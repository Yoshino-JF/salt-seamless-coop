# Local game pair, fresh isolated profiles. The host beats the ship boss before the guest creates a character.
param([int]$Port = 27743, [switch]$Trio)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$key = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$a = "smoke-coop-$key-a"
$b = "smoke-coop-$key-b"
$c = "smoke-coop-$key-c"
$profiles = @($a,$b)
if ($Trio) { $profiles += $c }
$procs = @()
$before = Get-TreeHash $OriginalDir
Write-Host "Profiles $a $b"
foreach ($profileName in $profiles) {
    if (Test-Path (Join-Path $ModRoot "profiles\$profileName")) { throw 'Profile already exists' }
    Reset-Profile $profileName | Out-Null
}
function Request($who, $action, [string]$value = '') {
    Set-Content -LiteralPath (Join-Path $ModRoot "profiles\$who\logs\$action.request") -Value $value -Encoding ASCII
}
function Events($who, $kind) { Read-Events $who | Where-Object { $_.event -eq $kind } }
function AwaitEvent($who, $kind, $number = 1, $timeout = 35) {
    if (!(Wait-Until { @(Events $who $kind).Count -ge $number } $timeout $procs)) { throw "$who missing $kind #$number" }
    Write-Host "$who $kind #$number"
}
function Wallet($who) {
    $n = @(Events $who 'wallet').Count
    Request $who 'wallet'
    if (!(Wait-Until { @(Events $who 'wallet').Count -gt $n } 6 $procs)) { throw "$who no wallet" }
    Events $who 'wallet' | Select-Object -Last 1
}
$game = @('--game-dir', ('"' + $GameDir + '"'), '--password', 'smoke', '--smoke-input', '--smoke-new-character',
          '--delay-ms', 60, '--jitter-ms', 120, '--loss', 0.25)
