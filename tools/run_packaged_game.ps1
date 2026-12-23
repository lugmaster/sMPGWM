Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$godotExe = 'C:\Users\lober\godot_engine\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe'
$repositoryPath = Split-Path $PSScriptRoot -Parent
$sourcePath = Join-Path $repositoryPath 'sMPGWM.Game'
$linuxBuilder = Join-Path $PSScriptRoot 'linux\manage.py'
$exportsPath = 'C:\Users\lober\Documents\Godot\Exports'
$destinationPath = 'G:\Meine Ablage\sMPGWM\game_exports'

if (-not (Test-Path -LiteralPath $godotExe -PathType Leaf)) {
    throw "Godot executable missing: $godotExe"
}
if (-not (Test-Path -LiteralPath $linuxBuilder -PathType Leaf)) {
    throw "Linux builder missing: $linuxBuilder"
}
Get-Command python, podman -CommandType Application -ErrorAction Stop | Out-Null

$commitId = git -C $repositoryPath rev-parse --verify HEAD
if ($LASTEXITCODE -ne 0) { throw 'Could not read the current Git commit.' }
$shortCommitId = $commitId.Trim().Substring(0, 9)
$archiveStem = "sMPGWM_$shortCommitId"
$windowsZip = Join-Path $exportsPath "$archiveStem.zip"
$linuxZip = Join-Path $exportsPath "${archiveStem}_linux.zip"

# A fresh export folder prevents old files from entering the archive.
$exportPath = Join-Path $exportsPath ($archiveStem + "_" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $exportPath -Force | Out-Null
$gameExe = Join-Path $exportPath 'sMPGWM.exe'

function Invoke-GodotPackagingStep([string]$step, [string[]]$options) {
    Write-Host "Running Godot $step..."
    $arguments = @('--headless', '--path', ('"' + $projectPath + '"')) + $options
    $outputLog = "$exportPath.$step.stdout.log"
    $errorLog = "$exportPath.$step.stderr.log"
    $process = Start-Process -FilePath $godotExe -ArgumentList $arguments -WindowStyle Hidden -Wait -PassThru `
        -RedirectStandardOutput $outputLog -RedirectStandardError $errorLog
    $failure = Select-String -LiteralPath $errorLog, $outputLog -Pattern '\b(?:ERROR|SCRIPT ERROR):' | Select-Object -First 1
    if ($process.ExitCode -ne 0 -or $failure) {
        $reason = if ($failure) { $failure.Line } else { "Exit code $($process.ExitCode)" }
        throw "Godot $step failed. $reason`nSee $outputLog and $errorLog."
    }
}

# The live editor can hold GodotSteam's Windows hot-reload DLL open.
$stageName = 'sMPGWM-' + [guid]::NewGuid().ToString('N')
$stageRoot = (Resolve-Path -LiteralPath ([IO.Path]::GetTempPath())).Path
$projectPath = Join-Path $stageRoot $stageName
New-Item -ItemType Directory -Path $projectPath | Out-Null
try {
    & robocopy $sourcePath $projectPath /E /XJ /R:1 /W:1 /XD .godot bin obj /XF '~*' /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Windows project staging failed with exit code $LASTEXITCODE." }

    # Export plugins run from the editor's Debug assembly.
    & dotnet build (Join-Path $projectPath 'sMPGWM.csproj') --configuration Debug
    if ($LASTEXITCODE -ne 0) { throw "Editor assembly build failed with exit code $LASTEXITCODE." }

    # Keep the resolved startup paths even if the import rewrites project.godot.
    & python (Join-Path $PSScriptRoot 'linux\build\prepare_project.py') $projectPath
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve startup resources for the Windows export.' }
    $settings = Join-Path $projectPath 'project.godot'
    $exportSettings = [IO.File]::ReadAllBytes($settings)
    Invoke-GodotPackagingStep 'import' @('--import')
    [IO.File]::WriteAllBytes($settings, $exportSettings)
    Invoke-GodotPackagingStep 'export' @('--export-debug', '"Windows Desktop"', ('"' + $gameExe + '"'))
} finally {
    $stage = Get-Item -LiteralPath $projectPath -Force
    if ($stage.FullName -eq (Join-Path $stageRoot $stageName) -and
        -not ($stage.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        Remove-Item -LiteralPath $stage.FullName -Recurse -Force
    }
}
if (-not (Test-Path -LiteralPath $gameExe -PathType Leaf)) {
    throw "Export did not produce $gameExe"
}

$temporaryLinuxZip = $exportPath + '_linux.zip'
& python $linuxBuilder build --configuration Debug --zip $temporaryLinuxZip
if ($LASTEXITCODE -ne 0) { throw "Linux export failed with exit code $LASTEXITCODE." }
if (-not (Test-Path -LiteralPath $temporaryLinuxZip -PathType Leaf)) {
    throw "Linux export did not produce $temporaryLinuxZip"
}

# Publish only after both archives are complete.
Add-Type -AssemblyName System.IO.Compression.FileSystem
$temporaryWindowsZip = $exportPath + '.zip'
[IO.Compression.ZipFile]::CreateFromDirectory($exportPath, $temporaryWindowsZip)
Move-Item -LiteralPath $temporaryWindowsZip -Destination $windowsZip -Force
Move-Item -LiteralPath $temporaryLinuxZip -Destination $linuxZip -Force

New-Item -ItemType Directory -Path $destinationPath -Force | Out-Null
foreach ($zipPath in @($windowsZip, $linuxZip)) {
    $target = Join-Path $destinationPath (Split-Path $zipPath -Leaf)
    Copy-Item -LiteralPath $zipPath -Destination $target -Force
    Write-Host "Saved $zipPath"
    Write-Host "Copied $target"
}
