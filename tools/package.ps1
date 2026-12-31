<#
.SYNOPSIS
  Builds the Windows x64 Setup (Velopack) and Portable packages from this source tree.
  Local builds and both GitHub workflows use this one script.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\package.ps1
  powershell -File tools\package.ps1 -Version 0.1.1-ci.7 -SkipTests
  powershell -File tools\package.ps1 -Repository github.com/owner/Ohm

.PARAMETER Version
  SemVer. Default: the version in Directory.Build.props (the single source).
.PARAMETER Repository
  "github.com/owner/name". Only the Setup build gets it, so only installed builds check GitHub Releases for updates.
  Empty (default) = no update checks.
.PARAMETER SkipTests
  Skip the --selftest run (CI runs it as its own step).
#>
param(
    [string]$Version,
    [string]$OutDir,
    [string]$Repository = '',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

function Fail([string]$message) { throw "package.ps1: $message" }
function Step([string]$message) { Write-Host "== $message" -ForegroundColor Cyan }

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { Fail 'dotnet SDK not found. Install the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0' }
$dotnet = $dotnet.Source
if (-not ((& $dotnet --list-sdks) -match '^8\.')) { Fail 'The .NET 8 SDK is required (dotnet --list-sdks shows none).' }

if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { Fail "Invalid version '$Version' (expected MAJOR.MINOR.PATCH[-suffix])." }
if ($Repository -and $Repository -notmatch '^github\.com/[A-Za-z0-9][A-Za-z0-9._-]*/[A-Za-z0-9._-]+$') {
    Fail "Invalid -Repository '$Repository' (expected github.com/owner/name)."
}
if (-not $OutDir) { $OutDir = Join-Path $root "out\packages\v$Version" }
$OutDir = [IO.Path]::GetFullPath($OutDir)
Write-Host "Ohm $Version -> $OutDir"

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ohm-build-" + [Guid]::NewGuid().ToString('N'))
$setupDir = Join-Path $tmp 'setup'; $portableDir = Join-Path $tmp 'portable'; $vpkOut = Join-Path $tmp 'vpk'
$project = Join-Path $root 'src\BatteryTray'
# Velopack installs into %LOCALAPPDATA%\<packId>, and its Setup ("Repair") and uninstaller delete that whole folder.
# It must therefore never be the data folder (AppInfo.DataFolderName), or settings and history go with it.
$packId = 'OhmApp'
if ((Get-Content (Join-Path $project 'Ui\AppInfo.cs') -Raw) -match (' DataFolderName = "' + $packId + '";')) { Fail "packId $packId is also the data folder; the installer would delete the settings." }
function Clean-Build { foreach ($d in 'obj', 'bin') { $p = Join-Path $project $d; if (Test-Path $p) { Remove-Item $p -Recurse -Force } } }

try {
    if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
    New-Item $OutDir -ItemType Directory -Force | Out-Null

    if (-not $SkipTests) {
        Step 'Self-test'
        & $dotnet run --project (Join-Path $root 'tools\diag') -c Release -- --selftest
        if ($LASTEXITCODE) { Fail "self-test failed ($LASTEXITCODE). Nothing was packaged." }
    }

    # --- Setup (installed build: standard Windows user data folder, updater on when -Repository is given)
    Step 'Publish (Setup build)'
    $setupArgs = @('-c', 'Release', '--nologo', '-v', 'q', "-p:Version=$Version")
    if ($Repository) { $setupArgs += "-p:OhmRepository=$Repository" }
    Clean-Build
    & $dotnet publish $project @setupArgs -o $setupDir
    if ($LASTEXITCODE) { Fail "dotnet publish (setup) failed ($LASTEXITCODE)." }
    if (-not (Test-Path (Join-Path $setupDir 'Ohm.exe'))) { Fail 'Ohm.exe is missing from the setup publish output.' }

    Step 'Pack Setup (Velopack)'
    Push-Location $root   # vpk is a local tool (.config\dotnet-tools.json, pinned)
    try {
        & $dotnet tool restore
        if ($LASTEXITCODE) { Fail "dotnet tool restore failed ($LASTEXITCODE)." }
        & $dotnet tool run vpk -- pack --runtime win-x64 --packId $packId --packVersion $Version --packDir $setupDir `
            --mainExe Ohm.exe --packTitle Ohm --packAuthors Ohm `
            --icon (Join-Path $root 'src\BatteryTray\ohm.ico') --shortcuts StartMenuRoot --outputDir $vpkOut
        if ($LASTEXITCODE) { Fail "vpk pack failed ($LASTEXITCODE)." }
    } finally { Pop-Location }

    $setupExe = Join-Path $vpkOut "$packId-win-Setup.exe"
    if (-not (Test-Path $setupExe)) { Fail "Velopack did not produce $packId-win-Setup.exe. Found: $((Get-ChildItem $vpkOut -Name) -join ', ')" }
    Copy-Item $setupExe (Join-Path $OutDir "Ohm-Setup-v$Version-win-x64.exe")
    # Update feed files the installed app reads from GitHub Releases (vpk's own Portable.zip is not shipped).
    Get-ChildItem $vpkOut -File | Where-Object { $_.Name -match '\.nupkg$|^releases\..*\.json$|^RELEASES|^assets\..*\.json$' } |
        ForEach-Object { Copy-Item $_.FullName $OutDir }

    # --- Portable (own build flag: Data folder next to the exe, updater off; never decided by the file name)
    Step 'Publish (Portable build)'
    Clean-Build
    & $dotnet publish $project -c Release --nologo -v q "-p:Version=$Version" -p:OhmPortable=true -o $portableDir
    if ($LASTEXITCODE) { Fail "dotnet publish (portable) failed ($LASTEXITCODE)." }
    if (-not (Test-Path (Join-Path $portableDir 'Ohm.exe'))) { Fail 'Ohm.exe is missing from the portable publish output.' }

    $stage = Join-Path $tmp 'Ohm-Portable'
    New-Item $stage -ItemType Directory | Out-Null
    Get-ChildItem $portableDir -File | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object { Copy-Item $_.FullName $stage }
    @"
Ohm Portable $Version (Windows x64)

Run Ohm.exe. No installation, no administrator rights, no shortcuts, no registry entries
(unless you turn on "Start with Windows" yourself in Settings).

- Settings, cache and logs live in the Data folder next to Ohm.exe (created on first run).
  This build never reads or writes the installed Ohm profile.
- The folder must be writable. If it is not, Ohm tells you and exits.
- Portable builds do not update themselves. Download a newer Portable package to update;
  keep the Data folder to keep your settings.
- The taskbar battery indicator is OFF on first run. Turn it on in Settings.
- The app is not code-signed, so Windows SmartScreen may warn on first run.

LICENSE.txt and THIRD-PARTY-NOTICES.txt are in this folder.
"@ | Set-Content (Join-Path $stage 'PORTABLE-README.txt') -Encoding UTF8
    Compress-Archive -Path $stage -DestinationPath (Join-Path $OutDir "Ohm-Portable-v$Version-win-x64.zip") -CompressionLevel Optimal
    Copy-Item (Join-Path $portableDir 'Ohm.exe') (Join-Path $OutDir "Ohm-Portable-v$Version-win-x64.exe")

    # --- Checksums (integrity only; this is not a code signature)
    Step 'SHA-256'
    Get-ChildItem $OutDir -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name |
        ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower())  $($_.Name)" } |
        Set-Content (Join-Path $OutDir 'SHA256SUMS.txt') -Encoding ascii
    Get-Content (Join-Path $OutDir 'SHA256SUMS.txt')
    Write-Host "Done: $OutDir" -ForegroundColor Green
} finally {
    if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
