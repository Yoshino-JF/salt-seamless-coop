# A guest joins, leaves and joins again. The second puppet must spawn without breaking the host (first real two-PC test).
param([int]$Slot = 0, [int]$Port = 27532, [int]$Rounds = 3)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$profileName = 'smoke-rejoin'

function Count-Events([string]$Event) { @(Read-Events $profileName | Where-Object { $_.event -eq $Event }).Count }

function Wait-Count([string]$Event, [int]$Count, [int]$TimeoutSec) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if ((Count-Events $Event) -ge $Count) { return $true }
        if ($game.HasExited) { return $false }
        Start-Sleep -Milliseconds 500
    }
    $false
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $profileName | Out-Null
$game = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'rejoin-host'

try {
    Assert-That (Wait-Event $profileName 'world_ready' 180 $game) 'host entered the world through autoload'
    if ($script:Failed) { throw 'host never reached the world' }
    Start-Sleep -Seconds 3

    for ($round = 1; $round -le $Rounds; $round++) {
        $fake = Start-Process -FilePath $FakeExe -ArgumentList @('--join', "127.0.0.1:$Port", '--script', 'idle', '--duration', 8, '--password', 'smoke', '--game-fingerprint', $SupportedHash, '--name', "fake$round") -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $DistDir "rejoin-fake$round.out.txt") -RedirectStandardError (Join-Path $DistDir "rejoin-fake$round.err.txt")
        Assert-That (Wait-Count 'puppet_spawned' $round 30) "round ${round}: puppet spawned"
        [void]$fake.WaitForExit(30000)
        Assert-That (Wait-Count 'puppet_removed' $round 20) "round ${round}: puppet removed after the client left"
        Assert-That ((Count-Events 'frame_exception') -eq 0) "round ${round}: no frame exception"
        if ($script:Failed) { break }
    }
    Assert-That (-not $game.HasExited) 'host game survived every round'
}
finally {
    Stop-Mod $game
}

Read-Events $profileName | Where-Object { $_.event -in 'puppet_spawned', 'frame_exception', 'status' } | ForEach-Object { Write-Host ($_ | ConvertTo-Json -Compress) }
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
