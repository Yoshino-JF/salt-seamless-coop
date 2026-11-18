# Disconnects (design 5.9, phase 6A). The guest starts with --autoload, so once back at the title it opens its save again
# by itself whenever a host's world is there.
#  blackout-short  the link is dead for 6 s: the guest's game holds still with a line on the screen and goes on where it
#                  was; nobody leaves.
#  blackout-long   dead for 15 s: the host lets the guest go at 10 s (its character is gone); when the link is back the
#                  guest is told, saves, returns to the title and joins again by itself.
#  host-quit       the host's game is closed: the guest saves, returns to the title, keeps looking; a host started again
#                  is found and joined without restarting the guest.  -Dying: the guest was dying when the host went.
#  host-title      the host quits to its title screen (game still running): the guest saves and returns to its title;
#                  when the host loads its save again the guest comes back in.
#  guest-freeze    the guest's game freezes for 12 s: the host lets it go; awake again it is told, and joins again.
#  solo-after      after host-quit the guest, still running and back at its title, opens its save with no host about:
#                  it is in its own world with its own monsters (nothing of the session lingers).
param([ValidateSet('blackout-short', 'blackout-long', 'host-quit', 'host-title', 'guest-freeze', 'solo-after')][string]$Scenario = 'blackout-short',
    [int]$Slot = 0, [int]$Port = 27598, [switch]$Dying)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-disc-host'
