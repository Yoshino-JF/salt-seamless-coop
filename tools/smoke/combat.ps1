# Phase 2 Tasks 7-9: real fights between a guest and host monsters.
#   -Scenario attack : the guest keeps attacking the host's test monster; the host applies the guest's hits.
#   -Scenario idle   : the guest stands still and the test monster attacks it (judged on the guest).
#   -Scenario execute: the host keeps the test monster staggered at intervals; the guest executes it.
#   -Scenario lethal : the host replays one lethal guest sword hit whose death check reads the attacker.
#   -Scenario death  : the guest dies next to host monsters; its own death refresh must not hijack their mirrors.
#   -Scenario stomp  : the host holds a knight knocked down at half health; the guest stomps it, which kills it.
#   -Scenario giant  : the guest attacks a giant monster (crab), whose hit rectangles must follow its animation.
#   -Scenario guard  : a knight holds its shield and turns round every 6 s; the guest's blows stop on the shield from the
#                      front only. -Side right puts the knight right of the guest, so the guest swings facing right.
#   -Scenario ward   : an eyeball wards a knight; the guest shows no health loss for the blows the ward swallows.
#   -Scenario sanctuary: a knight comes up on the sanctuary's side; the host's recruited sellsword fights it, and the
#                      guest's own sellsword plays that fight instead of standing still (owner, 2026-11-13).
param([ValidateSet('attack', 'idle', 'execute', 'lethal', 'death', 'stomp', 'giant', 'guard', 'ward', 'sanctuary')][string]$Scenario = 'attack', [int]$DurationSec = 90, [int]$Slot = 0, [int]$Port = 27537, [string]$Spawn = 'auto', [ValidateSet('left', 'right')][string]$Side = 'left')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-combat-host'
$b = 'smoke-combat-guest'

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
# Executions need a monster with a stagger animation; the nearby dog has none, the knight does.
$hostScene = if ($Scenario -eq 'execute') { @('--smoke-spawn', 'knight', '--smoke-stagger') }
    elseif ($Scenario -eq 'stomp') { @('--smoke-spawn', 'knight', '--smoke-down') }
    elseif ($Scenario -eq 'giant') { @('--smoke-spawn', 'crab') }
    elseif ($Scenario -eq 'guard') { @('--smoke-spawn', "knight:0:$Side", '--smoke-guard') }
    elseif ($Scenario -eq 'ward') { @('--smoke-spawn', 'knight', '--smoke-ward') }
    elseif ($Scenario -eq 'sanctuary') { @('--smoke-spawn', 'knight:0:right', '--smoke-guards-fight', '--smoke-sturdy') }
    # A soldier's body bursts when overkilled (it has the 'gibbed' animation); the lethal blow is such an overkill.
    elseif ($Scenario -eq 'lethal' -and $Spawn -eq 'auto') { @('--smoke-spawn', 'soldier') }
    else { @('--smoke-spawn', $Spawn) }
