from pathlib import Path
import tempfile
import unittest
import zipfile

from tools.linux import manage


class PackageTests(unittest.TestCase):
    def test_zip_preserves_layout_and_only_marks_the_game_executable(self):
        with tempfile.TemporaryDirectory() as directory:
            folder = Path(directory) / "export"
            (folder / "data").mkdir(parents=True)
            (folder / manage.EXE).write_bytes(b"linux")
            (folder / "data/hidden.dll").write_bytes(b"assembly")
            archive = Path(directory) / "game.zip"

            manage.write_linux_zip(folder, archive)

            with zipfile.ZipFile(archive) as package:
                self.assertEqual(set(package.namelist()), {manage.EXE, "data/hidden.dll"})
                self.assertEqual(package.read("data/hidden.dll"), b"assembly")
                self.assertEqual(package.getinfo(manage.EXE).create_system, 3)
                self.assertEqual(package.getinfo(manage.EXE).external_attr >> 16, 0o100755)
                self.assertEqual(package.getinfo("data/hidden.dll").external_attr >> 16, 0o100644)
