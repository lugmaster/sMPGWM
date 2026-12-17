# Running tests

Run from the repository root with .NET 8 and Godot 4.7.2 .NET. Import the game in Godot once so its imported assets are available. Set `GODOT_BIN` to the Godot console executable if needed.

```powershell
dotnet test sMPGWM.Tests
```

The default run includes managed tests, headless Godot groups and rendered checks. Each Godot process uses a disposable project and user directory. The run settings keep native fixtures inside Godot. Use `--no-build` for repeat runs or `--filter 'FullyQualifiedName~Inventory'` for managed cases.

To save PNGs of the menus and HUD with the rendered checks, set `SMPGWM_STATION_UI_CAPTURE` to an absolute output directory.

```powershell
$env:SMPGWM_STATION_UI_CAPTURE = Join-Path $PWD 'artifacts/ui-theme'
dotnet test sMPGWM.Tests --filter 'FullyQualifiedName~GodotIntegrationTests.Rendering'
```

## Optional integrations

Run the four local ENet station scenarios or the designer export check separately. The latter requires Python and `tools/gameplay-validation-requirements.txt`. These commands clear the default category filter so NUnit can select explicit cases.

```powershell
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~StationTransportTests'
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~DesignerAbilityExportTests'
```

## Python tools

Use Python 3.11 or newer with Pillow, NumPy and the packages in `tools/game_data_designer/requirements.txt`. Discover each tool separately because some test modules share names.

```powershell
foreach ($folder in 'linux', 'art_board', 'asset_browser', 'asteroid_generator/tests', 'celestial_exporter', 'game_data_designer/tests') {
    python -m unittest discover -s "tools/$folder"
    if ($LASTEXITCODE) { throw "Tests failed in $folder" }
}
```
