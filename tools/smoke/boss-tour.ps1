# One boss fought across machines from start to win, for bosses other than the first (design 5.4): phases, summoned
# helpers, grabs and arenas with several bosses. Both players are sturdy (they never die): this is about the fight, not
# about dying. The guest jumps into the arena and keeps attacking; the host drops every boss's health step by step
# (75%, 50%, 25%, 10%) so each phase plays for a while; then the host kills the bosses one at a time.
#  Checked: the fight starts on both machines and both are locked in; it is won only when the last boss falls (an arena
#  with three bosses needs three kills); both hear of the win and both arenas open again; no frame errors on either.
#  Reported: helpers the guest saw appear, grabs of the guest, the guest's blows that landed.
param([Parameter(Mandatory)][string]$Boss, [int]$Slot = 0, [int]$Port = 27554, [int]$PhaseSec = 12)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
# A boss is named as the test console lists it, "monster flag"; one word stands for both (most bosses).
if ($Boss -notmatch ' ') { $Boss = "$Boss $Boss" }
$tag = ($Boss -split ' ')[0]
# The torture tree's blows knock players onto the ledges beside its arena and into the pits beyond (the game's own
# terrain; they were safe only while the test console buried them in the floor): its fight is ended right away.
$phases = if ($tag -eq 'torturetree') { @() } else { @('0.75', '0.5', '0.25', '0.1') }
# Each boss keeps its own logs, so a run of several bosses can be read afterwards.
$a = "smoke-tour-$tag-host"
$b = "smoke-tour-$tag-guest"
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function States([string]$Profile, [double]$After = 0) { @(Read-Events $Profile | Where-Object { $_.event -eq 'arena_state' -and [double]$_.t -gt $After }) }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "tour-$tag-host"
$guestGame = $null
$arena = -1
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    # The host stands where it is (its patrol would run it into a pit, as at the torture tree).
    Request $a 'stand'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy', '--smoke-attack') "tour-$tag-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Request $b 'dev-select' "Boss:$Boss"
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 30 $procs) "the host started the fight with $Boss"
    if ($script:Failed) { throw 'no fight' }
    $start = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) | Select-Object -First 1
    $arena = [int]$start.arena
    $t0 = [double]$start.t
    $tough = Last $a 'boss_toughness'
    Write-Host "fight in arena $arena, boss netId $($start.boss), $($tough.bosses) boss(es) standing, toughness $($tough.toughness)"
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 10 $procs) 'the guest heard of the fight'
    foreach ($who in @($a, $b)) {
        Assert-That (Wait-Until { @(States $who | Where-Object { [int]$_.latest -eq $arena }).Count -ge 1 } 20 $procs) "$who is locked in arena $arena"
    }
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_mirror_found' }) -ge 1 } 15 $procs) "the guest counts the boss's mirror as its boss"
    Start-Sleep -Seconds 6
    Request-Shot $b "tour-$tag-guest-start"

    foreach ($share in $phases) {
        Request $a 'hurt-boss' $share
        Start-Sleep -Seconds $PhaseSec
        $hurt = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_boss_hurt' }) | Select-Object -Last 1
        Write-Host "at $share`: $(@(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }).Count) boss(es) named, last hurt $($hurt.name) to $([int]$hurt.hp)"
        if ($share -eq '0.25') { Request-Shot $b "tour-$tag-guest-late"; Request-Shot $a "tour-$tag-host-late" }
    }

    # One kill at a time: the fight is won with the last boss, not before. Where an arena has several bosses they fall from
    # the last one back, so the one that falls last is not the one whose drops the game names (2026-11-14: the guests got
    # only the drops of the boss that fell last).
    $order = if ($tag -in @('deadking', 'monster')) { 'last' } else { '' }
    # (Those fall in the order asked for only while the guest's own blows do not finish one first: at a tenth of their
    # health two that stand together fall to it within seconds. They are given half of it back for the kills.)
    if ($order) { Request $a 'hurt-boss' '0.5'; Start-Sleep -Seconds 1 }
    $kills = 0
    for ($i = 0; $i -lt 8 -and (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -eq 0; $i++) {
        $named = @(Read-Events $a | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' } | ForEach-Object { [int]$_.boss } | Sort-Object -Unique).Count
        Request $a 'kill-boss' $order
        [void](Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_killed' -or $_.event -eq 'smoke_killed_none' }) -gt $i } 10 $procs)
        $k = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_killed' -or $_.event -eq 'smoke_killed_none' }) | Select-Object -Last 1
        if ($k.event -eq 'smoke_killed') { $kills++ }
        Start-Sleep -Seconds $(if ($tag -eq 'torturetree') { 1 } else { 4 })
        $won = (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -gt 0
        Write-Host "kill $($i + 1): $($k.event) $($k.name); bosses named so far $named; won: $won"
    }
    Assert-That ((Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -eq 1) 'the host won the fight once'
    # Every boss named in the fight fell (to the guest's blows or the host's test kill), and the win came with the last.
    $ev = @(Read-Events $a)
    $wonAt = @($ev | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' } | ForEach-Object { [double]$_.t }) | Select-Object -First 1
    $named = @($ev | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' } | ForEach-Object { [int]$_.boss } | Sort-Object -Unique)
    $fell = @{}
    $ev | Where-Object { ($_.event -eq 'hit_applied' -and [double]$_.hpAfter -le 0) -or ($_.event -eq 'smoke_killed' -and $_.player -eq 'boss') } |
        ForEach-Object { if (-not $fell.ContainsKey([int]$_.netId)) { $fell[[int]$_.netId] = [double]$_.t } }
    # A boss's passing helpers are named too while they are bosses (the ruined axe's knight that turns into a ghost): only
    # those still a fighting boss at the end must fall. Their last form is the guest's last mirror of them.
    $lastName = @{}
    Read-Events $b | Where-Object { $_.event -eq 'mirror_spawned' } | ForEach-Object { $lastName[[int]$_.netId] = $_.name }
    $named = @($named | Where-Object { $lastName[$_] -ne 'ruinghost' })
    foreach ($id in $named) {
        $at = $fell[$id]
        Write-Host "boss $id fell at $at (won at $wonAt)"
        Assert-That ($null -ne $at -and $null -ne $wonAt -and $at -le $wonAt + 0.1) "boss $id fell before the win"
    }
    if ($named.Count -gt 1 -and $null -ne $wonAt) {
        $lastFell = ($named | ForEach-Object { $fell[$_] } | Measure-Object -Maximum).Maximum
        Assert-That ($wonAt - $lastFell -lt 2) "the win came with the last boss ($([math]::Round($wonAt - $lastFell, 2)) s after)"
    }
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -eq 1 } 10 $procs) 'the guest heard of the win'
    # The guest's boss bar: drawn from the boss's mirror while it is flagged a boss, empty otherwise. A boss that changes
    # form (the ruined axe) gets a new mirror each time, and each must be flagged again.
    $guestWonAt = [double](@(Read-Events $b | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) | Select-Object -First 1).t
    $shown = @(States $b | Where-Object { [double]$_.t -lt $guestWonAt - 1 } | ForEach-Object { @($_.arenas) } | Where-Object { $_ -match "idx = $arena," -and $_ -match 'bossMirror = True' })
    $unflagged = @($shown | Where-Object { $_ -match 'bossFlag = False' })
    Write-Host "guest boss bar: $($shown.Count) samples of the boss's mirror, $($unflagged.Count) not flagged a boss"
    Assert-That ($shown.Count -gt 0 -and $unflagged.Count -eq 0) "the guest's boss bar showed the boss all fight long ($($unflagged.Count) of $($shown.Count) samples unflagged)"
    Start-Sleep -Seconds 10
    # The game gives a boss's drops when its body is gone, some seconds after the win.
    # Every boss drop the game gave the host reached the guest, whichever boss fell last.
    $shared = @(Read-Events $a | Where-Object { $_.event -eq 'items_taken_sent' -and "$($_.flag)".StartsWith('boss:') })
    Write-Host "boss drops shared by the host: $(@($shared | ForEach-Object { "$($_.flag) $(@($_.items) -join ',')" }) -join '; ')"
    foreach ($s in $shared) {
        Assert-That (Wait-Until { @(Read-Events $b | Where-Object { $_.event -eq 'items_granted' -and $_.flag -eq $s.flag }).Count -ge 1 } 10 $procs) "the guest got the boss's drops ($($s.flag))"
    }
    if ($tag -eq 'deadking') {
        # Only a run where the judge is not the last to fall shows it: the game names the last one's drops.
        $lastFell = @($named | Sort-Object { $fell[$_] }) | Select-Object -Last 1
        $judge = @(Read-Events $b | Where-Object { $_.event -eq 'mirror_spawned' -and $_.name -eq 'deadjudge' } | ForEach-Object { [int]$_.netId }) | Select-Object -First 1
        Write-Host "last to fall: boss $lastFell (the judge is $judge)"
        Assert-That ($null -ne $judge -and $lastFell -ne $judge) 'the judge was not the last boss to fall (else this run shows nothing)'
        Assert-That (@($shared | Where-Object { $_.flag -eq 'boss:deadjudge' }).Count -ge 1) "the judge's drops were shared though another boss fell last"
    }
    # A boss whose death opens a door of its own name (the inquisitor, the nameless god): the guest's opens too.
    $bossFlag = ($Boss -split ' ')[1]
    if ((Count-Matching $a { $_.event -eq 'sequence_activated' -and $_.name -eq $bossFlag }) -gt 0) {
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'sequence_applied' -and $_.name -eq $bossFlag }) -gt 0 } 10 $procs) "the boss's door ($bossFlag) opened on the guest too"
    }
    else { Write-Host "no door named $bossFlag opened on the host" }
    foreach ($who in @($a, $b)) {
        $s = @(States $who | Select-Object -Last 1)[0]
        Assert-That ($null -eq $s -or [int]$s.latest -ne $arena) "$who is no longer locked in (latest $($s.latest))"
    }
    Request-Shot $b "tour-$tag-guest-won"
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$ga = @(Read-Events $a); $gb = @(Read-Events $b)
$bossIds = @($ga | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' } | ForEach-Object { [int]$_.boss } | Sort-Object -Unique)
$helpers = @($gb | Where-Object { $_.event -eq 'mirror_spawned' -and [double]$_.t -gt 0 } | Group-Object name | ForEach-Object { "$($_.Name) x$($_.Count)" })
Write-Host "mirrors the guest saw: $($helpers -join ', ')"
$landed = @($ga | Where-Object { $_.event -eq 'hit_applied' -and $_.landed })
Write-Host "guest blows that landed on the host: $($landed.Count) ($(@($landed | Where-Object { $bossIds -contains [int]$_.netId }).Count) on bosses)"
Write-Host "guest grabbed: $(@($gb | Where-Object { $_.event -eq 'local_player_grabbed' }).Count), released by timeout: $(@($gb | Where-Object { $_.event -eq 'grab_force_released' }).Count); host showed remote grabs: $(@($gb + $ga | Where-Object { $_.event -eq 'remote_grab_shown' }).Count)"
Write-Host "boss mirrors on the guest: $(@($gb | Where-Object { $_.event -eq 'boss_mirror_found' }).Count), softened blows on the host: $(@($ga | Where-Object { $_.event -eq 'boss_softened' }).Count)"
foreach ($who in @($a, $b)) {
    $bad = @(Read-Events $who | Where-Object { $_.event -in @('frame_exception', 'mirror_error', 'mirror_spawn_failed') })
    if ($bad.Count) { $bad | Select-Object -First 3 | ForEach-Object { Write-Host "  $who $($_.event): $($_ | ConvertTo-Json -Compress -Depth 3)" } }
    Assert-That (@($bad | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
# The guest's blows shown ahead of the host; it always kills some of the gas bag's faces.
Assert-Predictions $b $a $(if ($tag -eq 'gasbag') { 1 } else { 0 })
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
