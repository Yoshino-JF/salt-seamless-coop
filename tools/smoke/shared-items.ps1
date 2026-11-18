# Fixed items reach everyone online (design 5.6): whoever takes a chest's, a sack's or a named enemy's item first, the
# others get the same items straight into their inventory, and nobody ends up without it or with a salt pouch instead.
#  sack     the guest opens a sack on the map: the host gets its item.
#  chest    the host opens a chest and picks up what falls out: the guest gets it.
#  carried  the host's test monster carries an item; the guest kills it, picks the drop up on its own machine, and the
#           host gets the item too.
#  npc      an NPC hands the guest an item at the end of a dialog line: the host gets it too.
#  retake   as sack; then the guest puts the sack back with the test console (F8) and opens it again: the host gets the
#           item a second time.
param([ValidateSet('sack', 'chest', 'carried', 'retake', 'npc')][string]$Scenario = 'sack', [int]$Slot = 0, [int]$Port = 27548, [int]$DurationSec = 90,
      [string]$CarriedItem = 'health_shard')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-items-host'
$b = 'smoke-items-guest'
$carriedFlag = 'smoke_carried_1'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
# Use pressed until the flagged pickup is taken: the game picks up the first pickup in reach, which can be another one.
function TakeFlagged([string]$Profile) {
    for ($i = 0; $i -lt 4 -and @(Of $Profile 'items_taken_sent' $flag).Count -eq 0; $i++) {
        Request $Profile 'use-near'
        Start-Sleep -Seconds 2
    }
}
function Of([string]$Profile, [string]$Event, [string]$Flag) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event -and $_.flag -eq $Flag }) }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostScene = if ($Scenario -eq 'carried') { @('--smoke-spawn', 'soldier') } else { @() }
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $hostScene) "items-$Scenario-host"
$guestGame = $null
$taker = if ($Scenario -eq 'chest') { $a } else { $b }
$receiver = if ($Scenario -eq 'chest') { $b } else { $a }
$flag = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    if ($Scenario -eq 'carried') {
        # Fight off the sanctuary: an item dropped on the altar cannot be picked up there (Use prays instead), as in the
        # game. Two seconds to the right, as the smokes' own patrol walks.
        Request $a 'walk' 'right 2'
        Start-Sleep -Seconds 3
    }
    $guestScene = @('--smoke-teleport-to-host')
    if ($Scenario -eq 'carried') { $guestScene += @('--smoke-attack', '--smoke-sturdy') }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $guestScene) "items-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }

    if ($Scenario -eq 'npc') {
        Request $b 'npc-gift' $CarriedItem
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_npc_gift' }) -ge 1 } 15 $procs) 'an NPC handed the guest an item'
        # The share is keyed by the dialog line, which the gift itself logs.
        Wait-Until { (Count-Matching $b { $_.event -eq 'items_taken_sent' }) -ge 1 } 10 $procs | Out-Null
        $flag = (Last $b 'items_taken_sent').flag
        Assert-That ("$flag".StartsWith('npc:')) "the gift was shared under its dialog line ($flag)"
    }
    elseif ($Scenario -eq 'carried') {
        Assert-That (Wait-Event $a 'smoke_spawned' 60 $hostGame) 'host spawned the test monster'
        Request $a 'carry' "$CarriedItem|$carriedFlag"
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_carry' }) -ge 1 } 10 $procs) 'the test monster carries an item'
        Assert-That ([bool](Last $a 'smoke_carry').known) "$CarriedItem is a real item"
        $flag = $carriedFlag
        Assert-That (Wait-Until { @(Of $b 'fixed_drop_spawned' $flag).Count -ge 1 } $DurationSec $procs) 'the guest killed it and its carried item dropped on the guest too'
        Start-Sleep -Seconds 2
        TakeFlagged $b
    }
    else {
        # Gear, not a salt pouch: an item turned into a salt pouch must show as a missing item.
        $kind = if ($Scenario -eq 'chest') { 'Chest' } else { 'GearItem|sack' }
        Request $taker 'dev-near' $kind
        Assert-That (Wait-Until { (Count-Matching $taker { $_.event -eq 'smoke_dev_near' }) -ge 1 } 15 $procs) "the taker looked for the nearest $kind"
        $near = Last $taker 'smoke_dev_near'
        if (-not [bool]$near.found) { throw "no $kind left to take" }
        $flag = $near.flag
        Write-Host "taking $($near.name) (flag $flag) at $($near.x),$($near.y)"
        # Let the jump settle: the game only opens a chest for a player standing on the ground.
        Start-Sleep -Seconds 3
        Request $taker 'use-near'
        if ($Scenario -eq 'chest') {
            # The chest opens, then drops its item above itself; picking it up is another press, as in the game.
            Start-Sleep -Seconds 3
            TakeFlagged $taker
        }
    }
    Assert-That (Wait-Until { @(Of $taker 'items_taken_sent' $flag).Count -ge 1 } 15 $procs) "the taker took the item under $flag and told the others"
    Assert-That (Wait-Until { @(Of $receiver 'items_granted' $flag).Count -ge 1 } 15 $procs) "the receiver got the items under $flag"
    # Long enough for the world flags of the take to come round, and for any wrong echo to show.
    Start-Sleep -Seconds 3
    if ($Scenario -eq 'retake') {
        Request $taker 'dev-key' 'F8'
        Assert-That (Wait-Until { @(Read-Events $receiver | Where-Object { $_.event -eq 'world_flags_reset' -and @($_.flags) -contains $flag }).Count -ge 1 } 15 $procs) 'the sack was put back on both machines'
        Start-Sleep -Seconds 2
        Request $taker 'use-near'
        Assert-That (Wait-Until { @(Of $taker 'items_taken_sent' $flag).Count -ge 2 } 15 $procs) 'the taker opened the sack again and told the others again'
        Assert-That (Wait-Until { @(Of $receiver 'items_granted' $flag).Count -ge 2 } 15 $procs) 'the receiver got the items a second time'
        Start-Sleep -Seconds 2
    }
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

