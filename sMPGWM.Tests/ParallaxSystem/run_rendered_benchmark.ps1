param(
    [int]$Samples = 240,
    [string]$Configuration = 'Debug',
    [switch]$Travel,
    [double]$TravelSpeed = 500,
    [double]$StartupDelay = 0
)

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$game = Join-Path $repository 'sMPGWM.Game'
$runName = 'parallax-rendered-' + (Get-Date -Format 'yyyyMMdd-HHmmss')
$measurementRoot = Join-Path $repository ('sMPGWM.Tests/TestResults/' + $runName)
$staging = Join-Path $repository ('artifacts/' + $runName + '/project')
$output = Join-Path $measurementRoot 'measurements'
New-Item -ItemType Directory -Path $staging, $output -Force | Out-Null
foreach ($relative in @(".godot/mono/temp/bin/$Configuration", 'Scripts/ParallaxSystem', 'addons/godot_advanced_logger', 'assets/world')) {
    $destination = Join-Path $staging $relative
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -Path (Join-Path (Join-Path $game $relative) '*') -Destination $destination -Recurse
}
$scriptName = if ($Travel) { 'parallax_travel_benchmark.gd' } else { 'parallax_benchmark.gd' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot $scriptName) -Destination (Join-Path $staging $scriptName)
@'
config_version=5
[application]
config/name="sMPGWM rendered parallax benchmark"
run/max_fps=60
[autoload]
LogManager="*res://addons/godot_advanced_logger/core/LogManager.cs"
[addons]
godot_advanced_logger/settings/min_log_level=2
godot_advanced_logger/writers/enable_overlay=false
[dotnet]
project/assembly_name="sMPGWM"
[rendering]
renderer/rendering_method="forward_plus"
rendering_device/driver.windows="d3d12"
'@ | Set-Content -Encoding utf8 (Join-Path $staging 'project.godot')

$godotBinary = $env:GODOT_BIN
if ([string]::IsNullOrWhiteSpace($godotBinary)) {
    $godotBinary = Join-Path ([Environment]::GetFolderPath('UserProfile')) 'godot_engine/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe'
}
$arguments = @('--path', ('"' + $staging + '"'), '--rendering-method', 'forward_plus', '--rendering-driver', 'd3d12',
    '--position', '-10000,-10000', '--script', ('res://' + $scriptName), '--', "--samples=$Samples", "--speed=$TravelSpeed", "--startup-delay=$StartupDelay", "--build=$Configuration", ('"--output=' + $output + '"'))
$process = Start-Process -FilePath $godotBinary -ArgumentList $arguments -WorkingDirectory $staging -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput (Join-Path $measurementRoot 'stdout.log') -RedirectStandardError (Join-Path $measurementRoot 'stderr.log')
$null = $process.Handle
if (-not $process.WaitForExit(600000)) {
    Stop-Process -Id $process.Id -Force
    throw 'Rendered parallax benchmark timed out.'
}
$process.WaitForExit()
Get-Content -LiteralPath (Join-Path $measurementRoot 'stdout.log')
Get-Content -LiteralPath (Join-Path $measurementRoot 'stderr.log')
Write-Output "Measurement directory: $measurementRoot"
if ($process.ExitCode -ne 0) { throw "Rendered benchmark exited with code $($process.ExitCode)." }

