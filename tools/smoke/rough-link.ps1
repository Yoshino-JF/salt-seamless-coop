# Two players on a bad link, as players far apart have it over Steam: every state report is late by 60 to 180 ms and
# one in four is lost, both ways. They do what players do, and nobody may end up in the ground (players' reports on
# 0.8.2: "teammates flicker up and down", "the guest was put under the ground", "stuck under the ground in boss fights").
#  1. Each jumps on the spot while the other watches: the jumping teammate is never drawn below the floor it jumps on.
#  2. The guest goes back to its title and opens its save again, three times over, while the host jumps: it is never put
#     below the floor.
#  3. The guest jumps into a boss's arena: the fight starts, the host is pulled in, both stand on the arena's floor and
#     can walk; they fight, the host kills the boss, both are alive on their feet.
# The log's own word of a body inside the ground (inside_ground) must not come up on either machine.
param([int]$Slot = 0, [int]$Port = 27694, [int]$DelayMs = 60, [int]$JitterMs = 120, [double]$Loss = 0.25, [int]$Entries = 3)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-rough-host'
$b = 'smoke-rough-guest'
$Solid = @(1, 4)
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Wallet([string]$Profile) {
    $n = Count-Matching $Profile { $_.event -eq 'wallet' }
    Request $Profile 'wallet'
    [void](Wait-Until { (Count-Matching $Profile { $_.event -eq 'wallet' }) -gt $n } 8 $procs)
    @(Read-Events $Profile | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
}
function Show([string]$Label, $w) {
    Write-Host ("{0,-18} ({1},{2}) hp {3} state {4} anim {5} feet {6} body {7} ground {8}" -f $Label, [int]$w.x, [int]$w.y, [int]$w.hp, $w.state, $w.anim, $w.feet, $w.body, [int]$w.ground)
}
# $Watcher looks at player $Id, who jumps on a floor at $Floor.
function Watch-Jumps([string]$Watcher, [int]$Id, [double]$Floor, [string]$Who) {
    $n = Count-Matching $Watcher { $_.event -eq 'puppet_watch' -and [int]$_.id -eq $Id }
    Request $Watcher 'puppet-watch' ("12,{0}" -f [int]$Floor)
    Assert-That (Wait-Until { (Count-Matching $Watcher { $_.event -eq 'puppet_watch' -and [int]$_.id -eq $Id }) -gt $n } 30 $procs) "$Watcher watched $Who jump"
    $w = @(Read-Events $Watcher | Where-Object { $_.event -eq 'puppet_watch' -and [int]$_.id -eq $Id }) | Select-Object -Last 1
    if ($null -eq $w) { return }
    Write-Host ("{0} drawn on {1}: {2} frames, highest {3} px above the floor, lowest {4} px below it, {5} frames below" -f $Who, $Watcher, $w.frames, [int]($Floor - [double]$w.highest), [int]([double]$w.lowest - $Floor), $w.below)
    Assert-That ($Floor - [double]$w.highest -gt 40) "$Who was seen jumping"
    Assert-That ([int]$w.below -eq 0) "$Who was never drawn below the floor it jumps on ($($w.below) frames, deepest $([int]([double]$w.lowest - $Floor)) px)"
}
$impair = @('--delay-ms', $DelayMs, '--jitter-ms', $JitterMs, '--loss', $Loss)
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') + $impair) 'rough-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') + $impair) 'rough-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Request $a 'stand'; Request $b 'stand'
    Start-Sleep -Seconds 3
    $h0 = Wallet $a; $g0 = Wallet $b
    Show 'host' $h0; Show 'guest' $g0

    # 1. Each jumps while the other watches.
    Request $b 'jump-on'
    Start-Sleep -Seconds 2
    Watch-Jumps $a 1 ([double]$g0.y) 'the guest'
    Request $b 'jump-off'
    Start-Sleep -Seconds 2
    Request $a 'jump-on'
    Start-Sleep -Seconds 2
    Watch-Jumps $b 0 ([double]$h0.y) 'the host'

    # 2. The guest comes in again and again while the host jumps.
    $first = Count-Matching $b { $_.event -eq 'joined_host' }
    for ($i = 1; $i -le $Entries; $i++) {
        Request $b 'quit-title'
        [void](Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_quit_title' }) -ge $i } 15 $procs)
        Start-Sleep -Seconds 6
        Request $b 'title-load' "$Slot"
        $in = Wait-Until { (Count-Matching $b { $_.event -eq 'joined_host' }) -ge $first + $i } 90 $procs
        Assert-That $in "the guest came in again ($i)"
        if (-not $in) { throw 'guest did not come in again' }
        Start-Sleep -Seconds 3
    }
    $floor = [double]$h0.y
    $came = @(Read-Events $b | Where-Object { $_.event -eq 'joined_host' }) | Select-Object -Last $Entries
    $came | ForEach-Object { Write-Host ("joined_host        guest ({0},{1}) {2} px below the host's floor" -f [int]$_.x, [int]$_.y, [int]([double]$_.y - $floor)) }
    $deepest = ($came | ForEach-Object { [double]$_.y - $floor } | Measure-Object -Maximum).Maximum
    Assert-That ($deepest -le 4) "the guest was never put below the floor the host jumps on (deepest $([int]$deepest) px)"
    Request $a 'jump-off'
    Request $b 'stand'
    Start-Sleep -Seconds 3
    $g1 = Wallet $b
    Show 'guest back in' $g1
    Assert-That ($Solid -notcontains [int]$g1.body -and [double]$g1.hp -gt 0) "the guest is alive and not inside the ground (cell $($g1.body))"

    # 3. The guest jumps into the boss's arena.
    Request $b 'jump-on'
    Start-Sleep -Seconds 1
    Request $b 'dev-near' 'Boss'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 30 $procs) 'the host started the fight'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 15 $procs) 'the guest heard of the fight'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_pulled_in' }) -ge 1 } 15 $procs) 'the host was pulled in'
    if ($script:Failed) { throw 'no fight' }
    $start = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) | Select-Object -First 1
    Assert-That ((Count-Matching $b { $_.event -eq 'boss_pulled_in' }) -eq 0) 'the guest, already inside, was not moved'
    Request $b 'jump-off'
    Start-Sleep -Seconds 4
    $h2 = Wallet $a; $g2 = Wallet $b
    Show 'host in the fight' $h2; Show 'guest in the fight' $g2
    Write-Host "fight began at ($([int]$start.x),$([int]$start.y)); the arena's floor there is at $([int]$g2.ground)"
    Assert-That ([double]$start.y -le [double]$g2.ground + 4) "the fight did not begin below the arena's floor ($([int]([double]$start.y - [double]$g2.ground)) px)"
    foreach ($w in @($h2, $g2)) { Assert-That ($Solid -notcontains [int]$w.body -and [double]$w.hp -gt 0) "a player in the fight is alive and not inside the ground (cell $($w.body))" }
    # Past the intro, both walk.
    Start-Sleep -Seconds 6
    Request $a 'walk' 'left 2'; Request $b 'walk' 'right 2'
    Start-Sleep -Seconds 4
    $h3 = Wallet $a; $g3 = Wallet $b
    Assert-That ([math]::Abs([double]$h3.x - [double]$h2.x) -gt 60) "the host can walk in the arena ($([int]$h2.x) -> $([int]$h3.x))"
    Assert-That ([math]::Abs([double]$g3.x - [double]$g2.x) -gt 60) "the guest can walk in the arena ($([int]$g2.x) -> $([int]$g3.x))"
    Request $a 'attack-on'; Request $b 'attack-on'
    Start-Sleep -Seconds 10
    Request $a 'attack-off'; Request $b 'attack-off'
    Request $a 'kill-boss'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -ge 1 } 30 $procs) 'the guest heard of the win'
    Start-Sleep -Seconds 4
    $h4 = Wallet $a; $g4 = Wallet $b
    Show 'host after' $h4; Show 'guest after' $g4
    foreach ($w in @($h4, $g4)) { Assert-That ($Solid -notcontains [int]$w.body -and [double]$w.hp -gt 0) "a player after the fight is alive and not inside the ground (cell $($w.body))" }
    Request-Shot $a 'rough-host'
    Request-Shot $b 'rough-guest'
    Start-Sleep -Seconds 2
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($who in @($a, $b)) {
    $in = @(Read-Events $who | Where-Object { $_.event -eq 'inside_ground' })
    $in | ForEach-Object { Write-Host "$who inside_ground at ($([int]$_.x),$([int]$_.y)) body $($_.body) anim $($_.anim) bossFight $($_.bossFight)" }
    Assert-That ($in.Count -eq 0) "$who was never inside the ground ($($in.Count) reports)"
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
