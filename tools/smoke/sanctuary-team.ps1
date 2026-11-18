# Team sanctuaries (design 5.7, phase 6A): a sanctuary the team holds is open to everyone and nobody can spoil it.
#  hire       a guest asks the sellsword for a local second player (the game's couch co-op): refused in a session, the
#             hire menu does not open and the game's second-player slot stays empty.
#  merchants  both stand in the first sanctuary; the guest rests three times, then the host: each machine keeps one
#             character per recruited NPC there, none left over outside the sanctuary's slots.
#  overwrite  the guest's world loses the sanctuary (emptied, then given another creed): the host refuses both, its
#             world keeps the sanctuary, and the guest's copy is put right.
#  apostate   the guest once desecrated this sanctuary's creed and is fully corrupted: standing at its altar nothing
#             is desecrated on either machine, its keepers stay friendly, the altar serves it, and its standing and
#             corruption are still its own afterwards.
#  supplies   a guest of another creed rests in the team's sanctuary: it gets its own creed's supplies, none of the
#             sanctuary's; a guest with no creed gets the sanctuary's.
#  altar      at the altar of another creed's team sanctuary, a guest who has a creed is not offered to join this one
#             (a slip would make it an apostate of its own); a guest with no creed is.
param([ValidateSet('hire', 'merchants', 'overwrite', 'apostate', 'supplies', 'altar')][string]$Scenario = 'hire', [int]$Slot = 0, [int]$Port = 27594)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-team-host'
$b = 'smoke-team-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Ask([string]$Profile, [string]$Name, [string]$Event, $Procs, [string]$Text = '') {
    $n = Count-Matching $Profile { $_.event -eq $Event }
    Request $Profile $Name $Text
    [void](Wait-Until { (Count-Matching $Profile { $_.event -eq $Event }) -gt $n } 10 $Procs)
    Last $Profile $Event
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') "team-$Scenario-host"
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host') "team-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'puppet_spawned' }) -ge 1 } 30 $procs) 'the host sees the guest'

    if ($Scenario -eq 'merchants') {
        Start-Sleep -Seconds 4
        $start = @{}
        foreach ($who in @($a, $b)) { $start[$who] = Ask $who 'sanctuary-state' 'smoke_sanctuary_state' $procs '0' }
        Write-Host "at the start: host $($start[$a].chars) characters, guest $($start[$b].chars); pilgrims $(@($start[$a].pilgrims) -join ',')"
        Assert-That ([int]$start[$a].chars -ge 1 -and [int]$start[$a].chars -eq [int]$start[$b].chars) 'both see the same sanctuary characters at the start'
        foreach ($rester in @($b, $b, $b, $a, $a, $a)) {
            Request $rester 'sanctuary-rest'
            Start-Sleep -Seconds 4
            foreach ($who in @($a, $b)) {
                $s = Ask $who 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
                Write-Host "after $rester rested: $who has $($s.chars) characters, $($s.orphans) outside the slots, $($s.visitors) Steam visitor(s), visits $($s.visits)"
                Assert-That ([int]$s.chars -eq [int]$start[$who].chars -and [int]$s.orphans -eq 0) "$who still has one character per recruited NPC after $rester rested"
            }
        }
        $end = @{}
        foreach ($who in @($a, $b)) { $end[$who] = Ask $who 'sanctuary-state' 'smoke_sanctuary_state' $procs '0' }
        Assert-That ([int]$end[$a].visits -eq [int]$end[$b].visits -and [int]$end[$a].visits -ge [int]$start[$a].visits + 3) "both count the same visits ($($end[$a].visits), $($end[$b].visits); $($start[$a].visits) at the start)"
    }
    if ($Scenario -eq 'apostate') {
        Start-Sleep -Seconds 4
        $was = Ask $a 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        $me = Ask $b 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        $w = Ask $b 'wallet' 'wallet' $procs
        # To the altar, and stay there.
        Request $b 'hop' "$([int]([double]$me.altarX - [double]$w.x)),$([int]([double]$me.altarY - [double]$w.y)),600"
        Start-Sleep -Seconds 2
        $hp0 = [double](Ask $b 'wallet' 'wallet' $procs).hp
        Request $b 'creed-standing' "$($was.creed)|-1"
        Request $b 'corruption' '100'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_corruption' }) -ge 1 } 10 $procs) "the guest is an enemy of creed $($was.creed) and fully corrupted"
        Start-Sleep -Seconds 12
        $g = Ask $b 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        $h = Ask $a 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        $hp1 = [double](Ask $b 'wallet' 'wallet' $procs).hp
        Write-Host "guest: inside $($g.inside), desecration $($g.desecration), altar offers $($g.buy), standing $($g.standing), corruption $($g.corruption), hp $([int]$hp0) -> $([int]$hp1); host: desecration $($h.desecration), creed $($h.creed)"
        Assert-That ([int]$g.inside -eq 0) 'the guest stands in the sanctuary'
        Assert-That ([double]$g.desecration -le 0 -and [double]$h.desecration -le 0) 'nothing is desecrated on either machine'
        Assert-That ($hp1 -ge $hp0) 'the sanctuary keepers did not hurt the guest'
        Assert-That ([int]$g.buy -eq 8) 'the altar serves the guest (rest and its menu)'
        Assert-That ([int]$g.standing -eq -1 -and [int]$g.corruption -eq 100) 'the guest keeps its own standing and corruption'
        Assert-That ([int]$h.creed -eq [int]$was.creed -and [int]$g.creed -eq [int]$was.creed) 'the team still holds the sanctuary'
    }
    if ($Scenario -in @('supplies', 'altar')) {
        Start-Sleep -Seconds 4
        $was = Ask $a 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        $mine = if ([int]$was.creed -eq 3) { 4 } else { 3 }
        $me = Ask $b 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        $w = Ask $b 'wallet' 'wallet' $procs
        Request $b 'hop' "$([int]([double]$me.altarX - [double]$w.x)),$([int]([double]$me.altarY - [double]$w.y)),600"
        Start-Sleep -Seconds 2
        foreach ($level in @(3, 0)) {
            [void](Ask $b 'creed-set' 'smoke_creed_set' $procs "$mine|$level")
            $who = if ($level -gt 0) { "a guest of creed $mine" } else { 'a guest with no creed' }
            if ($Scenario -eq 'supplies') {
                Request $b 'sanctuary-rest'
                Start-Sleep -Seconds 3
                $items = Ask $b 'creed-items' 'smoke_creed_items' $procs
                $creeds = @($items.creeds | ForEach-Object { [int]$_ } | Sort-Object -Unique)
                Write-Host "${who} rested in the creed $($was.creed) sanctuary: $(@(for ($i = 0; $i -lt @($items.names).Count; $i++) { "$(@($items.names)[$i]) x$(@($items.counts)[$i]) (creed $(@($items.creeds)[$i]))" }) -join ', ')"
                $want = if ($level -gt 0) { $mine } else { [int]$was.creed }
                Assert-That (@($items.names).Count -ge 1 -and $creeds.Count -eq 1 -and $creeds[0] -eq $want) "$who carries only creed $want's supplies"
                Assert-That ([int]@($items.counts)[0] -ge 3) "$who got at least three of the first supply"
            }
            else {
                $menu = Ask $b 'altar-menu' 'smoke_altar_menu' $procs
                Write-Host "${who} at the altar: $($menu.items) items, join offered: $($menu.joinCreed)"
                Assert-That ([bool]$menu.joinCreed -eq ($level -eq 0)) $(if ($level -gt 0) { "$who is not offered to join the sanctuary's creed" } else { "$who is offered to join the sanctuary's creed" })
            }
        }
    }
    if ($Scenario -eq 'overwrite') {
        Start-Sleep -Seconds 4
        $was = Ask $a 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
        Assert-That ([int]$was.creed -gt 0) "the team holds the first sanctuary (creed $($was.creed))"
        $other = if ([int]$was.creed -eq 3) { 4 } else { 3 }
        foreach ($creed in @(0, $other)) {
            $refused = Count-Matching $a { $_.event -eq 'sanctuary_refused' }
            Request $b 'sanctuary-wreck' "0|$creed"
            Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'sanctuary_refused' }) -gt $refused } 10 $procs) "the host refused creed $creed for its sanctuary"
            Start-Sleep -Seconds 3
            foreach ($who in @($a, $b)) {
                $s = Ask $who 'sanctuary-state' 'smoke_sanctuary_state' $procs '0'
                Write-Host "after creed $creed from the guest: $who has creed $($s.creed) (live $($s.live)), pilgrims $(@($s.pilgrims) -join ','), $($s.chars) characters"
                Assert-That ([int]$s.creed -eq [int]$was.creed -and [int]$s.live -eq [int]$was.creed -and (@($s.pilgrims) -join ',') -eq (@($was.pilgrims) -join ',')) "$who has the sanctuary as it was"
                Assert-That ([int]$s.chars -eq [int]$was.chars -and [int]$s.orphans -eq 0) "$who has its characters as before"
            }
        }
    }
    if ($Scenario -eq 'hire') {
        $asked = Ask $b 'hire-local' 'smoke_hire_local' $procs
        Assert-That ($null -ne $asked) 'the guest asked for a local second player'
        Write-Host "after asking: menu level $($asked.menuLevel), second player slot $($asked.coopIdx)"
        Assert-That ((Count-Matching $b { $_.event -eq 'local_coop_refused' }) -ge 1) 'the mod refused it'
        Assert-That ($null -ne $asked -and [int]$asked.menuLevel -ne 19 -and [int]$asked.coopIdx -eq -1) 'the hire menu did not open and no second player joined'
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
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
