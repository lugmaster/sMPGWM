# TEMPORARY-TEST: UNIVERSE-GRAPHICS-EXPLORATION-001
# Remove once universe size and parallax settings are stable.
# Run UniverseScaleExplorationTests first to create the in-memory preset exports.
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $repository 'artifacts/universe'
$results = @()
$first = $true
foreach ($scenario in @('small_current-42', 'five_large-42', 'large_mixed-999999', 'hundred_mixed-42', 'dense_large-1')) {
    $env:CELESTIAL_EXPLORATION_PRESET = Join-Path $artifacts "exploration-presets/$scenario.json"
    if (-not (Test-Path -LiteralPath $env:CELESTIAL_EXPLORATION_PRESET)) {
        throw "Missing exploratory preset: $env:CELESTIAL_EXPLORATION_PRESET"
    }
    $env:CELESTIAL_OVERLAP_TEXTURES = if ($scenario -in @('small_current-42', 'five_large-42', 'large_mixed-999999')) {
        Join-Path $artifacts "exploration-textures/$scenario"
    } else { $null }
    $arguments = @('test', (Join-Path $repository 'sMPGWM.Tests/sMPGWM.Tests.csproj'), '--filter', 'FullyQualifiedName~CelestialProcessTests&Name~0.41', '--verbosity', 'minimal')
    if (-not $first) { $arguments += '--no-build' }
    $first = $false
    $log = Join-Path $artifacts "$scenario-graphics-test.log"
    $started = Get-Date
    & dotnet @arguments *> $log
    $code = $LASTEXITCODE
    $results += [pscustomobject]@{scenario=$scenario; factor_percent=41; exit_code=$code; elapsed_seconds=((Get-Date)-$started).TotalSeconds; log=$log}
    $results | Export-Csv -LiteralPath (Join-Path $artifacts 'graphics-exploration.csv') -NoTypeInformation
    Write-Output "$scenario graphics exit=$code; log=$log"
}
foreach ($result in $results) {
    if ($result.exit_code -ne 0) { exit 1 }
}
