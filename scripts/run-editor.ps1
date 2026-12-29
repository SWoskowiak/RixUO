<#
.SYNOPSIS
    Starts the particle editor (tools/particle-editor) and opens it in the browser.

.DESCRIPTION
    1. Installs the editor's npm packages the first time, or when package-lock.json changes.
    2. Builds the editor when its sources are newer than the last build.
    3. Serves it on http://127.0.0.1:5178/ (local machine only) and opens the browser.

    The editor saves into the repository's src/ClassicUO.Client/Data/Particles, the folder that
    scripts/run-dev.ps1 points the client at, so every save reloads in the running game.
    Stop it with Ctrl+C.

.EXAMPLE
    .\scripts\run-editor.ps1
.EXAMPLE
    .\scripts\run-editor.ps1 -Dev
    Vite dev server with hot module reload, for working on the editor itself.

.NOTES
    Needs Node.js 20 or later. If scripts are blocked on this machine, run:
    powershell -ExecutionPolicy Bypass -File .\scripts\run-editor.ps1
#>
[CmdletBinding()]
param(
    [int]$Port = 5178,

    # Particle data folder to edit.
    [string]$Data,

    # Do not open a browser window.
    [switch]$NoOpen,

    # Run the Vite dev server instead of the built editor.
    [switch]$Dev
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$editor = Join-Path $repo 'tools\particle-editor'

if (-not $Data) {
    $Data = if ($env:RIXUO_PARTICLES_DIR) { $env:RIXUO_PARTICLES_DIR } else { Join-Path $repo 'src\ClassicUO.Client\Data\Particles' }
}

if (-not (Get-Command node -ErrorAction SilentlyContinue)) {
    throw 'Node.js was not found on PATH. Install Node.js 20 or later from https://nodejs.org/.'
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

    $env:RIXUO_PARTICLES_DIR = (Resolve-Path $Data).Path

    if ($Dev) {
        Write-Host "Editing $env:RIXUO_PARTICLES_DIR" -ForegroundColor Cyan
        $viteArgs = @('vite', '--port', $Port)
        if (-not $NoOpen) { $viteArgs += '--open' }
        npx @viteArgs
        return
    }

    $built = Join-Path $editor 'dist\index.html'
    $sources = @('src', 'index.html', 'vite.config.ts', 'package-lock.json') | ForEach-Object { Join-Path $editor $_ }
    $newest = Get-ChildItem $sources -Recurse -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1

    if (-not (Test-Path $built) -or $newest.LastWriteTime -gt (Get-Item $built).LastWriteTime) {
        Write-Host 'Building the editor...' -ForegroundColor Cyan
        npm run build --silent
        if ($LASTEXITCODE -ne 0) { throw "Editor build failed (exit code $LASTEXITCODE)." }
    }

    $serverArgs = @('server/index.mjs', '--data', $env:RIXUO_PARTICLES_DIR, '--port', $Port)
    if (-not $NoOpen) { $serverArgs += '--open' }

    Write-Host 'Press Ctrl+C to stop the editor.' -ForegroundColor DarkGray
    node @serverArgs
}
finally {
    Pop-Location
}
