<#
.SYNOPSIS
    Installs btflick for the current user and creates its shortcuts.

.DESCRIPTION
    Copies the published single exe to a stable per-user location and creates a
    Desktop shortcut and a Startup shortcut.

    This is not an installer in the sense the brief rules out: no MSI, no
    service, no admin rights, no registry. It copies one file and writes two
    .lnk files, all inside the user's own profile.

    The copy matters. A shortcut pointing into bin\Release breaks the first time
    anyone runs dotnet clean, and it would break silently - the icon stays on the
    desktop and simply stops working.

    The Startup shortcut is deliberately given the same name and location that
    the app's own "Start with Windows" tray toggle uses, so the two agree about
    whether autostart is on.

.PARAMETER InstallDir
    Where to put the exe. Defaults to %LOCALAPPDATA%\Programs\btflick, the
    convention for per-user installs that need no elevation.

.PARAMETER SourceExe
    The published exe. Defaults to the Release publish output, and is built
    automatically if it is missing.

.PARAMETER NoDesktop
    Skip the Desktop shortcut.

.PARAMETER NoStartup
    Skip the Startup shortcut, so btflick does not launch at logon.

.PARAMETER Launch
    Start btflick once the shortcuts are in place.

.EXAMPLE
    .\scripts\install.ps1 -Launch

.EXAMPLE
    .\scripts\install.ps1 -NoStartup
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\btflick'),
    [string]$SourceExe,
    [switch]$NoDesktop,
    [switch]$NoStartup,
    [switch]$Launch
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot 'src\BtFlick.App\bin\Release\net8.0-windows10.0.19041.0\win-x64\publish'
if (-not $SourceExe) { $SourceExe = Join-Path $publishDir 'btflick.exe' }

# Build on demand so a fresh clone works without a separate publish step.
if (-not (Test-Path $SourceExe)) {
    Write-Host "No published exe at $SourceExe - publishing..." -ForegroundColor Yellow
    $project = Join-Path $repoRoot 'src\BtFlick.App\BtFlick.App.csproj'
    & dotnet publish $project -c Release --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}
if (-not (Test-Path $SourceExe)) { throw "Still no exe at $SourceExe." }

# A running instance holds a lock on its own exe, so the copy would fail.
$running = Get-Process -Name 'btflick' -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Stopping $($running.Count) running btflick instance(s)..." -ForegroundColor Yellow
    $running | Stop-Process -Force
    # Give Windows a moment to release the file handle.
    $deadline = (Get-Date).AddSeconds(5)
    while ((Get-Process -Name 'btflick' -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 200
    }
}

New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
$targetExe = Join-Path $InstallDir 'btflick.exe'
Copy-Item -Path $SourceExe -Destination $targetExe -Force
$sizeMb = [Math]::Round((Get-Item $targetExe).Length / 1MB, 1)
Write-Host "Installed btflick.exe (${sizeMb} MB) to $InstallDir" -ForegroundColor Green

# Never clobber favourites or a rebound hotkey on reinstall.
$config = Join-Path $InstallDir 'btflick.config.json'
if (Test-Path $config) {
    Write-Host "Kept existing config at $config" -ForegroundColor DarkGray
}

function New-Shortcut {
    param([string]$Path, [string]$Target, [string]$Description)

    # WScript.Shell is the only way to author a .lnk without shipping a
    # dependency or hand-writing the shell link binary format.
    $shell = New-Object -ComObject WScript.Shell
    $lnk = $shell.CreateShortcut($Path)
    $lnk.TargetPath = $Target
    $lnk.WorkingDirectory = Split-Path -Parent $Target
    $lnk.Description = $Description
    $lnk.IconLocation = "$Target,0"
    $lnk.Save()
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null
}

$created = @()

if (-not $NoDesktop) {
    $desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'btflick.lnk'
    New-Shortcut -Path $desktop -Target $targetExe -Description 'btflick - Bluetooth quick-connect'
    $created += $desktop
    Write-Host "Desktop shortcut: $desktop" -ForegroundColor Green
}

if (-not $NoStartup) {
    # Same name and folder the app's own tray toggle uses, so they agree.
    $startup = Join-Path ([Environment]::GetFolderPath('Startup')) 'btflick.lnk'
    New-Shortcut -Path $startup -Target $targetExe -Description 'btflick - Bluetooth quick-connect'
    $created += $startup
    Write-Host "Startup shortcut: $startup" -ForegroundColor Green
}

# Verify rather than trust: a .lnk that resolves nowhere looks fine in Explorer.
$shell = New-Object -ComObject WScript.Shell
foreach ($path in $created) {
    if (-not (Test-Path $path)) { throw "Shortcut was not created: $path" }
    $resolved = $shell.CreateShortcut($path).TargetPath
    if ($resolved -ne $targetExe) { throw "Shortcut $path points at '$resolved', expected '$targetExe'." }
}
[System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null
Write-Host "Verified $($created.Count) shortcut(s) resolve to the installed exe." -ForegroundColor Green

if ($Launch) {
    Start-Process -FilePath $targetExe
    Write-Host 'Launched btflick - look for the tray icon.' -ForegroundColor Green
}

Write-Host ''
Write-Host 'Done. Ctrl+Alt+B or a left-click on the tray icon opens the popup.'
if (-not $NoStartup) { Write-Host 'btflick will start automatically at your next logon.' }
Write-Host 'To undo: delete the shortcuts, or untick "Start with Windows" in the tray menu.'
