<#
.SYNOPSIS
  Releases the version in the app's csproj: packages, tag, GitHub release, Mac packages, website.

.DESCRIPTION
  1. Checks: a clean working tree on main, pushed to origin; no tag or release for this version
     yet; a "## vX.Y" section in CHANGELOG.md (its text becomes the release notes).
  2. Runs the tests.
  3. Builds the Windows (.zip) and Linux (.tar.gz) packages on this PC into out\, both at once,
     with SHA256SUMS.txt, and puts the same Windows build into Publish-latest\.
  4. Tags the commit vX.Y, pushes the tag, and publishes the GitHub release with both packages.
  5. Starts the macos-release workflow, which builds the Mac apps (Apple Silicon and Intel - they
     can only be signed on a Mac) and adds them to the same release.
  The website (docs/, GitHub Pages) reads the releases from GitHub, so it shows the new version,
  its downloads and its notes as soon as the release is published.

  The version lives in src\AdpcmOptimizer.App\AdpcmOptimizer.App.csproj (<Version>); bump it there,
  add its CHANGELOG.md section, commit and push, then run this.

.PARAMETER DryRun
  Checks and builds the packages only: no tag, no release, no workflow.

.PARAMETER SkipMac
  Releases without starting the Mac workflow (start it later with
  `gh workflow run macos-release.yml -f tag=vX.Y`).

.EXAMPLE
  .\tools\Release.ps1 -DryRun
  .\tools\Release.ps1
