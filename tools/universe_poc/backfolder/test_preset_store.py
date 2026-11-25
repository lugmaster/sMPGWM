import tempfile
import unittest
from unittest.mock import patch
from preset_store import PresetStore


class PresetStoreTests(unittest.TestCase):
    def test_revision_and_independent_copy(self):
        with tempfile.TemporaryDirectory() as directory:
            store = PresetStore(directory)
            first, second = "a" * 32, "b" * 32
            asset = store.write(first, "sources/example/source.png", b"pixels")
            entry = {"asset_id": "example"}
            revision = store.save(first, "Original", {}, [entry, entry], [asset])
            self.assertEqual(len(store.load(first)["entries"]), 1)
            self.assertEqual(store.copy_revision(first, revision, second, "Copy"), revision)
            store.save(first, "Original", {}, [], [])
            self.assertEqual(len(store.load(first, revision)["entries"]), 1)
            store.path(first, asset["path"]).write_bytes(b"tampered")
            with self.assertRaises(ValueError):
                store.load(first, revision)
            self.assertEqual(len(store.load(second)["entries"]), 1)

    def test_collision_and_traversal(self):
        with tempfile.TemporaryDirectory() as directory:
            store = PresetStore(directory)
            preset = "a" * 32
            store.write(preset, "source.png", b"one")
            with self.assertRaises(ValueError):
                store.write(preset, "source.png", b"two")
            with self.assertRaises(ValueError):
                store.write(preset, "../escape", b"bad")

    def test_interrupted_publication_preserves_previous_revision(self):
        with tempfile.TemporaryDirectory() as directory:
            store = PresetStore(directory)
            preset = "a" * 32
            original = store.save(preset, "Before", {"value": 1}, [], [])
            with patch("preset_store.os.replace", side_effect=OSError("simulated interrupted save")):
                with self.assertRaises(OSError):
                    store.save(preset, "After", {"value": 2}, [], [])
            self.assertEqual(store.load(preset)["settings"], {"value": 1})
            self.assertEqual(store.load(preset, original)["settings"], {"value": 1})

    def test_windows_unsafe_references_rejected(self):
        with tempfile.TemporaryDirectory() as directory:
            store = PresetStore(directory)
            for reference in ("C:/elsewhere.png", "source.png:stream", "a//b", "a/./b", "a/../b", "a./b"):
                with self.subTest(reference=reference), self.assertRaises(ValueError):
                    store.path("a" * 32, reference)


if __name__ == "__main__":
    unittest.main()
