# A guest joins a host who has just come off the opening's ship (a player's report, 0.8.2: "new save, the guest was
# put under the ground when it connected; it came in after I had beaten the ship's boss").
# The host plays a new character, leaves the ship and is washed ashore; only then the guest makes its own new character.
#  standing  the host stands on the beach, its words long over;
#  lying     the guest's character is made the moment the host's words begin, so it comes in while the host is still
#            on the ship or lying on the beach.
#  jumping   the host jumps on the spot while the guest comes in, six times over (it goes back to the title and opens
#            its save again). A guest was put where the host's figure was drawn, and that figure ran ahead of the
#            host by its speed: under the ground whenever the host was coming down.
# In every case the guest must end on its feet on the beach's ground beside the host, not inside it.
param([ValidateSet('standing', 'lying', 'jumping')][string]$Scenario = 'standing', [int]$Port = 27693)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-beach-host'
$b = 'smoke-beach-guest'
$BeachAbove = 14000
$Solid = @(1, 4)
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Wallet([string]$Profile) {
    $n = Count-Matching $Profile { $_.event -eq 'wallet' }
    Request $Profile 'wallet'
    [void](Wait-Until { (Count-Matching $Profile { $_.event -eq 'wallet' }) -gt $n } 5 $procs)
    @(Read-Events $Profile | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
}
function Show([string]$Label, $w) {
    Write-Host ("{0,-16} ({1},{2}) hp {3} state {4} anim {5} feet {6} body {7} ground {8}" -f $Label, [int]$w.x, [int]$w.y, [int]$w.hp, $w.state, $w.anim, $w.feet, $w.body, [int]$w.ground)
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'beach-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'the host entered the world with a new character'
    if ($script:Failed) { throw 'host not ready' }
    Start-Sleep -Seconds 3
    Request $a 'stand'
    if ($Scenario -eq 'lying') {
        # The guest waits at the title, connected, as a player does while the host is on the ship.
        $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--smoke-input') 'beach-guest'
        $procs = @($hostGame, $guestGame)
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'session_welcomed' }) -ge 1 } 90 $procs) 'the guest connected at the title'
        Start-Sleep -Seconds 4
    }
    Request $a 'dev-key' 'F10'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'ashore_alone' }) -ge 1 } 40 $procs) 'the host left the ship and is washed ashore'
    if ($Scenario -eq 'lying') {
        Request $b 'new-character'
    }
    else {
        Assert-That (Wait-Until { [double](Wallet $a).y -gt $BeachAbove } 40 $procs) 'the host is on the beach'
        Start-Sleep -Seconds 25
        $stood = Wallet $a
        Show 'host standing' $stood
        if ($Scenario -eq 'jumping') {
            Request $a 'jump-on'
            Start-Sleep -Seconds 2
            $air = 0
            1..8 | ForEach-Object { if ([int](Wallet $a).state -ne 0) { $air++ }; Start-Sleep -Milliseconds 150 }
            Assert-That ($air -ge 2) "the host is jumping (in the air in $air of 8 looks)"
        }
        $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'beach-guest'
        $procs = @($hostGame, $guestGame)
    }
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_applied' }) -ge 1 } 150 $procs) 'the guest came into the host world'
    if ($script:Failed) { throw 'guest not in' }
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'joined_host' }) -ge 1 } 30 $procs) 'the guest was put beside the host'
    # It stays where it was put (the test's own walking about would take it off).
    Request $b 'stand'
    $j = @(Read-Events $b | Where-Object { $_.event -eq 'joined_host' }) | Select-Object -Last 1
    Write-Host ("joined_host      guest ({0},{1}) host ({2},{3})" -f [int]$j.x, [int]$j.y, [int]$j.hostX, [int]$j.hostY)
    Start-Sleep -Seconds 2
    Show 'guest at 2 s' (Wallet $b)
    if ($Scenario -eq 'jumping') {
        $slot = [int](@(Read-Events $b | Where-Object { $_.event -eq 'new_character_made' }) | Select-Object -Last 1).slot
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'new_character_joined' }) -ge 1 } 30 $procs) 'the new character is in'
        for ($i = 2; $i -le 6; $i++) {
            Start-Sleep -Seconds 3
            Request $b 'quit-title'
            [void](Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_quit_title' }) -ge ($i - 1) } 15 $procs)
            Start-Sleep -Seconds 6
            Request $b 'title-load' "$slot"
            Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'joined_host' }) -ge $i } 60 $procs) "the guest came in again ($i)"
            if ($script:Failed) { throw 'guest did not come in again' }
        }
        Start-Sleep -Seconds 2
        $floor = [double]$stood.y
        $entries = @(Read-Events $b | Where-Object { $_.event -eq 'joined_host' })
        $entries | ForEach-Object { Write-Host ("joined_host      guest ({0},{1}) {2} px below the floor" -f [int]$_.x, [int]$_.y, [int]([double]$_.y - $floor)) }
        $deepest = ($entries | ForEach-Object { [double]$_.y - $floor } | Measure-Object -Maximum).Maximum
        Assert-That ($entries.Count -ge 6 -and $deepest -le 4) "the guest was never put below the floor the host jumps on ($($entries.Count) entries, deepest $([int]$deepest) px)"
        Request $a 'jump-off'
    }
    # Long enough for the host's words to end and both to be on their feet.
    Start-Sleep -Seconds 40
    $h = Wallet $a; $g = Wallet $b
    Show 'host' $h; Show 'guest' $g
    Request-Shot $a "beach-$Scenario-host"
    Request-Shot $b "beach-$Scenario-guest"
    Assert-That ([double]$h.y -gt $BeachAbove -and [double]$g.y -gt $BeachAbove) 'host and guest are both on the beach'
    Assert-That ($Solid -notcontains [int]$g.body) "the guest's body is not inside the ground (cell $($g.body))"
    Assert-That ($Solid -notcontains [int]$h.body) "the host's body is not inside the ground (cell $($h.body))"
    Assert-That ([Math]::Abs([double]$g.y - [double]$h.y) -lt 120) "the guest stands at the host's height (guest $([int]$g.y), host $([int]$h.y))"
    Assert-That ([Math]::Abs([double]$g.x - [double]$h.x) -lt 600) 'they stand together'
    Assert-That ([double]$g.hp -gt 0 -and [double]$h.hp -gt 0) 'both are alive'
    # The guest can walk: buried, it would not move.
    Request $b 'walk' 'right 2'
    Start-Sleep -Seconds 4
    $g2 = Wallet $b
    Show 'guest walked' $g2
    Assert-That ([Math]::Abs([double]$g2.x - [double]$g.x) -gt 60) "the guest can walk ($([int]$g.x) -> $([int]$g2.x))"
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
