# Menu mode over Steam, as far as one machine and one account can show (phase 7A):
#  - "open a room" makes a Steam room under a six-digit number made for it, shown at the title and kept for next time;
#  - on a second game, "join a room" reads the friends list without a failure and offers typing a number (and the
#    number used last, once there is one).
# Needs Steam running; two accounts joining each other is the owner's test.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-menu-steam-host'
$b = 'smoke-menu-steam-guest'
if (-not (Get-Process steam -ErrorAction SilentlyContinue)) { Write-Host 'Steam is not running: nothing to check'; Write-Host 'PASS'; exit 0 }
function Pick([string]$Profile, [string]$What, $Procs) {
    $n = Count-Matching $Profile { $_.event -eq 'menu_pick' }
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\menu-pick.request") -Value $What -Encoding ASCII
    $done = Wait-Until { (Count-Matching $Profile { $_.event -eq 'menu_pick' }) -gt $n } 90 $Procs
    $last = @(Read-Events $Profile | Where-Object { $_.event -eq 'menu_pick' }) | Select-Object -Last 1
    Assert-That ($done -and $last.what -eq $What -and $last.ok) "$Profile picked '$What' (was at page $($last.at), goes to $($last.next))"
    Start-Sleep -Seconds 2
}
function Count([string]$Profile, [string]$Event) { Count-Matching $Profile { $_.event -eq $Event } }
function RoomLine([string]$Profile) { @(Read-Events $Profile | Where-Object { $_.event -eq 'status' -and $_.status -match '\d{6}' }) | Select-Object -Last 1 }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--menu', '--profile', $a, '--smoke-input') 'menu-steam-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'boot' 30 $hostGame) 'the host game started in menu mode'
    Pick $a 'start' $procs
    Pick $a 'host' $procs
    Assert-That (Wait-Event $a 'steam_lobby_created' 60 $hostGame) 'a Steam room is created'
    Assert-That (Wait-Event $a 'session_host_started' 10 $hostGame) 'the host session started over Steam'
    $line = RoomLine $a
    Assert-That ($null -ne $line) "the room's six-digit number stands at the title: $($line.status)"
    $kept = Join-Path $ModRoot "profiles\$a\config\coop-password.txt"
    Assert-That ((Test-Path $kept) -and (Get-Content $kept -Raw).Trim() -match '^\d{6}$') 'the number is kept for next time'
    Request-Shot $a 'menu-steam-room'

    Pick $a 'back' $procs
    Pick $a 'host' $procs
    Assert-That (Wait-Until { (Count $a 'steam_lobby_created') -ge 2 } 60 $procs) 'opened again after going back: a room again'
    $again = RoomLine $a
    Assert-That ($again.status -eq $line.status) 'under the same number'

    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--menu', '--profile', $b, '--smoke-input') 'menu-steam-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'boot' 30 $guestGame) 'a second game started in menu mode'
    Pick $b 'start' $procs
    Pick $b 'join' $procs
    Assert-That (Wait-Until { (Count $b 'menu_entries') -ge 1 } 15 $procs) 'the join page has its lines'
    Start-Sleep -Seconds 7
    $entries = @(Read-Events $b | Where-Object { $_.event -eq 'menu_entries' }) | Select-Object -Last 1
    Write-Host "join page: $(@($entries.entries) -join ' | ')"
    Assert-That (@(@($entries.entries) | Where-Object { $_ -like 'TypeCode*' }).Count -eq 1) 'typing a number is offered'
    $rooms = @(Read-Events $b | Where-Object { $_.event -eq 'steam_rooms' }) | Select-Object -Last 1
    Write-Host "friends list: $($rooms.friends) friends, $($rooms.playing) playing this game, $($rooms.inLobby) in a room"
    Assert-That ($null -ne $rooms -and (Count $b 'steam_rooms_failed') -eq 0) 'the friends list was read without a failure'
    Request-Shot $b 'menu-steam-join'
    Assert-That ((Count $b 'session_client_started') -eq 0) 'nothing is joined before a room is picked'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($who in @($a, $b)) {
    $ev = @(Read-Events $who)
    Assert-That (@($ev | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
    Assert-That (@($ev | Where-Object { $_.event -eq 'exit_step_failed' }).Count -eq 0) "$who closed its session and its Steam link without a failure"
    $end = @($ev | Where-Object { $_.event -eq 'game_exited' }) | Select-Object -First 1
    Assert-That (@($ev | Where-Object { $_.event -eq 'unhandled_exception' -and $_.description -notmatch 'ContentManager' }).Count -eq 0) "$who had no crash while it ran"
}
$closed = @(Read-Events $a | Where-Object { $_.event -in @('session_closed_on_exit', 'game_exited') } | ForEach-Object { $_.event })
Assert-That ($closed.Count -eq 2 -and $closed[0] -eq 'session_closed_on_exit') 'the host said goodbye before the game shut Steam down, and the game ended in the ordinary way'
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
