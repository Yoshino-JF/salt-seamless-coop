# Local three-process PvP contact timing. Launch with nonzero delay to enable the adjustable network harness.
param([int]$Port = 27743, [switch]$InputTest)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$key = [Guid]::NewGuid().ToString('N').Substring(0, 8)
$a = "smoke-coop-$key-a"
$b = "smoke-coop-$key-b"
$c = "smoke-coop-$key-c"
$profiles = @($a,$b)
$d = "smoke-coop-$key-d"
$e = "smoke-coop-$key-e"
$profiles += @($c)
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
          '--delay-ms', 60, '--jitter-ms', 120, '--loss', 0)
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
    foreach ($who in @($b,$c)) {
        $procs += Start-Mod ($game + @('--profile', $who, '--join', "127.0.0.1:$Port")) $who
        AwaitEvent $who 'joined_host' 1 110
        Request $who 'stand'
    }
    AwaitEvent $c 'teammate_mark' 1 55
    Request $c 'test-egg'
    foreach ($who in $profiles) { AwaitEvent $who 'duel_state' 1 12 }
    if ($InputTest) {
        foreach ($label in @('direct','relay','evade')) {
            $actor = if ($label -eq 'direct') { $a } else { $c }
            $other = if ($actor -eq $a) { $c } else { $a }
            foreach ($who in $profiles) { Request $who 'duel-net' "$label,40,0,0" }
            foreach ($who in $profiles) {
                if (!(Wait-Until { @(Events $who 'duel_probe' | Where-Object profile -eq $label).Count } 6 $procs)) {throw 'No active profile'}
            }
            Request $other 'duel-place' '600'
            Request $actor 'duel-place' '900'
            Request $b 'duel-place' '974'
            foreach ($who in $profiles) {
                if (!(Wait-Until { @(Events $who 'duel_probe' | Where-Object { $_.profile -eq $label -and $_.step -eq 'placed' }).Count } 5 $procs)) {throw 'Placement failed'}
            }
            Request $actor 'duel-button' 'attack'
            if ($label -eq 'evade') {
                Request $b 'duel-button' 'roll'
                $observed = Wait-Until { @(Events $b 'duel_probe' | Where-Object { $_.profile -eq $label -and $_.step -eq 'immune' }).Count } 3 $procs
                Assert-That $observed 'native roll became invulnerable'
                $damaged = Wait-Until { @(Events $b 'duel_probe' | Where-Object { $_.profile -eq $label -and $_.step -eq 'damage' }).Count } 2 $procs
                Assert-That (@(Events $b 'duel_probe' | Where-Object { $_.profile -eq $label -and $_.step -in 'protected','dodge_grace' }).Count -gt 0) 'incoming hit rejected by native dodge or verified grace'
                Assert-That (!$damaged) 'rolled through the incoming swing'
            } else {
                $hit = Wait-Until { @(Events $actor 'duel_probe' | Where-Object { $_.profile -eq $label -and $_.step -eq 'frame' -and $_.peer -eq 1 }).Count } 4 $procs
                Assert-That $hit "$label native attack reached a rendered response"
            }
        }
    }
    else {
    foreach ($network in @('local,0,0,0','mid,40,0,0','rough,75,50,10')) {
        foreach ($actor in @($a,$c)) {
            $idx = [array]::IndexOf($profiles,$actor)
            $label = "$idx-$network"
            $tag = $label.Split(',')[0]
            foreach ($who in $profiles) { Request $who 'duel-net' $label }
            foreach ($who in $profiles) {
                if (!(Wait-Until { @(Events $who 'duel_probe' | Where-Object profile -eq $tag).Count -ge 1 } 5 $procs)) {throw "Network $who"}
            }
            Request $actor 'duel-probe' '1,5'
            if (!(Wait-Until { @(Events $actor 'duel_probe' | Where-Object { $_.profile -eq $tag -and $_.step -eq 'complete' }).Count } 12 $procs)) {throw "Probe $tag"}
            $ok = Wait-Until { @(Events $actor 'duel_probe' | Where-Object { $_.profile -eq $tag -and $_.step -eq 'frame' -and $_.peer -eq 1 }).Count -ge 5 } 3 $procs
            Assert-That $ok "$tag received all five responses"
        }
    }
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
