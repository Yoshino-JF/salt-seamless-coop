# The opening's ship in a session (phase 7A, PrologueRules). Host and guest both play new characters.
#  - the guest comes into the host's world on the ship, beside the host;
#  - both go into the ship's boss fight; the boss is killed with both alive: the host's game washes the host ashore
#    and tells the guest, which is washed ashore by its own game. Both stand on the beach.
#  - apart: the host dies on the ship, the guest ten seconds later. Each is washed ashore by its own game at its own
#    time; on the host the guest's puppet lies as long as its owner does and gets up once (owner's test, 0.8.0).
param([ValidateSet('boss', 'apart')][string]$Scenario = 'boss', [int]$Port = 27691)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-prologue-host'
$b = 'smoke-prologue-guest'
$ShipBelow = 8000
$BeachAbove = 14000
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Wallet([string]$Profile) {
    $n = Count-Matching $Profile { $_.event -eq 'wallet' }
    Request $Profile 'wallet'
    [void](Wait-Until { (Count-Matching $Profile { $_.event -eq 'wallet' }) -gt $n } 5 $procs)
    @(Read-Events $Profile | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
}
function Where-Is([string]$Label) {
    $h = Wallet $a; $g = Wallet $b
    Write-Host ("{0,-14} host ({1},{2}) hp {3} | guest ({4},{5}) hp {6}" -f $Label, [int]$h.x, [int]$h.y, [int]$h.hp, [int]$g.x, [int]$g.y, [int]$g.hp)
    @($h, $g)
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'prologue-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'the host entered the world with a new character'
    if ($script:Failed) { throw 'host not ready' }
    Start-Sleep -Seconds 3
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'prologue-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_applied' }) -ge 1 } 150 $procs) 'the guest came into the host world'
    if ($script:Failed) { throw 'guest not in' }
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'puppet_spawned' }) -ge 1 } 30 $procs) 'the host sees the guest'
    Start-Sleep -Seconds 6
    $at = Where-Is 'joined'
    Assert-That ([double]$at[0].y -lt $ShipBelow -and [double]$at[1].y -lt $ShipBelow) 'both are on the ship'
    Request-Shot $a 'prologue-ship-host'
    Request-Shot $b 'prologue-ship-guest'

    if ($Scenario -eq 'apart') {
        Request $a 'dev-key' 'F10'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'ashore_alone' }) -ge 1 } 40 $procs) 'the host died on the ship and is washed ashore alone'
        Start-Sleep -Seconds 10
        Request $b 'dev-key' 'F10'
        $both = Wait-Until {
            $p = Where-Is 'after'
            [double]$p[0].y -gt $BeachAbove -and [double]$p[1].y -gt $BeachAbove
        } 80 $procs
        Assert-That $both 'host and guest are both on the beach'
        Start-Sleep -Seconds 30
        # The owner lies at the first key while its words show; a puppet playing by itself was 15 keys and more ahead
        # (on its feet), then pulled back to lie again.
        $poses = @(Read-Events $a | Where-Object { $_.event -eq 'puppet_pose' })
        $lead = ($poses | ForEach-Object { [int]$_.puppet - [int]$_.owner } | Measure-Object -Maximum).Maximum
        Assert-That ($poses.Count -ge 20 -and $lead -le 2) "on the host the guest's puppet lies and gets up with its owner ($($poses.Count) poses, at most $lead key(s) ahead)"
        $at = Where-Is 'ashore'
        Assert-That ([double]$at[0].hp -gt 0 -and [double]$at[1].hp -gt 0) 'both are alive on the beach'
    }
    else {
    Request $a 'boss-list'
    [void](Wait-Until { (Count-Matching $a { $_.event -eq 'boss_arena' }) -ge 1 } 10 $procs)
    Start-Sleep -Seconds 1
    $ar = @(Read-Events $a | Where-Object { $_.event -eq 'boss_arena' -and @($_.monsters) -contains 'leviathan' }) | Select-Object -First 1
    Assert-That ($null -ne $ar) "the ship's boss arena is known"
    if ($script:Failed) { throw 'no arena' }
    foreach ($who in @($a, $b)) {
        $w = Wallet $who
        Request $who 'stand'
        Request $who 'hop' ("{0},{1},900" -f [int]([double]$ar.x - [double]$w.x), [int]([double]$ar.y - [double]$w.y - 40))
    }
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 40 $procs) "the ship's boss fight started"
    Start-Sleep -Seconds 4
    $at = Where-Is 'in the fight'
    Assert-That ([double]$at[0].hp -gt 0 -and [double]$at[1].hp -gt 0) 'both are alive in the fight'

    Request $a 'kill-boss'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'ashore_told' }) -ge 1 } 30 $procs) 'the host told the guests it is washed ashore'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'ashore_followed' }) -ge 1 } 10 $procs) 'the guest follows by its own game'
    $both = Wait-Until {
        $p = Where-Is 'after'
        [double]$p[0].y -gt $BeachAbove -and [double]$p[1].y -gt $BeachAbove
    } 60 $procs
    Assert-That $both 'host and guest both stand on the beach'
    Start-Sleep -Seconds 4
    $at = Where-Is 'ashore'
    Assert-That ([double]$at[0].hp -gt 0 -and [double]$at[1].hp -gt 0) 'both are alive on the beach'
    Assert-That ([Math]::Abs([double]$at[0].x - [double]$at[1].x) -lt 600) 'they stand together'
    Request-Shot $a 'prologue-beach-host'
    Request-Shot $b 'prologue-beach-guest'
    }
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
