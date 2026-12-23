Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exportsPath = Join-Path $PSScriptRoot 'game_data_designer\exports'

$latest = Get-ChildItem -LiteralPath $exportsPath -Directory |
    Where-Object { $_.Name -match '^game_data_v6\.[0-9]+$' } |
    Sort-Object { [version]$_.Name.Substring('game_data_v'.Length) } -Descending |
    Select-Object -First 1

if ($null -eq $latest) {
    throw "No game data 6.x export found in $exportsPath"
}

python -B (Join-Path $PSScriptRoot 'import_game_data.py') $latest.FullName
if ($LASTEXITCODE -ne 0) {
    throw "Failed to import $($latest.Name)"
}
