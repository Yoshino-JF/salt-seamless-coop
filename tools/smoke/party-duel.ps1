# Local game pair, fresh isolated profiles. The host beats the ship boss before the guest creates a character.
param([int]$Port = 27743, [string[]]$Bosses = @('dragon','bull','cutqueen','inquisitor'))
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
    Request $a 'test-swing' '1'
    AwaitEvent $a 'test_swing'
    Assert-That (@(Events $a 'duel_strike').Count -eq 0) 'friendly fire off by default'
    Request $c 'test-egg'
    AwaitEvent $c 'test_egg'
    foreach ($who in $profiles) { AwaitEvent $who 'duel_state' 1 8 }
    foreach ($pair in @(@($c,$b,1),@($b,$a,0),@($a,$c,2))) {
        $sender,$target,$id = $pair
        $source = [array]::IndexOf($profiles,$sender)
        $landed = $false
        for ($attempt=0; $attempt -lt 3 -and !$landed; $attempt++) {
            Request $sender 'test-swing' "$id"
            $landed = Wait-Until { @(Events $target 'duel_hit' | Where-Object { $_.attacker -eq $source -and $_.landed }).Count -gt 0 } 2 $procs
        }
        $hit = Events $target 'duel_hit' | Where-Object attacker -eq $source | Select-Object -Last 1
        Assert-That ($hit.hpAfter -lt $hit.hpBefore) "$sender damaged $target ($($hit.hpBefore) to $($hit.hpAfter))"
    }
    Request $b 'dev-key' 'F10'
    foreach ($who in $profiles) {
        AwaitEvent $who 'duel_state' 2 10
        Assert-That (!(Events $who 'duel_state' | Select-Object -Last 1).active) "$who PvP ended on death"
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
