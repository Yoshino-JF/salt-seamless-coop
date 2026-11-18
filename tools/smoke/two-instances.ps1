# Task 9: two real game instances on one machine see each other under 150 ms round trip and 2% loss.
param([int]$DurationSec = 300, [int]$HostSlot = 0, [int]$GuestSlot = 0, [int]$Port = 27533)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-host'
$b = 'smoke-guest'

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$impair = @('--delay-ms', 75, '--jitter-ms', 5, '--loss', 0.02)
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $HostSlot, '--smoke-input') + $impair) 'two-host'
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host never reached the world' }

    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $GuestSlot, '--smoke-input') + $impair) 'two-guest'
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $a 'puppet_spawned' 60 $hostGame) 'host sees the guest'
    Assert-That (Wait-Event $b 'puppet_spawned' 60 $guestGame) 'guest sees the host'

    Start-Sleep -Seconds 10
    Request-Shot $a 'two-host-view'
    Request-Shot $b 'two-guest-view'

    Start-Sleep -Seconds ([Math]::Max(0, $DurationSec - 10))
    Request-Shot $a 'two-host-end'
    Request-Shot $b 'two-guest-end'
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
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    $applied = @($set.Events | Where-Object { $_.event -eq 'puppet_state_applied' })
    Assert-That ($applied.Count -ge [int]($DurationSec / 6)) "$($set.Name) kept applying remote state ($($applied.Count) samples)"
    $seqs = @($applied | ForEach-Object { [int]$_.seq })
    if ($seqs.Count -gt 1) {
        $steps = for ($i = 1; $i -lt $seqs.Count; $i++) { $seqs[$i] - $seqs[$i - 1] }
        # Five-second log interval at 30 states per second is about 150 sequence numbers; below 130 means the pacer is slipping.
        $ok = @($steps | Where-Object { $_ -lt 130 }).Count -eq 0
        Assert-That $ok "$($set.Name) remote state kept flowing at close to 30 Hz (smallest step $(($steps | Measure-Object -Minimum).Minimum))"
    }
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'tether_blocked' }).Count -eq 0) "$($set.Name) no tether attempts"
    $frames = @($set.Events | Where-Object { $_.event -eq 'frame_stats' -and $_.puppets -eq 1 })
    if ($frames.Count) {
        Write-Host "$($set.Name) frames: avg $([math]::Round(($frames | Measure-Object avgMs -Average).Average, 2)) ms, worst $(($frames | Measure-Object maxMs -Maximum).Maximum) ms"
    }
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

$summary = @{
    durationSec = $DurationSec
    delayMs = 75; lossRate = 0.02
    hostSamples = @($hostEvents | Where-Object { $_.event -eq 'puppet_state_applied' }).Count
    guestSamples = @($guestEvents | Where-Object { $_.event -eq 'puppet_state_applied' }).Count
    passed = -not $script:Failed
}
$summary | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $DistDir 'two-instances.json')

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
