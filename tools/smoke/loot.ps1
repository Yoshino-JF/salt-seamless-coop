# Salt and loot (design 5.6). Every machine settles a death for its own player. Everyone online gets a death's salt and
# gold, wherever they are: a player near the death settles it in full as the game does (gold to pick up, a roll for the
# random drops), a player far away is just given salt and gold.
#  kill       the guest kills the host's test monster next to both of them: both settle it in full.
#  kill-far   a monster dies next to the guest, at least three cells from the host: the guest settles it in full, the far
#             host is given its salt (and gold) and rolls no drops. The host kills it as a trap would, credited to the
#             guest: the far monsters are strong ones that can kill a test guest, who would then respawn next to the host.
#  far-guest  the host's test monster dies next to the host while the guest stands at least three cells away: the host
#             settles it in full, the far guest is given its salt (and gold).
param([ValidateSet('kill', 'kill-far', 'far-guest')][string]$Scenario = 'kill', [int]$Slot = 0, [int]$Port = 27547, [int]$DurationSec = 90)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-loot-host'
$b = 'smoke-loot-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
# Salt still on its way to the counter counts as given: the game adds a kill's salt a moment later.
function Wallet([string]$Profile, $procs) {
    $before = Count-Matching $Profile { $_.event -eq 'wallet' }
    Request $Profile 'wallet'
    if (-not (Wait-Until { (Count-Matching $Profile { $_.event -eq 'wallet' }) -gt $before } 10 $procs)) { return $null }
    $w = Last $Profile 'wallet'
    [pscustomobject]@{ Salt = [int]$w.salt + [int]$w.pendingSalt; Gold = [int]$w.gold }
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostScene = if ($Scenario -eq 'kill-far') { @() } else { @('--smoke-spawn', 'soldier') }
if ($Scenario -eq 'far-guest') { $hostScene += '--smoke-sturdy' }
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $hostScene) "loot-$Scenario-host"
$guestGame = $null
$hostStart = $null; $guestStart = $null; $hostEnd = $null; $guestEnd = $null
$netId = -1
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    # Sturdy: a guest killed among the monsters respawns next to the host and would fight there instead.
    $guestScene = @('--smoke-teleport-to-host', '--smoke-attack', '--smoke-sturdy')
    if ($Scenario -ne 'kill') {
        Assert-That (Wait-Event $a 'smoke_far_monster' 30 $hostGame) 'host picked a far monster'
        $far = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_far_monster' -and $_.mapIdx -ge 0 }) | Select-Object -First 1
        if (-not $far) { throw 'no far monster' }
        Write-Host "far monster $($far.mapIdx) at $($far.x),$($far.y), $($far.cells) cells from the host"
        $guestScene = @('--smoke-teleport', ('{0},{1}' -f [double]$far.x, [double]$far.y), '--smoke-sturdy')
    }
    $hostStart = Wallet $a @($hostGame)
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $guestScene) "loot-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest moved to its test spot'
    $guestStart = Wallet $b $procs
    if ($Scenario -eq 'kill') {
        Assert-That (Wait-Event $a 'smoke_spawned' 60 $hostGame) 'host spawned the test monster'
        $netId = [int](Last $a 'smoke_spawned').netId
        $goal = { (Count-Matching $b { $_.event -eq 'loot_drops' -and $_.netId -eq $netId }) -ge 1 }
    }
    elseif ($Scenario -eq 'kill-far') {
        Assert-That (Wait-Event $b 'mirror_spawned' 30 $guestGame) 'the guest sees the far monsters'
        Start-Sleep -Seconds 2
        Request $a 'kill-near' '1'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_killed' }) -ge 1 } 10 $procs) 'the host killed the monster next to the guest'
        $killed = Last $a 'smoke_killed'
        Write-Host "killed $($killed.name) $($killed.mapIdx) next to the guest"
        # A map monster's netId is its map index.
        $netId = [int]$killed.mapIdx
        $goal = { (Count-Matching $b { $_.event -eq 'loot_drops' -and $_.netId -eq $netId }) -ge 1 }
    }
    else {
        Assert-That (Wait-Event $a 'smoke_spawned' 60 $hostGame) 'host spawned the test monster'
        $netId = [int](Last $a 'smoke_spawned').netId
        Start-Sleep -Seconds 2
        Request $a 'kill-spawned'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_killed' }) -ge 1 } 10 $procs) 'the host killed its test monster next to itself'
        $goal = { (Count-Matching $b { $_.event -eq 'loot_far' -and $_.netId -eq $netId }) -ge 1 }
    }
    Assert-That (Wait-Until $goal $DurationSec $procs) 'the monster died and the guest settled its share'
    # The host settles its own monster's drops when the body goes, a moment after the guest saw it go.
    Start-Sleep -Seconds 3
    $hostEnd = Wallet $a $procs
    $guestEnd = Wallet $b $procs
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$hostEvents = @(Read-Events $a)
$guestEvents = @(Read-Events $b)
function Mine($events, [string]$Event) { @($events | Where-Object { $_.event -eq $Event -and $_.netId -eq $netId }) }
foreach ($side in @(@('host', $hostEvents), @('guest', $guestEvents))) {
    Write-Host "$($side[0]):"
    @($side[1] | Where-Object { $_.event -in @('loot_salt', 'loot_drops', 'loot_far') }) | ForEach-Object {
        Write-Host ("  {0} netId {1} {2} near {3} gold {4}" -f $_.event, $_.netId, $_.monster, $_.near, $_.gold)
    }
}
Write-Host "host wallet $($hostStart.Salt) -> $($hostEnd.Salt) salt, $($hostStart.Gold) -> $($hostEnd.Gold) gold"
Write-Host "guest wallet $($guestStart.Salt) -> $($guestEnd.Salt) salt, $($guestStart.Gold) -> $($guestEnd.Gold) gold"

