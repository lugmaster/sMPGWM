# Running tests

Run the full suite from the repository root:

```powershell
python tools/run_tests.py
```

The runner builds once, then starts five separate test-host processes: one each for
`ItemDefinitionSchemaTests`, `DefinitionValueBoundsTests`, `DefinitionVersionTests`,
and `GameplayDefinitionSchemaTests`, plus one for all remaining tests. The schema-heavy fixtures each stay below Newtonsoft's
1,000-validations-per-hour process quota. Increasing NUnit's thread count does
not isolate that counter.

The groups run sequentially and all groups run even if an earlier group fails.
Any failed group makes the command fail. Each group writes its own TRX report
under `sMPGWM.Tests/TestResults`. Godot cases still run through the existing
`GodotIntegrationTests` wrapper; explicit tests remain opt-in.

Use `--no-build` with an up-to-date build, `--configuration Release` for a release
build, or `--filter 'FullyQualifiedName~Inventory'` to narrow the selection.
Filters intersect each group and preserve the Godot category exclusion.

Individual fixtures can still be run with `dotnet test --filter ...` or Rider.
Running the entire assembly in one test-host process can exhaust the schema
quota. If a fixture grows beyond the quota on its own, split its test group
further or revisit the validator choice.
