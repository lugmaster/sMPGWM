"""Run with: python -m unittest tools.test_run_tests."""

from contextlib import redirect_stdout
from io import StringIO
import subprocess
import unittest
from unittest.mock import patch

from tools import run_tests


class TestRunnerTests(unittest.TestCase):
    def run_runner(self, arguments, return_codes):
        output = StringIO()
        results = [subprocess.CompletedProcess([], code) for code in return_codes]
        with patch.object(run_tests.subprocess, "run", side_effect=results) as run:
            with redirect_stdout(output):
                exit_code = run_tests.main(arguments)
        return exit_code, run.call_args_list, output.getvalue()

    def test_groups_partition_schema_fixtures_and_exclude_direct_godot_cases(self):
        groups = dict(run_tests.test_groups())
        schema = "sMPGWM.Tests.ItemSystem.ItemDefinitionSchemaTests."
        bounds = "sMPGWM.Tests.ItemSystem.DefinitionValueBoundsTests."
        version = "sMPGWM.Tests.FileLoader.DefinitionVersionTests."
        gameplay = "sMPGWM.Tests.GameplayDefinitionSchemaTests."
        self.assertEqual(groups, {
            "item-schema": f"(FullyQualifiedName~{schema})&TestCategory!=Godot",
            "item-bounds": f"(FullyQualifiedName~{bounds})&TestCategory!=Godot",
            "version-schema": f"(FullyQualifiedName~{version})&TestCategory!=Godot",
            "gameplay-schema": f"(FullyQualifiedName~{gameplay})&TestCategory!=Godot",
            "remaining": f"(FullyQualifiedName!~{schema}&FullyQualifiedName!~{bounds}&FullyQualifiedName!~{version}&FullyQualifiedName!~{gameplay})&TestCategory!=Godot",
        })

    def test_user_filter_intersects_every_group_without_changing_or_precedence(self):
        user_filter = "FullyQualifiedName~Weapons|FullyQualifiedName~Items"
        plain = dict(run_tests.test_groups())
        filtered = dict(run_tests.test_groups(user_filter))
        self.assertEqual(filtered.keys(), plain.keys())
        for name, selection in plain.items():
            self.assertEqual(filtered[name], f"{selection}&({user_filter})")

    def test_build_failure_stops_before_starting_any_test_process(self):
        exit_code, calls, _ = self.run_runner([], [2])
        self.assertEqual(exit_code, 2)
        self.assertEqual(len(calls), 1)
        self.assertEqual(calls[0].args[0][:2], ["dotnet", "build"])

    def test_successful_build_is_followed_by_separate_test_processes_without_rebuilds(self):
        exit_code, calls, _ = self.run_runner(["--configuration", "Release"], [0] * 6)
        self.assertEqual(exit_code, 0)
        self.assertEqual(len(calls), 6)
        self.assertEqual(calls[0].args[0][:2], ["dotnet", "build"])
        result_directories = set()
        filters = []
        for call in calls[1:]:
            command = call.args[0]
            self.assertEqual(command[:2], ["dotnet", "test"])
            self.assertIn("--no-build", command)
            self.assertEqual(command[command.index("--configuration") + 1], "Release")
            filters.append(command[command.index("--filter") + 1])
            result_directories.add(command[command.index("--results-directory") + 1])
        self.assertEqual(filters, [selection for _, selection in run_tests.test_groups()])
        self.assertEqual(len(result_directories), 5)

    def test_failed_group_does_not_skip_later_groups_and_sets_failure_exit_code(self):
        exit_code, calls, output = self.run_runner(["--no-build"], [1, 0, 0, 0, 3])
        self.assertEqual(exit_code, 1)
        self.assertEqual(len(calls), 5)
        for call in calls:
            self.assertEqual(call.args[0][:2], ["dotnet", "test"])
            self.assertIn("--no-build", call.args[0])
        self.assertIn("Failed test groups: item-schema, remaining", output)
        self.assertNotIn("All test groups passed", output)


if __name__ == "__main__":
    unittest.main()
