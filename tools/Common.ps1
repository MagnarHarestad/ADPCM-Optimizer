# Shared by tools\Publish-Latest.ps1 and tools\Release.ps1 (dot-sourced). Windows PowerShell 5.1.

$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$script:AppProject = Join-Path $script:RepoRoot 'src\AdpcmOptimizer.App\AdpcmOptimizer.App.csproj'
$script:Utf8 = New-Object System.Text.UTF8Encoding $false

# The one version number, from the app's csproj (<Version>2.0</Version>).
function Get-AppVersion {
    $xml = [xml](Get-Content -LiteralPath $script:AppProject -Raw)
    $version = @($xml.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
    if ($version -notmatch '^[0-9]+\.[0-9]+(\.[0-9]+)?$') { throw "The app's <Version> must be major.minor[.patch], not '$version'." }
    return $version
}

function Get-GitValue([string[]] $gitArgs) {
    $eap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'   # Windows PowerShell turns redirected stderr into errors
    try { $v = & git -C $script:RepoRoot @gitArgs 2>$null } finally { $ErrorActionPreference = $eap }
    if ($LASTEXITCODE -ne 0) { return '' }
    return (@($v) | Select-Object -First 1)
}

function Invoke-Checked([string] $what, [scriptblock] $command) {
    # git, gh and dotnet write progress to stderr ("To https://github.com/..."), which Windows
    # PowerShell turns into a terminating error under ErrorActionPreference Stop - the v2.0 release
    # stopped right after pushing its tag that way. Only the exit code says whether it failed.
    $eap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $command 2>&1 | ForEach-Object { Write-Host "$_" } }
    finally { $ErrorActionPreference = $eap }
    if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)." }
}

# Self-contained single-file build for one system, into $dir (emptied first). The native
# libraries (Skia, HarfBuzz, ANGLE, PortAudio) are packed inside the one file too.
function Publish-App([string] $rid, [string] $version, [string] $dir) {
    if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force }
    Invoke-Checked "dotnet publish $rid" {
        dotnet publish $script:AppProject -c Release -r $rid --self-contained true `
            -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none `
            -p:Version=$version -o $dir -nologo -v q
    }
}

# The same for several systems at once: $dirs has each system's folder by its name (win-x64, linux-x64).
# Each has a build folder of its own (out\build\<system>, kept, so the next build is quicker), as they
# would write over each other's files in one. They share the processor's threads, less two, and run
# at below-normal priority, so the computer stays usable.
function Publish-Apps([System.Collections.IDictionary] $dirs, [string] $version) {
    [System.Diagnostics.Process]::GetCurrentProcess().PriorityClass = [System.Diagnostics.ProcessPriorityClass]::BelowNormal
    $workers = [Math]::Max([Math]::Floor(([Environment]::ProcessorCount - 2) / $dirs.Count), 1)
    $out = Join-Path $script:RepoRoot 'out'
    $builds = foreach ($rid in $dirs.Keys) {
        if (Test-Path -LiteralPath $dirs[$rid]) { Remove-Item -LiteralPath $dirs[$rid] -Recurse -Force }
        $log = Join-Path $out "$rid.log"
        $build = Start-Process -FilePath 'dotnet' -PassThru -WindowStyle Hidden -RedirectStandardOutput $log -RedirectStandardError "$log.errors" -ArgumentList @(
            'publish', "`"$script:AppProject`"", '-c', 'Release', '-r', $rid, '--self-contained', 'true', "-m:$workers",
            '--artifacts-path', "`"$(Join-Path $out "build\$rid")`"",
            '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:DebugType=none',
            "-p:Version=$version", '-o', "`"$($dirs[$rid])`"", '-nologo', '-v', 'q')
        $null = $build.Handle   # keeps the exit code readable
        [pscustomobject]@{ Rid = $rid; Process = $build; Log = $log }
    }
    $failed = @()
    foreach ($build in $builds) {
        $build.Process.WaitForExit()
        if ($build.Process.ExitCode -eq 0) { continue }
        $failed += $build.Rid
        Get-Content -LiteralPath $build.Log, "$($build.Log).errors" -Tail 40 | ForEach-Object { Write-Host $_ }
    }
    if ($failed) { throw "dotnet publish failed for $($failed -join ' and '); the log is in $out." }
}

# Writes Publish-latest\ADPCM-Optimizer.exe from a published folder, and manifest.json saying
# which version and commit it is. Refuses while the exe there is running; never stops it.
function Update-PublishLatest([string] $publishedDir, [string] $version, [string] $source) {
    $out = Join-Path $script:RepoRoot 'Publish-latest'
    $exe = Join-Path $out 'ADPCM-Optimizer.exe'
    $running = @(Get-Process -Name 'ADPCM-Optimizer' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe })
    if ($running.Count -gt 0) {
        throw "ADPCM-Optimizer.exe is running from Publish-latest (pid $(@($running | ForEach-Object { $_.Id }) -join ', ')). Close it, then run this again."
    }

    New-Item -ItemType Directory -Force -Path $out | Out-Null
    Copy-Item -LiteralPath (Join-Path $publishedDir 'ADPCM-Optimizer.exe') -Destination $exe -Force

    $commit = Get-GitValue @('rev-parse', 'HEAD')
    $dirty = Get-GitValue @('status', '--porcelain', '--untracked-files=no')
    $manifest = [ordered]@{
        file    = 'ADPCM-Optimizer.exe'
        version = $version
        commit  = $commit + $(if ($dirty) { ' (+ uncommitted changes)' } else { '' })
        built   = (Get-Date).ToString('yyyy-MM-dd HH:mm')
        source  = $source
        sha256  = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
        bytes   = (Get-Item -LiteralPath $exe).Length
    }
    [System.IO.File]::WriteAllText((Join-Path $out 'manifest.json'), (($manifest | ConvertTo-Json) + "`n"), $script:Utf8)
    return $manifest
}
