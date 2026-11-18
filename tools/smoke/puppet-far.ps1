# Task 8: a real game hosts, a fake client walks far away and back. The puppet must survive distance and appear on screen.
param([int]$DurationSec = 300, [int]$Slot = 0, [int]$Port = 27531)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$profileName = 'smoke-far'

$before = Get-TreeHash $OriginalDir
Reset-Profile $profileName | Out-Null
$game = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'far-host'

$fake = $null
try {
    Assert-That (Wait-Event $profileName 'world_ready' 180 $game) 'host entered the world through autoload'
    if ($script:Failed) { throw 'host never reached the world' }
    Start-Sleep -Seconds 5
    Request-Shot $profileName 'far-0-before'

    $fakeOut = Join-Path $DistDir 'far-fake.out.txt'
    $fake = Start-Process -FilePath $FakeExe -ArgumentList @('--join', "127.0.0.1:$Port", '--script', 'far', '--duration', $DurationSec, '--password', 'smoke', '--game-fingerprint', $SupportedHash, '--name', 'fake') -PassThru -NoNewWindow -RedirectStandardOutput $fakeOut -RedirectStandardError (Join-Path $DistDir 'far-fake.err.txt')
    Assert-That (Wait-Event $profileName 'peer_joined' 30 $game) 'fake client joined'
    Assert-That (Wait-Event $profileName 'puppet_spawned' 30 $game) 'puppet spawned'

    # The fake script stays near until 20%, is 20000 units away until 60%, then returns.
    Start-Sleep -Seconds ([int]($DurationSec * 0.1))
    if (-not $game.HasExited) { Request-Shot $profileName 'far-1-near' }
    Start-Sleep -Seconds ([int]($DurationSec * 0.3))
    if (-not $game.HasExited) { Request-Shot $profileName 'far-2-away' }
    Start-Sleep -Seconds ([int]($DurationSec * 0.3))
    if (-not $game.HasExited) { Request-Shot $profileName 'far-3-back' }

    [void]$fake.WaitForExit(($DurationSec + 30) * 1000)
    Assert-That (Wait-Event $profileName 'puppet_removed' 15 $game) 'puppet removed after the client left'
    Assert-That (-not $game.HasExited) 'host game survived the whole run'
}
finally {
    if ($fake -and -not $fake.HasExited) { $fake.Kill() }
    Stop-Mod $game
}

$events = Read-Events $profileName
$xs = @($events | Where-Object { $_.event -eq 'puppet_state_applied' } | ForEach-Object { [double]$_.x })
Assert-That ($xs.Count -ge 3) "puppet kept receiving state ($($xs.Count) samples)"
if ($xs.Count -ge 3) {
    $range = ($xs | Measure-Object -Maximum).Maximum - ($xs | Measure-Object -Minimum).Minimum
    Assert-That ($range -gt 15000) "puppet travelled far while alive (range $range)"
}
Assert-That (@($events | Where-Object { $_.event -eq 'tether_blocked' }).Count -eq 0) 'no tether attempts'
Assert-That (@($events | Where-Object { $_.event -eq 'puppet_lost' }).Count -eq 0) 'puppet never lost'
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
$events | Where-Object { $_.event -eq 'frame_stats' } | Select-Object -Last 3 | ForEach-Object { Write-Host "frame: avg $($_.avgMs) ms, max $($_.maxMs) ms, puppets $($_.puppets)" }
Write-Host "fake: $(Get-Content $fakeOut -ErrorAction SilentlyContinue)"

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
