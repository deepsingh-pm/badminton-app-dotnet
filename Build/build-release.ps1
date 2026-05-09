# Build a self-contained Windows x64 client distribution.
#
# Output (under <repo>/dist/):
#   Badminton App/                  staged folder, exactly the files the client unzips
#     badminton-tournament.exe      single-file .NET runtime + server, ready-to-run compiled
#     wwwroot/                      built React SPA
#     config.json                   sanitized config -- port, host, paths, asset blocks
#     start.bat                     double-click launcher; opens browser, runs server in console
#     README.txt                    user-facing only; no dev / .NET / npm references
#     LICENSE.txt
#   Badminton-App-<version>.zip     zipped form of the staged folder, ready to send
#
# Idempotent: re-running wipes dist/ and rebuilds. No source files
# (.cs/.tsx/.csproj/.pdb) may appear in the staged folder -- verified by
# an explicit allowlist sweep before zipping.

[CmdletBinding()]
param(
    [switch]$SkipZip
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# ---------- paths ----------

$RepoRoot   = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$Server     = Join-Path $RepoRoot 'BadmintonTournament.Server'
$ClientApp  = Join-Path $Server   'ClientApp'
$Dist       = Join-Path $RepoRoot 'dist'
$Staging    = Join-Path $Dist     'staging'
$AppDir     = Join-Path $Dist     'Badminton App'
$VersionFile= Join-Path $RepoRoot 'VERSION'

if (-not (Test-Path $VersionFile)) { throw "VERSION file not found at $VersionFile" }
$Version = (Get-Content -Raw $VersionFile).Trim()
if ([string]::IsNullOrEmpty($Version)) { throw "VERSION file is empty" }

# ---------- helpers ----------

function Step([string]$msg) {
    Write-Host ""
    Write-Host "==> $msg" -ForegroundColor Cyan
}

function Run([string]$exe, [string[]]$argv, [string]$cwd) {
    # Use the call operator directly so paths with spaces survive intact -
    # Start-Process -ArgumentList re-tokenizes on spaces, breaking
    # "C:\Users\mandeep\source\repos\Badminton App .NET\..." style paths.
    Write-Host "    $exe $($argv -join ' ')"
    Push-Location $cwd
    try {
        & $exe @argv
        if ($LASTEXITCODE -ne 0) { throw "$exe failed with exit code $LASTEXITCODE" }
    } finally {
        Pop-Location
    }
}

# ---------- embedded artifact templates ----------
# Defined here (before the pipeline) because Windows PowerShell does NOT
# hoist function declarations across the file. Same pattern the Node
# project's build.js uses: the script is the single source of truth for
# every byte that ships to the client.

function Write-ConfigJson([string]$Path) {
    # Top-level "port" / "host" stay lowercase so they match the start.bat
    # reader and the README. The Persistence block uses C# casing because
    # ASP.NET binds it directly via IOptions<PersistenceOptions>.
    $json = @'
{
  "port": 3000,
  "host": "127.0.0.1",

  "Swagger": {
    "Enabled": true
  },

  "Persistence": {
    "OutputDirectory": "./scoring-output",
    "MasterFilename": "badminton.json",
    "PrettyPrint": true,
    "EnableJsonExport": true,
    "JsonExportFilename": "badminton-export.json",

    "Database": {
      "DatabaseFilename": "badminton.db"
    },

    "Assets": {
      "Flags": {
        "Wasp3dPath": "X:\\Wasp3D\\Textures\\Flags",
        "FilenameKey": "name",
        "Extension": "png",
        "LocalCachePath": "flags"
      },
      "Photos": {
        "Wasp3dPath": "X:\\Wasp3D\\Textures\\Players",
        "FilenameKey": "id",
        "Extension": "jpg",
        "LocalCachePath": "photos"
      }
    }
  }
}
'@
    [System.IO.File]::WriteAllText($Path, $json, [System.Text.UTF8Encoding]::new($false))
}

function Write-StartBat([string]$Path) {
    # CRLF line endings (Windows .bat). The here-string uses single quotes
    # so %~dp0 / %errorlevel% / etc. are not expanded by PowerShell at
    # write time.
    $bat = @'
@echo off
setlocal EnableDelayedExpansion
title Badminton Tournament Server
cd /d "%~dp0"

REM Read top-level "port" from config.json. Fall back to 3000 if the file
REM is missing or unparseable. PowerShell ships with every supported Windows.
set "PORT=3000"
for /f "usebackq tokens=*" %%i in (`powershell -NoProfile -ExecutionPolicy Bypass -Command "try { ([int](Get-Content -Raw config.json | ConvertFrom-Json).port) } catch { 3000 }"`) do set "PORT=%%i"

REM Kill any orphaned previous-run server before launching a new one. Two
REM passes: anything bound to the configured port, then anything matching
REM the .exe name (catches mid-startup processes not yet bound). Both are
REM silent no-ops if nothing matches. Brief sleep lets Windows release
REM the socket before the new instance tries to bind.
echo Checking for previous server instances...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-Process -Id (Get-NetTCPConnection -LocalPort %PORT% -ErrorAction SilentlyContinue).OwningProcess -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue" >nul 2>&1
powershell -NoProfile -Command "Get-Process badminton-tournament -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue" >nul 2>&1
REM .exe suffix forces Windows lookup -- prevents a stray "timeout" alias on
REM PATH (e.g. GNU coreutils via Git Bash) from intercepting and breaking us.
timeout.exe /t 1 /nobreak >nul

echo Starting Badminton Tournament Server on port %PORT%...

REM Open the default browser after a short delay (detached so we proceed
REM straight to launching the server below).
start "" /b powershell -NoProfile -Command "Start-Sleep -Seconds 2; Start-Process 'http://localhost:!PORT!/'"

REM Run the server in this console window. Closing the window stops the server.
badminton-tournament.exe

if errorlevel 1 (
    echo.
    echo Server exited with code %errorlevel%. Press any key to close.
    pause >nul
)
'@
    $batCrlf = $bat -replace "(`r)?`n", "`r`n"
    [System.IO.File]::WriteAllText($Path, $batCrlf, [System.Text.UTF8Encoding]::new($false))
}

function Write-ClientReadme([string]$Path, [string]$Version) {
    # CRLF + ASCII text - opens cleanly in Notepad on stock Windows.
    # No developer instructions, no .NET / npm references, no architecture.
    $lines = @(
        "Badminton Tournament Scoring - $Version",
        ('=' * 60),
        '',
        '',
        'QUICK START',
        '',
        '  Double-click start.bat. A console window opens with the',
        '  server log, and your default browser opens to the app.',
        '',
        '  To stop: close the browser tab AND the console window.',
        '  Closing the console window is what actually stops the server.',
        '',
        '  Note: launching start.bat will automatically close any',
        '  previous instance of the server. If you have manually started',
        '  another web server on the same port, it will also be stopped.',
        '',
        '',
        'HOW IT WORKS',
        '',
        '  start.bat launches a small server in the console window.',
        '  The browser tab is the user interface; the console is the',
        '  server. Both stay open while you use the app.',
        '',
        '  No installation. No internet connection required after first',
        '  page load. All data lives on this machine in a JSON file.',
        '',
        '',
        'API DOCUMENTATION',
        '',
        '  Optional. While the server is running, browse',
        '',
        '    http://localhost:3000/swagger',
        '',
        '  for an interactive index of every HTTP endpoint the app',
        '  exposes -- handy if the graphics team is wiring an overlay',
        '  to one of the /api/wasp/* views or you just want to inspect',
        '  the live JSON. To turn this off, set Swagger.Enabled = false',
        '  in config.json (see CONFIGURATION below).',
        '',
        '',
        'PIN TO TASKBAR',
        '',
        '  Right-click start.bat -> Create shortcut -> drag the new',
        '  shortcut onto the taskbar. Windows cannot pin .bat files',
        '  directly, but a shortcut to a .bat pins fine.',
        '',
        '',
        'CONFIGURATION (config.json)',
        '',
        '  Edit config.json next to start.bat. Changes take effect on',
        '  next start. The keys you might want to touch:',
        '',
        '  port               TCP port the web page is served on.',
        '                     Default: 3000',
        '',
        '  host               127.0.0.1 = local machine only.',
        '                     0.0.0.0   = also reachable from other',
        '                                 devices on the LAN. See the',
        '                                 "Network access" section below.',
        '                     Default: 127.0.0.1',
        '',
        '  Persistence.OutputDirectory',
        '                     Where the master JSON file lives. Set to a',
        '                     shared drive (e.g. \\SERVER\Share\Badminton',
        '                     or Z:\Tournaments) for multi-device access.',
        '                     Default: ./scoring-output  (next to this .exe)',
        '',
        '  Persistence.MasterFilename',
        '                     Name of the JSON file. Default: badminton.json',
        '',
        '  Persistence.PrettyPrint',
        '                     true -> human-readable indented JSON. Default: true',
        '',
        '  Persistence.EnableJsonExport',
        '                     true -> regenerate a sibling JSON file on every',
        '                     write. Derived export of the SQLite database;',
        '                     safe to drop. Default: true',
        '',
        '  Persistence.Database.DatabaseFilename',
        '                     Name of the SQLite database file (the source of',
        '                     truth in this build). Default: badminton.db',
        '',
        '  Swagger.Enabled',
        '                     true -> serve interactive API docs at',
        '                     http://localhost:<port>/swagger and the raw',
        '                     OpenAPI document at /swagger/v1/swagger.json.',
        '                     Optional; useful for the graphics team and',
        '                     ops folks who want to poke at the API live.',
        '                     Default: true',
        '',
        '',
        '  Country Flags',
        '  -------------',
        '',
        '  Flag image files at <Wasp3dPath> are shared between the web',
        '  app (operator UI) and the broadcast graphics overlays --',
        '  drop them once and every consumer sees them.',
        '',
        '    "Assets": {',
        '      "Flags": {',
        '        "Wasp3dPath": "X:\\Wasp3D\\Textures\\Flags",',
        '        "FilenameKey": "name",',
        '        "Extension": "png",',
        '        "LocalCachePath": "flags"',
        '      }',
        '    }',
        '',
        '  Files at <Wasp3dPath> are named by country name (default) or',
        '  ISO-2 code (set FilenameKey to "code"). Example with the',
        '  defaults above: a player from Bolivia resolves to',
        '',
        '    X:\Wasp3D\Textures\Flags\Bolivia.png',
        '',
        '  LocalCachePath is the local fallback for setups without the',
        '  shared drive mapped (default: <OutputDirectory>/flags/).',
        '',
        '  The web UI falls back to flagcdn.com if the local file is',
        '  not present, so a fresh deployment shows flags immediately',
        '  even before you populate the shared drive.',
        '',
        '',
        '  Player Photos',
        '  -------------',
        '',
        '  Photo files at <Wasp3dPath> are the single source of truth.',
        '  Both the web app (operator UI) and the broadcast graphics',
        '  overlays read them from this shared drive. Drop image files',
        '  there or upload through the web UI -- both reach the same',
        '  location.',
        '',
        '    "Assets": {',
        '      "Photos": {',
        '        "Wasp3dPath": "X:\\Wasp3D\\Textures\\Players",',
        '        "FilenameKey": "id",',
        '        "Extension": "jpg",',
        '        "LocalCachePath": "photos"',
        '      }',
        '    }',
        '',
        '  Files at <Wasp3dPath> are named by player ID (default; safe',
        '  because IDs are unique) or by player name (set FilenameKey to',
        '  "name" - risky if two players share a name). Example with the',
        '  defaults above: a player with id "p_2tl1791m" resolves to',
        '',
        '    X:\Wasp3D\Textures\Players\p_2tl1791m.jpg',
        '',
        '  Use the web UI photo picker to upload from a phone or tablet.',
        '  The bytes are POSTed to the server, which writes the file to',
        '  the shared drive at the path above. Once the file is there,',
        '  every other device sees it on next page load -- no manual',
        '  copy-around step.',
        '',
        '  LocalCachePath is the local fallback when the shared drive',
        '  is not mapped on this machine (single-operator dev/demo',
        '  setups). Resolved relative to OutputDirectory; the app',
        '  writes uploads here when the shared drive is unreachable',
        '  and reads from here when the shared drive does not have',
        '  the file. Default: <OutputDirectory>/photos/',
        '',
        '  The app works fine with no photo files present; the UI and',
        '  broadcast overlays both fall back to a placeholder when the',
        '  file is missing.',
        '',
        '',
        'BACKUP',
        '',
        '  Everything important lives in two files inside the output',
        '  directory:',
        '',
        '    badminton.json         the master data file',
        '    badminton-export.db    a derived SQLite copy (regenerated',
        '                           on every save - disposable)',
        '',
        '  Back up badminton.json like any other document. The .db file',
        '  rebuilds itself from the JSON on the next save.',
        '',
        '',
        'NETWORK ACCESS',
        '',
        '  To let other devices on your LAN score:',
        '',
        '    1. Set "host": "0.0.0.0" in config.json.',
        '    2. Open the configured port (default 3000) in Windows',
        '       Defender Firewall: Settings -> Privacy & security ->',
        '       Windows Security -> Firewall & network protection ->',
        '       Advanced settings -> Inbound Rules -> New Rule ->',
        '       Port -> TCP -> 3000 -> Allow.',
        '    3. Other devices browse to http://<this-machine-ip>:3000',
        '',
        '',
        'TROUBLESHOOTING',
        '',
        '  Port already in use: change "port" in config.json (try 3001)',
        '  and restart. Match the new port in any pinned shortcuts.',
        '',
        '  Browser does not open: the URL is shown in the console',
        '  window. Copy http://localhost:<port> into the address bar.',
        '',
        '  Cannot access output directory: the path in',
        '  Persistence.OutputDirectory does not exist or you do not',
        '  have write permission. Fix the path or share permissions.',
        '',
        '  SQLite export looks stale: stop the server, delete',
        '  badminton-export.db, restart. The next save rebuilds it from',
        '  the master JSON. Never edit the .db file directly - it gets',
        '  overwritten on every save.',
        '',
        '  Firewall prompt on first launch: allow on Private networks',
        '  (Domain too if you are on one) so other devices can reach the',
        '  app. If you accidentally clicked block: Windows Security ->',
        '  Firewall & network protection -> Allow an app through firewall.',
        '',
        '',
        "Version: $Version",
        ''
    )
    $text = ($lines -join "`r`n")
    [System.IO.File]::WriteAllText($Path, $text, [System.Text.UTF8Encoding]::new($false))
}

function Write-License([string]$Path) {
    $year = (Get-Date).Year
    $lines = @(
        'Badminton Tournament Scoring',
        ('=' * 60),
        '',
        "Copyright (c) $year [Client name]",
        '',
        'This software is licensed for internal use only by the named',
        'recipient above. Source code is not provided. Do not redistribute,',
        'sublicense, or share copies with third parties without written',
        'permission from the author.',
        ''
    )
    $text = ($lines -join "`r`n")
    [System.IO.File]::WriteAllText($Path, $text, [System.Text.UTF8Encoding]::new($false))
}

# ---------- pipeline ----------

Step "Clean previous build output"
if (Test-Path $Dist) { Remove-Item -Recurse -Force $Dist }
New-Item -ItemType Directory -Path $Dist | Out-Null

Step "npm install (ClientApp)"
Run -exe 'npm.cmd' -argv @('install','--no-fund','--no-audit') -cwd $ClientApp

Step "npm run build (production SPA bundle, no source maps)"
Run -exe 'npm.cmd' -argv @('run','build') -cwd $ClientApp

Step "dotnet publish (self-contained, single-file, no symbols)"
# ReadyToRun is disabled because the .NET 10 SDK's CrossGen tool crashes
# with an Access Violation while pre-compiling this codebase's assemblies
# (NETSDK1096: "Optimizing assemblies for performance failed."). Re-enable
# `-p:PublishReadyToRun=true` once the SDK ships a fix — record the SDK
# version that builds cleanly so future bumps know what threshold to test
# against. The runtime cost of leaving it off is a few hundred ms of
# first-launch JIT; correctness, throughput, and steady-state perf are
# unaffected.
$publishArgs = @(
    'publish', $Server,
    '-c','Release',
    '-r','win-x64',
    '--self-contained',
    '-o', $Staging,
    '-p:PublishSingleFile=true',
    '-p:PublishReadyToRun=false',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false',
    '--nologo'
)
Run -exe 'dotnet' -argv $publishArgs -cwd $RepoRoot

Step "Verify staging output"
$builtExe = Join-Path $Staging 'BadmintonTournament.Server.exe'
if (-not (Test-Path $builtExe)) { throw "Expected $builtExe not found in publish output" }
$builtWwwroot = Join-Path $Staging 'wwwroot'
if (-not (Test-Path $builtWwwroot)) { throw "Expected wwwroot/ not found in publish output" }
$wwwrootCount = (Get-ChildItem -Recurse -File $builtWwwroot).Count
if ($wwwrootCount -lt 1) { throw "wwwroot/ in publish output is empty -- SPA build did not produce assets" }
Write-Host "    OK -- exe + wwwroot ($wwwrootCount files) present"

Step "Stage clean client folder: dist/Badminton App/"
New-Item -ItemType Directory -Path $AppDir | Out-Null

# Allowlist copy: only the .exe (renamed) and wwwroot/ go from publish into
# dist/Badminton App/. Everything else (appsettings*.json, config.template.json,
# .pdb, .deps.json, .runtimeconfig.json -- all bundled into the single-file
# .exe already, or replaced by config.json below) stays behind in dist/staging
# and gets deleted at the end.
Copy-Item $builtExe (Join-Path $AppDir 'badminton-tournament.exe')
Copy-Item -Recurse $builtWwwroot (Join-Path $AppDir 'wwwroot')

Step "Write config.json + start.bat + README.txt + LICENSE.txt"
Write-ConfigJson  -Path (Join-Path $AppDir 'config.json')
Write-StartBat    -Path (Join-Path $AppDir 'start.bat')
Write-ClientReadme -Path (Join-Path $AppDir 'README.txt') -Version $Version
Write-License     -Path (Join-Path $AppDir 'LICENSE.txt')

Step "Verify staged folder contains only the documented files"
$expected = @('badminton-tournament.exe','wwwroot','config.json','start.bat','README.txt','LICENSE.txt')
$actual   = @(Get-ChildItem -Force $AppDir | Select-Object -ExpandProperty Name)
$unexpected = @($actual | Where-Object { $_ -notin $expected })
if ($unexpected.Count -gt 0) { throw "Unexpected files in staged folder: $($unexpected -join ', ')" }
$missing = @($expected | Where-Object { $_ -notin $actual })
if ($missing.Count -gt 0) { throw "Missing expected files: $($missing -join ', ')" }

# Recursive blocklist: no source / symbols / build artifacts may have leaked.
# @() coerces to array so .Count is defined under Set-StrictMode even if
# Where-Object returns nothing (which it should -- that's the success path).
$forbidden = @(Get-ChildItem -Recurse -File $AppDir | Where-Object {
    $_.Extension -in @('.cs','.csproj','.sln','.tsx','.ts','.jsx','.pdb','.user','.editorconfig')
})
if ($forbidden.Count -gt 0) {
    $names = $forbidden | Select-Object -ExpandProperty FullName
    throw "Forbidden files leaked into staged folder:`n  $($names -join "`n  ")"
}
Write-Host "    OK -- exactly $($expected.Count) top-level entries; no source/symbol leaks"

# Drop the staging dir -- its contents (other than what we copied) aren't shipped.
Remove-Item -Recurse -Force $Staging

if ($SkipZip) {
    Step "SkipZip set -- leaving dist/Badminton App/ unzipped"
    Step "Done"
    Write-Host "    Output: $AppDir" -ForegroundColor Green
    return
}

Step "Zip dist/Badminton App/ -> dist/Badminton-App-$Version.zip"
$ZipPath = Join-Path $Dist "Badminton-App-$Version.zip"
if (Test-Path $ZipPath) { Remove-Item -Force $ZipPath }
Compress-Archive -Path $AppDir -DestinationPath $ZipPath -CompressionLevel Optimal

$zipSize = (Get-Item $ZipPath).Length
$zipMB   = [math]::Round($zipSize / 1MB, 1)
$dirSize = (Get-ChildItem -Recurse -File $AppDir | Measure-Object -Property Length -Sum).Sum
$dirMB   = [math]::Round($dirSize / 1MB, 1)

Step "Done"
Write-Host "    Staged folder : $AppDir ($dirMB MB across $((Get-ChildItem -Recurse -File $AppDir).Count) files)"
Write-Host "    Zip           : $ZipPath ($zipMB MB)" -ForegroundColor Green
