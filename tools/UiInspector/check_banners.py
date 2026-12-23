"""Check localized large banners against the local game cache and optional UI snapshots."""

import argparse
import gc
import json
import re
from collections import Counter
from pathlib import Path

from check_tutorials import DEFAULT_CATALOG, DEFAULT_MANIFEST, inspect_bundle, region_hash, write_report
from scan_prefab_labels import asset_bundles

ASSET = "Assets/AssetBundles/Sprites/Banner/L/"
GACHA = "Assets/AssetBundles/Sprites/Gacha/Bg/"
SPRITE = re.compile(r"m_(?:event|gacha|common_event|common_gacha|mission|other)_[0-9]{4,8}")
OFFER = re.compile(r"page_(?:common_)?bg_[0-9]{4,8}_front")
HOME = re.compile(r"/Home%28Clone%29/View/UICanvas/BannerView/ListView/Viewport/Content/[^/]+/Banner$")
QUEST = re.compile(r"/QuestEventListView%28Clone%29/ListCanvas/ListRoot/ListView/Viewport/Content/[^/]+/trigger/banner$")
FRONT = re.compile(r"/Gacha%28Clone%29/View/BackgroundCanvas/BackgroundRoot/Background_Front$")


def fingerprint(image):
    """UiBannerArtRule checks the interior to exclude the decorative frame."""
    if image.size == (1920, 1080):
        return region_hash(image, (1920, 1080), (336, 425, 1520, 795))
    return region_hash(image, (300, 110), (10, 10, 290, 100))


def visible_rows(document):
    if document.get("schemaVersion") != 1 or document.get("truncated", True):
        raise ValueError("Use a complete UI Inspector v1 snapshot")
    nodes = [n for n in document["nodes"] if n["activeInHierarchy"]]
    captions = {}
    for n in nodes:
        if "/TSKHook.BannerTitle[" in n["path"] and n["texts"]:
            parent = n["path"].split("/TSKHook.BannerTitle[")[0]
            captions.setdefault(parent, []).extend(text["currentText"] for text in n["texts"])
    for n in nodes:
        path = re.sub(r"\[\d+\]", "", n["path"])
        location = ("home" if HOME.search(path) else "quest" if QUEST.search(path) else
                    "recruit" if FRONT.search(path) else None)
        if not location:
            continue
        match, w, h = (OFFER, 1920, 1080) if location == "recruit" else (SPRITE, 300, 110)
        for image in n["images"]:
            key = image.get("sprite")
            if image.get("enabled") and key and match.fullmatch(key):
                valid = (image.get("texture") == key and image.get("spriteRect") == [0, 0, w, h]
                         and image.get("textureWidth") == w and image.get("textureHeight") == h)
                yield location, key, valid, captions.get(n["path"], [])


