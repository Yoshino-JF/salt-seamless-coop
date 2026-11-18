# Task 7: the mod boots the unmodified game, redirects its files, and leaves originals untouched.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$profileName = 'smoke-boot'

$before = Get-TreeHash $OriginalDir
$gameBefore = Get-GameDirListing
$home_ = Reset-Profile $profileName

$p = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--smoke-input') 'boot'
Assert-That (Wait-Event $profileName 'game_started' 60 $p) 'game reached its first frame'
Assert-That (Wait-Event $profileName 'content_loaded' 120 $p) 'game content loaded'
if (-not $p.HasExited) { Start-Sleep -Seconds 30 }
Assert-That (-not $p.HasExited) 'game still running after 30 s'
if (-not $p.HasExited) { Request-Shot $profileName 'boot-menu' }
Stop-Mod $p

$events = Read-Events $profileName
$paths = $events | Where-Object { $_.event -eq 'paths' } | Select-Object -First 1
Assert-That ($paths.save -like "*profiles\$profileName\savedata") "save dir redirected: $($paths.save)"
Assert-That ($paths.config -like "*profiles\$profileName\config") "config dir redirected: $($paths.config)"
$originalSaves = @(Get-ChildItem (Join-Path $OriginalDir 'savedata') -Filter *.slv).Count
Assert-That (@(Get-ChildItem (Join-Path $home_ 'savedata') -Filter *.slv).Count -eq $originalSaves) "profile received $originalSaves saves"
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves, config and logs unchanged'
Assert-That ((Get-GameDirListing) -ceq $gameBefore) 'game directory unchanged'
Assert-That ((Get-FileHash (Join-Path $GameDir 'salt.exe') -Algorithm SHA256).Hash.ToLower() -eq $SupportedHash) 'salt.exe unchanged'

$bad = Start-Process -FilePath $ModExe -ArgumentList @('--game-dir', '"Z:\no\such\dir"') -PassThru -Wait -RedirectStandardError (Join-Path $DistDir 'badpath.err.txt') -RedirectStandardOutput (Join-Path $DistDir 'badpath.out.txt')
Assert-That ($bad.ExitCode -eq 3) "wrong path exits with 3 (got $($bad.ExitCode))"

$fakeDir = Join-Path $env:TEMP "saltcoop-fake-$PID"
New-Item -ItemType Directory -Force $fakeDir | Out-Null
'not the game' | Set-Content (Join-Path $fakeDir 'salt.exe')
$wrong = Start-Process -FilePath $ModExe -ArgumentList @('--game-dir', "`"$fakeDir`"") -PassThru -Wait -RedirectStandardError (Join-Path $DistDir 'badhash.err.txt') -RedirectStandardOutput (Join-Path $DistDir 'badhash.out.txt')
Remove-Item -Recurse -Force $fakeDir
Assert-That ($wrong.ExitCode -eq 4) "unknown game version exits with 4 (got $($wrong.ExitCode))"

# A released copy has no developer's mark beside it: it runs no test profile and no test switch, whatever is typed.
$releaseDir = Join-Path $env:TEMP "saltcoop-release-$PID"
if (Test-Path $releaseDir) { Remove-Item -Recurse -Force $releaseDir }
New-Item -ItemType Directory -Force $releaseDir | Out-Null
foreach ($name in @('SaltCoop.exe', 'SaltCoop.exe.config', 'SaltCoop.Core.dll', '0Harmony.dll')) { Copy-Item (Join-Path $RunDir $name) $releaseDir }
$releaseExe = Join-Path $releaseDir 'SaltCoop.exe'
foreach ($try in @(@('--profile', 'dev-host', '--host'), @('--profile', 'smoke-boot', '--smoke-input'), @('--profile', 'main', '--smoke-input'))) {
    $refused = Start-Process -FilePath $releaseExe -ArgumentList (@('--game-dir', "`"$GameDir`"") + $try) -PassThru -Wait -RedirectStandardError (Join-Path $DistDir 'release.err.txt') -RedirectStandardOutput (Join-Path $DistDir 'release.out.txt')
    Assert-That ($refused.ExitCode -eq 2) "a released copy refuses '$($try -join ' ')' (exit $($refused.ExitCode))"
}
Remove-Item -Recurse -Force $releaseDir

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
