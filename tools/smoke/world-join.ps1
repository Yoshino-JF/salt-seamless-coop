# Phase 3 Task 4: a guest's save opens in the host's world. The host pulls a switch first; the joining guest must see it
# pulled, stand next to the host, and get no keys, runes or dropped salt from the host's world or its own.
param([int]$Slot = 0, [int]$Port = 27540, [int]$TimeoutSec = 90)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-wjoin-host'
$b = 'smoke-wjoin-guest'

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-world-mark') 'wjoin-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_world_mark' -or $_.event -eq 'smoke_world_mark_none' }) -ge 1 } 30 $procs) 'host tried to pull a switch'
    $mark = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_world_mark' }) | Select-Object -First 1
    Assert-That ($null -ne $mark) 'host found a switch to pull'
    if ($script:Failed) { throw 'no switch' }
    Write-Host "host pulled $($mark.flag) at $($mark.x),$($mark.y)"

    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-check-flag', $mark.flag) 'wjoin-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_applied' }) -ge 1 } 180 $procs) 'guest applied the host world while loading'
    Assert-That (Wait-Event $b 'world_ready' 120 $guestGame) 'guest entered the world'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_flag_check' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'joined_host' }) -ge 1 } $TimeoutSec $procs) 'guest checked the flag and moved next to the host'
    Request-Shot $b 'wjoin-guest-view'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$hostEvents = Read-Events $a
$guestEvents = Read-Events $b
# A guest at the title screen sends no state, so the host's puppet for it appears only once it is in the world. Clocks
# differ between processes, so compare durations: host join -> puppet must not be shorter than guest welcome -> world.
$welcomed = @($guestEvents | Where-Object { $_.event -eq 'session_welcomed' }) | Select-Object -First 1
$gReady = @($guestEvents | Where-Object { $_.event -eq 'world_ready' }) | Select-Object -First 1
$hJoined = @($hostEvents | Where-Object { $_.event -eq 'peer_joined' }) | Select-Object -First 1
$hPuppet = @($hostEvents | Where-Object { $_.event -eq 'puppet_spawned' }) | Select-Object -First 1
Assert-That ($welcomed -and $gReady -and $hJoined -and $hPuppet) 'join and entry events were logged on both sides'
if ($welcomed -and $gReady -and $hJoined -and $hPuppet) {
    $guestWait = [double]$gReady.t - [double]$welcomed.t
    $hostWait = [double]$hPuppet.t - [double]$hJoined.t
    Assert-That ($hostWait -ge $guestWait - 1) "host made the puppet only after the guest entered (host $([Math]::Round($hostWait, 1)) s, guest $([Math]::Round($guestWait, 1)) s)"
}
Assert-That (@($hostEvents | Where-Object { $_.event -eq 'world_snapshot_sent' }).Count -ge 1) 'host sent its world'
$applied = @($guestEvents | Where-Object { $_.event -eq 'world_applied' }) | Select-Object -First 1
if ($applied) {
    Assert-That ([int]$applied.saltTiedUp -eq 0 -and [double]$applied.saltOwnerX -eq 0 -and [double]$applied.saltOwnerY -eq 0) 'no dropped salt of the guest in the host world'
}
$check = @($guestEvents | Where-Object { $_.event -eq 'smoke_flag_check' }) | Select-Object -First 1
if ($check) {
    Write-Host "flag check: present $($check.present), sequence on $($check.sequenceOn), states $($check.playStates -join ','), switch $($check.switchAnim)"
    Assert-That ([bool]$check.present) "guest has the host's switch flag $($check.flag)"
    Assert-That ([bool]$check.sequenceOn) 'the switch is pulled and its door open on the guest'
}
$keys = @($guestEvents | Where-Object { $_.event -eq 'inv_keys' })
$k0 = $keys | Where-Object { $_.phase -eq 'before' } | Select-Object -First 1
$k1 = $keys | Where-Object { $_.phase -eq 'after' } | Select-Object -First 1
Assert-That ($k0 -and $k1) 'guest logged its keys before and after loading'
if ($k0 -and $k1) {
    Assert-That ((($k0.keys -join ',') -eq ($k1.keys -join ',')) -and (($k0.runes -join ',') -eq ($k1.runes -join ','))) "loading granted no keys or runes (before $($k0.keys -join ',') / $($k0.runes -join ','), after $($k1.keys -join ',') / $($k1.runes -join ','))"
}
$joined = @($guestEvents | Where-Object { $_.event -eq 'joined_host' }) | Select-Object -First 1
$ready = @($guestEvents | Where-Object { $_.event -eq 'world_ready' }) | Select-Object -First 1
if ($joined -and $ready) {
    Assert-That (([double]$joined.t - [double]$ready.t) -le 10) "guest moved next to the host within 10 s of entering ($([Math]::Round([double]$joined.t - [double]$ready.t, 1)) s)"
}
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
