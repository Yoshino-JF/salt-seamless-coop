# Boss fights across machines (design 5.4), on the first test save's nearest boss not yet won (cutqueen).
#  enter       the guest walks into the arena while the host stays at the start: the host is the referee and starts the
#              fight, both are pulled in, both play the intro, both are locked in (the guest runs left and right and stays
#              inside), the guest shows the boss bar on the boss's mirror.
#  enter-host  the same with the host walking in and the guest pulled in.
#  fight       the guest walks in and fights the boss alone: its blows take the boss's health on the host; resting at a
#              sanctuary during the fight is refused.
#  die         the guest walks in and dies (test console F10): it waits in the arena instead of respawning; the host
#              kills the boss; the guest comes back where it lies, with the salt and gold it had before dying.
#  god         as die, but before the boss dies the host, in the game's god mode, takes a blow far above its full health:
#              god mode keeps it alive, so the fight goes on and the guest still comes back (2026-11-12, nameless).
#  wipe        both die: the fight is lost, both respawn at their own sanctuary as the game does, the boss is whole again.
#  win         both in the fight, the host beats the boss: both hear of the win, both get the boss's salt (the same),
#              and the boss's drops reach the guest too.
#  spectate    three players (a fake third one beside the host): the guest dies and watches the host, steps right to the
#              third and back; the host dies, and both now watch the third, who is still fighting; the boss dies and both
#              come back.
#  die-before  the guest dies beside the host, then the host walks in: the guest was dying when the fight began, so it is
#              not in it; the game respawns it at a sanctuary as ever, no hold, no revival (2026-11-14).
#  host-quits the guest walks in and dies; while it lies in the arena the host goes back to the title (the session stays
#              open): the guest hears the fight was lost, and (0.6.0) saves and returns to its title screen.
#  pit         the guest walks in and falls into the nearest pit (deadly ground, outside the arena's bounds); the host
#              kills the boss: the guest comes back inside the arena on its feet, not at the pit's bottom (players'
#              reports on 0.8.2: stuck under the ground in boss fights).
#  die also owes 321 salt from an earlier death before dying: a won fight leaves it owed, as it was.
param([ValidateSet('enter', 'enter-host', 'fight', 'die', 'god', 'wipe', 'win', 'spectate', 'die-before', 'host-quits', 'pit')][string]$Scenario = 'enter', [int]$Slot = 0, [int]$Port = 27552,
    # The host's settings file (coop.ini) asks for this boss health bonus per extra player; -1: no file, the default 70.
    [int]$Bonus = -1)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-boss-host'
