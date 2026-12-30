<#
.SYNOPSIS
    Starts the biome editor (tools/biome-editor) and opens it in the browser.

.DESCRIPTION
    1. Installs the editor's npm packages the first time, or when package-lock.json changes.
    2. Builds the editor when its sources are newer than the last build.
    3. Serves it on http://127.0.0.1:5180/ (local machine only) and opens the browser.

    The editor saves into the repository's src/ClassicUO.Client/Data/Weather/biomes.json.
    Stop it with Ctrl+C.

.EXAMPLE
    .\scripts\run-biome-editor.ps1

.NOTES
    Needs Node.js 22 or later. If scripts are blocked on this machine, run:
    powershell -ExecutionPolicy Bypass -File .\scripts\run-biome-editor.ps1
#>
[CmdletBinding()]
param(
    [int]$Port = 5180,

    # Folder with the biomes.json to edit.
    [string]$Data,

    # Do not open a browser window.
    [switch]$NoOpen
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$editor = Join-Path $repo 'tools\biome-editor'

if (-not $Data) {
    $Data = if ($env:RIXUO_WEATHER_DIR) { $env:RIXUO_WEATHER_DIR } else { Join-Path $repo 'src\ClassicUO.Client\Data\Weather' }
}

$Data = (Resolve-Path $Data).Path

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    throw 'Node.js was not found on PATH. Install Node.js 22 or later from https://nodejs.org/.'
}

Push-Location $editor

try {
    $lock = Join-Path $editor 'package-lock.json'
    $installed = Join-Path $editor 'node_modules\.package-lock.json'

    if (-not (Test-Path $installed) -or (Get-Item $lock).LastWriteTime -gt (Get-Item $installed).LastWriteTime) {
        Write-Host 'Installing editor packages...' -ForegroundColor Cyan
        npm ci --no-audit --no-fund
        if ($LASTEXITCODE -ne 0) { throw "npm ci failed (exit code $LASTEXITCODE)." }
    }

    $built = Join-Path $editor 'dist\index.html'
    $sources = @('src', 'public', 'index.html', 'vite.config.ts', 'package-lock.json') | ForEach-Object { Join-Path $editor $_ }
    $newest = Get-ChildItem $sources -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1

    if (-not (Test-Path $built) -or $newest.LastWriteTime -gt (Get-Item $built).LastWriteTime) {
        Write-Host 'Building the editor...' -ForegroundColor Cyan
        npm run build --silent
        if ($LASTEXITCODE -ne 0) { throw "Editor build failed (exit code $LASTEXITCODE)." }
    }

    $serverArgs = @('server/index.mjs', '--data', $Data, '--port', $Port)
    if (-not $NoOpen) { $serverArgs += '--open' }

    Write-Host 'Press Ctrl+C to stop the editor.' -ForegroundColor DarkGray
    node @serverArgs
}
finally {
    Pop-Location
}
