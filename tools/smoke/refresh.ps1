# Phase 3 Task 8: a rest refreshes monsters except near the other online players. The guest stands at a far monster; the
# host hurts it, removes one near itself and rests: the far one must stay hurt, the removed one come back. Then the guest
# rests: the far one is refreshed, while a monster the host hurt near itself stays hurt.
param([int]$Slot = 0, [int]$Port = 27543, [int]$StepSec = 15)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-refresh-host'
$b = 'smoke-refresh-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Probe([string]$List) {
    $known = Count-Matching $a { $_.event -eq 'smoke_probe' }
    Request $a 'probe' $List
    $n = @($List.Split(',')).Count
    [void](Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_probe' }) -ge $known + $n } 10 $procs)
    $all = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_probe' })
    $result = @{}
    foreach ($p in $all[$known..($all.Count - 1)]) { $result[[int]$p.mapIdx] = $p }
    $result
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'refresh-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    Assert-That (Wait-Event $a 'smoke_far_monster' 30 $hostGame) 'host picked a far monster'
    $far = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_far_monster' -and $_.mapIdx -ge 0 }) | Select-Object -First 1
    if ($script:Failed -or -not $far) { throw 'no far monster' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport', "$($far.x),$($far.y)") 'refresh-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_teleported' }) -ge 1 } 180 $procs) 'guest went to the far monster'
    Start-Sleep -Seconds 4

    # Step 1: the host rests while the guest stands at the hurt far monster, next to one the guest already killed.
    Request $a 'remove-near' '1'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -like 'smoke_removed*' }) -ge 1 } 10 $procs) 'a monster at the guest was killed'
    $killed = Last $a 'smoke_removed'
    Request $a 'hurt-near' '1'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -like 'smoke_hurt*' }) -ge 1 } 10 $procs) 'host hurt the monster at the guest'
    $hurt = Last $a 'smoke_hurt'
    Request $a 'remove-near' '0'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -like 'smoke_removed*' }) -ge 2 } 10 $procs) 'host removed a monster near itself'
    $gone = Last $a 'smoke_removed'
    if (-not $hurt -or -not $gone) { throw 'no monsters to test with' }
    Write-Host "far monster $($hurt.mapIdx) hurt to $($hurt.hp)/$($hurt.maxHp); removed near host $($gone.mapIdx)"
    Request $a 'rest'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'refresh_filtered' -and $_.by -eq 'host' }) -ge 1 } $StepSec $procs) 'host refreshed'
    Start-Sleep -Seconds 1
    $p1 = Probe "$($hurt.mapIdx),$($gone.mapIdx),$($killed.mapIdx)"
    $f1 = $p1[[int]$hurt.mapIdx]; $h1 = $p1[[int]$gone.mapIdx]
    Assert-That ($f1 -and [int]$f1.alive -eq 1 -and [int]$f1.charIdx -eq [int]$hurt.charIdx -and [double]$f1.hp -eq [double]$hurt.hp) "the monster at the guest was kept as it was (alive $($f1.alive), char $($f1.charIdx), hp $($f1.hp))"
    Assert-That ($h1 -and [int]$h1.alive -eq 1) "the monster removed near the host came back (alive $($h1.alive))"
    $k1 = $p1[[int]$killed.mapIdx]
    Assert-That ($killed.mapIdx -ne $hurt.mapIdx -and $k1 -and [int]$k1.alive -eq 0) "the monster killed at the guest stayed dead (map $($killed.mapIdx), alive $($k1.alive))"

    # Step 2: the guest rests; the host now stands protected.
    Request $a 'hurt-near' '0'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_hurt' }) -ge 2 } 10 $procs) 'host hurt a monster near itself'
    $hurtHost = Last $a 'smoke_hurt'
    Request $b 'rest'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'refresh_local' }) -ge 1 } $StepSec $procs) 'guest refreshed its local things'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'refresh_filtered' -and $_.by -eq '1' }) -ge 1 } $StepSec $procs) 'host refreshed for the guest'
    Start-Sleep -Seconds 1
    $p2 = Probe "$($hurt.mapIdx),$($hurtHost.mapIdx)"
    $f2 = $p2[[int]$hurt.mapIdx]; $h2 = $p2[[int]$hurtHost.mapIdx]
    Assert-That ($f2 -and [int]$f2.alive -eq 1 -and [double]$f2.hp -eq [double]$f2.maxHp) "the monster at the guest was refreshed to full health (alive $($f2.alive), hp $($f2.hp)/$($f2.maxHp))"
    Assert-That ($h2 -and [int]$h2.alive -eq 1 -and [double]$h2.hp -eq [double]$hurtHost.hp) "the monster near the host was kept as it was (alive $($h2.alive), hp $($h2.hp))"
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$hostEvents = Read-Events $a
$guestEvents = Read-Events $b
$filtered = @($hostEvents | Where-Object { $_.event -eq 'refresh_filtered' })
foreach ($f in $filtered) { Write-Host "refresh by $($f.by): kept $($f.kept), removed $($f.removed)" }
Assert-That (@($filtered | Where-Object { [int]$_.kept -gt 0 }).Count -eq $filtered.Count -and $filtered.Count -ge 2) 'every refresh kept something'
$dupes = @($hostEvents | Where-Object { $_.event -eq 'smoke_probe' -and [int]$_.alive -gt 1 })
Assert-That ($dupes.Count -eq 0) 'no map entity ever had two live monsters'
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
