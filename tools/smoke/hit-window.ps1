# A guest's blow that reaches the host inside a monster's hit window is kept until the window is over (HitBridge).
# In the three seconds of flashing after a boss falls the game runs at a tenth of its speed and so does the window:
# the blow must still land (full tier 2026-11-16, boss-tour gasbag: a blow on a minion was dropped after 0.4 real
# seconds and the kill the guest had shown was undone).
# The guest reports two blows of its own 0.15 s apart while the host flashes: both land on the host, none is dropped.
param([string]$Spawn = 'soldier', [int]$Slot = 0, [int]$Port = 27602)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-window-host'
$b = 'smoke-window-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-spawn', $Spawn, '--smoke-sturdy') "window-host"
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "window-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $a 'smoke_spawned' 90 $hostGame) 'host spawned the test monster'
    Start-Sleep -Seconds 3
    Request $a 'boss-flash'
    Assert-That (Wait-Event $a 'smoke_boss_flash' 10 $hostGame) 'the host flashes as after a boss'
    Request $b 'fake-blow' '0'
    Start-Sleep -Milliseconds 150
    Request $b 'fake-blow' '0'
    Start-Sleep -Seconds 5
    $sent = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_fake_blow' }).Count
    $applied = @(Read-Events $a | Where-Object { $_.event -eq 'hit_applied' }).Count
    $deferred = @(Read-Events $a | Where-Object { $_.event -eq 'hit_deferred' }).Count
    $dropped = @(Read-Events $a | Where-Object { $_.event -eq 'hit_dropped' })
    Write-Host "guest blows: $sent; on the host applied $applied, kept through the window $deferred, dropped $($dropped.Count) $(@($dropped | ForEach-Object { $_.reason }) -join ',')"
    Assert-That ($sent -eq 2) 'the guest reported two blows'
    Assert-That ($deferred -ge 1) 'the second blow reached the host inside the hit window'
    Assert-That ($applied -eq 2 -and $dropped.Count -eq 0) 'both blows landed on the host, none was dropped'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
