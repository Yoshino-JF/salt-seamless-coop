# Phase 3 review C1/I2: a guest that is connected but opened a save without the host's world (a new character, or a
# save picked before the world arrived) must leave the session at once: none of its own world flags reach the host,
# and its own world keeps its monsters. --smoke-no-world makes the guest forget the host's world to stage this.
param([int]$Slot = 0, [int]$Port = 27544)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-guard-host'
$b = 'smoke-guard-guest'

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'guard-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-no-world') 'guard-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered a world'
    Start-Sleep -Seconds 3
    New-Item -ItemType File -Force (Join-Path $ModRoot "profiles\$b\logs\world-mark.request") | Out-Null
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_world_mark' -or $_.event -eq 'smoke_world_mark_none' }) -ge 1 } 20 $procs) 'guest pulled a switch in its own world'
    Start-Sleep -Seconds 3
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
$hostEvents = @(Read-Events $a)
$guestEvents = @(Read-Events $b)
Assert-That (@($guestEvents | Where-Object { $_.event -eq 'joined_without_host_world' }).Count -ge 1) 'guest left the session because it is not in the host world'
Assert-That (@($guestEvents | Where-Object { $_.event -eq 'world_flags_sent' }).Count -eq 0) 'guest sent none of its own world flags'
Assert-That (@($hostEvents | Where-Object { $_.event -eq 'world_flags_applied' }).Count -eq 0) 'host took no flags from the guest'
Assert-That (@($guestEvents | Where-Object { $_.event -eq 'local_monster_blocked' }).Count -eq 0) 'the guest world kept its own monsters'
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
