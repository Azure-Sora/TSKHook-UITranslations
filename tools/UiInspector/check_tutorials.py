"""Compare the tutorial caption manifest to the current local Addressables cache."""

import argparse
import gc
import hashlib
import json
import re
from collections import Counter, defaultdict
from pathlib import Path
from tempfile import NamedTemporaryFile

from scan_prefab_labels import asset_bundles

PAGE = re.compile(r"Assets/AssetBundles/Sprites/SubTutorial/(?:[A-Za-z0-9_-]+/)*([0-9]{3}_[0-9]{2})\.png")
DEFAULT_CATALOG = (Path.home() / "AppData/LocalLow/FANZAGAMES/twinkle_starknightsX"
                   / "com.unity.addressables/catalog_0.0.0.json")
DEFAULT_MANIFEST = Path(__file__).resolve().parents[2] / "translations/images/ui_images/manifest.json"


def fingerprint(image):
    """Match UiTutorialRule.Matches in Unity. The interior uses top-down, straight RGBA bytes."""
    return region_hash(image, (1024, 1024), (16, 232, 1008, 792))


def region_hash(image, size, box):
    if image.size != size:
        raise ValueError("Unknown texture dimensions")
    interior = image.crop(box).convert("RGBA")
    data = interior.tobytes()
    if interior.getchannel("A").getextrema()[0] == 0:
        data = bytearray(data)
        for offset, alpha in enumerate(data[3::4]):
            if not alpha:
                data[offset*4:offset*4+3] = b"\0\0\0"
    return hashlib.sha256(data).hexdigest()


def inspect_bundle(env, wanted, identify=fingerprint):
    textures = {}
    for obj in env.objects:
        if obj.type.name != "Texture2D":
            continue
        tex = obj.read()
        key = tex.m_Name
        if key in wanted:
            if key in textures:
                raise ValueError("Ambiguous texture")
            textures[key] = identify(tex.image)
    return textures


def check(catalog, cache, manifest, load):
    known = defaultdict(set)
    for page in json.loads(manifest.read_text("utf-8-sig")).get("tutorials", []):
        variants = known[page["sprite"]]
        if page["sourceRgbaSha256"] in variants:
            raise ValueError("Duplicate tutorial sprite and digest")
        variants.add(page["sourceRgbaSha256"])
    rows = {}
    stats = Counter()
    for names, path in asset_bundles(catalog, cache, stats, PAGE.fullmatch):
        wanted = {PAGE.fullmatch(name).group(1) for name in names}
        snapshots = {}
        if path:
            try:
                snapshots = inspect_bundle(load(path.read_bytes()), wanted)
            except Exception:
                stats["bundle_errors"] += 1
            gc.collect()
        for full in sorted(names):
            name = PAGE.fullmatch(full).group(1)
            key = full.split("/SubTutorial/")[1][:-4]
            actual = snapshots.get(name)
            if key in rows or len(wanted) != len(names):
                status = "ambiguous"
            elif not path:
                status = "not_cached"
            elif not actual:
                status = "unreadable"
            elif name not in known:
                status = "new"
            elif actual not in known[name]:
                status = "changed"
            else:
                status = "matched"
            rows[key] = dict(page=key, sprite=name, status=status,
                             expected=sorted(known.get(name, [])), observed=actual)
    if not rows:
        raise ValueError("No known tutorial paths in the selected catalog")
    for name in known.keys() - {row["sprite"] for row in rows.values()}:
        rows[name] = dict(page=name, sprite=name, status="not_in_catalog", expected=sorted(known[name]), observed=None)
    return [rows[key] for key in sorted(rows)], stats


def write_report(path, rows):
    path.parent.mkdir(parents=True, exist_ok=True)
    file = NamedTemporaryFile("w", encoding="utf-8", dir=path.parent, delete=False)
    try:
        with file as output:
            for row in rows:
                output.write(json.dumps(row) + "\n")
        Path(file.name).replace(path)
    finally:
        Path(file.name).unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-path", type=Path, required=True)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    parser.add_argument("--manifest", type=Path, default=DEFAULT_MANIFEST)
    parser.add_argument("--output", type=Path, help="Write a separate *.tutorials.jsonl report")
    parser.add_argument("--fail-on-change", action="store_true")
    args = parser.parse_args()
    if args.output:
        out = args.output.resolve()
        if (not out.name.endswith(".tutorials.jsonl") or out.is_relative_to(args.game_path.resolve())
                or out in (args.catalog.resolve(), args.manifest.resolve())):
            parser.error("Choose a separate *.tutorials.jsonl path outside the game")
    try:
        import UnityPy
    except ImportError:
        parser.error("Install the optional UnityPy dependency in a local virtual environment")
    cache = args.game_path / "GameData/FANZAGAMES_twinkle_starknightsX"
    rows, stats = check(args.catalog, cache, args.manifest, UnityPy.load)
    if args.output:
        write_report(out, rows)
    statuses = Counter(row["status"] for row in rows)
    print(json.dumps({"pages": dict(statuses), "bundles": dict(stats)}, sort_keys=True))
    for status in sorted(set(statuses) - {"matched"}):
        print(status, ", ".join(row["page"] for row in rows if row["status"] == status))
    if statuses["ambiguous"] or statuses["unreadable"] or stats["unsupported"]:
        return 2
    return int(args.fail_on_change and bool(set(statuses) - {"matched", "not_cached"}))


if __name__ == "__main__":
    raise SystemExit(main())
