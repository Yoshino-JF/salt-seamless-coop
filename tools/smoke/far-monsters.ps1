# Phase 2 Task 4: a guest standing far from the host still has live monsters around it on the host.
# -Spread sends three fake guests to three separate far areas and checks the character slots (design risk 6).
param([int]$Slot = 0, [int]$Port = 27535, [int]$DurationSec = 30, [switch]$Spread)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$profileName = 'smoke-far-monsters'

$before = Get-TreeHash $OriginalDir
Reset-Profile $profileName | Out-Null
$game = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'farmon-host'
$fakes = @()
$targets = @()
try {
    Assert-That (Wait-Event $profileName 'world_ready' 180 $game) 'host entered the world'
    Assert-That (Wait-Event $profileName 'smoke_far_monster' 30 $game) 'host picked far monsters'
    if ($script:Failed) { throw 'no far monster to visit' }
    $targets = @(Read-Events $profileName | Where-Object { $_.event -eq 'smoke_far_monster' -and $_.mapIdx -ge 0 })
    Assert-That ($targets.Count -ge 1) "found $($targets.Count) far monster(s)"
    if ($Spread) { Assert-That ($targets.Count -ge 3) 'found three separate far areas for -Spread' }
    if ($script:Failed) { throw 'not enough far monsters' }
    $count = if ($Spread) { 3 } else { 1 }

    for ($i = 0; $i -lt $count; $i++) {
        $t = $targets[$i]
        $fakes += Start-Process -FilePath $FakeExe -ArgumentList @('--join', "127.0.0.1:$Port", '--script', 'goto', '--x', $t.x, '--y', $t.y, '--duration', $DurationSec, '--password', 'smoke', '--game-fingerprint', $SupportedHash, '--name', "far$i") -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $DistDir "farmon-fake$i.out.txt") -RedirectStandardError (Join-Path $DistDir "farmon-fake$i.err.txt")
    }
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline -and @(Read-Events $profileName | Where-Object { $_.event -eq 'puppet_spawned' }).Count -lt $count) { Start-Sleep -Milliseconds 500 }
    Assert-That (@(Read-Events $profileName | Where-Object { $_.event -eq 'puppet_spawned' }).Count -ge $count) "$count fake guest(s) spawned on the host"
    foreach ($f in $fakes) { [void]$f.WaitForExit(($DurationSec + 30) * 1000) }
    Assert-That (-not $game.HasExited) 'host game survived'
}
finally {
    foreach ($f in $fakes) { if (-not $f.HasExited) { $f.Kill() } }
    Stop-Mod $game
}

$events = Read-Events $profileName
$spawns = @($events | Where-Object { $_.event -eq 'puppet_spawned' })
for ($i = 0; $i -lt $spawns.Count -and $i -lt $targets.Count; $i++) {
    $id = $spawns[$i].id
    $t = $targets | Where-Object { [Math]::Abs($_.x - $spawns[$i].x) -lt 1 -and [Math]::Abs($_.y - $spawns[$i].y) -lt 1 } | Select-Object -First 1
    if (-not $t) { $t = $targets[$i] }
    $arrived = [double]$spawns[$i].t
    # The fake stands at the target for 70% of its run, then walks back; judge only the time it stands there.
    $standing = @($events | Where-Object { $_.event -eq 'active_near_player' -and $_.id -eq $id -and [double]$_.t -gt $arrived + 2 -and [Math]::Abs($_.x - $t.x) -lt 1 })
    Assert-That ($standing.Count -ge 1) "player $id was logged standing at the far monster ($($standing.Count) samples)"
    $maxNear = ($standing | Measure-Object -Property near -Maximum).Maximum
    Assert-That ($maxNear -gt 0) "player $id had live monsters around it on the host (max $maxNear)"
    $lastStanding = if ($standing.Count) { [double]$standing[-1].t } else { $arrived }
    $moved = @($events | Where-Object { $_.event -eq 'reserve_moved' -and $_.mapIdx -eq $t.mapIdx -and [double]$_.t -gt $arrived + 1 -and [double]$_.t -lt $lastStanding })
    Assert-That ($moved.Count -eq 0) "far monster $($t.mapIdx) stayed out of reserve while player $id stood there"
}
if (-not $Spread -and $targets.Count) {
    # Task 5: the fake guest heard about the far monster while standing next to it, and was told when it walked away.
    $summaryLine = Get-Content (Join-Path $DistDir 'farmon-fake0.out.txt') -ErrorAction SilentlyContinue | Where-Object { $_ -like '{*' } | Select-Object -Last 1
    Assert-That ($null -ne $summaryLine) 'fake guest printed a summary'
    if ($summaryLine) {
        $summary = $summaryLine | ConvertFrom-Json
        $farId = [int]$targets[0].mapIdx
        Assert-That ($summary.monsterPackets -ge 1) "fake guest received monster states ($($summary.monsterPackets) packets)"
        Assert-That (@($summary.monsterIds) -contains $farId) "fake guest heard about far monster $farId"
        $left = @($summary.gone | Where-Object { $_.id -eq $farId -and $_.reason -eq 'OutOfRange' })
        Assert-That ($left.Count -ge 1) "fake guest was told far monster $farId went out of range after walking back"
        Write-Host "monster traffic: $($summary.monsterBytesPerSec) B/s"
        Assert-That ($summary.monsterBytesPerSec -le 100000) "monster traffic at or below 100 KB/s ($($summary.monsterBytesPerSec) B/s)"
    }
}
Assert-That (@($events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) 'no frame exception'
Assert-That (@($events | Where-Object { $_.event -eq 'puppet_spawn_failed' }).Count -eq 0) 'no puppet spawn failure'
$slots = @($events | Where-Object { $_.event -eq 'char_slots' })
if ($slots.Count) {
    $maxSlots = ($slots | Measure-Object -Property existing -Maximum).Maximum
    $capacity = ($slots | Select-Object -Last 1).capacity
    Write-Host "char slots: max existing $maxSlots of $capacity"
    Assert-That ($capacity -ge 256) "character array was enlarged ($capacity)"
    # Leave headroom below the capacity, as the plan's 120-of-128 rule did.
    if ($Spread) { Assert-That ($maxSlots -le $capacity - 16) "existing characters stayed $capacity - 16 or below (max $maxSlots)" }
}
$stats = @($events | Where-Object { $_.event -eq 'frame_stats' -and $_.puppets -gt 0 })
if ($stats.Count) {
    $avg = ($stats | Measure-Object -Property avgMs -Average).Average
    Write-Host "frame: avg $([Math]::Round($avg, 2)) ms over $($stats.Count) windows"
    Assert-That ($avg -le 20) "average frame time at or below 20 ms ($([Math]::Round($avg, 2)))"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