$b = 'smoke-boss-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function States([string]$Profile, [double]$After = 0) { @(Read-Events $Profile | Where-Object { $_.event -eq 'arena_state' -and [double]$_.t -gt $After }) }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$expectedTough = 1.7
if ($Bonus -ge 0) {
    $config = Join-Path $ModRoot "profiles\$a\config"
    New-Item -ItemType Directory -Force $config | Out-Null
    Set-Content -Path (Join-Path $config 'coop.ini') -Value "boss_health_bonus_percent = $Bonus" -Encoding ASCII
    $expectedTough = 1 + $Bonus / 100
}
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "boss-$Scenario-host"
$guestGame = $null
$fake = $null
$arena = -1
$walkFrom = 0
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestScene = @('--smoke-teleport-to-host', '--smoke-sturdy')
    if ($Scenario -eq 'fight') { $guestScene += '--smoke-attack' }
    # The dying players must be able to die: no sturdy for them.
    if ($Scenario -in @('die', 'god', 'wipe', 'spectate', 'die-before', 'host-quits', 'pit')) { $guestScene = @('--smoke-teleport-to-host') }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $guestScene) "boss-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    if ($Scenario -eq 'spectate') {
        # Close beside the host: 300 px off it stood outside the arena's rectangle at times, where no real player can be
        # (all are pulled in and walled in), and a dead player's camera only follows a teammate inside the arena.
        $fake = Start-Process -FilePath $FakeExe -ArgumentList @('--join', "127.0.0.1:$Port", '--script', 'follow', '--x', -80, '--duration', 300, '--password', 'smoke', '--game-fingerprint', $SupportedHash, '--name', 'third') -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $DistDir 'boss-third.out.txt') -RedirectStandardError (Join-Path $DistDir 'boss-third.err.txt')
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'puppet_spawned' }) -ge 2 } 20 $procs) 'the guest sees the host and the third player'
    }
    if ($Scenario -eq 'die-before') {
        Request $b 'dev-key' 'F10'
        Start-Sleep -Seconds 2
        Request $a 'dev-near' 'Boss'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 20 $procs) 'the host started the fight'
        $start = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) | Select-Object -First 1
        $arena = [int]$start.arena
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight_began_dead' }) -ge 1 } 10 $procs) 'the guest was already dying when the fight began'
        # Longer than the game takes to respawn a dead player (its death screen runs about 8 s).
        Start-Sleep -Seconds 14
        # Arena states are only traced near an arena; the wallet says where the guest is and whether it lives.
        $n = Count-Matching $b { $_.event -eq 'wallet' }
        Request $b 'wallet'
        [void](Wait-Until { (Count-Matching $b { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
        $now = Last $b 'wallet'
        Write-Host "guest now: ($([int]$now.x),$([int]$now.y)) arena $($now.arena) hp $([int]$now.hp)"
        Assert-That ((Count-Matching $b { $_.event -eq 'boss_player_died' }) -eq 0) 'the guest did not count itself dead in the fight'
        # The host may have counted the guest alive from its last report; then it must have heard it is dead.
        $tough = Last $a 'boss_toughness'
        Assert-That (([int]$tough.players -eq 1) -or (Count-Matching $a { $_.event -eq 'boss_death_counted' -and $_.id -eq 1 }) -ge 1) "the host does not count the guest alive in the fight (players at the start: $($tough.players))"
        Assert-That ($null -ne $now -and [int]$now.arena -ne $arena -and [double]$now.hp -gt 0) 'the game respawned the guest as ever'
        Request $a 'kill-boss'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -ge 1 } 20 $procs) 'the guest heard of the win'
        Start-Sleep -Seconds 2
        Assert-That ((Count-Matching $b { $_.event -eq 'boss_revived' }) -eq 0) 'the guest was not revived by a fight it was not in'
        throw 'fight-done'
    }
    $entrant = if ($Scenario -eq 'enter-host') { $a } else { $b }
    $other = if ($Scenario -eq 'enter-host') { $b } else { $a }
    Request $entrant 'dev-near' 'Boss'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 20 $procs) 'the host started the fight'
    $start = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) | Select-Object -First 1
    $arena = [int]$start.arena
    Write-Host "fight in arena $arena, boss netId $($start.boss), started by player $($start.by)"
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 10 $procs) 'the guest heard of the fight'
    Assert-That (Wait-Until { (Count-Matching $other { $_.event -eq 'boss_pulled_in' }) -ge 1 } 10 $procs) 'the other player was pulled in'
    # Both locked in: the game's own current arena on each machine.
    # Not $p: Wait-Until's own loop variable is $p, and the condition would read that one.
    foreach ($who in @($a, $b)) {
        Assert-That (Wait-Until { @(States $who | Where-Object { [int]$_.latest -eq $arena }).Count -ge 1 } 15 $procs) "$who is in arena $arena by the game's own count"
        Assert-That (Wait-Until { @(States $who | Where-Object { [bool]$_.toast }).Count -ge 1 } 15 $procs) "$who played the intro"
    }
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_mirror_found' }) -ge 1 } 10 $procs) "the guest counts the boss's mirror as its boss"
    Assert-That (Wait-Until { @(States $b | Select-Object -Last 1 | Where-Object { -not [bool]$_.toast }).Count -ge 1 } 15 $procs) 'the intro ended on the guest'
    if ($Scenario -eq 'win') {
        $w0 = @{}
        foreach ($who in @($a, $b)) {
            $n = Count-Matching $who { $_.event -eq 'wallet' }
            Request $who 'wallet'
            [void](Wait-Until { (Count-Matching $who { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
            $w0[$who] = Last $who 'wallet'
        }
        Request $a 'kill-boss'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -ge 1 } 20 $procs) 'the guest heard of the win'
        # The boss's salt is paid when its body goes, a few seconds after the blow.
        Start-Sleep -Seconds 8
        $gain = @{}
        foreach ($who in @($a, $b)) {
            $n = Count-Matching $who { $_.event -eq 'wallet' }
            Request $who 'wallet'
            [void](Wait-Until { (Count-Matching $who { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
            $w1 = Last $who 'wallet'
            $gain[$who] = ([int]$w1.salt + [int]$w1.pendingSalt) - ([int]$w0[$who].salt + [int]$w0[$who].pendingSalt)
        }
        Write-Host "salt gained: host $($gain[$a]), guest $($gain[$b])"
        Assert-That ($gain[$a] -gt 0 -and $gain[$a] -eq $gain[$b]) 'both got the same salt for the boss'
        $shared = @(Read-Events $a | Where-Object { $_.event -eq 'items_taken_sent' -and "$($_.flag)".StartsWith('boss:') })
        Write-Host "boss drops shared by the host: $(@($shared | ForEach-Object { "$($_.flag) $(@($_.items) -join ',')" }) -join '; ')"
        if ($shared.Count -gt 0) {
            $flag = $shared[0].flag
            Assert-That (Wait-Until { @(Read-Events $b | Where-Object { $_.event -eq 'items_granted' -and $_.flag -eq $flag }).Count -ge 1 } 10 $procs) "the guest got the boss's drops ($flag)"
            $g = @(Read-Events $b | Where-Object { $_.event -eq 'items_granted' -and $_.flag -eq $flag })[0]
            for ($i = 0; $i -lt @($g.items).Count; $i++) {
                Assert-That ([int]@($g.after)[$i] -gt [int]@($g.before)[$i]) "the guest has more $(@($g.items)[$i])"
            }
        }
        else { Write-Host 'this boss has no drops to share' }
        throw 'fight-done'
    }
    if ($Scenario -eq 'host-quits') {
        Request $b 'dev-key' 'F10'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_death_counted' -and $_.id -eq 1 }) -ge 1 } 15 $procs) "the host counted the guest's death"
        Start-Sleep -Seconds 3
        Request $a 'quit-title'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight_abandoned' }) -ge 1 } 30 $procs) 'the host, out of the world, ended the fight'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }) -ge 1 } 10 $procs) 'the guest heard the fight was lost'
        # Since 0.6.0 a host leaving its world ends the session for its guests: the dead guest is not revived in the
        # arena; the game brings it back at a sanctuary, it saves there and returns to its title screen.
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'back_at_title' }) -ge 1 } 60 $procs) 'the guest returned to its title screen'
        Assert-That ((Count-Matching $b { $_.event -eq 'boss_revived' }) -eq 0) 'the guest was not revived in the arena'
        $save = Last $b 'guest_save'
        $forced = Count-Matching $b { $_.event -eq 'left_without_save' }
        Write-Host "last save: $($save.reason); left without a save: $forced"
        Assert-That ($null -ne $save -and $save.savedFingerprint -eq $save.homeFingerprint) 'its last save keeps its own world'
        throw 'fight-done'
    }
    if ($Scenario -eq 'pit') {
        function Wallet([string]$Who) {
            $n = Count-Matching $Who { $_.event -eq 'wallet' }
            Request $Who 'wallet'
            [void](Wait-Until { (Count-Matching $Who { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
            Last $Who 'wallet'
        }
        Request $a 'boss-list'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_arena' -and [int]$_.idx -eq $arena }) -ge 1 } 10 $procs) 'the host listed the arena'
        $rect = @(Read-Events $a | Where-Object { $_.event -eq 'boss_arena' -and [int]$_.idx -eq $arena }) | Select-Object -Last 1
        $in0 = Wallet $b
        Write-Host "arena $arena at ($([int]$rect.x),$([int]$rect.y)) half $([int]$rect.halfW) x $([int]$rect.halfH); guest in the fight at ($([int]$in0.x),$([int]$in0.y))"
        Request $b 'pit-fall'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_pit' -and $_.found }) -ge 1 } 10 $procs) 'there is a pit near the arena'
        $pit = Last $b 'smoke_pit'
        Write-Host "pit floor at ($([int]$pit.x),$([int]$pit.y))"
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_death_counted' -and $_.id -eq 1 }) -ge 1 } 15 $procs) 'the pit killed the guest and the host counted it'
        if ($script:Failed) { throw 'fight-done' }
        Start-Sleep -Seconds 6
        $lying = Wallet $b
        Write-Host "guest lies at ($([int]$lying.x),$([int]$lying.y)) feet $($lying.feet) body $($lying.body)"
        Request $a 'kill-boss'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_revived' }) -ge 1 } 20 $procs) 'the guest came back'
        Start-Sleep -Seconds 3
        $back = Wallet $b
        Write-Host "guest came back at ($([int]$back.x),$([int]$back.y)) hp $([int]$back.hp) feet $($back.feet) body $($back.body)"
        $inside = [math]::Abs([double]$back.x - [double]$rect.x) -lt [double]$rect.halfW -and [math]::Abs([double]$back.y - [double]$rect.y) -lt [double]$rect.halfH
        Assert-That $inside 'the guest came back inside the arena, not where the pit killed it'
        Assert-That ([int]$back.feet -ne 4) 'the guest does not stand on deadly ground'
        Assert-That (@(1, 4) -notcontains [int]$back.body) "the guest's body is not inside the ground (cell $($back.body))"
        Assert-That ([double]$back.hp -gt 0) 'the guest is alive'
        Request $b 'walk' 'right 2'
        Start-Sleep -Seconds 4
        $walked = Wallet $b
        Assert-That ([math]::Abs([double]$walked.x - [double]$back.x) -gt 60 -and [double]$walked.hp -gt 0) "the guest can walk and lives ($([int]$back.x) -> $([int]$walked.x), hp $([int]$walked.hp))"
        throw 'fight-done'
    }
    if ($Scenario -in @('die', 'god', 'wipe')) {
        $wallet0 = $null
        if ($Scenario -eq 'die') {
            Request $b 'owe-salt' '321'
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'salt_owed' }) -ge 1 } 10 $procs) 'the guest owes 321 salt from an earlier death'
        }
        $before0 = Count-Matching $b { $_.event -eq 'wallet' }
        Request $b 'wallet'
        if (Wait-Until { (Count-Matching $b { $_.event -eq 'wallet' }) -gt $before0 } 10 $procs) { $wallet0 = Last $b 'wallet' }
        Request $b 'dev-key' 'F10'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_death_counted' -and $_.id -eq 1 }) -ge 1 } 15 $procs) "the host counted the guest's death"
        # Longer than the game takes to respawn a dead player (its death screen runs about 8 s).
        Start-Sleep -Seconds 12
        $held = Last $b 'arena_state'
        Assert-That ($null -ne $held -and [int]$held.activeHere -eq $arena) "the dead guest still lies in arena $arena (at $([int]$held.x),$([int]$held.y))"
        # Held, the game's death count stays put: dropping back would mean the game started its death screen again.
        $frames = @(States $b | Where-Object { [double]$_.deadFrame -ge 1 } | ForEach-Object { [double]$_.deadFrame })
        $dropped = 0; for ($i = 1; $i -lt $frames.Count; $i++) { if ($frames[$i] -lt $frames[$i - 1] - 0.01) { $dropped++ } }
        Write-Host "guest death count while held: $(($frames | ForEach-Object { [math]::Round($_, 1) }) -join ' ')"
        Assert-That ($frames.Count -ge 5 -and $dropped -eq 0) "the death screen was not started again ($dropped drops)"
        Request-Shot $b "boss-$Scenario-guest-dead"
        if ($Scenario -eq 'god') {
            Request $a 'god-overkill'
            Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_overkill' }) -ge 1 } 10 $procs) 'the host took a blow above its full health'
            Write-Host "host hp right after the blow: $((Last $a 'smoke_overkill').hp)"
            Start-Sleep -Seconds 3
            $n = Count-Matching $a { $_.event -eq 'wallet' }
            Request $a 'wallet'
            [void](Wait-Until { (Count-Matching $a { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
            Assert-That ([double](Last $a 'wallet').hp -gt 0) "the host is alive in god mode (hp $([int](Last $a 'wallet').hp))"
            Assert-That ((Count-Matching $a { $_.event -eq 'boss_player_died' }) -eq 0) 'the host did not count itself dead'
            Assert-That ((Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }) -eq 0) 'the fight was not called lost'
            Request $a 'god-off'
        }
        if ($Scenario -in @('die', 'god')) {
            Request $a 'kill-boss'
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_revived' }) -ge 1 } 20 $procs) 'the guest came back where it lay'
            $back = Last $b 'boss_revived'
            Write-Host "guest before death: salt $($wallet0.salt) gold $($wallet0.gold); revived: salt $($back.salt) gold $($back.gold)"
            Assert-That ($null -ne $wallet0 -and [int]$back.salt -eq [int]$wallet0.salt + [int]$wallet0.pendingSalt) 'the guest kept its salt'
            Assert-That ($null -ne $wallet0 -and [int]$back.gold -ge [int]$wallet0.gold) 'the guest kept its gold'
            if ($Scenario -eq 'die') { Assert-That ((Count-Matching $b { $_.event -eq 'boss_salt_taken' }) -eq 1) 'the game took the dying guest''s salt once, and it was kept for the win' }
            if ($Scenario -eq 'die') { Assert-That ([int]$back.owed -eq 321 -and [int]$back.ownerX -eq 1234) "the salt owed from the earlier death is still owed to its holder (owed $($back.owed), holder x $($back.ownerX))" }
            Start-Sleep -Seconds 3
            $after = Last $b 'arena_state'
            Write-Host "guest after: ($([int]$after.x),$([int]$after.y)) here $($after.activeHere)"
            Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }).Count -eq 1) 'the guest heard of the win'
        }
        else {
            Request $a 'dev-key' 'F10'
            Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }) -ge 1 } 15 $procs) 'the host called the fight lost'
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }) -ge 1 } 10 $procs) 'the guest heard the fight was lost'
            # Both respawn as the game does: away from the arena.
            Start-Sleep -Seconds 15
            foreach ($who in @($a, $b)) {
                $n = Count-Matching $who { $_.event -eq 'wallet' }
                Request $who 'wallet'
                [void](Wait-Until { (Count-Matching $who { $_.event -eq 'wallet' }) -gt $n } 10 $procs)
                $w = Last $who 'wallet'
                Write-Host "$who after the wipe: ($([int]$w.x),$([int]$w.y)) arena $($w.arena) hp $([int]$w.hp)"
                Assert-That ([int]$w.arena -ne $arena -and [double]$w.hp -gt 0) "$who respawned, alive, away from the arena"
            }
            $bossBack = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }).Count
        }
        throw 'fight-done'
    }
    if ($Scenario -eq 'spectate') {
        $tough = Last $a 'boss_toughness'
        Assert-That ($null -ne $tough -and [int]$tough.players -eq 3) "three players in the fight ($($tough.players), toughness $($tough.toughness))"
        function Watching([string]$Who, [int]$Player, [int]$Count) {
            Wait-Until { @(Read-Events $Who | Where-Object { $_.event -eq 'spectate_target' }).Count -ge $Count -and [int](Last $Who 'spectate_target').player -eq $Player } 15 $procs
        }
        # The game's camera works from the watched one's character (in an arena it frames them with the boss, so it does
        # not sit on them).
        function CameraOn([string]$Who) {
            $s = @(States $Who | Select-Object -Last 1)[0]
            Write-Host "$Who camera from character $($s.camChar), watched character $($s.watchChar) at x $([int]$s.watchX); camera x $([int]$s.camX), own body x $([int]$s.x)"
            $null -ne $s -and [int]$s.watchChar -ge 0 -and [int]$s.camChar -eq [int]$s.watchChar
        }
        Request $b 'dev-key' 'F10'
        Assert-That (Watching $b 0 1) 'the dead guest watches the host'
        # Past the game's own death screen.
        Start-Sleep -Seconds 9
        Request-Shot $b 'boss-spectate-guest-host'
        Request $b 'spectate-step' 'right'
        Assert-That (Watching $b 2 2) 'a step right: the guest watches the third player'
        Start-Sleep -Seconds 4
        Assert-That (CameraOn $b) "the guest's camera is on the third player"
        Request-Shot $b 'boss-spectate-guest-third'
        Request $b 'spectate-step' 'right'
        Assert-That (Watching $b 0 3) 'another step right: round to the host'
        Request $a 'dev-key' 'F10'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_death_counted' -and $_.id -eq 0 }) -ge 1 } 15 $procs) "the host counted its own death"
        Assert-That (Watching $b 2 4) 'the host died: the guest now watches the third player'
        Assert-That (Watching $a 2 1) 'the dead host watches the third player'
        Start-Sleep -Seconds 10
        Assert-That ((Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Wiped' }) -eq 0) 'with the third player standing the fight goes on'
        Assert-That (CameraOn $a) "the host's camera is on the third player"
        Request-Shot $a 'boss-spectate-host-third'
        Request $a 'kill-boss'
        foreach ($who in @($a, $b)) { Assert-That (Wait-Until { (Count-Matching $who { $_.event -eq 'boss_revived' }) -ge 1 } 20 $procs) "$who came back where it lay" }
        throw 'fight-done'
    }
    if ($Scenario -eq 'fight') {
        $bossNet = [int]$start.boss
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'hit_applied' -and $_.netId -eq $bossNet -and $_.landed }) -ge 2 } 40 $procs) "the guest's blows landed on the boss on the host"
        $tough = Last $a 'boss_toughness'
        Assert-That ($null -ne $tough -and [math]::Abs([double]$tough.toughness - $expectedTough) -lt 0.001) "two players make the boss $expectedTough times as tough ($($tough.toughness))"
        $soft = @(Read-Events $a | Where-Object { $_.event -eq 'boss_softened' }) | Select-Object -First 1
        if ($soft) {
            $taken = [double]$soft.before - [double]$soft.softened; $blow = [double]$soft.before - [double]$soft.after
            Write-Host "a blow of $([int]$blow) took $([int]$taken)"
            Assert-That ([math]::Abs($taken * $expectedTough - $blow) -lt 1) 'each blow took its share divided by the toughness'
        }
        else { Assert-That $false 'the host softened a blow' }
        Request $b 'sanctuary-rest'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'rest_refused' }) -ge 1 } 10 $procs) 'resting during the fight was refused'
        Request-Shot $b "boss-$Scenario-guest"
        throw 'fight-done'
    }
    # After the intro: the guest runs one way, then the other, and must stay inside.
    $walkFrom = [double](Last $b 'arena_state').t
    Request $b 'walk' 'left 4'
    Start-Sleep -Seconds 5
    Request $b 'walk' 'right 6'
    Start-Sleep -Seconds 7
    Request-Shot $b "boss-$Scenario-guest"
    Request-Shot $a "boss-$Scenario-host"
}
catch {
    if ("$_" -ne 'fight-done') { throw }
}
finally {
    if ($fake -and -not $fake.HasExited) { $fake.Kill() }
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

foreach ($p in @($a, $b)) {
    Write-Host "${p}:"
    $prev = ''
    States $p | ForEach-Object {
        $line = "latest=$($_.latest) here=$($_.activeHere) toast=$($_.toast) | $(@($_.arenas) -join ' ; ')"
        if ($line -ne $prev) { Write-Host ("  {0,7} ({1},{2}) {3}" -f $_.t, [int]$_.x, [int]$_.y, $line) }
        $prev = $line
    }
}
if ($Scenario -in @('fight', 'die', 'god', 'wipe', 'win', 'spectate', 'die-before', 'host-quits', 'pit')) {
    $hits = @(Read-Events $a | Where-Object { $_.event -eq 'hit_applied' -and $_.netId -eq [int]$start.boss })
    Write-Host "boss hits on the host: $($hits.Count), last hp $(@($hits)[-1].hpAfter)"
    foreach ($who in @($a, $b)) { Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception" }
    Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
    if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
    Write-Host 'PASS'
    exit 0
}
$walked = @(States $b $walkFrom)
$out = @($walked | Where-Object { [int]$_.activeHere -ne $arena -or [int]$_.latest -ne $arena })
$xs = @($walked | ForEach-Object { [double]$_.x })
if ($xs.Count -gt 0) { Write-Host "guest x while running: $([int]($xs | Measure-Object -Minimum).Minimum) .. $([int]($xs | Measure-Object -Maximum).Maximum)" }
Assert-That ($walked.Count -ge 8) "the guest's position was watched while it ran ($($walked.Count) samples)"
Assert-That ($out.Count -eq 0) "the guest stayed in arena $arena while running ($($out.Count) samples outside)"
$bar = @(States $b | Where-Object { @($_.arenas) -match "bossFlag = True" -and @($_.arenas) -match "bossMirror = True" })
Assert-That ($bar.Count -ge 1) 'the guest shows the boss bar on the mirror (boss flag set on it)'
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($Scenario -eq 'win') {
    # Nothing of a session goes to Steam's leaderboards and counts (CloudRules): the boss's fall and the win are held back.
    $held = @(Read-Events $a | Where-Object { $_.event -eq 'cloud_upload_skipped' } | ForEach-Object { $_.what })
    Assert-That (@($held | Where-Object { $_ -like 'leaderboard:BOSS_ALL' }).Count -eq 1 -and @($held | Where-Object { $_ -like 'stat:*_WIN' }).Count -ge 1) "the boss's fall is not sent to Steam ($($held -join ', '))"
}
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
