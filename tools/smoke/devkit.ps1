# Save-split test kit (design 5.6, 5.8): in the host's world the guest takes the kit (F9: a weapon, a prayer, a key, a
# rune, salt), dies once (F10), quits to the title; opened alone, its save is checked automatically: world as before,
# weapon and prayer home, key and rune left behind, the salt kept (the salt dropped at the death counts back).
param([int]$Slot = 0, [int]$Port = 27545, [int]$TimeoutSec = 60)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-kit-host'
$b = 'smoke-kit-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'kit-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'kit-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'joined_host' }) -ge 1 } 180 $procs) 'guest entered the host world'
    if ($script:Failed) { throw 'guest not in the world' }
    Start-Sleep -Seconds 2

    Request $b 'dev-key' 'F9'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_kit_given' }) -ge 1 } 10 $procs) 'guest took the test kit'
    $kit = Last $b 'dev_kit_given'
    Write-Host "kit: $(@($kit.items) -join ', '), salt $($kit.saltBefore) + $($kit.saltGiven), skipped $(@($kit.skipped) -join ', ')"
    Assert-That (@($kit.items).Count -ge 2) 'the kit gave at least the weapon and the prayer'

    $respawns = Count-Matching $b { $_.event -eq 'refresh_local' }
    Request $b 'dev-key' 'F10'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_kit_died' }) -ge 1 } 10 $procs) 'guest died'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'refresh_local' }) -gt $respawns } $TimeoutSec $procs) 'guest came back at a sanctuary'
    Start-Sleep -Seconds 2
    # Dying saves too; wait for the save the quit itself writes.
    $saves = Count-Matching $b { $_.event -eq 'guest_save' -and $_.reason -eq 'game' }
    Request $b 'quit-title'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_quit_title' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'guest_save' -and $_.reason -eq 'game' }) -gt $saves } 20 $procs) 'guest saved by quitting to the title'
    $save = @(Read-Events $b | Where-Object { $_.event -eq 'guest_save' -and $_.reason -eq 'game' }) | Select-Object -Last 1
    Write-Host "save: salt $($save.salt), left behind $(@($save.leftBehind) -join ', ')"
    Start-Sleep -Seconds 3
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

# The guest alone on the same save: the kit is checked when the save opens.
$solo = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--autoload', $Slot, '--smoke-input') 'kit-solo'
try {
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_kit_check' }) -ge 1 } 180 @($solo)) 'the kit was checked when the save opened alone'
    # For the eye: the result is drawn on screen, where full-screen players can see it.
    Start-Sleep -Seconds 3
    Request-Shot $b 'devkit-solo-check'
}
finally {
    Stop-Mod $solo
}
$check = Last $b 'dev_kit_check'
if ($check) {
    $what = @($check.what); $passed = @($check.passed); $detail = @($check.detail)
    Assert-That ($what.Count -eq 6) "six kit checks ($($what.Count))"
    for ($i = 0; $i -lt $what.Count; $i++) {
        Write-Host ("  {0,-16} {1,-5} {2}" -f $what[$i], $passed[$i], $detail[$i])
        Assert-That ([bool]$passed[$i]) "kit check: $($what[$i]) ($($detail[$i]))"
    }
    Assert-That ([bool]$check.ok) 'every kit check passed'
}
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
