param(
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ComposeArguments
)

$ErrorActionPreference = 'Stop'
if (-not (Get-Command podman -ErrorAction SilentlyContinue)) {
    throw 'Install Podman and create its machine before running this launcher.'
}
if ($env:PROCESSOR_ARCHITECTURE -ne 'AMD64') {
    throw 'This launcher downloads the Windows x64 Compose provider. On other platforms use podman compose directly.'
}

$runtimeDirectory = Join-Path $PSScriptRoot '.runtime'
$composeVersion = 'v5.8.1'
$composeExecutable = Join-Path $runtimeDirectory "docker-compose-$composeVersion.exe"
$expectedHash = '7a0e8c884521adfb5dbf7c6250f89172cd7f5cb68ce284c401cc3fe1a116f988'
New-Item -ItemType Directory -Force -Path $runtimeDirectory | Out-Null
if (-not (Test-Path -LiteralPath $composeExecutable)) {
    $downloadPath = "$composeExecutable.download"
    $downloadUrl = "https://github.com/docker/compose/releases/download/$composeVersion/docker-compose-windows-x86_64.exe"
    Write-Host "Downloading Compose $composeVersion into the tool's .runtime directory."
    Invoke-WebRequest -UseBasicParsing -Uri $downloadUrl -OutFile $downloadPath
    if ((Get-FileHash -LiteralPath $downloadPath -Algorithm SHA256).Hash -ne $expectedHash) {
        throw "Compose checksum mismatch. The download has not been executed: $downloadPath"
    }
    Move-Item -LiteralPath $downloadPath -Destination $composeExecutable
}
if ((Get-FileHash -LiteralPath $composeExecutable -Algorithm SHA256).Hash -ne $expectedHash) {
    throw "Compose checksum mismatch: $composeExecutable"
}

$probeErrorPreference = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    & podman info --format '{{.Host.Arch}}' 2>$null | Out-Null
    $podmanReady = $LASTEXITCODE -eq 0
} finally {
    $ErrorActionPreference = $probeErrorPreference
}
if (-not $podmanReady) {
    & podman machine start
    if ($LASTEXITCODE -ne 0) {
        throw 'Podman machine could not start.'
    }
}

New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot 'exports') | Out-Null
if (-not $ComposeArguments -or $ComposeArguments.Count -eq 0) {
    $ComposeArguments = @('up', '--build', '--detach', '--wait', '--wait-timeout', '120')
}
$previousProvider = $env:PODMAN_COMPOSE_PROVIDER
try {
    $env:PODMAN_COMPOSE_PROVIDER = $composeExecutable
    & podman compose --file (Join-Path $PSScriptRoot 'compose.yml') @ComposeArguments
    if ($LASTEXITCODE -ne 0) {
        throw "Podman Compose failed with exit code $LASTEXITCODE."
    }
} finally {
    $env:PODMAN_COMPOSE_PROVIDER = $previousProvider
}
