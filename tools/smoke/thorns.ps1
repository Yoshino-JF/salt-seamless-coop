# A guest's thorns (recon C2): a guest wearing the coat whose wearer hurts whoever strikes it stands still while the
# host's monster strikes it. The game takes the health from the guest's mirror, which never loses health by itself; the
# guest tells the host, and the host's monster loses it.
param([string]$Spawn = 'soldier', [int]$Slot = 0, [int]$Port = 27640, [int]$DurationSec = 90)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-thorns-host'
$b = 'smoke-thorns-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-spawn', $Spawn, '--smoke-sturdy') "thorns-host"
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "thorns-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Request $b 'ring-wear' '41'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_ring' }) -ge 1 } 10 $procs) 'the guest was asked to wear the ring'
    $ring = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_ring' }) | Select-Object -Last 1
    Assert-That ($ring.worn) "the guest wears thorns ($($ring.ring)$($ring.armour))"
    Assert-That (Wait-Event $a 'smoke_spawned' 90 $hostGame) 'host spawned the test monster'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'thorns_applied' }) -ge 2 } $DurationSec $procs) "the host's monster lost health to the guest's thorns, twice"
    $struck = Count-Matching $b { $_.event -eq 'local_player_damaged' }
    $sent = @(Read-Events $b | Where-Object { $_.event -eq 'thorns_sent' })
    $applied = @(Read-Events $a | Where-Object { $_.event -eq 'thorns_applied' })
    Write-Host "guest struck $struck time(s); thorns sent $($sent.Count) ($(@($sent | ForEach-Object { '{0:N1}' -f [double]$_.amount }) -join ', ')); on the host: $(@($applied | ForEach-Object { '{0:N1}->{1:N1}' -f [double]$_.hpBefore, [double]$_.hpAfter }) -join ', ')"
    Assert-That ($sent.Count -ge 2) 'the guest told the host of its thorns'
    Assert-That (@($applied | Where-Object { [double]$_.hpAfter -lt [double]$_.hpBefore }).Count -ge 2) 'each took health off the monster'
    Assert-That ((Count-Matching $a { $_.event -eq 'hit_rejected' }) -eq 0) 'the host refused nothing'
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
