# A Steam guest that finds no room keeps looking: the host may not have opened it yet, or runs another mod version
# (the lobby search filters on the version). Up to 0.3.8 it crashed on the second search with a native heap corruption.
# Then the host opens the room and the same guest finds it, joins and gets the world (one Steam account is enough).
param([int]$Searches = 3, [int]$TimeoutSec = 60)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-steam-host'
$g = 'smoke-steam-guest'

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $g | Out-Null
# A password no other room uses, so the guest's searches come back empty until this host opens its room.
$password = 'smoke-steam-' + [Guid]::NewGuid().ToString('N')
$guest = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $g, '--join', '--transport', 'steam', '--password', $password, '--autoload', '0') 'steam-retry-guest'
$hostGame = $null
try {
    $searched = Wait-Until { (Count-Matching $g { $_.event -eq 'steam_join_retry' }) -ge $Searches } $TimeoutSec @($guest)
    Assert-That (-not $guest.HasExited) 'the guest kept running while it found no room'
    Assert-That $searched "the guest searched $Searches times ($(Count-Matching $g { $_.event -eq 'steam_join_retry' }) seen)"
    if ($script:Failed) { throw 'guest did not survive the searches' }

    $hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--transport', 'steam', '--password', $password, '--autoload', '0') 'steam-retry-host'
    Assert-That (Wait-Event $a 'world_ready' 120 $hostGame) 'the host opened its room and entered the world'
    $joined = Wait-Until { (Count-Matching $a { $_.event -eq 'peer_joined' }) -ge 1 } $TimeoutSec @($guest, $hostGame)
    Assert-That (@(Read-Events $g | Where-Object { $_.event -eq 'steam_lobby_joined' }).Count -ge 1) 'the guest found the room and joined it'
    Assert-That $joined 'the host took the guest in'
    Assert-That (-not $guest.HasExited) 'the guest is still running'
}
finally {
    Stop-Mod $guest
    Start-Sleep -Seconds 2
    if ($hostGame) { Stop-Mod $hostGame }
}
foreach ($p in @($a, $g)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