def check(catalog, cache, manifest, snapshots, load, exact=False):
    rules = {}
    for rule in json.loads(manifest.read_text("utf-8-sig")).get("bannerCaptions", []):
        name = rule["sprite"]
        placement = rule.get("placement")
        valid = ((SPRITE.fullmatch(name) and placement is None) or
                 (OFFER.fullmatch(name) and placement in ("middle", "lower", "left", "left-high")))
        if not valid or name in rules:
            raise ValueError("Unknown or duplicate banner rule")
        rules[name] = rule

    def expected_hash(name):
        # Some BC3 decoders round differently from the live GPU. Never use
        # the offline digest as a replacement for a captured sprite digest.
        rule = rules.get(name, {})
        return rule.get("cacheRgbaSha256") or rule.get("sourceRgbaSha256")
    stats = Counter()
    seen = {}
    for snapshot in snapshots:
        count = 0
        for location, key, valid, titles in visible_rows(json.loads(snapshot.read_text("utf-8-sig"))):
            count += 1
            stats[location] += 1
            counts = seen.setdefault(key, Counter())
            if not valid:
                counts["unexpected_layout"] += 1
            elif exact and (key not in rules or titles != [rules[key]["title"]]):
                counts["unexpected_caption"] += 1
            elif not titles:
                counts["no_caption"] += 1
            else:
                counts["caption"] += 1
        if not count:
            raise ValueError("Snapshot has no active home, quest or recruitment artwork: " + snapshot.name)
    # Never assume a historical event from the catalog is active. Only inspect
    # translated assets and artwork actually seen on these game screens.
    wanted = {}
    for name in rules.keys() | seen.keys():
        directories = (ASSET,)
        if OFFER.fullmatch(name):
            if name in rules:
                directories = (GACHA+"adult/" if rules[name].get("variantFolder") else GACHA,)
            else:
                directories = (GACHA, GACHA+"adult/")
        for directory in directories:
            wanted[directory + name + ".png"] = name
    if not wanted:
        raise ValueError("No banner captions or relevant UI snapshots")
    rows = {}
    for names, path in asset_bundles(catalog, cache, stats, wanted.__contains__):
        selected = {wanted[n] for n in names}
        decoded = {}
        if path:
            try:
                decoded = inspect_bundle(load(path.read_bytes()), selected, fingerprint)
            except Exception:
                stats["bundle_errors"] += 1
            gc.collect()
        for name in selected:
            actual = decoded.get(name)
            expected = expected_hash(name)
            # Editions can share a layer ID while only one bundle is installed.
            # Do not let an uninstalled edition mask a verified local one.
            previous = rows.get(name)
            if previous and not path:
                continue
            if previous and previous["status"] != "not_cached":
                if actual and previous["observed"] == actual:
                    continue
                status = "ambiguous"
            elif not path:
                status = "not_cached"
            elif not actual:
                status = "unreadable"
            elif not expected:
                status = "new"
            else:
                status = "matched" if actual == expected else "changed"
            rows[name] = dict(sprite=name, status=status, expected=expected, observed=actual, ui=seen.get(name, {}))
    for name in set(wanted.values()) - rows.keys():
        rows[name] = dict(sprite=name, status="not_in_catalog", observed=None, ui=seen.get(name, {}),
                          expected=expected_hash(name))
    return [rows[name] for name in sorted(rows)], stats


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-path", type=Path, required=True)
    parser.add_argument("--catalog", type=Path, default=DEFAULT_CATALOG)
    parser.add_argument("--manifest", type=Path, default=DEFAULT_MANIFEST)
    parser.add_argument("--ui", action="append", type=Path, default=[], help="Repeat for home, quest or recruit UI snapshots")
    parser.add_argument("--exact", action="store_true", help="Require one verbatim simplified Chinese title per live row")
    parser.add_argument("--output", type=Path, help="Write a separate *.banners.jsonl report")
    parser.add_argument("--fail-on-change", action="store_true")
    args = parser.parse_args()
    if args.exact and not args.ui:
        parser.error("--exact needs at least one --ui file")
    if args.output:
        out = args.output.resolve()
        if (not out.name.endswith(".banners.jsonl") or out.is_relative_to(args.game_path.resolve())
                or out in {f.resolve() for f in [args.catalog, args.manifest, *args.ui]}):
            parser.error("Choose a separate *.banners.jsonl outside the game")
    try:
        import UnityPy
    except ImportError:
        parser.error("Install the optional UnityPy dependency in a local virtual environment")
    cache = args.game_path / "GameData/FANZAGAMES_twinkle_starknightsX"
    rows, stats = check(args.catalog, cache, args.manifest, args.ui, UnityPy.load, args.exact)
    if args.output:
        write_report(out, rows)
    statuses = Counter(row["status"] for row in rows)
    ui = Counter()
    for row in rows:
        ui.update(row["ui"])
    print(json.dumps({"banners": statuses, "stats": stats, "ui": ui}, sort_keys=True))
    for row in rows:
        if row["status"] != "matched" or set(row["ui"]) - {"caption"}:
            print(row["sprite"], row["status"], dict(row["ui"]))
    if statuses["ambiguous"] or statuses["unreadable"] or stats["unsupported"]:
        return 2
    if ui["unexpected_caption"] or ui["unexpected_layout"]:
        return 1
    return int(args.fail_on_change and bool(set(statuses) - {"matched", "not_cached"}))


if __name__ == "__main__":
    raise SystemExit(main())
