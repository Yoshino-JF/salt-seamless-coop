# Phase 3 Task 6: live world sync. With both in the world, the guest pulls a switch, then the host pulls another. Each
# side must get the other's flag and open door once, with no echo or replayed door, and the host's save keeps both.
param([int]$Slot = 0, [int]$Port = 27542, [int]$SyncSec = 5)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-wlive-host'
$b = 'smoke-wlive-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Applied([string]$Profile, [string]$Flag) { Count-Matching $Profile { $_.event -eq 'world_flags_applied' -and @($_.flags) -contains $Flag } }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'wlive-host'
$guestGame = $null
$procs = @($hostGame)
$guestFlag = $null
$hostFlag = $null
$claim = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'wlive-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'joined_host' }) -ge 1 } 180 $procs) 'guest entered and stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Start-Sleep -Seconds 2

    Request $b 'world-mark'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_world_mark' }) -ge 1 } 20 $procs) 'guest pulled a switch'
    $guestFlag = (@(Read-Events $b | Where-Object { $_.event -eq 'smoke_world_mark' }) | Select-Object -First 1).flag
    Assert-That (Wait-Until { (Applied $a $guestFlag) -ge 1 } $SyncSec $procs) "host got the guest's flag $guestFlag within $SyncSec s"
    Request $a 'flag-check' $guestFlag

    # Only one switch is loaded around the start, so the host goes to the nearest one elsewhere.
    Request $a 'world-mark-far'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_world_mark' -or $_.event -eq 'smoke_world_mark_none' }) -ge 1 } 20 $procs) 'host tried another switch'
    $hostMark = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_world_mark' }) | Select-Object -First 1
    Assert-That ($null -ne $hostMark) 'host pulled another switch'
    $hostFlag = $hostMark.flag
    Assert-That ($hostFlag -ne $guestFlag) "host pulled a different switch ($hostFlag)"
    Assert-That (Wait-Until { (Applied $b $hostFlag) -ge 1 } $SyncSec $procs) "guest got the host's flag $hostFlag within $SyncSec s"
    Request $b 'flag-check' "$hostFlag|$(@($hostMark.sequences) -join ',')"
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_flag_check' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'smoke_flag_check' }) -ge 1 } 10 $procs) 'both checked the other side''s flag'
    # A sanctuary claimed on the guest reaches the host's world.
    Request $b 'sanctuary-set'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -like 'smoke_sanctuary_*' }) -ge 1 } 10 $procs) 'guest changed a sanctuary'
    $claim = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_sanctuary_set' }) | Select-Object -First 1
    Assert-That ($null -ne $claim) 'guest found an unclaimed sanctuary'
    if ($claim) {
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'sanctuary_applied' -and [int]$_.index -eq [int]$claim.index -and [int]$_.creed -eq [int]$claim.creed }) -ge 1 } $SyncSec $procs) "host took the guest's claim of sanctuary $($claim.index) within $SyncSec s"
    }
    # A door the guest pushes opens on the host and can no longer be pushed there.
    Request $b 'door-open'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -like 'smoke_door_*' }) -ge 1 } 10 $procs) 'guest tried a door'
    $door = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_door_opened' }) | Select-Object -First 1
    Assert-That ($null -ne $door) 'guest pushed a closed door'
    if ($door) {
        Assert-That (Wait-Until { (Applied $a $door.name) -ge 1 } $SyncSec $procs) "host got the guest's door $($door.name) within $SyncSec s"
        Request $a 'door-check' $door.name
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_door_state' }) -ge 1 } 10 $procs) 'host checked the door'
        $state = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_door_state' }) | Select-Object -Last 1
        Assert-That ($state -and [int]$state.doors -ge 1 -and -not [bool]$state.firable) "the host can no longer push the door the guest opened ($($state.doors) doors, firable $($state.firable))"
    }
    # Let any echo or replayed door show up before judging.
    Start-Sleep -Seconds 4
    Request $a 'quit-title'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_quit_title' }) -ge 1 } 10 $procs) 'host saved by quitting to the title'
    Start-Sleep -Seconds 3
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
$hostEvents = @(Read-Events $a)
$guestEvents = @(Read-Events $b)

# The host alone on its save: both flags must be in it.
if ($guestFlag -and $hostFlag) {
    $known = Count-Matching $a { $_.event -eq 'world_fingerprint' }
    $solo = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--autoload', $Slot, '--smoke-input', '--smoke-check-flag', "$guestFlag,$hostFlag") 'wlive-solo'
    try {
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'world_fingerprint' }) -gt $known } 180 @($solo)) 'host loaded its save alone'
    }
    finally {
        Stop-Mod $solo
    }
    $fp = @(Read-Events $a | Where-Object { $_.event -eq 'world_fingerprint' }) | Select-Object -Last 1
    Assert-That ($fp -and [bool]$fp.checkFlags) "the host's save holds both flags ($guestFlag, $hostFlag)"
    if ($claim) {
        Assert-That ($fp -and (@($fp.claimed) -contains [int]$claim.index)) "the host's save holds the guest's claim of sanctuary $($claim.index)"
    }
}

foreach ($set in @(@{ Name = 'host'; Events = $hostEvents; Flag = $guestFlag }, @{ Name = 'guest'; Events = $guestEvents; Flag = $hostFlag })) {
    $check = @($set.Events | Where-Object { $_.event -eq 'smoke_flag_check' }) | Select-Object -Last 1
    if ($check) {
        Write-Host "$($set.Name) check $($check.flag): present $($check.present), open $($check.sequenceOn), states $($check.playStates -join ','), switch $($check.switchAnim)"
        Assert-That ([bool]$check.present -and [bool]$check.sequenceOn) "$($set.Name) has the other side's flag and its door open"
    }
    $applied = @($set.Events | Where-Object { $_.event -eq 'world_flags_applied' } | ForEach-Object { @($_.flags) })
    $dupes = @($applied | Group-Object | Where-Object { $_.Count -gt 1 })
    Assert-That ($dupes.Count -eq 0) "$($set.Name) applied each flag once ($(($dupes | ForEach-Object { $_.Name }) -join ', '))"
    $acts = @($set.Events | Where-Object { $_.event -eq 'sequence_activated' } | Group-Object name | Where-Object { $_.Count -gt 1 })
    Assert-That ($acts.Count -eq 0) "$($set.Name) played each door once ($(($acts | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', '))"
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