try {
    $procs += Start-Mod ($game + @('--profile', $a, '--host', '--port', $Port)) $a
    AwaitEvent $a 'world_ready' 1 110
    Request $a 'stand'
    Request $a 'boss-list'
    AwaitEvent $a 'boss_arena'
    $ar = Events $a 'boss_arena' | Where-Object { @($_.monsters) -contains 'leviathan' } | Select-Object -First 1
    if (!$ar) { throw 'Missing ship arena' }
    $w = Wallet $a
    Request $a 'hop' ("{0},{1},900" -f [int]($ar.x - $w.x), [int]($ar.y - $w.y - 40))
    # No co-op boss session exists until a guest has joined.
    if (!(Wait-Until { @(Events $a 'arena_chars' | Where-Object { $_.arena -eq $ar.idx -and $_.chars -match 'leviathan.*hp[1-9]' }).Count -gt 0 } 20 $procs)) { throw 'Missing Leviathan' }
    Request $a 'kill-near' '0'
    AwaitEvent $a 'smoke_killed'
    if ((Events $a 'smoke_killed' | Select-Object -Last 1).name -ne 'leviathan') { throw 'Wrong enemy' }
    if (!(Wait-Until { (Wallet $a).y -gt 14000 } 60 $procs)) { throw 'Host did not reach the beach' }
    $procs += Start-Mod ($game + @('--profile', $b, '--join', "127.0.0.1:$Port")) $b
    AwaitEvent $b 'joined_host' 1 130
    Request $b 'stand'
    AwaitEvent $b 'new_character_joined'
    AwaitEvent $a 'puppet_spawned'
    $h = Wallet $a
    $g = Wallet $b
    $entry = Events $b 'joined_host' | Select-Object -First 1
    Write-Host "Entry $($entry.y), host $($h.x),$($h.y), guest $($g.x),$($g.y), body $($g.body), HP $($g.hp)"
    Assert-That ($g.hp -gt 0 -and $g.y -gt 14000 -and $g.body -notin @(1,4) -and [math]::Abs($g.y-$h.y) -lt 120 -and [math]::Abs($g.x-$h.x) -lt 300 -and $entry.y -le $h.y+4) 'Guest arrived above ground beside host'
    Request $b 'prayer' '34'
    AwaitEvent $a 'prayer_received'
    Assert-That ((Wallet $a).will -gt 0 -and (Wallet $b).will -gt 0) 'Guest will prayer affected both players'
    Request $a 'prayer' '4'
    AwaitEvent $b 'prayer_received'
    Assert-That ((Events $a 'prayer_received').prayer -eq 34 -and (Events $b 'prayer_received').prayer -eq 4) 'Each player received the correct prayer'
    foreach ($who in @($a,$b)) { Request $who 'jump-on' }
    Request $a 'puppet-watch' ("7,{0}" -f [int]$g.y)
    Request $b 'puppet-watch' ("7,{0}" -f [int]$h.y)
    foreach ($who in @($a,$b)) {
        AwaitEvent $who 'puppet_watch'
        Request $who 'jump-off'
        $watch = Events $who 'puppet_watch' | Select-Object -Last 1
        Assert-That ($watch.frames -gt 30 -and $watch.floor-$watch.highest -gt 40 -and $watch.below -eq 0) "$who saw jumps in $($watch.frames) frames, $($watch.below) below ground, height $($watch.floor-$watch.highest)"
        Assert-That (@(Events $who 'prayer_received').Count -eq 1) "$who received one remote prayer only"
    }
    $slot = (Events $b 'new_character_made' | Select-Object -Last 1).slot
    Request $b 'net-blackout' '15'
    AwaitEvent $a 'puppet_removed'
    AwaitEvent $b 'dropped'
    AwaitEvent $b 'back_at_title'
    AwaitEvent $b 'session_welcomed' 2 60
    Request $b 'title-load' "$slot"
    AwaitEvent $b 'joined_host' 2 70
    AwaitEvent $a 'puppet_spawned' 2
    $save = Events $b 'guest_save' | Select-Object -Last 1
    Assert-That ($save -and $save.savedFingerprint -eq $save.homeFingerprint) 'Rejoined with own world preserved'
    $worlds = @(Events $b 'world_applied')
    Assert-That ($worlds.Count -eq 2 -and $worlds[0].homeFingerprint -ceq $worlds[1].homeFingerprint) 'Guest world fingerprint matches on reload'
    Request $a 'god-on'
    Request $b 'stand'
    if ($Trio) {
        Request $b 'god-on'
        $procs += Start-Mod ($game + @('--profile', $c, '--join', "127.0.0.1:$Port")) $c
        AwaitEvent $c 'joined_host' 1 130
        Request $c 'stand'
        AwaitEvent $c 'new_character_joined'
        AwaitEvent $a 'puppet_spawned' 3
        Assert-That ((Events $c 'session_welcomed' | Select-Object -Last 1).id -eq 2) 'Third player assigned ID 2'
        AwaitEvent $c 'teammate_mark' 1 50
        # Unreliable cosmetic events may be lost, or hidden during the initial level title.
        foreach ($pair in @(@($b,$c,11),@($c,$b,24))) {
            $sender,$receiver,$kind = $pair
            $seen = $false
            for ($try = 0; $try -lt 5 -and !$seen; $try++) {
                Request $sender 'test-shot' "$kind"
                $seen = Wait-Until { @(Events $receiver 'shot_draw' | Where-Object kind -eq $kind).Count -gt 0 -and @(Events $a 'shot_draw' | Where-Object kind -eq $kind).Count -gt 0 } 2 $procs
            }
            if (!$seen) { throw "Missing shot $kind" }
        }
        if (!(Wait-Until { @(Events $a 'shot_draw' | Select-Object -ExpandProperty kind -Unique).Count -ge 2 } 6 $procs)) { throw 'Host missing shots' }
        Request $c 'test-debt'
        AwaitEvent $a 'shared_bat_spawn'
        AwaitEvent $b 'bat_mirror'
        AwaitEvent $c 'bat_mirror'
        Request $a 'kill-bat'
        AwaitEvent $a 'test_bat_killed'
        if (!(Wait-Until { $wallet = Wallet $c; $wallet.owed -eq 0 -and $wallet.salt -ge 47 } 10 $procs)) { throw 'Guest did not recover salt' }
        Write-Host 'Guest recovered salt'
        Assert-That (@(Events $a 'shared_bat_spawn').Count -eq 1) 'Exactly one guest bat'
        $b = $c # Exercise both sides of rescue with player three.
    }
    Request $a 'dev-near' 'Boss'
    AwaitEvent $a 'boss_fight'
    AwaitEvent $b 'boss_fight'
    if ($Trio) {
        AwaitEvent $b 'boss_mirror_found'
        if (!(Wait-Until { @(Events $b 'arena_state' | Where-Object { $_.latest -eq 17 -and !$_.toast -and $_.camChar -eq -1 }).Count -gt 0 } 8 $procs)) { throw '3P camera or intro still locked' }
    }
    Request $b 'dev-key' 'F10'
    AwaitEvent $a 'boss_rescue_ready'
    AwaitEvent $b 'boss_salt_taken'
    if ($Trio) {
        Request $b 'salt-holder'
        AwaitEvent $b 'smoke_salt_holder'
        $holder = Events $b 'smoke_salt_holder' | Select-Object -Last 1
        Assert-That ($holder.found -and $holder.mirror -and $holder.name -eq 'cutqueen') '3P salt held by the queen'
    }
    Request $a 'chant-rescue'
    AwaitEvent $a 'smoke_rescue_chant'
    AwaitEvent $b 'boss_revived'
    $rescued = Wallet $b
    Assert-That ($rescued.hp -gt 0 -and $rescued.body -notin @(1,4)) 'Guest was revived inside the fight above ground'
    Request $b 'god-on'
    Request $a 'god-off'
    if (!(Wait-Until { (Wallet $b).hp -gt 0 } 8 $procs)) { throw 'Rescued guest not alive' }
    Request $a 'dev-key' 'F10'
    AwaitEvent $b 'boss_rescue_ready' 2
    AwaitEvent $a 'boss_salt_taken'
    Request $b 'chant-rescue'
    AwaitEvent $b 'smoke_rescue_chant'
    AwaitEvent $a 'boss_revived'
    Assert-That ((Wallet $a).hp -gt 0) 'The rescued guest could rescue the host'
    Request $a 'god-on'
    Request $a 'kill-boss'
    if (!(Wait-Until { @(Events $a 'boss_fight' | Where-Object kind -eq 'Won').Count -eq 1 } 40 $procs)) { throw 'Fight did not finish' }
    foreach ($who in @($a,$b)) {
        Assert-That (@(Events $who 'boss_revived').Count -eq 1) "$who was not revived twice"
    }
} finally {
    for ($i = $procs.Count-1; $i -ge 0; $i--) { Stop-Mod $procs[$i] }
    Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'Original saves unchanged'
    foreach ($who in $profiles) {
        Assert-That (@(Events $who 'teammate_marks_failed').Count -eq 0) "$who no visual exceptions"
        Assert-That (@(Events $who 'frame_exception').Count -eq 0) "$who no frame exceptions" }
}
if ($script:Failed) { exit 1 }
Write-Host 'PASS'
