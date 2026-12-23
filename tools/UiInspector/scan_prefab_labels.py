"""List locally cached TSK UI labels for translation review. No running game needed."""

import argparse
import base64
import gc
import hashlib
import json
import re
import struct
from collections import Counter, defaultdict
from pathlib import Path
from tempfile import NamedTemporaryFile

PREFIXES = tuple("Assets/Prefabs/" + name + "/" for name in ("Popup", "View", "Common", "Presenter"))
EXCLUDED = re.compile(r"Adult|R18|Adventure|Debug|AppealMovie", re.I)
JAPANESE = re.compile(r"[\u3040-\u30ff\u3400-\u4dbf\u4e00-\u9fff]")
POSSIBLE_UTF8 = re.compile(rb"[\xe3-\xe9][\x80-\xbf][\x80-\xbf]")
HEX_ID = re.compile(r"[a-fA-F0-9]{32}")


def is_ui(name):
    return name.startswith(PREFIXES) and name.endswith(".prefab") and not EXCLUDED.search(name)


def number(data, pos):
    value = struct.unpack_from("<i", data, pos)[0]
    if value < 0 or value > len(data):
        raise ValueError("Invalid record size in Addressables catalog")
    return value


def metadata(data, pos):
    # Addressables' serialized object tag 7 is UTF-16 JSON with assembly and type names.
    if pos < 0 or data[pos] != 7:
        return {}
    pos += 1
    for _ in range(2):
        pos += 1 + data[pos]
    size = number(data, pos)
    return json.loads(data[pos + 4:pos + 4 + size].decode("utf-16-le"))


def ui_bundles(catalog, cache, stats):
    for _, path in asset_bundles(catalog, cache, stats, is_ui):
        if path is not None:
            yield path


def asset_bundles(catalog, cache, stats, accepts):
    """Find the owning bundle only. Never follow URLs or fetch absent dependencies."""
    doc = json.loads(catalog.read_text("utf-8-sig"))

    def decode(kind):
        return base64.b64decode(doc["m_" + kind + "DataString"], validate=True)

    entries, buckets, extra = decode("Entry"), decode("Bucket"), decode("Extra")
    if len(entries) != 4 + number(entries, 0) * 28:
        raise ValueError("Unsupported Addressables entry layout")
    records = list(struct.iter_unpack("<7i", memoryview(entries)[4:]))
    first, pos = [], 4
    for _ in range(number(buckets, 0)):
        count = number(buckets, pos + 4)
        first.append(struct.unpack_from("<I", buckets, pos + 8)[0] if count else None)
        pos += 8 + 4 * count
    if pos != len(buckets):
        raise ValueError("Unsupported Addressables bucket layout")
    requested = defaultdict(set)
    for identifier, _, dep, *_ in records:
        name = doc["m_InternalIds"][identifier]
        prefix, sep, tail = name.partition("#")
        if sep and prefix.isdigit():
            name = doc["m_InternalIdPrefixes"][int(prefix)] + tail
        if not accepts(name) or dep < 0:
            continue
        owner = first[dep]
        if owner is not None and owner < len(records) and records[owner][1] == 0:
            requested[owner].add(name)
    stats["requested"] = len(requested)
    root = cache.resolve()
    for owner in sorted(requested):
        md = metadata(extra, records[owner][4])
        key, version = md.get("m_BundleName", ""), md.get("m_Hash", "")
        if not HEX_ID.fullmatch(key) or not HEX_ID.fullmatch(version):
            stats["unsupported"] += 1
            yield requested[owner], None
            continue
        path = (root / key / version / "__data").resolve()
        if path.is_relative_to(root) and path.is_file():
            yield requested[owner], path
        else:
            stats["not_cached"] += 1
            yield requested[owner], None


