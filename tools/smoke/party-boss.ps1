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
$profiles += @($c,$d,$e)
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
    Request $a 'god-on'
    foreach ($who in @($b,$c,$d,$e)) {
        $procs += Start-Mod ($game + @('--profile', $who, '--join', "127.0.0.1:$Port")) $who
        AwaitEvent $who 'joined_host' 1 110
        Request $who 'stand'
        Request $who 'god-on'
        $id = (Events $who 'session_welcomed' | Select-Object -Last 1).id
        Assert-That ($id -eq [math]::Min(3,$procs.Count-1)) "$who seat $id"
        if ($who -in @($d,$e)) {
            $number = if ($who -eq $d) { 1 } else { 2 }
            foreach ($peer in @($a,$b,$c)) {
                if (!(Wait-Until { @(Events $peer 'puppet_spawned' | Where-Object id -eq 3).Count -ge $number } 15 $procs)) { throw 'Missing 4P puppet' }
            }
            Stop-Mod $procs[-1]
            $procs = $procs[0..2]
            AwaitEvent $a 'puppet_removed' $number 22
        }
    }
    foreach ($name in $Bosses) {
        $arena = (Events $a 'boss_arena' | Where-Object { $_.monsters -contains $name } | Select-Object -First 1).idx
        Request $a 'dev-select' "Boss:$name $name"
        if (!(Wait-Until { @(Events $c 'arena_state' | Where-Object latest -eq $arena).Count -gt 0 } 25 $procs)) { throw "3P missing $name" }
        foreach ($slot in @(1,2,0)) {
            $ok = $false
            for ($i=0; $i -lt 3 -and !$ok; $i++) {
                Request $a 'test-threat' "$slot"
                $ok = Wait-Until { @(Events $a 'boss_choice' | Where-Object { $_.arena -eq $arena -and $_.recent -and $_.slot -eq $slot }).Count -gt 0 } 3 $procs
            }
            Assert-That $ok "$name target slot $slot"
        }
        $cam = @(Events $c 'arena_state' | Where-Object latest -eq $arena)
        $good = @($cam | Where-Object { $_.visible -and !$_.toast -and $_.camChar -eq -1 })
        Assert-That ($good.Count -gt 0 -and $good.Count -eq $cam.Count) "$name camera $($good.Count)/$($cam.Count)"
        Request $a 'kill-boss'
        if (!(Wait-Until { @(Events $c 'boss_fight' | Where-Object { $_.kind -eq 'Won' -and $_.arena -eq $arena }).Count -gt 0 } 25 $procs)) { throw "No victory $name" }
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
