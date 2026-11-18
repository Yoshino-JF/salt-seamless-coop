# Joining and starting (design 5.1, phase 6A).
#  overlay    what the mod tells the player is drawn on the game's picture, not only in the window title: at the title
#             screen a connected guest reads that it should pick a character; in the world a refusal stays for seconds.
#  menu-pick  the launcher names no save slot: the guest connects, waits at the title, and only then picks its save (as
#             in the game's menu); the save opens in the host's world.
#  new-char   a connected guest makes a new character: it goes back to the title by itself and opens in the host's
#             world beside the host; its save keeps its own untouched new world.
#  midfight   the host and a first (fake) guest are in a boss fight when the real guest starts: it is told to wait,
#             joins by itself once the boss falls, and never was part of the fight.
#  midfight-title  the real guest is connected and waits at the title when the fight starts; picking its save during
#             the fight is held back; it enters once the boss falls.
param([ValidateSet('overlay', 'menu-pick', 'new-char', 'midfight', 'midfight-title')][string]$Scenario = 'overlay', [int]$Slot = 0, [int]$Port = 27596)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-join-host'
$b = 'smoke-join-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Drawn([string]$Profile, [string]$Text) { @(Read-Events $Profile | Where-Object { $_.event -eq 'status_drawn' -and $_.text -eq $Text }) }
function HostArgs([string[]]$Extra) { @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $Extra }
function GuestArgs([string[]]$Extra) { @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--smoke-input') + $Extra }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod (HostArgs @()) "join-$Scenario-host"
$guestGame = $null
$fake = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }

    if ($Scenario -eq 'menu-pick') {
        $guestGame = Start-Mod (GuestArgs @('--smoke-pick-slot', $Slot, '--smoke-pick-after', '8')) "join-$Scenario-guest"
        $procs = @($hostGame, $guestGame)
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'session_welcomed' }) -ge 1 } 60 $procs) 'the guest connected at the title'
        Start-Sleep -Seconds 5
        Assert-That ((Count-Matching $b { $_.event -eq 'world_applied' }) -eq 0) 'it waits at the title until a save is picked'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_applied' }) -ge 1 } 60 $procs) "the picked save opened in the host's world"
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'puppet_spawned' }) -ge 1 } 30 $procs) 'the host sees the guest'
        Assert-That ((Count-Matching $b { $_.event -in @('joined_without_host_world', 'save_mode_mismatch', 'save_challenge_mode') }) -eq 0) 'the guest stayed in the session'
    }
    if ($Scenario -eq 'new-char') {
        $guestGame = Start-Mod (GuestArgs @('--smoke-new-character')) "join-$Scenario-guest"
        $procs = @($hostGame, $guestGame)
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_new_character' }) -ge 1 } 90 $procs) 'the guest made a new character'
        $newSlot = [int](Last $b 'smoke_new_character').slot
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'new_character_back_to_title' }) -ge 1 } 30 $procs) 'it went back to the title by itself'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_applied' }) -ge 1 } 60 $procs) "the new character opened in the host's world"
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'puppet_spawned' }) -ge 1 } 30 $procs) 'the host sees it'
        Assert-That ((Count-Matching $b { $_.event -in @('joined_without_host_world', 'save_mode_mismatch') }) -eq 0) 'it was never put out of the session'
        Start-Sleep -Seconds 3
        $n = Count-Matching $b { $_.event -eq 'guest_save' }
        Request $b 'guest-save'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'guest_save' }) -gt $n } 20 $procs) 'the guest saved'
        $save = Last $b 'guest_save'
        Assert-That ($save.savedFingerprint -eq $save.homeFingerprint) 'the save keeps its own world'
        $joined = @(Read-Events $b | Where-Object { $_.event -eq 'world_fingerprint' }) | Select-Object -Last 1
        Stop-Mod $guestGame
        Start-Sleep -Seconds 2
        # Alone, the same slot: the new character's own new world, as it was.
        $known = Count-Matching $b { $_.event -eq 'world_fingerprint' }
        $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--autoload', $newSlot, '--smoke-input') "join-$Scenario-solo"
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_fingerprint' }) -gt $known } 180 @($guestGame)) "the new character's save (slot $newSlot) opens alone"
        $alone = @(Read-Events $b | Where-Object { $_.event -eq 'world_fingerprint' }) | Select-Object -Last 1
        Write-Host "new character's world: $($joined.flags) flags when it joined, $($alone.flags) alone afterwards"
        Assert-That ($alone.fingerprint -eq $joined.fingerprint -and [int]$alone.flags -eq [int]$joined.flags) "its own world is untouched by the host's"
    }
    if ($Scenario -in @('midfight', 'midfight-title')) {
        $fake = Start-Process -FilePath $FakeExe -ArgumentList @('--join', "127.0.0.1:$Port", '--script', 'follow', '--x', -300, '--duration', 300, '--password', 'smoke', '--game-fingerprint', $SupportedHash, '--name', 'first') -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $DistDir 'join-first.out.txt') -RedirectStandardError (Join-Path $DistDir 'join-first.err.txt')
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'puppet_spawned' }) -ge 1 } 20 @($hostGame)) 'a first (fake) guest is online'
        if ($Scenario -eq 'midfight-title') {
            # Connected at the title before the fight; it picks its save 25 s later, in the middle of the fight.
            $guestGame = Start-Mod (GuestArgs @('--smoke-pick-slot', $Slot, '--smoke-pick-after', '25')) "join-$Scenario-guest"
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'session_welcomed' }) -ge 1 } 60 @($hostGame, $guestGame)) 'the real guest connected at the title'
        }
        Request $a 'dev-near' 'Boss'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 20 @($hostGame)) 'the host started a boss fight'
        $tough = Last $a 'boss_toughness'
        if ($Scenario -eq 'midfight') {
            $guestGame = Start-Mod (GuestArgs @('--autoload', $Slot)) "join-$Scenario-guest"
            $procs = @($hostGame, $guestGame)
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'session_rejected' -and $_.reason -eq 'BossFightInProgress' }) -ge 2 } 60 $procs) 'the real guest is told to wait for the fight, and keeps asking'
        }
        else {
            $procs = @($hostGame, $guestGame)
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'autoload_requested' }) -ge 1 } 40 $procs) 'the real guest picked its save during the fight'
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'load_held' }) -ge 1 } 10 $procs) 'opening it is held back'
        }
        Start-Sleep -Seconds 6
        Assert-That ((Count-Matching $b { $_.event -eq 'world_applied' }) -eq 0) 'it did not enter the world during the fight'
        Request $a 'kill-boss'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) -ge 1 } 20 $procs) 'the boss fell'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_applied' }) -ge 1 } 90 $procs) 'the real guest entered once the fight was over'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'puppet_spawned' }) -ge 2 } 30 $procs) 'the host sees it'
        Start-Sleep -Seconds 3
        Assert-That ([int]$tough.players -eq 2) "the fight was the host's and the first guest's ($($tough.players) players)"
        Assert-That ((Count-Matching $b { $_.event -in @('boss_pulled_in', 'boss_player_died', 'boss_revived') }) -eq 0) 'the real guest was never part of the fight'
    }
    if ($Scenario -eq 'overlay') {
        # At the title: connected, no character picked yet.
        $guestGame = Start-Mod (GuestArgs @()) "join-$Scenario-guest-title"
        $procs = @($hostGame, $guestGame)
        # "Connected to the host, pick a character" (the script stays ASCII: Windows PowerShell reads it in the ANSI code page).
        $pick = (-join [char[]](0x5DF2,0x8FDE,0x63A5,0x623F,0x4E3B,0xFF0C,0x8BF7,0x9009,0x62E9,0x89D2,0x8272))
        Assert-That (Wait-Until { @(Drawn $b $pick).Count -ge 1 } 60 $procs) "at the title the guest's screen tells it to pick a character"
        Request-Shot $b 'join-overlay-title'
        Assert-That ((Count-Matching $b { $_.event -eq 'status_draw_failed' }) -eq 0) 'drawing it did not fail'
        Stop-Mod $guestGame
        Start-Sleep -Seconds 2

        # In the world: a refusal is on the screen for seconds, then goes.
        $guestGame = Start-Mod (GuestArgs @('--autoload', $Slot, '--smoke-teleport-to-host')) "join-$Scenario-guest"
        $procs = @($hostGame, $guestGame)
        $ready = Count-Matching $b { $_.event -eq 'world_ready' }
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_teleported' }) -ge 1 } 180 $procs) 'guest entered the host world'
        Start-Sleep -Seconds 2
        # "No local second player in a session".
        $no = (-join [char[]](0x8054,0x673A,0x4E2D,0x4E0D,0x80FD,0x52A0,0x5165,0x672C,0x5730,0x7B2C,0x4E8C,0x540D,0x73A9,0x5BB6))
        Request $b 'hire-local'
        Assert-That (Wait-Until { @(Drawn $b $no).Count -ge 1 } 10 $procs) "in the world the guest's screen shows the refusal"
        $at = [double]@(Drawn $b $no)[0].t
        Request-Shot $b 'join-overlay-world'
        Assert-That (Wait-Until { @(Read-Events $b | Where-Object { $_.event -eq 'status_cleared' -and $_.text -eq $no }).Count -ge 1 } 15 $procs) 'and goes after a few seconds'
        $gone = [double](@(Read-Events $b | Where-Object { $_.event -eq 'status_cleared' -and $_.text -eq $no })[0].t)
        Write-Host "shown for $([math]::Round($gone - $at, 1)) s"
        # By the game's own clock: reading the log three seconds later raced the four seconds it stays.
        Assert-That (($gone - $at) -ge 3) 'it stayed on the screen for at least three seconds'
        # The log is in order: nothing of kind "state" may be drawn after the guest's last entry into the world.
        $ev = @(Read-Events $b)
        $in = -1; for ($i = 0; $i -lt $ev.Count; $i++) { if ($ev[$i].event -eq 'world_ready') { $in = $i } }
        $states = @($ev | Select-Object -Skip ($in + 1) | Where-Object { $_.event -eq 'status_drawn' -and $_.kind -eq 'state' })
        Assert-That ($in -ge 0 -and $states.Count -eq 0) "the title state is not drawn in the world ($($states.Count))"
    }
}
finally {
    if ($fake -and -not $fake.HasExited) { $fake.Kill() }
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