def scan_bundle(env, labels, stats):
    roots = {obj.path_id: path.removeprefix("Assets/Prefabs/").removesuffix(".prefab")
             for path, obj in env.container.items() if is_ui(path)}
    if not roots:
        stats["no_ui_root"] += 1
        return
    stats["read"] += 1
    # Include named child prefabs embedded in UI bundles, e.g. MissionListItemView.
    objects = list(env.objects)
    parents, transforms, names = {}, {}, {}
    for obj in objects:
        kind = obj.type.name
        if kind not in ("GameObject", "RectTransform", "Transform"):
            continue
        record = obj.read_typetree()
        if kind == "GameObject":
            names[obj.path_id] = record["m_Name"]
        else:
            go = record["m_GameObject"]["m_PathID"]
            transforms[obj.path_id] = go
            parents[go] = record["m_Father"]["m_PathID"]
    for obj in objects:
        if obj.type.name != "MonoBehaviour" or not POSSIBLE_UTF8.search(obj.get_raw_data()):
            continue
        try:
            record = obj.read_typetree()
        except Exception:
            stats["unreadable_component"] += 1
            continue
        text = record.get("m_text") or record.get("m_Text")
        if not isinstance(text, str) or len(text) > 2000 or not JAPANESE.search(text):
            continue
        go = record["m_GameObject"]["m_PathID"]
        chain = []
        for _ in range(64):
            if not go or go in roots:
                break
            chain.append(names.get(go, "?").strip())
            go = transforms.get(parents.get(go))
        origin = roots.get(go)
        if not origin:
            if go or not chain or not re.fullmatch(r"[A-Za-z0-9_]+", chain[-1]):
                stats["unidentified"] += 1
                continue
            origin = "Nested/" + chain.pop()
        if EXCLUDED.search(origin) or any(EXCLUDED.search(s) for s in chain):
            continue
        labels[text].add("prefab:" + "/".join([origin, *reversed(chain[:3])]))
        stats["occurrences"] += 1
        stats["tmp" if record.get("m_text") else "legacy"] += 1


def write_labels(path, labels):
    path.parent.mkdir(exist_ok=True, parents=True)
    temp = NamedTemporaryFile("w", encoding="utf-8", dir=path.parent, delete=False)
    try:
        with temp as file:
            for text in sorted(labels):
                row = dict(schemaVersion=1, source=text, sourceHash=hashlib.sha256(text.encode()).hexdigest(),
                           translation="", status="needs_review", origins=sorted(labels[text])[:4])
                file.write(json.dumps(row, ensure_ascii=False, separators=(",", ":")) + "\n")
        Path(temp.name).replace(path)
    finally:
        Path(temp.name).unlink(missing_ok=True)


def main():
    default = (Path.home() / "AppData/LocalLow/FANZAGAMES/twinkle_starknightsX"
               / "com.unity.addressables/catalog_0.0.0.json")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-path", type=Path, required=True)
    parser.add_argument("--catalog", type=Path, default=default)
    parser.add_argument("--output", type=Path, required=True, help="Review candidates only, e.g. .local/prefabs.jsonl")
    args = parser.parse_args()
    out = args.output.resolve()
    if out.suffix != ".jsonl" or out.name.lower() in {"static-ui.jsonl", "ui_preview.jsonl", "ui_translations.jsonl"}:
        parser.error("Use a separate .jsonl report path")
    if out.is_relative_to(args.game_path.resolve()):
        parser.error("Keep reports outside the game directory")
    try:
        import UnityPy
    except ImportError:
        parser.error("Install the optional UnityPy dependency in a local virtual environment")
    stats = Counter()
    labels = defaultdict(set)
    cache = args.game_path / "GameData/FANZAGAMES_twinkle_starknightsX"
    for path in ui_bundles(args.catalog, cache, stats):
        try:
            scan_bundle(UnityPy.load(path.read_bytes()), labels, stats)
        except Exception as exc:
            stats["read_errors"] += 1
            print(f"Skipped {path.parent.name} ({type(exc).__name__})")
        gc.collect()
    if not labels:
        parser.error("No cached interface labels found. Check the catalog and game paths.")
    write_labels(out, labels)
    print(json.dumps(dict(unique=len(labels), **stats), sort_keys=True))
    return 1 if stats["read_errors"] else 0


if __name__ == "__main__":
    raise SystemExit(main())
