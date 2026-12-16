# Builds dist\SaltCoop-phase<N>.zip with only the mod's own files, never any game file.
# -Release: the package players get: no test console launchers and no developer's mark, so no test tools at all.
param([int]$Phase = 2, [string]$Version = '', [switch]$Release)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$bin = Join-Path $root $(if ($Release) { 'src\SaltCoop\bin\Release' } else { 'src\SaltCoop\bin\Debug' })
if ($Release) {
    $Phase = 7
    $built = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $bin 'SaltCoop.exe')).FileVersion
    if (!$Version -or $built -ne "$Version.0") { throw "Release version $Version does not match executable $built" }
    if ([Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $bin 'SaltCoop.Core.dll')).FileVersion -ne $built) { throw 'Core version mismatch' }
}
$name = if ($Release) { "SaltCoop-v$Version" } elseif ($Version) { "SaltCoop-phase$Phase-v$Version" } else { "SaltCoop-phase$Phase" }
$stage = Join-Path $root "dist\$name"
$zip = Join-Path $root "dist\$name.zip"
$allowed = 'SaltCoop.exe', 'SaltCoop.exe.config', 'SaltCoop.Core.dll', '0Harmony.dll'
if ($Release -and ((Test-Path -LiteralPath $stage) -or (Test-Path -LiteralPath $zip) -or (Test-Path -LiteralPath "$zip.sha256"))) {
    throw "Release $Version already exists. Preserve it and build a new version."
}

if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null
foreach ($name in $allowed) { Copy-Item (Join-Path $bin $name) $stage }
# A release carries the players' notes; a test package, the phase's notes for the tester.
$readme = if ($Release) { 'docs\release-notes.md' } else { "tools\smoke\phase$Phase-readme.txt" }
Copy-Item (Join-Path $root $readme) (Join-Path $stage 'readme.txt')
# The license (noncommercial) and the notice for the Harmony library travel with every copy.
Copy-Item (Join-Path $root 'LICENSE.md') (Join-Path $stage 'LICENSE.txt')
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.txt') $stage
# From phase 6 the launchers ask for no save slot (the player picks a character in the game) and remember the password.
$launch = if ($Phase -ge 6) { 'phase6' } else { 'phase1' }
# From phase 7 the way to play is picked in the game's title menu: SaltCoop.exe alone, no host/join/solo launcher.
if ($Phase -lt 7) {
    Copy-Item (Join-Path $root "tools\smoke\$launch-host.cmd") (Join-Path $stage 'host.cmd')
    Copy-Item (Join-Path $root "tools\smoke\$launch-join.cmd") (Join-Path $stage 'join.cmd')
}
if ($Phase -eq 6) {
    foreach ($cmd in @('host.cmd', 'join.cmd')) {
        if ((Get-Content (Join-Path $stage $cmd) -Raw) -match '--autoload') { throw "$cmd must not ask for a save slot" }
    }
}
if (-not $Release -and $Phase -ge 7) { Copy-Item (Join-Path $bin 'SaltCoop.dev') $stage }
if ($Phase -ge 3 -and -not $Release) {
    if ($Phase -lt 7) { Copy-Item (Join-Path $root 'tools\smoke\phase3-solo.cmd') (Join-Path $stage 'solo.cmd') }
    # From phase 6 the test console's host has quick boss fights (every blow at least a tenth of a boss).
    Copy-Item (Join-Path $root $(if ($Phase -ge 6) { 'tools\smoke\phase6-dev-host.cmd' } else { 'tools\smoke\phase3-dev-host.cmd' })) (Join-Path $stage 'dev-host.cmd')
    Copy-Item (Join-Path $root 'tools\smoke\phase3-dev-join.cmd') (Join-Path $stage 'dev-join.cmd')
    Copy-Item (Join-Path $root 'tools\smoke\phase3-dev-solo.cmd') (Join-Path $stage 'dev-solo.cmd')
}

if (Test-Path $zip) { Remove-Item -Force $zip }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)

$archive = [IO.Compression.ZipFile]::OpenRead($zip)
$names = @($archive.Entries | ForEach-Object { $_.FullName })
$archive.Dispose()
$forbidden = @($names | Where-Object { $_ -match '(?i)^(salt\.exe|MonoGame|SharpDX|Steamworks|steam_api|CSteamworks|ContentLibrary)|\.slv$' })
Write-Host ($names -join "`n")
if ($Release -and @($names | Where-Object { $_ -match '(?i)^dev-|\.dev$' }).Count) { Write-Host 'FAIL: test tools in a release package'; exit 1 }
if ($forbidden.Count) { Write-Host "FAIL: game files in package: $($forbidden -join ', ')"; exit 1 }
if ($Release) {
    $expected = $allowed + @('readme.txt', 'LICENSE.txt', 'THIRD-PARTY-NOTICES.txt')
    if (Compare-Object $expected $names -CaseSensitive) { throw 'Unexpected release contents' }
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($zip))" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
    Write-Host "SHA256 $hash"
}
Write-Host 'PASS'