#>
[CmdletBinding()]
param(
    [switch] $DryRun,
    [switch] $SkipMac,
    [string] $Repository = 'MagnarHarestad/ADPCM-Optimizer'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Common.ps1')
Set-Location $RepoRoot

$version = Get-AppVersion
$tag = "v$version"
Write-Host "ADPCM Optimizer $tag" -ForegroundColor Cyan

# ---- 1. checks
$notes = ''
$changelog = [System.IO.File]::ReadAllText((Join-Path $RepoRoot 'CHANGELOG.md'), $Utf8)
$section = [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($tag))\b[^\n]*\n(.*?)(?=^## v|\z)")
if (-not $section.Success) { throw "CHANGELOG.md has no '## $tag' section." }
$notes = $section.Groups[1].Value.Trim()

if (-not $DryRun) {
    if (Get-GitValue @('status', '--porcelain', '--untracked-files=no')) { throw 'The working tree has uncommitted changes: commit (or stash) them first.' }
    if ((Get-GitValue @('rev-parse', '--abbrev-ref', 'HEAD')) -ne 'main') { throw 'Release from main.' }
    Invoke-Checked 'git fetch' { git fetch origin --tags --quiet }
    if ((Get-GitValue @('rev-parse', 'HEAD')) -ne (Get-GitValue @('rev-parse', 'origin/main'))) { throw 'main is not the same as origin/main: push (or pull) first.' }
    if (Get-GitValue @('tag', '--list', $tag)) { throw "Tag $tag already exists - bump <Version> in the app's csproj." }
    $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    & gh release view $tag -R $Repository *> $null
    $exists = $LASTEXITCODE -eq 0
    $ErrorActionPreference = $eap
    if ($exists) { throw "A GitHub release $tag already exists." }
}

# ---- 2. tests
Write-Host 'Running the tests...'
Invoke-Checked 'dotnet test' { dotnet test (Join-Path $RepoRoot 'AdpcmOptimizer.sln') -c Release -nologo -v q --blame-hang-timeout 5m }

# ---- 3. packages
$out = Join-Path $RepoRoot 'out'
New-Item -ItemType Directory -Force -Path $out | Out-Null
# All but the build folders, which make the next build quicker.
Get-ChildItem -LiteralPath $out -Force | Where-Object { $_.Name -ne 'build' } | Remove-Item -Recurse -Force
$pack = Join-Path $PSScriptRoot 'Pack.cs'
$notices = Join-Path $RepoRoot 'THIRD-PARTY-NOTICES.md'
$license = Join-Path $RepoRoot 'LICENSE'

# Both systems at once, each in a folder named after the version.
$winName = "ADPCM-Optimizer-$version-windows-x64"
$winDir = Join-Path $out "win-x64\$winName"
$linName = "ADPCM-Optimizer-$version-linux-x64"
$linDir = Join-Path $out "linux-x64\$linName"
Publish-Apps ([ordered]@{ 'win-x64' = $winDir; 'linux-x64' = $linDir }) $version

# Windows: the one exe, the license, the notices and a short README.
Copy-Item -LiteralPath $license, $notices -Destination $winDir
[System.IO.File]::WriteAllText((Join-Path $winDir 'README.txt'), (@"
ADPCM Optimizer $version for Windows 10 and 11 (x64)

Run ADPCM-Optimizer.exe - nothing to install, .NET is inside. The first start unpacks the native
libraries it carries, so it takes a moment longer than the next.
Windows SmartScreen may say it comes from an unknown publisher (it is not code-signed):
choose More info, then Run anyway.

Website, newer versions and release notes: https://magnarharestad.github.io/ADPCM-Optimizer/
"@ -replace "`r`n", "`r`n"), $Utf8)
Invoke-Checked 'pack windows' { dotnet run $pack -- $winDir (Join-Path $out "$winName.zip") }

# Linux: the one program (marked executable in the tar.gz), an icon and a menu entry.
Copy-Item -LiteralPath $license, $notices -Destination $linDir
Copy-Item -LiteralPath (Join-Path $RepoRoot 'docs\logo.png') -Destination (Join-Path $linDir 'adpcm-optimizer.png')
[System.IO.File]::WriteAllText((Join-Path $linDir 'adpcm-optimizer.desktop'), (@"
[Desktop Entry]
Type=Application
Name=ADPCM Optimizer
Comment=Prepares, optimizes and converts audio to Amiga IMA ADPCM
Exec=ADPCM-Optimizer
Icon=adpcm-optimizer
Categories=AudioVideo;Audio;
"@ -replace "`r`n", "`n") + "`n", $Utf8)
[System.IO.File]::WriteAllText((Join-Path $linDir 'README.txt'), (@"
ADPCM Optimizer $version for Linux (x64)

Run ./ADPCM-Optimizer - nothing to install, .NET is inside.
Sound goes through PortAudio (ALSA, or PulseAudio/PipeWire through ALSA).

To have it in the desktop menu:
  install -Dm755 ADPCM-Optimizer ~/.local/bin/ADPCM-Optimizer
  install -Dm644 adpcm-optimizer.png ~/.local/share/icons/hicolor/256x256/apps/adpcm-optimizer.png
  install -Dm644 adpcm-optimizer.desktop ~/.local/share/applications/adpcm-optimizer.desktop

Website, newer versions and release notes: https://magnarharestad.github.io/ADPCM-Optimizer/
"@ -replace "`r`n", "`n") + "`n", $Utf8)
Invoke-Checked 'pack linux' { dotnet run $pack -- $linDir (Join-Path $out "$linName.tar.gz") 'ADPCM-Optimizer' }

$packages = @(Get-ChildItem -LiteralPath $out -File | Where-Object { $_.Name -like 'ADPCM-Optimizer-*' })
$sums = foreach ($p in $packages) { "$((Get-FileHash -LiteralPath $p.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($p.Name)" }
[System.IO.File]::WriteAllText((Join-Path $out 'SHA256SUMS.txt'), (($sums -join "`n") + "`n"), $Utf8)
foreach ($p in $packages) { Write-Host ("  {0}  {1:N1} MB" -f $p.Name, ($p.Length / 1MB)) }

$manifest = Update-PublishLatest $winDir $version "release $tag"
Write-Host "Publish-latest\ADPCM-Optimizer.exe updated to $tag ($($manifest.sha256))"

# Release notes: the CHANGELOG section, then what to download and how to start it.
$notesFile = Join-Path $out 'notes.md'
[System.IO.File]::WriteAllText($notesFile, (@"
$notes

| Download | For |
|---|---|
| ``ADPCM-Optimizer-$version-windows-x64.zip`` | Windows 10 and 11 |
| ``ADPCM-Optimizer-$version-macos-arm64.zip`` | Macs with Apple Silicon (M1 and later) |
| ``ADPCM-Optimizer-$version-macos-x64.zip`` | Macs with an Intel processor |
| ``ADPCM-Optimizer-$version-linux-x64.tar.gz`` | Linux on x64 |

Nothing to install: .NET is inside each package. The Mac packages are added a few minutes after
the others, when GitHub's Mac has built them.

**Windows:** unzip and run ``ADPCM-Optimizer.exe``. It is not code-signed, so SmartScreen may ask the first time: **More info**, then **Run anyway**.

**macOS:** unzip and move *ADPCM Optimizer* to Applications. It is not notarised by Apple, so macOS stops it the first time: on macOS 15 and later open it once, then **System Settings → Privacy & Security → Open Anyway**; on macOS 14 and earlier right-click it, **Open**, then **Open** again.

**Linux:** unpack (``tar -xf ADPCM-Optimizer-$version-linux-x64.tar.gz``) and run ``./ADPCM-Optimizer``; README.txt says how to add it to the menu.

SHA-256 checksums are in SHA256SUMS.txt. Website: https://magnarharestad.github.io/ADPCM-Optimizer/
"@ -replace "`r`n", "`n"), $Utf8)

if ($DryRun) {
    Write-Host "Dry run: packages and notes are in $out - no tag, no release." -ForegroundColor Yellow
    return
}

# ---- 4. tag and release
Invoke-Checked 'git tag' { git tag -a $tag -m "ADPCM Optimizer $version" }
Invoke-Checked 'git push tag' { git push origin $tag }
$assets = @($packages | ForEach-Object { $_.FullName }) + (Join-Path $out 'SHA256SUMS.txt')
Invoke-Checked 'gh release create' { gh release create $tag @assets -R $Repository --title "ADPCM Optimizer $version" --notes-file $notesFile --latest }
Write-Host "Released: https://github.com/$Repository/releases/tag/$tag" -ForegroundColor Green

# ---- 5. the Mac packages
if ($SkipMac) {
    Write-Host "Mac packages skipped: gh workflow run macos-release.yml -R $Repository -f tag=$tag"
}
else {
    Invoke-Checked 'gh workflow run' { gh workflow run macos-release.yml -R $Repository -f tag=$tag }
    Write-Host "Mac packages: the macos-release workflow is building them (gh run list -R $Repository -w macos-release.yml)."
}
