# Phase 5 recon, changes nothing in play: both machines log what they think of the boss arena near them (arena_state)
# while one of them, or both, jumps into the nearest boss arena not yet won. Shows how a boss fight looks on each side
# before any boss sync exists. Prints a timeline; asserts only that the run itself worked.
#  host   the host jumps in, the guest stays at the start
#  guest  the guest jumps in, the host stays at the start
#  both   both jump in
param([ValidateSet('host', 'guest', 'both')][string]$Who = 'guest', [int]$Slot = 0, [int]$Port = 27551, [int]$WatchSec = 20)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-recon-host'
$b = 'smoke-recon-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "recon-$Who-host"
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "recon-$Who-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    $jumpers = switch ($Who) { 'host' { @($a) } 'guest' { @($b) } default { @($a, $b) } }
    foreach ($p in $jumpers) { Request $p 'dev-near' 'Boss' }
    # Not $p: Wait-Until's own loop variable is $p, and the condition would read that one.
    foreach ($who in $jumpers) {
        Assert-That (Wait-Until { (Count-Matching $who { $_.event -eq 'smoke_dev_near' }) -ge 1 } 15 $procs) "$who looked for the nearest boss"
        $near = Last $who 'smoke_dev_near'
        Write-Host "$who jumped to boss $($near.name) at $($near.x),$($near.y)"
    }
    Start-Sleep -Seconds 3
    Request-Shot $a "recon-$Who-host-in"
    Request-Shot $b "recon-$Who-guest-in"
    Start-Sleep -Seconds $WatchSec
    Request-Shot $a "recon-$Who-host-end"
    Request-Shot $b "recon-$Who-guest-end"
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

foreach ($p in @($a, $b)) {
    Write-Host "${p}:"
    $prev = ''
    @(Read-Events $p | Where-Object { $_.event -eq 'arena_state' }) | ForEach-Object {
        $s = $_
        $ar = @($s.arenas) | ForEach-Object { "#$($_.idx) active=$($_.active) count=$($_.bossCount) map=$($_.bossMap) char=$($_.bossChar) $($_.boss) bossFlag=$($_.bossFlag) mirror=$($_.bossMirror) hp=$([int]$_.bossHp)/$([int]$_.bossMaxHp) $($_.bossAnim)" }
        $line = "latest=$($s.latest) here=$($s.activeHere) toast=$($s.toast)/$([math]::Round([double]$s.toastFrame, 1)) | $($ar -join ' ; ')"
        if ($line -ne $prev) { Write-Host ("  {0,7} ({1},{2}) {3}" -f $s.t, [int]$s.x, [int]$s.y, $line) }
        $prev = $line
    }
}
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'arena_state' }).Count -ge 1) "$p logged arena states"
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
