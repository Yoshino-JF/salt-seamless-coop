# Test console (dev and smoke profiles): the game's debug menu is switched on, fixtures are read from the map, and a
# switch and a door the guest opened can be put back from the guest's console, on both machines, and opened again.
param([int]$Slot = 0, [int]$Port = 27543, [int]$SyncSec = 5)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-dev-host'
$b = 'smoke-dev-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Applied([string]$Profile, [string]$Flag) { Count-Matching $Profile { $_.event -eq 'world_flags_applied' -and @($_.flags) -contains $Flag } }
function ResetSeen([string]$Profile, [string]$Flag) { Count-Matching $Profile { $_.event -eq 'world_flags_reset' -and @($_.flags) -contains $Flag } }
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'dev-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'dev-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'joined_host' }) -ge 1 } 180 $procs) 'guest entered and stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Start-Sleep -Seconds 2

    foreach ($p in @($a, $b)) {
        $on = Last $p 'dev_console_on'
        Assert-That ($on -and [int]$on.debugMenu -eq 1) "$p switched the game's debug menu on"
        $fx = Last $p 'dev_fixtures'
        Write-Host "$p map items: $($fx.items) ($($fx.keyItems) keys and story items, $($fx.runeItems) runes, $($fx.magicItems) prayers and spells, $($fx.gearItems) gear, $($fx.consumableItems) consumables)"
        Assert-That ($fx -and [int]$fx.items -gt 200 -and [int]$fx.keyItems -gt 0 -and [int]$fx.magicItems -gt 0 -and [int]$fx.gearItems -gt 0) "$p read the map's items, sacks included"
        Assert-That ($fx -and [int]$fx.doors -gt 0 -and [int]$fx.switches -gt 0 -and [int]$fx.chests -gt 0 -and [int]$fx.sanctuaries -gt 0 -and [int]$fx.bosses -gt 0) "$p read the map's fixtures ($($fx.doors) doors, $($fx.switches) switches, $($fx.chests) chests, $($fx.traps) traps, $($fx.sanctuaries) sanctuaries, $($fx.bosses) bosses)"
    }

    # A switch: pulled by the guest, put back from the guest's console, so the host's is ready to pull again.
    Request $b 'world-mark'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_world_mark' }) -ge 1 } 20 $procs) 'guest pulled a switch'
    $switch = (Last $b 'smoke_world_mark').flag
    Assert-That (Wait-Until { (Applied $a $switch) -ge 1 } $SyncSec $procs) "host got the guest's switch $switch"
    Request $b 'dev-select' "Switch:$switch"
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_jump' -and $_.name -eq $switch }) -ge 1 } 10 $procs) "guest's console jumped to switch $switch"
    Request $b 'dev-key' 'F8'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_reset' -and $_.name -eq $switch }) -ge 1 } 10 $procs) "guest put switch $switch back"
    Assert-That (Wait-Until { (ResetSeen $a $switch) -ge 1 } $SyncSec $procs) "host took switch $switch back within $SyncSec s"
    Request $a 'flag-check' $switch
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_flag_check' }) -ge 1 } 10 $procs) 'host checked the switch'
    $check = Last $a 'smoke_flag_check'
    Write-Host "host switch $switch after reset: present $($check.present), open $($check.sequenceOn), anim $($check.switchAnim)"
    Assert-That (-not [bool]$check.present -and -not [bool]$check.sequenceOn) "host's switch $switch is unpulled and its door shut"

    # A door: pushed by the guest, put back from the guest's console, pushable again on the host and pushed again.
    Request $b 'door-open'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_door_opened' }) -ge 1 } 10 $procs) 'guest pushed a closed door'
    $door = (Last $b 'smoke_door_opened').name
    Assert-That (Wait-Until { (Applied $a $door) -ge 1 } $SyncSec $procs) "host got the guest's door $door"
    Request $b 'dev-select' "Door:$door"
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_jump' -and $_.name -eq $door }) -ge 1 } 10 $procs) "guest's console jumped to door $door"
    Request $b 'dev-key' 'F8'
    Assert-That (Wait-Until { (ResetSeen $a $door) -ge 1 } $SyncSec $procs) "host took door $door back within $SyncSec s"
    Request $a 'door-check' $door
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_door_state' }) -ge 1 } 10 $procs) 'host checked the door'
    $state = Last $a 'smoke_door_state'
    Assert-That ($state -and [bool]$state.firable) "host can push door $door again"
    Request $b 'door-open'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_door_opened' }) -ge 2 } 10 $procs) 'guest pushed a door again'
    $again = (Last $b 'smoke_door_opened').name
    Assert-That ($again -eq $door) "the door pushed again is $door ($again)"
    Assert-That (Wait-Until { (Applied $a $door) -ge 2 } $SyncSec $procs) "host got door $door a second time"

    # A map item: taken on the guest, put back from the guest's console; the item comes back and the host forgets it.
    Request $b 'dev-kind' 'ConsumableItem'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_selected' }) -ge 1 } 10 $procs) 'guest selected the nearest map item'
    $item = Last $b 'dev_selected'
    Assert-That ($item -and $item.name) "guest found a consumable on the map ($($item.name))"
    Request $b 'dev-take'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_take' }) -ge 1 } 10 $procs) 'guest took the item'
    $take = Last $b 'dev_take'
    $itemFlag = @($take.flags)[0]
    Assert-That (Wait-Until { (Applied $a $itemFlag) -ge 1 } $SyncSec $procs) "host got the guest's item flag $itemFlag"
    Request $b 'dev-key' 'F8'
    Assert-That (Wait-Until { (ResetSeen $a $itemFlag) -ge 1 } $SyncSec $procs) "host took item $itemFlag back within $SyncSec s"
    $guestReset = @(Read-Events $b | Where-Object { $_.event -eq 'world_flags_reset' -and @($_.flags) -contains $itemFlag }) | Select-Object -Last 1
    Request $b 'flag-check' $itemFlag
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_flag_check' -and $_.flag -eq $itemFlag }) -ge 1 } 10 $procs) 'guest checked the item'
    $guestItem = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_flag_check' -and $_.flag -eq $itemFlag }) | Select-Object -Last 1
    # A sack is closed again; a body or named enemy is made again.
    $back = $guestItem.switchAnim -eq 'chest' -or ($guestReset -and [int]$guestReset.recreated -ge 1)
    Assert-That (-not [bool]$guestItem.present -and $back) "the item is back on the guest (flag $($guestItem.present), pose $($guestItem.switchAnim), made again $($guestReset.recreated))"
    Request $a 'flag-check' $itemFlag
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_flag_check' -and $_.flag -eq $itemFlag }) -ge 1 } 10 $procs) 'host checked the item flag'
    Assert-That (-not [bool](Last $a 'smoke_flag_check').present) "host no longer has item flag $itemFlag"

    # A switch put back while the guest is far away: on the guest it waits in the reserve and must come back unpulled.
    Request $a 'world-mark'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_world_mark' }) -ge 1 } 20 $procs) 'host pulled a switch'
    $far = (Last $a 'smoke_world_mark').flag
    Assert-That (Wait-Until { (Applied $b $far) -ge 1 } $SyncSec $procs) "guest got the host's switch $far"
    Request $b 'dev-select' 'Sanctuary:#1'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_jump' -and $_.name -eq '#1' }) -ge 1 } 10 $procs) 'guest went far away'
    Start-Sleep -Seconds 3
    Request $a 'dev-select' "Switch:$far"
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'dev_jump' -and $_.name -eq $far }) -ge 1 } 10 $procs) "host's console selected switch $far"
    Request $a 'dev-key' 'F8'
    Assert-That (Wait-Until { (ResetSeen $b $far) -ge 1 } $SyncSec $procs) "guest took switch $far back while far away"
    Request $b 'dev-select' "Switch:$far"
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_jump' -and $_.name -eq $far }) -ge 1 } 10 $procs) "guest went back to switch $far"
    Start-Sleep -Seconds 3
    $checks = Count-Matching $b { $_.event -eq 'smoke_flag_check' -and $_.flag -eq $far }
    Request $b 'flag-check' $far
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_flag_check' -and $_.flag -eq $far }) -gt $checks } 10 $procs) 'guest checked the switch'
    $back = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_flag_check' -and $_.flag -eq $far }) | Select-Object -Last 1
    Write-Host "guest switch $far back from the reserve: present $($back.present), anim $($back.switchAnim)"
    Assert-That (-not [bool]$back.present -and $back.switchAnim -eq 'open') "guest's switch $far came back from the reserve unpulled"

    # Jumping: next kind, next fixture.
    $kindBefore = (Last $b 'dev_jump').kind
    Request $b 'dev-key' 'F7'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_kind' }) -ge 1 } 10 $procs) 'guest changed kind with F7'
    $kind = (Last $b 'dev_kind').kind
    Assert-That ($kind -ne $kindBefore) "F7 moved on from $kindBefore ($kind)"
    $jumps = Count-Matching $b { $_.event -eq 'dev_jump' }
    # F6 only selects the next one; F4 jumps to it.
    Request $b 'dev-key' 'F6'
    Start-Sleep -Seconds 2
    Assert-That ((Count-Matching $b { $_.event -eq 'dev_jump' }) -eq $jumps) 'F6 selected without jumping'
    Request $b 'dev-key' 'F4'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_jump' }) -gt $jumps } 10 $procs) 'guest jumped with F4'
    Assert-That ((Last $b 'dev_jump').kind -eq $kind) "F4 jumped within the kind F7 chose ($kind)"
    Start-Sleep -Seconds 2
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
