# The owner's boss test (2026-11-12): the host dies first and watches; the guest, in the game's god mode, beats the boss
# alone with strong blows (the test saves are second playthroughs, where bosses are tough). Pictures of both screens are
# taken at each step, for reading the boss bar, the death screen and the spectate camera by eye. Nobody attacks until
# the host has died and watches: the guest starts then (attack-on), so each step is seen with the boss still standing.
#  Checked: the fight starts and both are locked in; both bars are full once the intro ends (the one pulled in too);
#  the host's death is counted and the fight goes on; the host watches the guest (the camera works from the guest's
#  puppet); the guest's boss bar shows the boss all fight long; the guest wins; the host comes back where it lay with its
#  salt and gold; both end with the same salt (both start alike and get the same boss salt), and the boss's drops reach
#  the guest; both arenas open again; no frame errors.
#  -Hop: while the dead one watches, the fighter is thrown just past the arena's edge for a second and comes back (a
#  human player knocked against its wall): the dead one's boss bar and music stay, and no intro plays again after the win
#  (2026-11-14, owner at the ruined axe).
#  -Swap: the other way round. The host walks in first and the guest is pulled in (the guest's bar must be full at once
#  too, from a fresh mirror); the guest dies first and watches the host, who wins alone.
param([Parameter(Mandatory)][string]$Boss, [int]$Slot = 0, [int]$Port = 27556, [int]$Blows = 6, [int]$FightSec = 150, [switch]$Swap, [switch]$Hop)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
if ($Boss -notmatch ' ') { $Boss = "$Boss $Boss" }
$tag = ($Boss -split ' ')[0]
# The alchemist's blobs grab the fighter again and again, a dozen seconds each: its fight can take far longer.
if ($tag -eq 'alchemist' -and -not $PSBoundParameters.ContainsKey('FightSec')) { $FightSec = 240 }
$sfx = if ($Swap) { '-swap' } elseif ($Hop) { '-hop' } else { '' }
$a = "smoke-solo-$tag$sfx-host"
$b = "smoke-solo-$tag$sfx-guest"
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function States([string]$Profile, [double]$After = 0) { @(Read-Events $Profile | Where-Object { $_.event -eq 'arena_state' -and [double]$_.t -gt $After }) }
function Wallet([string]$Profile) {
    $n = Count-Matching $Profile { $_.event -eq 'wallet' }
    Request $Profile 'wallet'
    [void](Wait-Until { (Count-Matching $Profile { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
    Last $Profile 'wallet'
}
function Won([string]$Profile) { @(Read-Events $Profile | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) | Select-Object -First 1 }
function Shot([string]$Step) { Request-Shot $a "solo-$tag$sfx-$Step-host"; Request-Shot $b "solo-$tag$sfx-$Step-guest" }
# Who walks in and fights alone, who is pulled in and dies first.
$fighter = if ($Swap) { $a } else { $b }
$dead = if ($Swap) { $b } else { $a }
$fighterId = if ($Swap) { 0 } else { 1 }
$deadId = 1 - $fighterId
$puller = if ($Swap) { $b } else { $a }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy', '--smoke-boss-blows', $Blows) "solo-$tag$sfx-host"
$guestGame = $null
$procs = @($hostGame)
$arena = -1
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    # The host stands where it is (its patrol would run it into a pit, as at the torture tree).
    Request $a 'stand'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host') "solo-$tag$sfx-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Request $fighter 'god-on'
    $w0 = @{ $a = (Wallet $a); $b = (Wallet $b) }

    # One jumps into the arena; the other is pulled in.
    Request $fighter 'dev-select' "Boss:$Boss"
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 30 $procs) "the host started the fight with $Boss"
    if ($script:Failed) { throw 'no fight' }
    $start = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) | Select-Object -First 1
    $arena = [int]$start.arena
    Write-Host "fight in arena $arena, boss netId $($start.boss), toughness $((Last $a 'boss_toughness').toughness), $Blows blows a boss before softening"
    Assert-That (Wait-Until { (Count-Matching $puller { $_.event -eq 'boss_pulled_in' }) -ge 1 } 10 $procs) "$puller was pulled in"
    foreach ($who in @($a, $b)) {
        Assert-That (Wait-Until { @(States $who | Where-Object { [int]$_.latest -eq $arena }).Count -ge 1 } 20 $procs) "$who is locked in arena $arena"
    }
    Start-Sleep -Seconds 2
    Shot 'intro'
    foreach ($who in @($a, $b)) {
        Assert-That (Wait-Until { @(States $who | Select-Object -Last 1 | Where-Object { -not [bool]$_.toast }).Count -ge 1 } 25 $procs) "the intro ended on $who"
    }
    Shot 'fight'
    # Both bars full: the boss is untouched, and the bar shows its health at once (not filling slowly from empty).
    foreach ($who in @($a, $b)) {
        $bar = @(States $who | Select-Object -Last 1 | ForEach-Object { @($_.arenas) } | Where-Object { $_ -match "idx = $arena," }) | Select-Object -First 1
        $hp = if ($bar -match 'bossHp = ([\d.]+)') { [double]$Matches[1] } else { -1 }
        $max = if ($bar -match 'bossMaxHp = ([\d.]+)') { [double]$Matches[1] } else { -1 }
        $shownHp = if ($bar -match 'bossShown = ([\d.]+)') { [double]$Matches[1] } else { -1 }
        Write-Host "$who boss bar after the intro: health $([int]$hp) of $([int]$max), shown $([int]$shownHp)"
        # Untouched, a boss is at full health, except one made of parts (the torture tree: half its health plus what its
        # tortured have left); either way the bar shows its health at once, not filling slowly toward it.
        if ($tag -ne 'torturetree') { Assert-That ($max -gt 0 -and $hp -ge $max * 0.99) "$who sees the boss at full health" }
        Assert-That ($hp -gt 0 -and $shownHp -ge $hp * 0.99) "$who sees the bar at the boss's health at once"
    }

    # One dies first; the fight goes on with the other.
    Request $dead 'dev-key' 'F10'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_death_counted' -and $_.id -eq $deadId }) -ge 1 } 15 $procs) "the host counted $dead's death"
    $died = Last $a 'boss_death_counted'
    Assert-That ([int]$died.alive -eq 1) "$fighter is still in the fight ($($died.alive) alive)"
    Assert-That (Wait-Until { (Count-Matching $dead { $_.event -eq 'spectate_target' -and [int]$_.player -eq $fighterId }) -ge 1 } 10 $procs) "$dead watches $fighter"
    # Past the game's death screen (held at its fourth second), the arena seen through the guest. Not at the torture tree:
    # its blows knock players onto a ledge and into the pits beside it (the host falls there too, in the game's own
    # world), so the fight is ended at once.
    if ($tag -eq 'torturetree') { $FightSec = 0 } else {
    Start-Sleep -Seconds 7
    Assert-That (-not (Won $a)) 'the boss still stands while the dead one watches'
    Shot 'spectate'
    $watching = @(States $dead | Select-Object -Last 3)
    $onMate = @($watching | Where-Object { [int]$_.camChar -ge 0 -and [int]$_.camChar -eq [int]$_.watchChar })
    Write-Host "$dead camera: $(@($watching | ForEach-Object { "cam $($_.camChar) watch $($_.watchChar) dead $([math]::Round([double]$_.deadFrame, 1))" }) -join '; ')"
    Assert-That ($onMate.Count -ge 1) "the dead one's camera follows $fighter"
    if ($Hop) {
        $hopAt = [double](Last $dead 'arena_state').t
        # Just past the arena's left edge, wherever the fighter stands.
        $me = Last $fighter 'arena_state'
        $rect = [regex]::Match((@($me.arenas) -match "idx = $arena," | Select-Object -First 1), 'rect = (-?\d+),').Groups[1].Value
        $dx = [int]$rect - 60 - [int]$me.x
        Write-Host "$fighter at x $([int]$me.x), arena $arena left edge $rect; thrown $dx"
        Request $fighter 'hop' "$dx,0,1"
        Assert-That (Wait-Until { (Count-Matching $fighter { $_.event -eq 'smoke_hop' -and $_.back }) -ge 1 } 10 $procs) "$fighter was thrown out of the arena and came back"
        Start-Sleep -Seconds 4
        $after = @(States $dead | Where-Object { [double]$_.t -gt $hopAt })
        $lost = @($after | Where-Object { -not [bool]$_.toastOk -or [bool]$_.toast })
        Write-Host "$dead after the hop: $(@($after | ForEach-Object { "latest $($_.latest) toast $($_.toast) ok $($_.toastOk)" }) -join '; ')"
        Assert-That ($after.Count -ge 2 -and $lost.Count -eq 0) "the dead one's boss bar and music stayed (no new intro while watching: $($lost.Count) of $($after.Count) samples)"
        Assert-That (-not (Won $a)) 'the boss still stands after the hop (it was not put away out of sight and taken as beaten)'
        Shot 'hop'
    }
    }

    # The guest fights on alone until the boss falls (at the torture tree the host's test kill ends it).
    if ($tag -ne 'torturetree') { Request $fighter 'attack-on' }
    $deadline = (Get-Date).AddSeconds($FightSec)
    $mid = $false
    while ((Get-Date) -lt $deadline -and -not (Won $a)) {
        Start-Sleep -Seconds 3
        if (-not $mid -and (Get-Date) -gt $deadline.AddSeconds(-$FightSec / 2)) { $mid = $true; Shot 'mid' }
    }
    $byGuest = [bool](Won $a)
    if (-not $byGuest) {
        Write-Host "the guest did not beat $Boss in $FightSec s; the host's test kill ends it"
        for ($i = 0; $i -lt 8 -and -not (Won $a); $i++) { Request $a 'kill-boss'; Start-Sleep -Seconds 1 }
    }
    Assert-That ([bool](Won $a)) 'the host won the fight'
    # The test input only runs and swings: it cannot climb to the tortured hanging high on the torture tree.
    if ($tag -eq 'torturetree') { Write-Host "note: at the torture tree the host's test kill ends the fight" }
    else { Assert-That $byGuest "$fighter beat $Boss with its own blows within $FightSec s" }
    $sent = @(Read-Events $b | Where-Object { $_.event -eq 'hit_sent' }).Count
    $landed = @(Read-Events $a | Where-Object { $_.event -eq 'hit_applied' -and $_.landed }).Count
    $rejected = @(Read-Events $a | Where-Object { $_.event -eq 'hit_rejected' } | Group-Object reason | ForEach-Object { "$($_.Name) x$($_.Count)" })
    Write-Host "guest blows sent $sent, landed on the host $landed, refused: $($rejected -join ', ')"
    if ($Swap -and $tag -ne 'torturetree') {
        # The host fought alone while the guest watched: each of its blows is seen on the guest, blood and sound on the
        # boss as the game plays a hit (2026-11-15, owner: watching the host fight, monsters showed no hit effects).
        $seen = @(Read-Events $b | Where-Object { $_.event -eq 'remote_hit_shown' }).Count
        Write-Host "the host's blows shown on the watching guest: $seen"
        Assert-That ($seen -ge 3) "the guest saw the host's blows land ($seen shown)"
        Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'remote_hit_failed' }).Count -eq 0) 'showing them never failed'
    }

    Assert-That (Wait-Until { (Count-Matching $dead { $_.event -eq 'boss_revived' }) -ge 1 } 15 $procs) "$dead came back where it lay"
    $back = Last $dead 'boss_revived'
    $diedWith = Last $dead 'boss_player_died'
    Write-Host "$dead before: salt $($w0[$dead].salt)+$($w0[$dead].pendingSalt) gold $($w0[$dead].gold); died with salt $($diedWith.salt) gold $($diedWith.gold); revived: salt $($back.salt) gold $($back.gold)"
    # Salt can still be on its way when the host stands up (the game adds salt a second after a kill, and salt a monster
    # took back comes that way too); the final wallets below are the real check. Gold the game took at death comes back.
    Assert-That ([int]$back.gold -ge [int]$diedWith.gold) "$dead kept its gold"
    Assert-That (Wait-Until { [bool](Won $b) } 10 $procs) 'the guest heard of the win'
    # The boss's salt is paid when its body goes, a few seconds after the blow.
    Start-Sleep -Seconds 8
    Shot 'won'
    # No intro after the win (2026-11-14: one replayed on the one who had watched, with the boss music, before the win).
    $wonT = [double](Won $dead).t
    $replays = @(States $dead $wonT | Where-Object { [bool]$_.toast })
    Assert-That ($replays.Count -eq 0) "no boss intro played again after the win for $dead ($($replays.Count) samples)"
    $w1 = @{ $a = (Wallet $a); $b = (Wallet $b) }
    $gain = @{}
    foreach ($who in @($a, $b)) { $gain[$who] = ([int]$w1[$who].salt + [int]$w1[$who].pendingSalt) - ([int]$w0[$who].salt + [int]$w0[$who].pendingSalt) }
    Write-Host "salt gained: host $($gain[$a]), guest $($gain[$b]); hp now: host $([int]$w1[$a].hp), guest $([int]$w1[$b].hp)"
    Assert-That ($gain[$a] -gt 0 -and $gain[$a] -eq $gain[$b]) 'both got the same salt for the boss, and the dead one lost none by dying'
    foreach ($who in @($a, $b)) { Assert-That ([double]$w1[$who].hp -gt 0) "$who is alive after the win" }
    # The one who fought on never died (a fall or a blow after all would show the game's death screen).
    $fighterDead = @(States $fighter | Where-Object { [double]$_.deadFrame -gt 0 }).Count
    Assert-That ($fighterDead -eq 0) "$fighter never died ($fighterDead samples on the death screen)"
    Assert-That ((Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }) -eq 0) 'the fight was not lost'
    $shared = @(Read-Events $a | Where-Object { $_.event -eq 'items_taken_sent' -and "$($_.flag)".StartsWith('boss:') })
    Write-Host "boss drops shared by the host: $(@($shared | ForEach-Object { "$($_.flag) $(@($_.items) -join ',')" }) -join '; ')"
    foreach ($s in $shared) {
        Assert-That (Wait-Until { @(Read-Events $b | Where-Object { $_.event -eq 'items_granted' -and $_.flag -eq $s.flag }).Count -ge 1 } 10 $procs) "the guest got the boss's drops ($($s.flag))"
    }

    # The guest's boss bar, from the boss's mirror, all fight long.
    $guestWonAt = [double](Won $b).t
    $shown = @(States $b | Where-Object { [double]$_.t -lt $guestWonAt - 1 } | ForEach-Object { @($_.arenas) } | Where-Object { $_ -match "idx = $arena," -and $_ -match 'bossMirror = True' })
    $unflagged = @($shown | Where-Object { $_ -match 'bossFlag = False' })
    Assert-That ($shown.Count -gt 0 -and $unflagged.Count -eq 0) "the guest's boss bar showed the boss all fight long ($($unflagged.Count) of $($shown.Count) samples unflagged)"
    Start-Sleep -Seconds 4
    foreach ($who in @($a, $b)) {
        $s = @(States $who | Select-Object -Last 1)[0]
        Assert-That ($null -eq $s -or [int]$s.latest -ne $arena) "$who is no longer locked in (latest $($s.latest))"
    }
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
# The guest's blows shown ahead of the host. Fighting alone, a guest kills the monsters the gas bag and the alchemist call up.
Assert-Predictions $b $a $(if (-not $Swap -and $tag -in @('gasbag', 'alchemist')) { 1 } else { 0 })
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
Write-Host "pictures: $DistDir\solo-$tag$sfx-*.png"
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
