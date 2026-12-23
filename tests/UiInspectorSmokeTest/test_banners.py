"""Banner checks with synthetic Inspector snapshots and texture objects."""

import json
from pathlib import Path
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools/UiInspector"))
import check_banners as scan
from test_tutorials import Page


class Banner(Page):
    size = (300, 110)

    def crop(self, rectangle):
        assert rectangle == (10, 10, 290, 100)
        return self


class Offer(Page):
    size = (1920, 1080)

    def crop(self, rectangle):
        assert rectangle == (336, 425, 1520, 795)
        return self


def row(name, title=None, quest=False):
    parent = ("/QuestEventListView%28Clone%29[0]/ListCanvas[0]/ListRoot[0]/ListView[0]/Viewport[0]"
              "/Content[0]/item2[2]/trigger[0]/banner[0]" if quest else
              "/Home%28Clone%29[0]/View[0]/UICanvas[1]/BannerView[4]/ListView[0]/Viewport[0]/Content[0]/0[0]/Banner[0]")
    result = [dict(path=parent, activeInHierarchy=True, texts=[], images=[
        dict(enabled=True, sprite=name, texture=name, spriteRect=[0, 0, 300, 110], textureWidth=300, textureHeight=110)])]
    if title:
        result.append(dict(path=parent+"/TSKHook.BannerTitle[0]/Title[0]", activeInHierarchy=True, images=[],
                           texts=[dict(currentText=title)]))
    return result


class BannerTest(unittest.TestCase):
    def test_verifies_game_and_cache_independently(self):
        name = "page_bg_0200_front"
        path = ("/Gacha%28Clone%29[0]/View[0]/BackgroundCanvas[0]/BackgroundRoot[0]/Background_Front[3]")
        fixture = row(name, "活动")
        fixture[0]["path"] = path
        fixture[0]["images"][0].update(spriteRect=[0, 0, 1920, 1080], textureWidth=1920, textureHeight=1080)
        fixture[1]["path"] = path+"/TSKHook.BannerTitle[0]/Title[0]"
        document = dict(schemaVersion=1, truncated=False, nodes=fixture)
        self.assertEqual(list(scan.visible_rows(document)), [("recruit", name, True, ["活动"])])
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            snapshot = root / "snapshot.json"
            snapshot.write_text(json.dumps(document), "utf8")
            manifest = root / "manifest.json"
            manifest.write_text(json.dumps({"bannerCaptions": [dict(
                sprite=name, placement="lower", title="活动", sourceRgbaSha256="a"*64,
                cacheRgbaSha256=scan.fingerprint(Offer()))]}), "utf8")

            def bundles(catalog, cache, stats, accepts):
                key = scan.GACHA + name + ".png"
                self.assertTrue(accepts(key))
                self.assertFalse(accepts(scan.ASSET + name + ".png"))
                self.assertFalse(accepts(scan.GACHA + "page_bg_0201_front.png"))
                yield {key}, snapshot

            texture = SimpleNamespace(type=SimpleNamespace(name="Texture2D"),
                                      read=lambda: SimpleNamespace(m_Name=name, image=Offer()))
            with patch.object(scan, "asset_bundles", bundles):
                rows, stats = scan.check(None, root, manifest, [snapshot],
                                         lambda _: SimpleNamespace(objects=[texture]), True)
            self.assertEqual(stats, {"recruit": 1})
            self.assertEqual(rows[0]["status"], "matched")
            self.assertEqual(rows[0]["ui"], {"caption": 1})

    def test_restrict_to_live_large_banners(self):
        fixture = dict(schemaVersion=1, truncated=False, nodes=row("m_gacha_0358", "标题")+row("m_event_7028", quest=True))
        self.assertEqual(list(scan.visible_rows(fixture)), [
            ("home", "m_gacha_0358", True, ["标题"]), ("quest", "m_event_7028", True, [])])
        fixture["nodes"][0]["path"] = "/GachaListView%28Clone%29[0]/Banner[0]"
        fixture["nodes"][2]["images"][0]["spriteRect"] = [0, 0, 240, 90]
        self.assertEqual(list(scan.visible_rows(fixture)), [("quest", "m_event_7028", False, [])])
        fixture["truncated"] = True
        with self.assertRaises(ValueError):
            list(scan.visible_rows(fixture))

    def test_report_only_selected_identifiers(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            src = root / "src"
            src.write_bytes(b"fixture")
            manifest = root / "manifest.json"
            snapshot = root / "snapshot.json"
            digest = scan.fingerprint(Banner())
            manifest.write_text(json.dumps({"bannerCaptions": [
                dict(sprite="m_event_1234", sourceRgbaSha256=digest, title="活动"),
                dict(sprite="m_gacha_1000", sourceRgbaSha256="b"*64, title="招募"),
                dict(sprite="m_event_2001", sourceRgbaSha256="c"*64, title="旧活动")]}), "utf8")
            snapshot.write_text(json.dumps(dict(schemaVersion=1, truncated=False,
                                                nodes=row("m_gacha_2000")+row("m_event_1234", "错位", True))), "utf8")

            def bundles(catalog, cache, stats, accepts):
                self.assertFalse(accepts(scan.ASSET + "m_event_4444.png"))
                self.assertFalse(accepts(scan.ASSET.replace("/L/", "/S/") + "m_gacha_1000.png"))
                self.assertTrue(accepts(scan.ASSET + "m_gacha_2000.png"))
                yield {scan.ASSET+n+".png" for n in ("m_event_1234", "m_gacha_1000", "m_gacha_2000")}, src

            def texture(name):
                return SimpleNamespace(type=SimpleNamespace(name="Texture2D"),
                                       read=lambda: SimpleNamespace(m_Name=name, image=Banner()))

            def load(data):
                self.assertEqual(data, b"fixture")
                return SimpleNamespace(objects=[texture(n) for n in ("m_event_1234", "m_gacha_1000", "m_gacha_2000")])

            with patch.object(scan, "asset_bundles", bundles):
                rows, stats = scan.check(None, root, manifest, [snapshot], load, True)
            self.assertEqual(stats, {"home": 1, "quest": 1})
            self.assertEqual({r["sprite"]: r["status"] for r in rows}, {
                "m_event_1234": "matched", "m_gacha_1000": "changed",
                "m_gacha_2000": "new", "m_event_2001": "not_in_catalog"})
            self.assertEqual(rows[0]["ui"], {"unexpected_caption": 1})
            self.assertNotIn("错位", json.dumps(rows, ensure_ascii=False))


if __name__ == "__main__":
    unittest.main()
