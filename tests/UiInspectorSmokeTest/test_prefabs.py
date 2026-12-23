"""Local prefab review fixtures. No game, UnityPy or downloaded assets required."""

import base64
import hashlib
import importlib.util
import json
import struct
import tempfile
import unittest
from collections import Counter, defaultdict
from pathlib import Path
from types import SimpleNamespace as Item

script = Path(__file__).resolve().parents[2] / "tools/UiInspector/scan_prefab_labels.py"
spec = importlib.util.spec_from_file_location("prefabs", script)
scan = importlib.util.module_from_spec(spec)
spec.loader.exec_module(scan)


def obj(kind, index, **data):
    return Item(type=Item(name=kind), path_id=index, read_typetree=lambda: data,
                get_raw_data=lambda: json.dumps(data, ensure_ascii=False).encode())


class PrefabsTest(unittest.TestCase):
    def test_catalog_uses_owning_cached_ui_bundle_only(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            catalog = root / "catalog.json"
            key, version = "a" * 32, "1" * 32
            file = root / key / version / "__data"
            file.parent.mkdir(parents=True)
            file.write_bytes(b"local fixture")
            def extra(k):
                payload = json.dumps({"m_BundleName": k, "m_Hash": version}).encode("utf-16-le")
                return b"\x07\0\0" + struct.pack("<i", len(payload)) + payload
            data = extra(key)
            rows = [(0, 0, -1, 0), (0, 0, -1, len(data)), (1, 1, 0, -1), (2, 1, 1, -1)]
            b64 = lambda data: base64.b64encode(data).decode("ascii")
            doc = {"m_InternalIdPrefixes": ["Assets/Prefabs/"],
                   "m_InternalIds": ["example.bundle", "0#Popup/Home/Menu.prefab", "0#View/Debug/Developer.prefab"],
                   "m_BucketDataString": b64(struct.pack("<8i", 2, 0, 2, 0, 1, 0, 1, 1)),
                   "m_EntryDataString": b64(struct.pack("<i", len(rows)) + b"".join(
                       struct.pack("<7i", identifier, provider, bucket, -1, offset, -1, -1)
                       for identifier, provider, bucket, offset in rows)),
                   "m_ExtraDataString": b64(data + extra("../other"))}
            catalog.write_text(json.dumps(doc), encoding="utf-8")
            stats = Counter()
            self.assertEqual(list(scan.ui_bundles(catalog, root, stats)), [file.resolve()])
            self.assertEqual(stats, {"requested": 1})
            file.unlink()
            self.assertFalse(list(scan.ui_bundles(catalog, root, stats)))
            self.assertEqual(stats["not_cached"], 1)
            doc["m_InternalIds"][2] = "0#View/Menu.prefab"
            catalog.write_text(json.dumps(doc), encoding="utf-8")
            self.assertFalse(list(scan.ui_bundles(catalog, root, stats)))
            self.assertEqual(stats["unsupported"], 1)

    def test_nested_labels_are_distinct_from_container_roots(self):
        source = "残り２回\n"
        objs = [obj("GameObject", 2, m_Name="Title"), obj("GameObject", 3, m_Name="MenuItemView"),
                obj("RectTransform", 11, m_GameObject={"m_PathID": 1}, m_Father={"m_PathID": 0}),
                obj("RectTransform", 12, m_GameObject={"m_PathID": 2}, m_Father={"m_PathID": 11}),
                obj("MonoBehaviour", 20, m_GameObject={"m_PathID": 2}, m_text=source),
                obj("MonoBehaviour", 21, m_GameObject={"m_PathID": 3}, m_Text=source),
                obj("MonoBehaviour", 22, m_GameObject={"m_PathID": 1}, m_text="12345")]
        env = Item(container={"Assets/Prefabs/View/Menu.prefab": Item(path_id=1)}, objects=objs)
        labels, stats = defaultdict(set), Counter()
        scan.scan_bundle(env, labels, stats)
        self.assertEqual(labels, {source: {"prefab:View/Menu/Title", "prefab:Nested/MenuItemView"}})
        self.assertEqual((stats["tmp"], stats["legacy"]), (1, 1))
        with tempfile.TemporaryDirectory() as tmp:
            output = Path(tmp) / "test.jsonl"
            scan.write_labels(output, labels)
            first = output.read_bytes()
            scan.write_labels(output, labels)
            self.assertEqual(output.read_bytes(), first)
            item = json.loads(first)
            self.assertEqual(item["status"], "needs_review")
            self.assertEqual(item["translation"], "")
            self.assertEqual(item["sourceHash"], hashlib.sha256(source.encode()).hexdigest())
        env.container = {"Assets/Prefabs/View/Debug.prefab": Item(path_id=1)}
        scan.scan_bundle(env, {}, stats)
        self.assertEqual(stats["no_ui_root"], 1)


if __name__ == "__main__":
    unittest.main()