$b = 'smoke-disc-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Count([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }).Count }
function Wallet([string]$Profile, $Procs) {
    $n = Count $Profile 'wallet'
    Request $Profile 'wallet'
    [void](Wait-Until { (Count $Profile 'wallet') -gt $n } 10 $Procs)
    Last $Profile 'wallet'
}
function Start-Host { Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "disc-$Scenario-host" }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Host
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestScene = if ($Dying) { @() } else { @('--smoke-sturdy') }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host') + $guestScene) "disc-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Until { (Count $a 'puppet_spawned') -ge 1 } 30 $procs) 'the host sees the guest'
    Start-Sleep -Seconds 3
    $applied = Count $b 'world_applied'
    $puppets = Count $a 'puppet_spawned'

    if ($Scenario -eq 'blackout-short') {
        $w0 = Wallet $b $procs
        Request $b 'net-blackout' '6'
        Assert-That (Wait-Until { (Count $b 'world_frozen') -ge 1 } 10 $procs) "the guest's game holds still"
        Assert-That (Wait-Until { (Count $b 'world_resumed') -ge 1 } 15 $procs) 'and goes on when the host is heard again'
        Start-Sleep -Seconds 3
        $w1 = Wallet $b $procs
        $froze = [double](Last $b 'world_resumed').t - [double](Last $b 'world_frozen').t
        Write-Host "held for $([math]::Round($froze, 1)) s; guest at ($([int]$w0.x),$([int]$w0.y)) before, ($([int]$w1.x),$([int]$w1.y)) after"
        Assert-That ($froze -gt 1 -and $froze -lt 6) 'held for the rest of the dead link (it starts 3 s into the silence)'
        Assert-That ((Count $b 'back_at_title') -eq 0 -and (Count $b 'dropped') -eq 0 -and (Count $b 'host_lost') -eq 0) 'the guest stayed in the session'
        Assert-That ((Count $a 'puppet_spawned') -eq $puppets) "the host kept the guest's character"
        Assert-That ([math]::Abs([double]$w1.x - [double]$w0.x) -lt 50) 'the guest is where it was'
        Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'status_drawn' -and $_.kind -eq 'state' }).Count -ge 1) 'a line on the screen said so'
    }
    if ($Scenario -in @('blackout-long', 'guest-freeze')) {
        if ($Scenario -eq 'blackout-long') { Request $b 'net-blackout' '15' } else { Request $b 'freeze' '12' }
        Assert-That (Wait-Until { (Count $a 'puppet_removed') -ge 1 } 25 $procs) 'the host let the silent guest go'
        Assert-That (Wait-Until { (Count $b 'dropped') -ge 1 } 25 $procs) 'back again, the guest is told it was dropped'
        Assert-That (Wait-Until { (Count $b 'back_at_title') -ge 1 } 40 $procs) 'it saved and returned to the title'
        $save = Last $b 'guest_save'
        Assert-That ($null -ne $save -and $save.savedFingerprint -eq $save.homeFingerprint) "its save keeps its own world ($($save.reason))"
        Assert-That (Wait-Until { (Count $b 'world_applied') -gt $applied } 90 $procs) "and joined the host's world again by itself"
        Assert-That (Wait-Until { (Count $a 'puppet_spawned') -gt $puppets } 30 $procs) 'the host sees it again'
    }
    if ($Scenario -in @('host-quit', 'solo-after')) {
        if ($Dying) { Request $b 'dev-key' 'F10'; Start-Sleep -Seconds 2 }
        Stop-Mod $hostGame
        Assert-That (Wait-Until { (Count $b 'host_lost') -ge 1 } 45 @($guestGame)) 'the guest noticed the host is gone'
        Assert-That (Wait-Until { (Count $b 'back_at_title') -ge 1 } 60 @($guestGame)) 'it returned to the title'
        if (-not $Dying) {
            $save = Last $b 'guest_save'
            Assert-That ($null -ne $save -and $save.savedFingerprint -eq $save.homeFingerprint) "its save keeps its own world ($($save.reason))"
        }
        if ($Scenario -eq 'host-quit') {
            Start-Sleep -Seconds 3
            $hostGame = Start-Host
            Assert-That (Wait-Until { (Count $b 'world_applied') -gt $applied } 240 @($hostGame, $guestGame)) 'a host started again is joined without restarting the guest'
            Assert-That (Wait-Until { (Count $a 'puppet_spawned') -gt $puppets } 30 @($hostGame, $guestGame)) 'the new host sees the guest'
            $w = Wallet $b @($hostGame, $guestGame)
            Assert-That ([double]$w.hp -gt 0) "the guest is alive in the host's world (hp $([int]$w.hp))"
        }
        else {
            Start-Sleep -Seconds 3
            $known = Count $b 'world_fingerprint'
            Request $b 'title-load' "$Slot alone"
            Assert-That (Wait-Until { (Count $b 'world_fingerprint') -gt $known } 60 @($guestGame)) 'the guest opens its save alone'
            Start-Sleep -Seconds 8
            Assert-That ((Count $b 'world_applied') -eq $applied) "it is not in a host's world"
            $ev = @(Read-Events $b)
            $in = -1; for ($i = 0; $i -lt $ev.Count; $i++) { if ($ev[$i].event -eq 'world_fingerprint') { $in = $i } }
            $blocked = @($ev | Select-Object -Skip ($in + 1) | Where-Object { $_.event -eq 'local_monster_blocked' }).Count
            $n = Count $b 'smoke_monsters_here'
            Request $b 'monsters-here'
            [void](Wait-Until { (Count $b 'smoke_monsters_here') -gt $n } 10 @($guestGame))
            $own = [int](Last $b 'smoke_monsters_here').count
            Write-Host "alone: $blocked local monsters refused, $own of its own monsters on the map"
            Assert-That ($blocked -eq 0 -and $own -gt 0) 'its own world has its own monsters again'
            Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'status_cleared' -and $_.key -eq 'left' }).Count -ge 1) 'the line about looking for the room is gone from its screen'
        }
    }
    if ($Scenario -eq 'host-title') {
        Request $a 'quit-title'
        Assert-That (Wait-Until { (Count $b 'host_lost') -ge 1 } 45 $procs) 'the guest heard the host left its world'
        Assert-That (Wait-Until { (Count $b 'back_at_title') -ge 1 } 60 $procs) 'it saved and returned to the title'
        $save = Last $b 'guest_save'
        Assert-That ($null -ne $save -and $save.savedFingerprint -eq $save.homeFingerprint) "its save keeps its own world ($($save.reason))"
        Start-Sleep -Seconds 5
        Assert-That ((Count $b 'world_applied') -eq $applied) 'it waits at the title while the host is at its title'
        Request $a 'title-load' "$Slot"
        Assert-That (Wait-Until { (Count $b 'world_applied') -gt $applied } 120 $procs) 'the host is back in its world: the guest comes in again'
        Assert-That (Wait-Until { (Count $a 'puppet_spawned') -gt $puppets } 30 $procs) 'the host sees it again'
    }
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    if ($hostGame -and -not $hostGame.HasExited) { Stop-Mod $hostGame }
}
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
