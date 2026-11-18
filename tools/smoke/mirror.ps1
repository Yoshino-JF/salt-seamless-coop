# Phase 2 Task 6: a guest shows the host's monsters as mirrors driven by host snapshots, without running their AI.
param([int]$DurationSec = 120, [int]$Slot = 0, [int]$Port = 27536, [double]$DelayMs = 0, [double]$JitterMs = 0, [double]$Loss = 0,
      [string]$Tag = 'mirror', [switch]$Far, [string]$Spawn = 'auto')
# -Far: the guest stands next to a monster far from the host instead of next to the host (gate check 3).
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-mirror-host'
$b = 'smoke-mirror-guest'

$impair = @()
if ($DelayMs -gt 0 -or $JitterMs -gt 0 -or $Loss -gt 0) { $impair = @('--delay-ms', $DelayMs, '--jitter-ms', $JitterMs, '--loss', $Loss) }
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostScene = if ($Far) { @() } else { @('--smoke-spawn', $Spawn) }
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $hostScene + $impair) "$Tag-host"
$farTarget = $null
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestScene = @('--smoke-teleport-to-host')
    if ($Far) {
        Assert-That (Wait-Event $a 'smoke_far_monster' 30 $hostGame) 'host picked a far monster'
        $farTarget = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_far_monster' -and $_.mapIdx -ge 0 }) | Select-Object -First 1
        if (-not $farTarget) { throw 'no far monster' }
        $guestScene = @('--smoke-teleport', ('{0},{1}' -f [double]$farTarget.x, [double]$farTarget.y))
    }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $guestScene + $impair) "$Tag-guest"
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest moved to its test spot'
    if (-not $Far) { Assert-That (Wait-Event $a 'smoke_spawned' 60 $hostGame) 'host spawned the test monster once the guest arrived' }
    Assert-That (Wait-Event $b 'mirror_spawned' 30 $guestGame) 'guest created a mirror'
    # Done once the mirror under test exists and three position-error samples (15 s of following) are in.
    $wanted = if ($Far) { [int]$farTarget.mapIdx } else { [int](@(Read-Events $a | Where-Object { $_.event -eq 'smoke_spawned' }) | Select-Object -First 1).netId }
    $goal = { (Count-Matching $b { $_.event -eq 'mirror_spawned' -and $_.netId -eq $wanted }) -ge 1 -and (Count-Matching $b { $_.event -eq 'mirror_error' }) -ge 3 }
    Assert-That (Wait-Until $goal $DurationSec @($hostGame, $guestGame)) 'mirror followed long enough to judge'
    Request-Shot $a "$Tag-host"
    Request-Shot $b "$Tag-guest"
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
$mirrors = @($guestEvents | Where-Object { $_.event -eq 'mirror_spawned' })
if ($Far) {
    Assert-That (@($mirrors | Where-Object { $_.netId -eq $farTarget.mapIdx }).Count -ge 1) "guest far from the host mirrored the far monster (map id $($farTarget.mapIdx))"
}
else {
    $spawned = @($hostEvents | Where-Object { $_.event -eq 'smoke_spawned' }) | Select-Object -First 1
    Assert-That ($null -ne $spawned -and @($mirrors | Where-Object { $_.netId -eq $spawned.netId }).Count -ge 1) "guest mirrored the spawned monster (net id $($spawned.netId), $($spawned.name))"
}
$blocked = ($guestEvents | Where-Object { $_.event -eq 'local_monster_blocked' } | Measure-Object -Property blocked -Sum).Sum
Assert-That ($blocked -gt 0) "guest skipped its own copies of host monsters ($blocked)"
$local = @($guestEvents | Where-Object { $_.event -eq 'local_combat_monsters' -and $_.count -gt 0 })
Assert-That ($local.Count -eq 0) 'guest never had a combat monster of its own'
$dirty = @($mirrors | Where-Object { $_.etherealFrame -ne 0 -or $_.grabbing -ne -1 -or $_.grabbedBy -ne -1 -or $_.grabbingExe -ne -1 -or $_.grabbedByExe -ne -1 })
Assert-That ($dirty.Count -eq 0) "every mirror started clean ($($mirrors.Count) mirrors)"
if ($Spawn -like '*:*') {
    # The test monster started under ground on the host; its mirror must be hidden too, then rise.
    $rising = @($guestEvents | Where-Object { $_.event -eq 'mirror_rising' -and $_.netId -eq $spawned.netId })
    $risen = @($guestEvents | Where-Object { $_.event -eq 'mirror_risen' -and $_.netId -eq $spawned.netId })
    Assert-That ($rising.Count -ge 1) 'the guest kept the rising monster hidden at first'
    Assert-That ($risen.Count -ge 1) 'the guest showed it once it had risen'
}
$errors = @($guestEvents | Where-Object { $_.event -eq 'mirror_error' } | ForEach-Object { [double]$_.median })
if ($errors.Count) {
    $sorted = $errors | Sort-Object
    $median = $sorted[[int][Math]::Floor($sorted.Count / 2)]
    Write-Host "mirror error: median $median px over $($errors.Count) samples"
    Assert-That ($median -le 32) "mirrors stayed within 32 px of the newest snapshot (median $median)"
}
else { Assert-That $false 'guest logged mirror_error samples' }
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
