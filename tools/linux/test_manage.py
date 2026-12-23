from pathlib import Path
import tempfile
import unittest
import zipfile

from tools.linux import manage
from tools.linux.build.prepare_project import prepare_project


class PackageTests(unittest.TestCase):
    def test_clean_project_keeps_startup_resources_without_a_uid_cache(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            settings = project / "project.godot"
            settings.write_text('[application]\nrun/main_scene="uid://scene"\n'
                                '[audio]\nbuses/default_bus_layout="uid://mix"\n'
                                '[autoload]\nLogger="*uid://other"\n')
            (project / "scenes").mkdir()
            (project / "scenes/menu.tscn").write_text('[gd_scene format=3 uid="uid://scene"]\n')
            (project / "mix.tres").write_text('[gd_resource type="AudioBusLayout" uid="uid://mix"]\n')

            prepare_project(project)

            self.assertEqual(settings.read_text(), '[application]\nrun/main_scene="res://scenes/menu.tscn"\n'
                             '[audio]\nbuses/default_bus_layout="res://mix.tres"\n'
                             '[autoload]\nLogger="*uid://other"\n')

    def test_unresolved_audio_bus_stops_packaging(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            (project / "project.godot").write_text('[audio]\nbuses/default_bus_layout="uid://missing"\n')
            with self.assertRaisesRegex(ValueError, "buses/default_bus_layout"):
                prepare_project(project)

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