$hostSalt = @(Mine $hostEvents 'loot_salt')
$guestSalt = @(Mine $guestEvents 'loot_salt')
Assert-That ($hostSalt.Count -eq 1) "the host settled the monster's salt once ($($hostSalt.Count))"
Assert-That ($guestSalt.Count -eq 1) "the guest settled the monster's salt once ($($guestSalt.Count))"
$hostNear = $Scenario -ne 'kill-far'
$guestNear = $Scenario -ne 'far-guest'
Assert-That ($hostSalt.Count -ge 1 -and [bool]$hostSalt[0].near -eq $hostNear) "the host was near the death: $hostNear"
Assert-That ($guestSalt.Count -ge 1 -and [bool]$guestSalt[0].near -eq $guestNear) "the guest was near the death: $guestNear"
# Far away: salt and gold are given once, and no drops are rolled.
Assert-That (@(Mine $hostEvents 'loot_far').Count -eq $(if ($hostNear) { 0 } else { 1 })) "the host was given a far share: $(-not $hostNear)"
Assert-That (@(Mine $guestEvents 'loot_far').Count -eq $(if ($guestNear) { 0 } else { 1 })) "the guest was given a far share: $(-not $guestNear)"
if (-not $hostNear) { Assert-That (@(Mine $hostEvents 'loot_drops' | Where-Object { [bool]$_.near }).Count -eq 0) 'the far host rolled no drops' }
if (-not $guestNear) { Assert-That (@(Mine $guestEvents 'loot_drops').Count -eq 0) 'the far guest rolled no drops' }
Assert-That ($null -ne $hostEnd -and $hostEnd.Salt -gt $hostStart.Salt) 'the host has more salt'
Assert-That ($null -ne $guestEnd -and $guestEnd.Salt -gt $guestStart.Salt) 'the guest has more salt'
# Both test characters come from the same save, with the same rings and bonuses: near or far, a full share is the same.
if ($hostEnd -and $guestEnd) {
    Assert-That (($hostEnd.Salt - $hostStart.Salt) -eq ($guestEnd.Salt - $guestStart.Salt)) "both got the same salt (host +$($hostEnd.Salt - $hostStart.Salt), guest +$($guestEnd.Salt - $guestStart.Salt))"
}
# A far share's gold goes straight to the counter.
$farGold = @(Mine $(if ($hostNear) { $guestEvents } else { $hostEvents }) 'loot_far') | Select-Object -First 1
if ($farGold) {
    $w0 = if ($hostNear) { $guestStart } else { $hostStart }; $w1 = if ($hostNear) { $guestEnd } else { $hostEnd }
    Assert-That ($w1.Gold - $w0.Gold -ge [int]$farGold.gold) "the far player's gold rose by the share's gold ($($w1.Gold - $w0.Gold) >= $($farGold.gold))"
}
# A kill the guest showed ahead of the host pays only if the host really killed the monster: an undone prediction pays
# nothing, and a later blow that does kill pays once (the "settled once" checks above).
$hostKilled = @($hostEvents | Where-Object { $_.event -eq 'loot_salt' } | ForEach-Object { [int]$_.netId })
$unbacked = @($guestEvents | Where-Object { $_.event -eq 'loot_salt' -and $hostKilled -notcontains [int]$_.netId })
$undone = @($guestEvents | Where-Object { $_.event -eq 'kill_prediction_undone' }).Count
Assert-That ($unbacked.Count -eq 0) "the guest was paid only for kills the host had ($undone prediction(s) undone on the way)"
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