Write-Host 'uses:'; @(Read-Events $taker | Where-Object { $_.event -eq 'smoke_use' }) | ForEach-Object { Write-Host "  $($_.target) used $($_.used)" }
$sent = @(Of $taker 'items_taken_sent' $flag)
$granted = @(Of $receiver 'items_granted' $flag)
foreach ($s in $sent) { Write-Host "taker: $(@($s.items) -join ',') $(@($s.before) -join ',') -> $(@($s.after) -join ',')" }
foreach ($g in $granted) { Write-Host "receiver: $(@($g.items) -join ',') $(@($g.before) -join ',') -> $(@($g.after) -join ',') (removed $($g.removed) local pickups)" }
$takes = if ($Scenario -eq 'retake') { 2 } else { 1 }
Assert-That ($sent.Count -eq $takes) "the take was shared $takes time(s) ($($sent.Count))"
Assert-That ($granted.Count -eq $takes) "the receiver was given it $takes time(s) ($($granted.Count))"
for ($n = 0; $n -lt [Math]::Min($sent.Count, $granted.Count); $n++) {
    $s = $sent[$n]; $g = $granted[$n]
    Assert-That ((@($s.items) -join ',') -eq (@($g.items) -join ',')) 'the receiver got the very items the taker took'
    for ($i = 0; $i -lt @($s.items).Count; $i++) {
        $took = [int]@($s.after)[$i] - [int]@($s.before)[$i]
        $got = [int]@($g.after)[$i] - [int]@($g.before)[$i]
        # A salt pouch in place of the item would leave the item's count where it was.
        Assert-That ($took -gt 0) "the taker has $took more $(@($s.items)[$i])"
        Assert-That ($got -eq $took) "the receiver has as many more ($got)"
    }
}
Assert-That (@(Of $receiver 'items_taken_sent' $flag).Count -eq 0) 'the receiver did not share the item back'
Assert-That (@(Of $taker 'items_granted' $flag).Count -eq 0) 'the taker was not given its own item again'
if ($Scenario -eq 'sack' -or $Scenario -eq 'retake') {
    # The moment the receiver is given the item its own sack is open too, so it cannot open it for a second one.
    $opened = @(Read-Events $receiver | Where-Object { $_.event -eq 'world_flags_applied' -and @($_.flags) -contains $flag }) | Select-Object -First 1
    Assert-That ($granted.Count -ge 1 -and $opened -and [double]$opened.t -le [double]$granted[0].t) "the receiver's sack was open by the time it was given the item (open at $($opened.t), given at $($granted[0].t))"
    Assert-That (@(Read-Events $receiver | Where-Object { $_.event -eq 'world_flags_applied' -and @($_.flags) -contains $flag }).Count -ge 1) 'the sack is open on the receiver too'
}
if ($Scenario -eq 'carried') {
    Write-Host "fixed drops: host sent $(@(Of $a 'fixed_drop_sent' $flag).Count), guest spawned $(@(Of $b 'fixed_drop_spawned' $flag).Count)"
    Assert-That (@(Of $b 'fixed_drop_spawned' $flag).Count -eq 1) 'the carried item fell once on the guest'
    Assert-That (@(Of $a 'fixed_drop_sent' $flag).Count -eq 1) 'the host sent the carried item to the guest once'
    Assert-That ($granted.Count -ge 1 -and [int]$granted[0].removed -ge 1) "the host's own copy on the ground went away ($($granted[0].removed))"
}
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
