"""No game cache, Unity, or third-party image decoder required."""

import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "tools/UiInspector"))
import check_tutorials as scan


class Page:
    size = (1024, 1024)

    def crop(self, rectangle):
        assert rectangle == (16, 232, 1008, 792)
        return self

    def convert(self, mode):
        assert mode == "RGBA"
        return self

    def getchannel(self, channel):
        assert channel == "A"
        return self

    def getextrema(self):
        return 0, 255

    def tobytes(self):
        return bytes([1, 2, 3, 255, 4, 5, 6, 0])


class TutorialsTest(unittest.TestCase):
    def test_only_hidden_colours_are_normalized(self):
        ref = hashlib.sha256(bytes([1, 2, 3, 255, 0, 0, 0, 0])).hexdigest()
        self.assertEqual(scan.fingerprint(Page()), ref)
        with self.assertRaises(ValueError):
            scan.fingerprint(SimpleNamespace(size=(1000, 400)))

    def test_report_keeps_paths_not_only_file_names(self):
        prefix = "Assets/AssetBundles/Sprites/SubTutorial/"
        self.assertTrue(scan.PAGE.fullmatch(prefix + "Minigame/Minigame1/080_01.png"))
        self.assertFalse(scan.PAGE.fullmatch(prefix + "../001_01.png"))
        self.assertFalse(scan.PAGE.fullmatch(prefix + "001_01.jpg"))
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            f = root / "local"
            f.write_bytes(b"test")
            digest = scan.fingerprint(Page())
            keys = [("080_01", digest), ("080_01", "b"*64), ("001_01", "a"*64), ("004_01", digest)]
            manifest = root / "manifest.json"
            manifest.write_text(json.dumps({"tutorials": [dict(sprite=k, sourceRgbaSha256=v)
                                                              for k, v in keys]}), "utf8")
            groups = [({prefix + "Minigame/Minigame1/080_01.png"}, f),
                      ({prefix + "Minigame/Minigame2/080_01.png"}, None),
                      ({prefix + name + ".png" for name in ("001_01", "002_01", "003_01")}, f)]
            def texture(name):
                return SimpleNamespace(type=SimpleNamespace(name="Texture2D"),
                                       read=lambda: SimpleNamespace(m_Name=name, image=Page()))

            def load(data):
                self.assertEqual(data, b"test")
                return SimpleNamespace(objects=[texture("080_01"), texture("001_01"), texture("002_01")])

            with patch.object(scan, "asset_bundles", return_value=groups):
                rows, stats = scan.check(None, root, manifest, load)
            self.assertEqual(stats, {})
            self.assertEqual({r["page"]: r["status"] for r in rows}, {
                "Minigame/Minigame1/080_01": "matched", "Minigame/Minigame2/080_01": "not_cached",
                "001_01": "changed", "002_01": "new", "003_01": "unreadable", "004_01": "not_in_catalog"})
            report = root / "local.tutorials.jsonl"
            scan.write_report(report, rows)
            self.assertEqual(list(map(json.loads, report.read_bytes().splitlines())), rows)


if __name__ == "__main__":
    unittest.main()
