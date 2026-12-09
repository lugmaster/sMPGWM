"""Run the .NET suite in separate processes for the schema-heavy fixtures."""

import argparse
from pathlib import Path
import subprocess


ISOLATED_FIXTURES = (
    ("item-schema", "sMPGWM.Tests.ItemSystem.ItemDefinitionSchemaTests"),
    ("item-bounds", "sMPGWM.Tests.ItemSystem.DefinitionValueBoundsTests"),
    ("version-schema", "sMPGWM.Tests.FileLoader.DefinitionVersionTests"),
    ("gameplay-schema", "sMPGWM.Tests.GameplayDefinitionSchemaTests"),
)


def test_groups(test_filter=None):
    groups = [(name, f"FullyQualifiedName~{fixture}.") for name, fixture in ISOLATED_FIXTURES]
    remainder = "&".join(f"FullyQualifiedName!~{fixture}." for _, fixture in ISOLATED_FIXTURES)
    groups.append(("remaining", remainder))
    for name, selection in groups:
        # Godot cases run through GodotIntegrationTests in the remaining group.
        selection = f"({selection})&TestCategory!=Godot"
        if test_filter:
            selection += f"&({test_filter})"
        yield name, selection


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--no-build", action="store_true", help="Use the existing test build.")
    parser.add_argument("--configuration", default="Debug")
    parser.add_argument("--filter", help="Intersect every group with a dotnet test filter.")
    args = parser.parse_args(argv)
    root = Path(__file__).resolve().parents[1]
    project = root / "sMPGWM.Tests/sMPGWM.Tests.csproj"
    if not args.no_build:
        result = subprocess.run(
            ["dotnet", "build", str(project), "--configuration", args.configuration, "--verbosity", "minimal"],
            cwd=root,
        )
        if result.returncode:
            return result.returncode

    failed = []
    for name, selection in test_groups(args.filter):
        print(f"\nTest group: {name}", flush=True)
        result = subprocess.run(
            ["dotnet", "test", str(project), "--no-build", "--configuration", args.configuration,
             "--filter", selection, "--verbosity", "minimal",
             "--results-directory", str(root / "sMPGWM.Tests/TestResults" / name),
             "--logger", "trx;LogFileName=results.trx"],
            cwd=root,
        )
        if result.returncode:
            failed.append(name)
    if failed:
        print("\nFailed test groups: " + ", ".join(failed), flush=True)
        return 1
    print("\nAll test groups passed.", flush=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
