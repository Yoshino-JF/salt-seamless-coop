# The way to play is picked in the game's title menu (phase 7A, CoopMenu), over the loopback link.
#  - "press start" leads to the page of the ways to play; alone, the game's main menu follows and no session starts;
#  - cancel in the main menu leads back; "open a room" starts the host's session; picking "alone" after that closes
#    it; "open a room" again opens it again;
#  - a guest picks "join a room", sees the local room on the join page, picks it, connects, then picks its save: it
#    opens in the host's world.
param([int]$Slot = 0, [int]$Port = 27692)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-menu-host'
$b = 'smoke-menu-guest'
$ModePage = 44
$JoinPage = 45
function MenuArgs([string]$Profile) { @('--game-dir', "`"$GameDir`"", '--menu', '--profile', $Profile, '--transport', 'loopback', '--port', $Port, '--password', 'smoke', '--smoke-input') }
function Pick([string]$Profile, [string]$What, $Procs) {
    $n = Count-Matching $Profile { $_.event -eq 'menu_pick' }
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\menu-pick.request") -Value $What -Encoding ASCII
    $done = Wait-Until { (Count-Matching $Profile { $_.event -eq 'menu_pick' }) -gt $n } 90 $Procs
    $last = @(Read-Events $Profile | Where-Object { $_.event -eq 'menu_pick' }) | Select-Object -Last 1
    Assert-That ($done -and $last.what -eq $What -and $last.ok) "$Profile picked '$What' (was at page $($last.at), goes to $($last.next))"
    Start-Sleep -Seconds 2
}
function Pages([string]$Profile, [int]$Level) { Count-Matching $Profile { $_.event -eq 'menu_level' -and [int]$_.level -eq $Level } }
function Count([string]$Profile, [string]$Event) { Count-Matching $Profile { $_.event -eq $Event } }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod (MenuArgs $a) 'menu-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'boot' 30 $hostGame) 'the host game started in menu mode'
    Pick $a 'start' $procs
    Assert-That (Wait-Until { (Pages $a $ModePage) -ge 1 } 15 $procs) 'press start leads to the page of the ways to play'
    $page = @(Read-Events $a | Where-Object { $_.event -eq 'menu_level' }) | Select-Object -Last 1
    Assert-That (@($page.items).Count -eq 3) "the page has three lines"
    Request-Shot $a 'menu-mode'
    Assert-That ((Count $a 'mode_chosen') -eq 0 -and (Count $a 'session_host_started') -eq 0) 'nothing is chosen or started yet'

    # The number page (not reachable on the test link by itself): what is typed shows, a short number is refused.
    Pick $a 'goto:46' $procs
    Pick $a 'show:4829' $procs
    Request-Shot $a 'menu-code'
    $shown = @(Read-Events $a | Where-Object { $_.event -eq 'menu_level' -and [int]$_.level -eq 46 }) | Select-Object -Last 1
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'menu_code' -and $_.shown -eq '4 8 2 9 - -' }) -ge 1 } 10 $procs) 'the number page shows the digits typed and the places left'
    Pick $a 'confirm' $procs
    Assert-That ((Count $a 'mode_chosen') -eq 0) 'a number of four digits is not taken'
    Pick $a 'back' $procs
    Pick $a 'back' $procs
    Assert-That (Wait-Until { (Pages $a $ModePage) -ge 2 } 15 $procs) 'back from the number page and the join page is the page of the ways to play'
    Start-Sleep -Seconds 2
    Assert-That (@(Read-Events $a | Where-Object { $_.event -eq 'status_cleared' -and $_.key -eq 'codehint' }).Count -ge 1) 'the line on how to set the number left the screen with its page'
    Pick $a 'solo' $procs
    Assert-That ((Count-Matching $a { $_.event -eq 'mode_chosen' -and $_.role -eq 'Solo' }) -eq 1) 'alone is chosen'
    Start-Sleep -Seconds 3
    Assert-That ((Count $a 'session_host_started') -eq 0) 'alone: no session'
    Request-Shot $a 'menu-main'

    # A new character's name typed with an input method (0.7.2): the page of the name takes Chinese text and Latin
    # text in its case, up to the game's sixteen characters.
    Pick $a 'main:0' $procs
    Start-Sleep -Seconds 2
    Pick $a 'type:5927,80a5,9c7c,41,62' $procs
    $typed = @(Read-Events $a | Where-Object { $_.event -eq 'name_typed' }) | Select-Object -Last 1
    Assert-That ($null -ne $typed -and $typed.name.EndsWith([string][char]0x5927 + [char]0x80a5 + [char]0x9c7c + 'Ab')) "the name takes what an input method types ($($typed.name))"
    Request-Shot $a 'menu-name'
    Pick $a 'goto:1' $procs
    Pick $a 'back' $procs
    Assert-That (Wait-Until { (Pages $a $ModePage) -ge 3 } 15 $procs) 'cancel in the main menu leads back to the page'
    Pick $a 'host' $procs
    Assert-That (Wait-Until { (Count $a 'session_host_started') -ge 1 } 15 $procs) 'open a room: the host session starts at the title'

    Pick $a 'back' $procs
    Pick $a 'solo' $procs
    Assert-That ((Count-Matching $a { $_.event -eq 'session_closed_for_menu' -and $_.host }) -eq 1) 'picking alone closes the room'
    Start-Sleep -Seconds 3
    Assert-That ((Count $a 'session_host_started') -eq 1) 'and no room opens by itself'

    Pick $a 'back' $procs
    Pick $a 'host' $procs
    Assert-That (Wait-Until { (Count $a 'session_host_started') -ge 2 } 15 $procs) 'open a room again: it opens again'
    # The guest picks the room while the host is still at its title: it holds no host world yet, so its main menu
    # opens no save (the save would start alone in its own world) and the screen says why.
    $guestGame = Start-Mod (MenuArgs $b) 'menu-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'boot' 30 $guestGame) 'the guest game started in menu mode'
    Pick $b 'start' $procs
    Pick $b 'join' $procs
    Assert-That (Wait-Until { (Pages $b $JoinPage) -ge 1 } 15 $procs) 'join a room leads to the join page'
    $entries = @(Read-Events $b | Where-Object { $_.event -eq 'menu_entries' }) | Select-Object -Last 1
    Write-Host "join page: $(@($entries.entries) -join ' | ')"
    Assert-That (@($entries.entries).Count -eq 1 -and @($entries.entries)[0] -like 'Loopback*') 'on the test link the page offers the local room'
    Request-Shot $b 'menu-join'
    Assert-That ((Count $b 'session_client_started') -eq 0) 'the guest has not connected before picking a room'
    Pick $b 'entry:0' $procs
    Start-Sleep -Seconds 4
    Pick $b 'main:1' $procs
    Assert-That ((Count $b 'menu_load_held') -eq 1) 'load game does nothing while the guest holds no host world'
    Pick $b 'main:0' $procs
    Assert-That ((Count $b 'menu_load_held') -eq 2) 'nor does new game'
    Request-Shot $b 'menu-held'
    Start-Sleep -Seconds 3
    Assert-That ((Count $b 'world_ready') -eq 0 -and (Count $b 'autoload_requested') -eq 0) 'the guest did not start alone in its own world'

    Pick $a "slot:$Slot" $procs
    Assert-That (Wait-Event $a 'world_ready' 120 $hostGame) 'the host picked its save and is in the world'
    if ($script:Failed) { throw 'host not ready' }
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'session_welcomed' -and $_.world }) -ge 1 } 40 $procs) 'the guest connected to the host by itself once the host was in its world'
    Start-Sleep -Seconds 2
    Request-Shot $b 'menu-connected'
    Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'status_cleared' -and $_.key -eq 'loadheld' }).Count -ge 1) 'the line about not being connected left the screen once the guest was connected'
    Pick $b "load:$Slot" $procs
    Assert-That (Wait-Until { (Count $b 'world_applied') -ge 1 } 120 $procs) "the guest's save opened in the host world"
    Assert-That (Wait-Until { (Count $a 'puppet_spawned') -ge 1 } 30 $procs) 'the host sees the guest'
    Start-Sleep -Seconds 8
    # The guest opened its save by hand. It goes back to its title by itself (to pick another save): it is connected
    # again and left at the title, not put into the same save again.
    Set-Content -Path (Join-Path $ModRoot "profiles\$b\logs\quit-title.request") -Value '' -Encoding ASCII
    Start-Sleep -Seconds 15
    Pick $b 'type:41' $procs
    Write-Host 'the guest is back at its title (a title request was answered)'
    Start-Sleep -Seconds 10
    Assert-That ((Count $b 'autoload_pressed_start') -eq 0 -and (Count $b 'world_applied') -eq 1) 'and is left at the title to pick a save: the one it opened by hand is not opened again by itself'
    Request-Shot $b 'menu-back-at-title'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
    $ev = @(Read-Events $who)
    $end = @($ev | Where-Object { $_.event -eq 'game_exited' }) | Select-Object -First 1
    Assert-That (@($ev | Where-Object { $_.event -eq 'unhandled_exception' -and $_.description -notmatch 'ContentManager' }).Count -eq 0) "$who had no crash while it ran"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
