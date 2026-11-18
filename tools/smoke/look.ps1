# Phase 2 Task 2: two real instances show each other's real equipment and appearance.
# Runs over a jittery link by default, as Steam's relay is: puppets must still animate smoothly.
param([int]$DurationSec = 60, [int]$HostSlot = 0, [int]$GuestSlot = 0, [int]$Port = 27534, [double]$DelayMs = 60, [double]$JitterMs = 20, [double]$Loss = 0.02)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-look-host'
$b = 'smoke-look-guest'

$impair = @('--delay-ms', $DelayMs, '--jitter-ms', $JitterMs, '--loss', $Loss)
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $HostSlot, '--smoke-input') + $impair) 'look-host'
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host never reached the world' }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $GuestSlot, '--smoke-input') + $impair) 'look-guest'
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $a 'look_applied' 60 $hostGame) 'host applied the guest look'
    Assert-That (Wait-Event $b 'look_applied' 60 $guestGame) 'guest applied the host look'

    # Both run about for a while, so each sees the other's puppet animate.
    Start-Sleep -Seconds 12
    Request-Shot $a 'look-host-view'
    Request-Shot $b 'look-guest-view'
    Assert-That (-not $hostGame.HasExited) 'host still running'
    Assert-That (-not $guestGame.HasExited) 'guest still running'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

function Look-Key($e) { "$($e.appearance -join ',')|$($e.armor -join ',')|$($e.loadout -join ',')|$($e.categories -join ',')|$($e.active)|$($e.twoHanded -join ',')" }

$hostEvents = Read-Events $a
$guestEvents = Read-Events $b
foreach ($pair in @(@{ From = 'host'; Sent = $hostEvents; To = 'guest'; Applied = $guestEvents; Id = 0 },
                    @{ From = 'guest'; Sent = $guestEvents; To = 'host'; Applied = $hostEvents; Id = 1 })) {
    $sent = @($pair.Sent | Where-Object { $_.event -eq 'look_sent' }) | Select-Object -Last 1
    $applied = @($pair.Applied | Where-Object { $_.event -eq 'look_applied' -and $_.id -eq $pair.Id }) | Select-Object -Last 1
    Assert-That ($null -ne $sent) "$($pair.From) logged look_sent"
    Assert-That ($null -ne $applied) "$($pair.To) logged look_applied for player $($pair.Id)"
    if ($sent -and $applied) {
        Assert-That ((Look-Key $sent) -eq (Look-Key $applied)) "$($pair.To) applied exactly the look $($pair.From) sent ($(Look-Key $sent))"
    }
}
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
    # A puppet's animation only ever moves forward within one animation; pulling it back each frame looks like twitching.
    $windbacks = (@($set.Events | Where-Object { $_.event -eq 'puppet_state_applied' }) | Measure-Object -Property windbacks -Sum).Sum
    Write-Host "$($set.Name) puppet animation windbacks: $windbacks"
    Assert-That ([int]$windbacks -eq 0) "$($set.Name) never pulled a puppet's animation back ($windbacks)"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
