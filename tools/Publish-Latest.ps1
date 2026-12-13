<#
.SYNOPSIS
  Builds the working tree into Publish-latest\ADPCM-Optimizer.exe - the latest build, to run and try.

.DESCRIPTION
  One self-contained Windows exe (.NET and the native libraries inside) and manifest.json saying
  which version and commit it was built from, and whether the tree had uncommitted changes.
  Publish-latest\ is git-ignored. A normal `dotnet build` only updates bin\, so run this after a
  change you want to try in the real app. It refuses to replace the exe while it is running from
  Publish-latest, and never stops it - close the app first.

.EXAMPLE
  .\tools\Publish-Latest.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'Common.ps1')

$version = Get-AppVersion
$tmp = Join-Path ([System.IO.Path]::GetTempPath()) 'adpcm-optimizer-publish-latest'
Publish-App 'win-x64' $version $tmp
$manifest = Update-PublishLatest $tmp $version 'local build (Publish-Latest.ps1)'
Remove-Item -LiteralPath $tmp -Recurse -Force

Write-Host "Publish-latest\ADPCM-Optimizer.exe: v$version, $([math]::Round($manifest.bytes / 1MB, 1)) MB, commit $($manifest.commit)"
Write-Host "SHA-256 $($manifest.sha256)"
