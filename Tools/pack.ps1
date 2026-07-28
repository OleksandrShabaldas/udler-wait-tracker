<#
.SYNOPSIS
    Builds the distributable zip for a Udler Wait Tracker release.

.DESCRIPTION
    Archives the current commit (so nothing untracked or gitignored leaks in) into
    dist/com.udler.waittracker-<version>.zip, with a com.udler.waittracker/ top-level
    folder so the zip can be extracted straight into <Project>/Packages/.

    The version is read from package.json and cross-checked against the Version
    constant in Editor/WaitTrackerUpdater.cs — the auto-updater compares that constant
    against the newest GitHub release, so the two must never drift apart.

.EXAMPLE
    ./Tools/pack.ps1
    ./Tools/pack.ps1 -Ref v1.0.0
#>
[CmdletBinding()]
param(
    # Commit-ish to archive. Defaults to HEAD.
    [string]$Ref = 'HEAD'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $pkg = Get-Content (Join-Path $root 'package.json') -Raw | ConvertFrom-Json
    $version = $pkg.version
    if (-not $version) { throw 'Could not read "version" from package.json.' }

    # Guard against package.json and the updater's baked-in version drifting apart.
    $updater = Join-Path $root 'Editor/WaitTrackerUpdater.cs'
    if (Test-Path $updater) {
        $m = Select-String -Path $updater -Pattern 'Version\s*=\s*"([^"]+)"' | Select-Object -First 1
        if ($m) {
            $codeVersion = $m.Matches[0].Groups[1].Value
            if ($codeVersion -ne $version) {
                throw "Version mismatch: package.json is $version but WaitTrackerUpdater.Version is $codeVersion."
            }
        }
    }

    $dist = Join-Path $root 'dist'
    if (-not (Test-Path $dist)) { New-Item -ItemType Directory -Path $dist | Out-Null }

    $out = Join-Path $dist "com.udler.waittracker-$version.zip"
    if (Test-Path $out) { Remove-Item $out -Force }

    git archive --format=zip --prefix='com.udler.waittracker/' -o $out $Ref
    if ($LASTEXITCODE -ne 0) { throw "git archive failed with exit code $LASTEXITCODE." }

    $size = [math]::Round((Get-Item $out).Length / 1KB, 1)
    Write-Host "Packed $out ($size KB) from $Ref"
}
finally {
    Pop-Location
}
