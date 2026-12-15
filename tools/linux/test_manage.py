"""Launcher tests with simulated processes. No Podman, game or Steam access."""
from contextlib import redirect_stderr, redirect_stdout
from io import StringIO
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
import zipfile

from tools.linux import manage


class LauncherTests(unittest.TestCase):
    container = "a" * 64

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.output = Path(temp.name)
        self.patch(manage, "OUTPUT", self.output)
        self.run = self.patch(subprocess, "run")
        self.run.return_value = subprocess.CompletedProcess([], 0, self.container + "\n")
        self.launch = self.patch(subprocess, "Popen")
        self.process = self.launch.return_value.__enter__.return_value
        self.process.stdout = ["\x1b[32mGame output\x1b[0m\n"]
        self.process.wait.return_value = 0
        self.console = redirect_stdout(StringIO())
        self.console.__enter__()
        self.addCleanup(self.console.__exit__, None, None, None)

    def patch(self, obj, key, *args):
        replacement = patch.object(obj, key, *args)
        self.addCleanup(replacement.stop)
        return replacement.start()

    def commands(self):
        return [call.args[0] for call in self.run.call_args_list]

    def log(self, name="run-game"):
        path, = (self.output / "logs").glob(f"{name}-*.log")
        return path.read_text(encoding="utf-8")

    def test_build_zips_only_the_fresh_export_and_preserves_linux_modes(self):
        folder = self.output / "new"
        folder.mkdir()
        (folder / manage.EXE).write_bytes(b"linux")
        (folder / "data").mkdir()
        (folder / "data" / "hidden.dll").write_bytes(b"assembly")
        archive = self.output / "output folder" / "sMPGWM_123456789_linux.zip"
        archive.parent.mkdir()
        build = self.patch(manage, "build")
        build.return_value = folder
        self.patch(manage.sys, "argv", ["manage.py", "build", "-c", "Debug", "--zip", str(archive)])
        manage.main()
        build.assert_called_once_with("Debug")
        self.launch.assert_not_called()
        self.run.assert_not_called()
        with zipfile.ZipFile(archive) as package:
            self.assertEqual(set(package.namelist()), {manage.EXE, "data/hidden.dll"})
            self.assertEqual(package.read("data/hidden.dll"), b"assembly")
            self.assertEqual(package.getinfo(manage.EXE).create_system, 3)
            self.assertEqual(package.getinfo(manage.EXE).external_attr >> 16, 0o100755)
            self.assertEqual(package.getinfo("data/hidden.dll").external_attr >> 16, 0o100644)

    def test_test_commands_are_disabled_by_default(self):
        for action in ("run-game", "test-data", "test-startup"):
            with self.subTest(action=action), patch.object(manage.sys, "argv", ["manage.py", action]):
                with redirect_stderr(StringIO()), self.assertRaises(SystemExit) as result:
                    manage.main()
                self.assertEqual(result.exception.code, 2)
        self.launch.assert_not_called()
        self.run.assert_not_called()

    def test_explicit_run_logs_and_closes_only_the_original_container(self):
        self.patch(manage.sys, "argv", ["manage.py", "run-game", "--enable-test"])
        manage.main()
        self.assertIn(self.container, self.launch.call_args.args[0])
        self.assertIs(self.launch.call_args.kwargs["stderr"], subprocess.STDOUT)
        self.assertIn("Game output\n", self.log())
        self.assertNotIn("\x1b", self.log())
        self.assertIn("Process exit code 0", self.log())
        self.assertEqual(self.commands()[1:], [
            ["podman", "exec", self.container, "smpgwm", "stop"],
            ["podman", "wait", self.container],
        ])

    def test_failed_game_and_stalled_steam(self):
        self.process.wait.return_value = 7
        self.run.side_effect = [self.run.return_value, self.run.return_value,
                                subprocess.TimeoutExpired("wait", 10), self.run.return_value]
        with self.assertRaises(subprocess.CalledProcessError) as failure:
            manage.steam("run-game", None)
        self.assertEqual(failure.exception.returncode, 7)
        self.assertIn("Process exit code 7", self.log())
        self.assertEqual(self.commands()[-1], ["podman", "stop", "--ignore", "--time", "15", self.container])

    def test_interruption_preserves_partial_log_and_requests_shutdown(self):
        def interrupted():
            yield "First line\n"
            raise KeyboardInterrupt

        self.process.stdout = interrupted()
        with self.assertRaises(KeyboardInterrupt):
            manage.steam("run-game", None)
        self.assertIn("First line\nInterrupted", self.log())
        self.assertIn(["podman", "exec", self.container, "smpgwm", "stop"], self.commands())

    def test_no_session_never_auto_starts_steam(self):
        self.run.return_value.stdout = ""
        with self.assertRaisesRegex(ValueError, "start-steam"):
            manage.steam("run-game", None)
        self.launch.assert_not_called()
        self.assertEqual(len(self.commands()), 1)

    def test_sign_in_and_dependency_checks_never_start_a_test(self):
        self.patch(manage, "latest").return_value = self.output
        manage.steam("start-steam", "Debug")
        manage.steam("check", "Debug")
        self.launch.assert_not_called()
        self.assertFalse((self.output / "logs").exists())
        self.assertFalse(any("game" in cmd for cmd in self.commands()))

    def test_offline_tests_keep_separate_logs_without_stopping_steam(self):
        self.patch(manage, "latest").return_value = self.output
        manage.test_data()
        self.process.stdout = ["Gameplay definitions and presentation assets are ready.\n",
                               "ERROR: Failed to initialize Steam.\n"]
        self.process.wait.return_value = 1
        manage.steam("test-startup", None)
        self.assertIn("Game output", self.log("test-data"))
        self.assertIn("Offline startup check passed", self.log("test-startup"))
        for call in self.launch.call_args_list:
            self.assertIn("--rm", call.args[0])
        self.assertFalse(any("stop" in cmd for cmd in self.commands()))
