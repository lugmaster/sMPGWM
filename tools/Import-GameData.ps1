Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exportsPath = Join-Path $PSScriptRoot 'game_data_designer\exports'
$repositoryPath = Split-Path $PSScriptRoot -Parent
$entitiesPath = Join-Path $repositoryPath 'sMPGWM.Game\assets\game_data\entities'

$latest = Get-ChildItem -LiteralPath $exportsPath -Directory |
    Where-Object { $_.Name -match '^game_data_v[0-9]+\.[0-9]+$' } |
    Sort-Object { [version]$_.Name.Substring('game_data_v'.Length) } -Descending |
    Select-Object -First 1

if ($null -eq $latest) {
    throw "No versioned game data export found in $exportsPath"
}

New-Item -ItemType Directory -Path $entitiesPath -Force | Out-Null
Get-ChildItem -LiteralPath $latest.FullName -Force |
    Copy-Item -Destination $entitiesPath -Recurse -Force

Write-Host "Copied $($latest.Name) to $entitiesPath"