if ($Scenario -eq 'lethal') { $hostScene += '--smoke-lethal-replay' }
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $hostScene) "combat-$Scenario-host"
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestScene = @('--smoke-teleport-to-host')
    if ($Scenario -in @('attack', 'giant', 'guard', 'ward')) { $guestScene += '--smoke-attack' }
    if ($Scenario -eq 'execute' -or $Scenario -eq 'stomp') { $guestScene += '--smoke-stagger' }
    if ($Scenario -eq 'death') { $guestScene += @('--smoke-die-after', '4') }
    if ($Scenario -eq 'sanctuary') { $guestScene += '--smoke-sturdy' }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $guestScene) "combat-$Scenario-guest"
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $a 'smoke_spawned' 90 $hostGame) 'host spawned the test monster'
    # Stop as soon as the scenario's goal is reached; DurationSec is only the upper limit.
    $spawnedId = (@(Read-Events $a | Where-Object { $_.event -eq 'smoke_spawned' }) | Select-Object -First 1).netId
    $goal = switch ($Scenario) {
        'idle'    { { (Count-Matching $b { $_.event -eq 'local_player_damaged' }) -ge 3 } }
        'execute' { { (Count-Matching $a { $_.event -eq 'execution_ended' }) -ge 1 } }
        'stomp'   { { (Count-Matching $a { $_.event -eq 'execution_ended' }) -ge 1 } }
        'giant'   { { (Count-Matching $a { $_.event -eq 'hit_applied' -and $_.netId -eq $spawnedId -and $_.landed }) -ge 1 } }
        # Four turns: two spells facing each way.
        'guard'   { { (Count-Matching $a { $_.event -eq 'smoke_guard_turn' }) -ge 5 } }
        # The point is the guest seeing the sellsword fight, not who wins: a swing, then its own AI back.
        'sanctuary' { { $sw = @(Read-Events $b | Where-Object { $_.event -eq 'guard_anim' -and $_.anim -match 'attack|strong' }); $sw.Count -ge 1 -and (Count-Matching $b { $_.event -eq 'guard_follow_ended' -and [double]$_.t -gt [double]$sw[0].t }) -ge 1 } }
        'ward'    { { (Count-Matching $a { $_.event -eq 'hit_applied' -and $_.netId -eq $spawnedId -and -not $_.landed }) -ge 6 -and (Count-Matching $a { $_.event -eq 'hit_applied' -and $_.netId -eq $spawnedId -and $_.landed }) -ge 3 } }
        'death'   { { $d = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_died' }); $d.Count -ge 1 -and (Count-Matching $b { $_.event -eq 'mirror_spawned' -and [double]$_.t -gt [double]$d[0].t + 3 }) -ge 1 } }
        default   { { (Count-Matching $b { $_.event -eq 'mirror_removed' -and $_.netId -eq $spawnedId -and $_.reason -eq 'Died' }) -ge 1 } }
    }
    $sw = [Diagnostics.Stopwatch]::StartNew()
    Assert-That (Wait-Until $goal $DurationSec @($hostGame, $guestGame)) "scenario goal reached ($([int]$sw.Elapsed.TotalSeconds) s after the monster appeared)"
    # The guest's sellsword hands back to its own AI a moment after the host's stops fighting.
    if ($Scenario -eq 'sanctuary') { Wait-Until { (Count-Matching $b { $_.event -eq 'guard_follow_ended' }) -ge 1 } 10 @($hostGame, $guestGame) | Out-Null }
    Start-Sleep -Seconds 2
    Request-Shot $a "combat-$Scenario-host"
    Request-Shot $b "combat-$Scenario-guest"
    if ($Scenario -eq 'idle') {
        # For the eye: when the host's monster grabs the host, the guest should see the host's puppet held.
        if (Wait-Until { (Count-Matching $b { $_.event -eq 'remote_grab_shown' }) -ge 1 } 20 @($hostGame, $guestGame)) {
            Start-Sleep -Milliseconds 300
            Request-Shot $b 'combat-idle-guest-remote-grab'
            Request-Shot $a 'combat-idle-host-remote-grab'
        }
    }
    Assert-That (-not $hostGame.HasExited) 'host still running'
    Assert-That (-not $guestGame.HasExited) 'guest still running'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$hostEvents = Read-Events $a
$guestEvents = Read-Events $b
$spawned = @($hostEvents | Where-Object { $_.event -eq 'smoke_spawned' }) | Select-Object -First 1
$netId = if ($spawned) { [int]$spawned.netId } else { -1 }

if ($Scenario -eq 'attack') {
    $applied = @($hostEvents | Where-Object { $_.event -eq 'hit_applied' -and $_.attacker -eq 1 })
    Assert-That ($applied.Count -ge 2) "host applied the guest's hits ($($applied.Count))"
    $onTest = @($applied | Where-Object { $_.netId -eq $netId })
    if ($onTest.Count) { Write-Host "test monster hp after guest hits: $(($onTest | ForEach-Object { $_.hpAfter }) -join ', ')" }
    Assert-That ($onTest.Count -ge 1) "the guest's hits landed on the test monster $netId"
    Assert-That (@($onTest | Where-Object { [double]$_.hpAfter -le 0 }).Count -ge 1) 'a guest hit was the killing blow on the host'

    $rejected = @($hostEvents | Where-Object { $_.event -eq 'hit_rejected' })
    if ($rejected.Count) { Write-Host "rejected: $(($rejected | Group-Object reason | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ', ')" }
    $died = @($guestEvents | Where-Object { $_.event -eq 'mirror_removed' -and $_.netId -eq $netId -and $_.reason -eq 'Died' })
    Assert-That ($died.Count -ge 1) 'the guest saw the test monster die'
    Assert-That (@($guestEvents | Where-Object { $_.event -eq 'local_monster_hp_changed' }).Count -eq 0) 'mirrors never lost health locally'

    # The killing blow feels like one on the guest at once: death sound, and if the game bursts the body (gib), the burst,
    # camera shake and rumble, without waiting for the host. A dead monster then takes no more hits.
    $lastHit = @($guestEvents | Where-Object { $_.event -eq 'hit_sent' -and $_.netId -eq $netId }) | Select-Object -Last 1
    $feedback = @($guestEvents | Where-Object { $_.event -eq 'kill_feedback' -and $_.netId -eq $netId }) | Select-Object -First 1
    Assert-That ($null -ne $feedback) 'the guest played the kill on its own screen'
    if ($feedback -and $lastHit) {
        Write-Host "kill feedback: predicted $($feedback.predicted), gib $($feedback.gib), $([math]::Round(([double]$feedback.t - [double]$lastHit.t) * 1000)) ms after the killing blow"
        Assert-That ([bool]$feedback.predicted -and [double]$feedback.t - [double]$lastHit.t -lt 0.05) 'the kill played in the same moment as the killing blow'
    }
    $gibbed = @($hostEvents | Where-Object { $_.event -eq 'monster_gibbed' -and $_.netId -eq $netId }).Count -gt 0
    $burst = @($guestEvents | Where-Object { $_.event -eq 'kill_feedback' -and $_.netId -eq $netId -and $_.gib }).Count -gt 0
    Write-Host "host burst the body: $gibbed; guest burst it: $burst"
    if ($gibbed) { Assert-That $burst 'the guest burst the body as the host did' }
    $corpse = @($hostEvents | Where-Object { $_.event -eq 'hit_rejected' -and $_.netId -eq $netId -and $_.reason -eq 'AlreadyDead' }).Count
    Assert-That ($corpse -eq 0) "the guest never hit the dead monster ($corpse hits on it after death)"

    # A hit slows both sides for a moment (the game's hit stop); on a mirror or a puppet it must wear off again, or the
    # character's attacks and effects keep running at a quarter speed.
    $firstHit = @($guestEvents | Where-Object { $_.event -eq 'hit_sent' }) | Select-Object -First 1
    if ($firstHit) {
        $mirrorSlow = @($guestEvents | Where-Object { $_.event -eq 'smoke_mirror' -and [double]$_.t -gt [double]$firstHit.t + 0.5 })
        $stuck = @($mirrorSlow | Where-Object { [double]$_.slow -gt 0 }).Count
        Write-Host "mirror slow-down after the first hit: $stuck of $($mirrorSlow.Count) traces"
        Assert-That ($mirrorSlow.Count -ge 2 -and $stuck * 2 -lt $mirrorSlow.Count) "the mirror's hit slow-down wears off ($stuck of $($mirrorSlow.Count) still slowed)"
    }
    $firstApplied = $applied | Select-Object -First 1
    if ($firstApplied) {
        $puppetSlow = @($hostEvents | Where-Object { $_.event -eq 'smoke_puppet' -and [double]$_.t -gt [double]$firstApplied.t + 0.5 })
        $stuckP = @($puppetSlow | Where-Object { [double]$_.slow -gt 0 }).Count
        Write-Host "puppet slow-down after the first hit: $stuckP of $($puppetSlow.Count) traces"
        Assert-That ($puppetSlow.Count -ge 2 -and $stuckP * 2 -lt $puppetSlow.Count) "the guest puppet's hit slow-down wears off on the host ($stuckP of $($puppetSlow.Count) still slowed)"
    }
}

if ($Scenario -eq 'execute') {
    $started = @($hostEvents | Where-Object { $_.event -eq 'execution_started' })
    Assert-That ($started.Count -ge 1) "the host saw the guest start an execution ($($started.Count))"
    if ($started.Count) {
        $t0 = [double]$started[0].t
        $ended = @($hostEvents | Where-Object { $_.event -eq 'execution_ended' -and [double]$_.t -gt $t0 }) | Select-Object -First 1
        $t1 = if ($ended) { [double]$ended.t } else { [double]::MaxValue }
        $during = @($hostEvents | Where-Object { $_.event -eq 'hit_applied' -and [double]$_.t -ge $t0 -and [double]$_.t -le $t1 })
        Assert-That ($during.Count -ge 1) "execution blows reached the host ($($during.Count))"
        Assert-That (@($during | Where-Object { [double]$_.hpAfter -lt 1 }).Count -eq 0) 'the monster stayed at 1 hp or more during the execution'
        Assert-That ($null -ne $ended) 'the execution ended on the host'

        # As in the unmodded game: the monster is impaled (or crushed) once, at the stab, and thrown off at the release.
        $holds = @('impaled', 'crushedin')
        $releases = @('bighit', 'jspin', 'jlift', 'jmid', 'hit')
        $hostAnims = @($hostEvents | Where-Object { $_.event -eq 'smoke_anim' -and $_.who -eq 'monster' -and $_.started })
        Write-Host "host monster: $(($hostAnims | Where-Object { [double]$_.t -ge $t0 - 0.5 -and [double]$_.t -le $t1 + 2 } | ForEach-Object { "$($_.anim)@$([math]::Round([double]$_.t - $t0, 2))" }) -join ' ')"
        $hostHolds = @($hostAnims | Where-Object { $holds -contains $_.anim -and [double]$_.t -ge $t0 -and [double]$_.t -le $t1 + 2 })
        Assert-That ($hostHolds.Count -eq 1) "the host played the impaled pose once ($($hostHolds.Count))"
        if ($hostHolds.Count -ge 1 -and $during.Count -ge 1) {
            Assert-That ([double]$hostHolds[0].t -ge [double]$during[0].t - 0.05) 'the host impaled the monster at the stab, not before it'
        }
        if ($ended -and $ended.why -eq 'finished') {
            $after = @($hostAnims | Where-Object { [double]$_.t -ge $t1 }) | Select-Object -First 1
            Assert-That ($after -and ($releases -contains $after.anim)) "the host threw the monster off at the release ($($after.anim))"
        }

        $sent = @($guestEvents | Where-Object { $_.event -eq 'execution_sent' })
        $g0 = @($sent | Where-Object { $_.started }) | Select-Object -First 1
        $g1 = @($sent | Where-Object { $_.ended }) | Select-Object -First 1
        if ($g0 -and $g1) {
            $guestAnims = @($guestEvents | Where-Object { $_.event -eq 'smoke_anim' -and $_.who -eq 'monster' -and $_.started -and [double]$_.t -ge [double]$g0.t - 0.5 -and [double]$_.t -le [double]$g1.t + 2.5 })
            Write-Host "guest mirror: $(($guestAnims | ForEach-Object { "$($_.anim)@$([math]::Round([double]$_.t - [double]$g0.t, 2))" }) -join ' ')"
            $guestHolds = @($guestAnims | Where-Object { $holds -contains $_.anim -and [double]$_.t -ge [double]$g0.t })
            Assert-That ($guestHolds.Count -eq 1) "the guest saw the impaled pose once ($($guestHolds.Count))"
        }
        Assert-That ($null -ne $g0 -and $null -ne $g1) 'the guest reported the execution start and end'
    }
}

# Each guest blow on the test monster beside the host's answer to it, in order.
function Get-BlowPairs {
    $sent = @($guestEvents | Where-Object { $_.event -eq 'hit_sent' -and $_.netId -eq $netId })
    $answers = @($hostEvents | Where-Object { $_.event -in @('hit_applied', 'hit_rejected') -and $_.netId -eq $netId })
    for ($i = 0; $i -lt [math]::Min($sent.Count, $answers.Count); $i++) { [pscustomobject]@{ Sent = $sent[$i]; Host = $answers[$i] } }
}

if ($Scenario -eq 'guard') {
    $turns = @($hostEvents | Where-Object { $_.event -eq 'smoke_guard_turn' })
    Assert-That ($turns.Count -ge 3 -and [bool]$turns[0].hasGuard) "the knight held its guard and turned round ($($turns.Count) turns, guard animation: $($turns[0].hasGuard))"
    # A blocked blow plays the shield's absorb animation (blockabs and the like); a knight hit in the back is back in its
    # guard pose at once, so 'block' alone says nothing.
    # Facing 1 is right (the game turns a blocker to 1 - the blow's direction). The host logs the knight's facing before
    # the blow and which side the guest swung from; blows in the first half second after a turn may have been aimed before it.
    $blows = @(Get-BlowPairs | Where-Object { $_.Host.event -eq 'hit_applied' } | ForEach-Object {
        $t = [double]$_.Host.t
        $turn = @($turns | Where-Object { [double]$_.t -le $t }) | Select-Object -Last 1
        if ($turn -and $t - [double]$turn.t -ge 0.5) {
            [pscustomobject]@{ T = [math]::Round($t, 2); Face = [int]$_.Host.face; FromRight = [bool]$_.Host.fromRight; Front = ([int]$_.Host.face -eq 1) -eq [bool]$_.Host.fromRight
                Blocked = [string]$_.Host.anim -match 'abs$'; Anim = [string]$_.Host.anim; Landed = [bool]$_.Host.landed; Loss = [math]::Round([double]$_.Sent.loss, 1) }
        }
    })
    $atFront = @($blows | Where-Object { $_.Front }); $atBack = @($blows | Where-Object { -not $_.Front })
    Write-Host "blows at the shield: $($atFront.Count) ($(@($atFront | Where-Object { $_.Blocked }).Count) blocked on the host, $(@($atFront | Where-Object { $_.Loss -eq 0 }).Count) shown as blocked on the guest)"
    Write-Host "blows at the back: $($atBack.Count) ($(@($atBack | Where-Object { $_.Landed }).Count) landed on the host, $(@($atBack | Where-Object { $_.Loss -gt 0 }).Count) shown as landed on the guest)"
    Assert-That ($atFront.Count -ge 2 -and @($atFront | Where-Object { -not $_.Blocked }).Count -eq 0) 'every blow at the shield was blocked on the host'
    Assert-That ($atBack.Count -ge 2 -and @($atBack | Where-Object { $_.Blocked -or -not $_.Landed }).Count -eq 0) 'every blow at the back landed on the host'
    Assert-That (@($atFront | Where-Object { $_.Loss -gt 0 }).Count -eq 0) 'the guest showed no health loss for the blows at the shield'
    if ($script:Failed) { $blows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host }
    Assert-Predictions $b $a
}

if ($Scenario -eq 'ward') {
    $ward = @($hostEvents | Where-Object { $_.event -eq 'smoke_ward_spawned' }) | Select-Object -First 1
    Assert-That ($null -ne $ward -and [int]$ward.charIdx -ge 0) 'the host spawned an eyeball above the knight'
    Assert-That (@($hostEvents | Where-Object { $_.event -eq 'smoke_warded' -and $_.on }).Count -ge 1) 'the eyeball warded the knight'
    $pairs = @(Get-BlowPairs | Where-Object { $_.Host.event -eq 'hit_applied' -and [double]$_.Sent.damage -gt 0 })
    $swallowed = @($pairs | Where-Object { -not $_.Host.landed })
    $shown = @($swallowed | Where-Object { [double]$_.Sent.loss -gt 0 }).Count
    Write-Host "guest blows: $($pairs.Count); swallowed by the host: $($swallowed.Count), of them shown as health loss on the guest: $shown"
    Assert-That ($swallowed.Count -ge 2 -and $shown -eq 0) 'the guest showed no health loss for the blows the ward swallowed'
    Assert-That (@($pairs | Where-Object { $_.Host.landed }).Count -ge 1) 'blows outside the ward still landed'
    Assert-Predictions $b $a
}

if ($Scenario -eq 'sanctuary') {
    $fought = @($hostEvents | Where-Object { $_.event -eq 'sanctuary_char' -and $_.name -eq 'sellsword' -and [int]$_.target -ge 0 })
    Assert-That ($fought.Count -ge 1) "the host's sellsword fought the knight ($($fought.Count) traces with a target)"
    $started = @($guestEvents | Where-Object { $_.event -eq 'guard_follow_started' })
    $ended = @($guestEvents | Where-Object { $_.event -eq 'guard_follow_ended' })
    $anims = @($guestEvents | Where-Object { $_.event -eq 'guard_anim' } | ForEach-Object { $_.anim })
    Write-Host "guest's sellsword: followed the host's $($started.Count) time(s), back on its own $($ended.Count) time(s); played: $($anims -join ' ')"
    Assert-That ($started.Count -ge 1 -and [int]$started[0].sanctuary -eq 0 -and [int]$started[0].slot -eq 2) "the guest's own sellsword (sanctuary 0, slot 2) played the host's fight"
    $swings = @($anims | Where-Object { $_ -match 'attack|strong' })
    Assert-That ($swings.Count -ge 1) "the guest saw the sellsword swing ($($swings -join ' '))"
    $mismatch = @($guestEvents | Where-Object { $_.event -eq 'guard_anim_mismatch' })
    Assert-That ($mismatch.Count -eq 0) "the guest's sellsword played every pose the host sent ($(($mismatch | ForEach-Object { $_.local }) -join ' '))"
    Assert-That ($ended.Count -ge 1) "the guest's sellsword went back to its own ways after the fight"
    Assert-That (@($guestEvents | Where-Object { $_.event -eq 'local_monster_hp_changed' }).Count -eq 0) 'the knight lost health on the guest only as the host said'
}

if ($Scenario -eq 'giant') {
    $landed = @($hostEvents | Where-Object { $_.event -eq 'hit_applied' -and $_.netId -eq $netId -and $_.landed })
    Assert-That ($landed.Count -ge 1) "the guest landed hits on the giant ($($landed.Count))"
}

if ($Scenario -eq 'stomp') {
    # As in the unmodded game, a stomp on a downed monster finishes it.
    $ended = @($hostEvents | Where-Object { $_.event -eq 'execution_ended' }) | Select-Object -First 1
    Assert-That ($null -ne $ended -and [double]$ended.hp -le 0) "the stomp killed the knight on the host (hp after: $($ended.hp))"
}

if ($Scenario -eq 'death') {
    Assert-That (@($guestEvents | Where-Object { $_.event -eq 'smoke_died' }).Count -eq 1) 'the guest died'
    $wrong = @($guestEvents | Where-Object { $_.event -eq 'mirror_wrong_kind' })
    Assert-That ($wrong.Count -eq 0) "no mirror was driven on a character the game had turned into something else ($($wrong.Count))"
}

if ($Scenario -eq 'lethal') {
    $replay = @($hostEvents | Where-Object { $_.event -eq 'smoke_lethal_replay' })
    Assert-That ($replay.Count -eq 1) 'the host replayed the lethal hit'
    $killed = @($hostEvents | Where-Object { $_.event -eq 'hit_applied' -and $_.netId -eq $netId -and [double]$_.hpAfter -le 0 })
    Assert-That ($killed.Count -ge 1) 'the replayed hit killed the monster on the host'
    $died = @($guestEvents | Where-Object { $_.event -eq 'mirror_removed' -and $_.netId -eq $netId -and $_.reason -eq 'Died' })
    Assert-That ($died.Count -ge 1) 'the guest saw it die'
    # Another player's kill: the guest still hears the death and, if the host burst the body, sees the burst.
    $remote = @($guestEvents | Where-Object { $_.event -eq 'kill_feedback' -and $_.netId -eq $netId }) | Select-Object -First 1
    Assert-That ($null -ne $remote -and -not [bool]$remote.predicted) "the guest played the host's kill (predicted $($remote.predicted), gib $($remote.gib))"
    $hostBurst = @($hostEvents | Where-Object { $_.event -eq 'monster_gibbed' -and $_.netId -eq $netId }).Count -gt 0
    $guestBurst = @($guestEvents | Where-Object { $_.event -eq 'kill_feedback' -and $_.netId -eq $netId -and $_.gib }).Count -gt 0
    Write-Host "host burst the body: $hostBurst; guest burst it: $guestBurst"
    # The replayed blow overkills a soldier, which the game bursts.
    Assert-That $hostBurst 'the host burst the body'
    Assert-That $guestBurst 'the guest burst the body as the host did'
}

if ($Scenario -eq 'idle') {
    $hurt = @($guestEvents | Where-Object { $_.event -eq 'local_player_damaged' })
    Assert-That ($hurt.Count -ge 3) "mirrored monsters hit the guest on the guest's machine ($($hurt.Count) hits)"
    $keys = @($hurt | ForEach-Object { "$($_.netId)/$($_.anim)/$($_.key)/$($_.swing)" })
    $dupes = @($keys | Group-Object | Where-Object { $_.Count -gt 1 })
    Assert-That ($dupes.Count -eq 0) "no single attack hit the guest twice ($(($dupes | ForEach-Object { $_.Name }) -join ', '))"
    Assert-That (@($hostEvents | Where-Object { $_.event -eq 'puppet_damaged' }).Count -eq 0) 'the host never damaged a puppet'
    Assert-That (@($guestEvents | Where-Object { $_.event -eq 'puppet_damaged' -or $_.event -eq 'mirror_damaged_other' }).Count -eq 0) 'mirrors on the guest hurt only the local player'
    $blockedFx = ($guestEvents | Where-Object { $_.event -eq 'mirror_side_effect_blocked' }).Count
    Write-Host "mirror side effects blocked: $blockedFx"
}

foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
