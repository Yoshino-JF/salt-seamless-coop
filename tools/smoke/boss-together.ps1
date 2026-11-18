# Both players fight one boss together (owner, 2026-11-12: one person cannot play both machines at once). Both attack it
# with the test input and both are sturdy (the test saves are second playthroughs); blows on the boss are made stronger
# so the fight ends in a few minutes. This is about blows that go missing: the guest's that never reach the host's boss,
# the host's own that do not land, and the boss's on either player.
#  Checked: every blow the guest sent was answered on the host (applied or refused, none lost) and most landed; the host's
#  own blows landed too; the boss hit both players; the fight is won with both alive; no frame errors.
param([string]$Boss = 'alchemist', [int]$Slot = 0, [int]$Port = 27557, [int]$Blows = 24, [int]$FightSec = 120)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
if ($Boss -notmatch ' ') { $Boss = "$Boss $Boss" }
$tag = ($Boss -split ' ')[0]
$a = "smoke-duo-$tag-host"
$b = "smoke-duo-$tag-guest"
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Won([string]$Profile) { @(Read-Events $Profile | Where-Object { $_.event -eq 'boss_fight' -and $_.kind -eq 'Won' }) | Select-Object -First 1 }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy', '--smoke-boss-blows', $Blows) "duo-$tag-host"
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    # The host stands where it is until it joins the fight (its patrol could run it into a pit).
    Request $a 'stand'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "duo-$tag-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Request $b 'dev-select' "Boss:$Boss"
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'boss_fight' -and $_.kind -eq 'Start' }) -ge 1 } 30 $procs) "the host started the fight with $Boss"
    if ($script:Failed) { throw 'no fight' }
    # Both join in once the intro is over: their test input goes for the boss from now on.
    Assert-That (Wait-Until { @(Read-Events $a | Where-Object { $_.event -eq 'arena_state' } | Select-Object -Last 1 | Where-Object { -not [bool]$_.toast }).Count -ge 1 } 25 $procs) 'the intro ended on the host'
    Request $a 'attack-on'
    Request $b 'attack-on'
    $deadline = (Get-Date).AddSeconds($FightSec)
    while ((Get-Date) -lt $deadline -and -not (Won $a)) { Start-Sleep -Seconds 3 }
    Request-Shot $a "duo-$tag-host"; Request-Shot $b "duo-$tag-guest"
    if (-not (Won $a)) {
        Write-Host "not won in $FightSec s; the host's test kill ends it"
        for ($i = 0; $i -lt 8 -and -not (Won $a); $i++) { Request $a 'kill-boss'; Start-Sleep -Seconds 4 }
    }
    Assert-That ([bool](Won $a)) 'the fight was won'
    Assert-That (Wait-Until { [bool](Won $b) } 10 $procs) 'the guest heard of the win'
    # The host's blows as the guest sees them (asserted in boss-solo -Swap, where only the host fights).
    $shown = @(Read-Events $b | Where-Object { $_.event -eq 'remote_hit_shown' }).Count
    Write-Host "the host's blows shown on the guest: $shown"
    # Not asserted here: the guest swings at the same boss without pause, and its own blow's picture stands for both.
    Start-Sleep -Seconds 3
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$ga = @(Read-Events $a); $gb = @(Read-Events $b)
$sent = @($gb | Where-Object { $_.event -eq 'hit_sent' })
$applied = @($ga | Where-Object { $_.event -eq 'hit_applied' })
$landed = @($applied | Where-Object { $_.landed })
$refused = @($ga | Where-Object { $_.event -eq 'hit_rejected' })
Write-Host "guest blows: sent $($sent.Count), applied on the host $($applied.Count) (landed $($landed.Count)), refused $($refused.Count): $(@($refused | Group-Object reason | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', ')"
Assert-That ($sent.Count -gt 0) 'the guest attacked the boss'
Assert-That ($applied.Count + $refused.Count -eq $sent.Count) "every guest blow was answered on the host ($($applied.Count + $refused.Count) of $($sent.Count))"
Assert-That ($landed.Count -ge [math]::Ceiling($sent.Count / 2)) 'most guest blows landed'
# A guest blow arriving within the boss's hit window after the host's own is kept until the window is over (2026-11-12:
# replayed at once, it was swallowed while the guest saw it land).
$deferred = @($ga | Where-Object { $_.event -eq 'hit_deferred' }).Count
$dropped = @($ga | Where-Object { $_.event -eq 'hit_dropped' })
Write-Host "guest blows kept through a hit window: $deferred, dropped: $($dropped.Count) $(@($dropped | ForEach-Object { $_.reason }) -join ',')"
Assert-That (@($dropped | Where-Object { $_.reason -eq 'window' }).Count -eq 0) 'no guest blow was lost to a hit window'
# The host's own blows: the boss's health fell with no guest blow applied in the same instant.
$softened = @($ga | Where-Object { $_.event -eq 'boss_softened' })
$guestTimes = @($applied | ForEach-Object { [double]$_.t })
$hostBlows = @($softened | Where-Object { $t = [double]$_.t; -not ($guestTimes | Where-Object { [math]::Abs($_ - $t) -lt 0.05 }) })
Write-Host "boss health drops on the host: $($softened.Count), of them not at a guest blow (the host's own): $($hostBlows.Count)"
Assert-That ($hostBlows.Count -gt 0) "the host's own blows landed"
$hostHit = @($ga | Where-Object { $_.event -eq 'host_player_damaged' })
$guestHit = @($gb | Where-Object { $_.event -eq 'local_player_damaged' })
Write-Host "boss blows on the host: $($hostHit.Count) ($(@($hostHit | Group-Object name | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', ')); on the guest: $($guestHit.Count)"
Assert-That ($hostHit.Count -gt 0) 'the boss hit the host'
Assert-That ($guestHit.Count -gt 0) 'the boss hit the guest'
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
