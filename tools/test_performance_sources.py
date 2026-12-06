"""Run with: python -m unittest tools.test_performance_sources."""

from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

from tools.performance_sources import FIXTURES, import_project_if_needed, select_source_root, source_identity, stage_project


class PerformanceSourceTests(unittest.TestCase):
    def make_source(self, root, content):
        game = root / "sMPGWM.Game"
        game.mkdir(parents=True)
        (game / "sMPGWM.csproj").write_text("<Project />")
        (game / "Game.cs").write_text(content)
        (game / "config.cfg").write_text(content + " configuration")
        return game

    def test_default_selects_current_source_and_explicit_root_selects_archive(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            harness, archive = root / "harness", root / "archive"
            self.make_source(harness, "current")
            self.make_source(archive, "baseline")
            self.assertEqual(select_source_root(harness), harness.resolve())
            self.assertEqual(select_source_root(harness, archive), archive.resolve())

    def test_missing_source_project_fails_before_staging(self):
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaisesRegex(ValueError, "has no sMPGWM.Game/sMPGWM.csproj"):
                select_source_root(Path(directory), Path(directory) / "missing")

    def test_archive_production_and_current_fixtures_are_staged_together(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            harness, archive, staged = root / "harness", root / "archive", root / "staged"
            self.make_source(harness, "current production")
            baseline = self.make_source(archive, "baseline production")
            (baseline / "obj").mkdir()
            (baseline / "obj/generated.cs").write_text("must not stage")
            (baseline / "addons/godot_advanced_logger/editor").mkdir(parents=True)
            (baseline / "addons/godot_advanced_logger/editor/EditorUi.cs").write_text("required plugin source")
            (baseline / ".godot/editor").mkdir(parents=True)
            (baseline / ".godot/editor/cache").write_text("must not stage")
            for source, value in ((harness, "current fixture"), (archive, "obsolete fixture")):
                fixtures = source / "tools/fixtures"
                fixtures.mkdir(parents=True)
                for name in FIXTURES:
                    (fixtures / (name + ".cs.txt")).write_text(value + " " + name)
            verification = stage_project(select_source_root(harness, archive), harness, staged)
            self.assertEqual((staged / "Game.cs").read_text(), "baseline production")
            self.assertEqual((staged / "config.cfg").read_text(), "baseline production configuration")
            self.assertFalse((staged / "obj").exists())
            self.assertFalse((staged / ".godot/editor").exists())
            self.assertEqual((staged / "addons/godot_advanced_logger/editor/EditorUi.cs").read_text(), "required plugin source")
            for name in FIXTURES:
                self.assertEqual((verification / (name + ".cs")).read_text(), "current fixture " + name)

    def test_archive_inside_another_checkout_does_not_inherit_its_revision(self):
        with tempfile.TemporaryDirectory() as directory:
            parent = Path(directory).resolve()
            archive = parent / "archive"
            archive.mkdir()
            with patch("tools.performance_sources.subprocess.run", return_value=subprocess.CompletedProcess([], 0, str(parent))):
                with patch("tools.performance_sources.subprocess.check_output") as git:
                    identity, diff = source_identity(archive, "baseline-commit")
            self.assertEqual(identity["revision"], "baseline-commit")
            self.assertIsNone(identity["gitRevision"])
            self.assertIsNone(identity["gitStatus"])
            self.assertEqual(diff, b"")
            git.assert_not_called()

    def test_checkout_identity_and_diff_use_selected_root(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory).resolve()
            with patch("tools.performance_sources.subprocess.run", return_value=subprocess.CompletedProcess([], 0, str(root))):
                with patch("tools.performance_sources.subprocess.check_output", side_effect=["abc123\n", " M Game.cs\n", b"source diff"]) as git:
                    identity, diff = source_identity(root)
            self.assertEqual(identity["revision"], "abc123")
            self.assertEqual(identity["gitRevision"], "abc123")
            self.assertEqual(identity["gitStatus"], " M Game.cs\n")
            self.assertEqual(diff, b"source diff")
            for call in git.call_args_list:
                self.assertEqual(call.kwargs["cwd"], root)

    def test_unlabeled_archive_revision_remains_unknown(self):
        with tempfile.TemporaryDirectory() as directory:
            with patch("tools.performance_sources.subprocess.run", return_value=subprocess.CompletedProcess([], 128, "")):
                identity, diff = source_identity(Path(directory))
            self.assertIsNone(identity["revision"])
            self.assertEqual(diff, b"")


    def test_existing_import_cache_does_not_launch_editor(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            (project / ".godot/imported").mkdir(parents=True)
            with patch("tools.performance_sources.subprocess.run") as run:
                self.assertFalse(import_project_if_needed(project, "engine", project / "import.log", {}))
            run.assert_not_called()

    def test_missing_import_cache_runs_checked_editor_with_isolated_environment(self):
        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            environment = {"APPDATA": str(project / "isolated")}
            with patch("tools.performance_sources.subprocess.run", return_value=subprocess.CompletedProcess([], 0)) as run:
                self.assertTrue(import_project_if_needed(project, "engine", project / "import.log", environment))
            self.assertEqual(run.call_args.args[0],
                             ["engine", "--headless", "--editor", "--path", str(project), "--import", "--quit"])
            self.assertEqual(run.call_args.kwargs["env"], environment)
            self.assertEqual(run.call_args.kwargs["timeout"], 600)
            self.assertTrue((project / "import.log").is_file())

    def test_failed_import_is_reported_and_log_preserved(self):
        def fail(*args, **kwargs):
            kwargs["stdout"].write("import failure details")
            return subprocess.CompletedProcess(args[0], 2)

        with tempfile.TemporaryDirectory() as directory:
            project = Path(directory)
            log = project / "import.log"
            with patch("tools.performance_sources.subprocess.run", side_effect=fail):
                with self.assertRaisesRegex(RuntimeError, r"import failed \(2\)"):
                    import_project_if_needed(project, "engine", log, {})
            self.assertEqual(log.read_text(), "import failure details")


if __name__ == "__main__":
    unittest.main()
