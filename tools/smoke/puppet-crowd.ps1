# Task 8 step 5: a real host with three fake clients is a full room; a fifth player must be refused.
param([int]$DurationSec = 300, [int]$Slot = 0, [int]$Port = 27532)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$profileName = 'smoke-crowd'

Reset-Profile $profileName | Out-Null
$game = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'crowd-host'

function Start-Fake([string]$Name, [int]$Seconds, [string]$Password = 'smoke') {
    Start-Process -FilePath $FakeExe -ArgumentList @('--join', "127.0.0.1:$Port", '--script', 'circle', '--duration', $Seconds, '--password', $Password, '--game-fingerprint', $SupportedHash, '--name', $Name, '--delay-ms', 75, '--jitter-ms', 5, '--loss', 0.02) -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $DistDir "crowd-$Name.out.txt") -RedirectStandardError (Join-Path $DistDir "crowd-$Name.err.txt")
}

$fakes = @()
try {
    Assert-That (Wait-Event $profileName 'world_ready' 180 $game) 'host entered the world'
    if ($script:Failed) { throw 'host never reached the world' }

    $early = Start-Fake 'wrongpw' 5 'nope'
    [void]$early.WaitForExit(15000)

    $fakes = 'a', 'b', 'c' | ForEach-Object { Start-Fake $_ $DurationSec }
    Start-Sleep -Seconds 15
    $spawned = @(Read-Events $profileName | Where-Object { $_.event -eq 'puppet_spawned' }).Count
    Assert-That ($spawned -eq 3) "three puppets spawned ($spawned)"
    Request-Shot $profileName 'crowd-full'

    $fifth = Start-Fake 'fifth' 5
    [void]$fifth.WaitForExit(15000)
    Assert-That ((Get-Content (Join-Path $DistDir 'crowd-fifth.out.txt')) -match '"rejected":"RoomFull"') 'fifth player refused with RoomFull'
    Assert-That ((Get-Content (Join-Path $DistDir 'crowd-wrongpw.out.txt')) -match '"rejected":"WrongPassword"') 'wrong password refused'

    $fakes | ForEach-Object { [void]$_.WaitForExit(($DurationSec + 30) * 1000) }
    Start-Sleep -Seconds 3
    Assert-That (-not $game.HasExited) 'host survived the run'
}
finally {
    $fakes | Where-Object { -not $_.HasExited } | ForEach-Object { $_.Kill() }
    Stop-Mod $game
}

$events = Read-Events $profileName
Assert-That (@($events | Where-Object { $_.event -eq 'puppet_removed' }).Count -eq 3) 'all puppets removed afterwards'
Assert-That (@($events | Where-Object { $_.event -eq 'puppet_lost' -or $_.event -eq 'tether_blocked' }).Count -eq 0) 'no lost puppets or tether attempts'
$solo = @($events | Where-Object { $_.event -eq 'frame_stats' -and $_.puppets -eq 0 } | Select-Object -Last 1)
$full = @($events | Where-Object { $_.event -eq 'frame_stats' -and $_.puppets -eq 3 })
if ($solo) { Write-Host "frame with 0 puppets: avg $($solo[0].avgMs) ms, max $($solo[0].maxMs) ms" }
if ($full.Count) {
    $avg = ($full | Measure-Object avgMs -Average).Average
    $max = ($full | Measure-Object maxMs -Maximum).Maximum
    Write-Host "frame with 3 puppets: avg $([math]::Round($avg, 2)) ms, worst $max ms over $($full.Count) windows"
}
'a', 'b', 'c' | ForEach-Object { Write-Host "$_`: $(Get-Content (Join-Path $DistDir "crowd-$_.out.txt"))" }

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
