<#
.SYNOPSIS
    Builds and launches the client for local testing, with live-reloaded particle effects.

.DESCRIPTION
    1. Builds src/ClassicUO.Client (skip with -NoBuild).
    2. The first time (or with -ResetSettings), creates settings.json in the build output from
       the launcher's settings file, with plugins removed: .NET Framework plugins such as Razor
       do not load in the standalone .NET build. Also copies the launcher's profiles the first
       time, so your layouts and options come along without touching the live install.
    3. Points RIXUO_PARTICLES_DIR at the repository's Data/Particles, so saving an effect or
       texture there updates the running client.
    4. Starts cuo.exe from the build output (the client reads settings.json and Data/Profiles
       from its working directory).

.EXAMPLE
    .\scripts\run-dev.ps1
.EXAMPLE
    .\scripts\run-dev.ps1 -NoBuild
.EXAMPLE
    .\scripts\run-dev.ps1 -Editor
    Also starts the particle editor (scripts/run-editor.ps1) in its own window.
.EXAMPLE
    .\scripts\run-dev.ps1 -ResetSettings -LauncherSettings 'C:\games\classicUO\ClassicUO\settings_Rix.json'

.NOTES
    If scripts are blocked on this machine, run:
    powershell -ExecutionPolicy Bypass -File .\scripts\run-dev.ps1
#>
[CmdletBinding()]
param(
    # Skip the build and launch what is already built.
    [switch]$NoBuild,

    # Build and prepare settings, but do not start the client.
    [switch]$NoLaunch,

    # Recreate settings.json from the launcher settings even if one exists.
    [switch]$ResetSettings,

    # Also start the particle editor in its own window.
    [switch]$Editor,

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',

    # The launcher's settings file to base the dev settings on.
    [string]$LauncherSettings = 'C:\games\classicUO\ClassicUO\settings_Rix.json',

    # Anything else is passed to the client, e.g. -skiploginscreen.
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ClientArgs
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repo 'src\ClassicUO.Client'
$output = Join-Path $repo "bin\$Configuration\net10.0"
$particles = Join-Path $project 'Data\Particles'
$exe = Join-Path $output 'cuo.exe'

if (-not $NoBuild) {
    Write-Host "Building client ($Configuration)..." -ForegroundColor Cyan
    dotnet build $project -c $Configuration --nologo -v quiet -consoleLoggerParameters:ErrorsOnly
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed (exit code $LASTEXITCODE)."
    }
}

if (-not (Test-Path $exe)) {
    throw "Client not found at $exe. Run without -NoBuild first."
}

# Settings: copy the launcher's, minus plugins.
$devSettings = Join-Path $output 'settings.json'

if ($ResetSettings -or -not (Test-Path $devSettings)) {
    if (Test-Path $LauncherSettings) {
        $settings = Get-Content -Raw $LauncherSettings | ConvertFrom-Json
        $settings.plugins = @()
        $json = $settings | ConvertTo-Json -Depth 5
        [IO.File]::WriteAllText($devSettings, $json, (New-Object Text.UTF8Encoding $false))
        Write-Host "Created $devSettings from $LauncherSettings (plugins removed)." -ForegroundColor Cyan
    }
    else {
        Write-Warning "Launcher settings not found at $LauncherSettings; the client will start with default settings."
    }
}

# Profiles: copy once so the dev client never writes to the live install's profiles.
$devProfiles = Join-Path $output 'Data\Profiles'
$launcherProfiles = Join-Path (Split-Path -Parent $LauncherSettings) 'Data\Profiles'

if (-not (Test-Path $devProfiles) -and (Test-Path $launcherProfiles)) {
    New-Item -ItemType Directory -Force (Join-Path $output 'Data') | Out-Null
    Copy-Item -Recurse $launcherProfiles (Join-Path $output 'Data')
    Write-Host "Copied profiles from $launcherProfiles." -ForegroundColor Cyan
}

# Live reload from the repository copy of the particle data.
$env:RIXUO_PARTICLES_DIR = $particles
Write-Host "Particle effects: $particles (saved changes reload live)" -ForegroundColor Cyan

if ($Editor) {
    $editorScript = Join-Path $PSScriptRoot 'run-editor.ps1'
    Start-Process powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-NoExit', '-File', $editorScript, '-Data', $particles)
    Write-Host 'Particle editor starting in its own window (http://127.0.0.1:5178/).' -ForegroundColor Cyan
}

if ($NoLaunch) {
    Write-Host 'Ready. Not launching (-NoLaunch).'
    return
}

$startArgs = @{
    FilePath         = $exe
    WorkingDirectory = $output
}

if ($ClientArgs) {
    $startArgs.ArgumentList = $ClientArgs
}

Start-Process @startArgs
Write-Host 'Client started. In game: -fireball, -particle <effect>, -particlestats, -particlereload.' -ForegroundColor Green
