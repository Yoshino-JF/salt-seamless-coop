# A monster a guest knocks into the air (2026-11-16, owner: after a dagger's launcher the enemy sometimes hangs in the
# air). The guest reports blows as its own launchers and air attacks would be; where the host's monster and the guest's
# mirror are is traced ten times a second. Checked: lifted, held up a moment by the air blows, down again on both
# machines. (The owner's case was not reproduced this way; MonsterCapture.NoteHang writes down what holds a monster
# that stays in the air.)
#  -Blows  the melee flags to report, in order, "flags@seconds after the first;..." (137 lifts; 230 and 19-34 are air blows).
param([string]$Blows = '137@0;20@0.4;21@0.8;22@1.2', [string]$Spawn = 'soldier', [int]$Slot = 0, [int]$Port = 27600, [double]$WatchSec = 6, [double]$MaxAirSec = 3)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-air-host'
$b = 'smoke-air-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-spawn', $Spawn, '--smoke-sturdy') "air-host"
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "air-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $a 'smoke_spawned' 90 $hostGame) 'host spawned the test monster'
    Start-Sleep -Seconds 3
    Request $a 'air-trace'
    Request $b 'air-trace'
    Start-Sleep -Seconds 1
    $t0 = Get-Date
    foreach ($blow in ($Blows -split ';')) {
        $flags, $at = $blow -split '@'
        $wait = [double]$at - ((Get-Date) - $t0).TotalSeconds
        if ($wait -gt 0) { Start-Sleep -Milliseconds ([int]($wait * 1000)) }
        Request $b 'fake-blow' $flags
        Start-Sleep -Milliseconds 120
    }
    Start-Sleep -Seconds $WatchSec
    foreach ($who in @($a, $b)) {
        $air = @(Read-Events $who | Where-Object { $_.event -eq 'smoke_air' })
        $ground = [double]($air | Select-Object -First 1).y
        $up = @($air | Where-Object { [double]$_.y -lt $ground - 20 })
        $span = if ($up.Count) { [double]$up[-1].t - [double]$up[0].t } else { 0 }
        $last = $air | Select-Object -Last 1
        Write-Host ("{0}: ground y {1:N0}; in the air for {2:N1} s ({3} samples), highest {4:N0} above; at the end y {5:N0} state {6} anim {7} juggle {8}" -f $who, $ground, $span, $up.Count, ($ground - [double](($air | Measure-Object -Property y -Minimum).Minimum)), [double]$last.y, $last.state, $last.anim, $last.juggle)
        Write-Host ("  " + (@($air | ForEach-Object { "{0:N0}/{1}/{2}/{3:N1}" -f ($ground - [double]$_.y), $_.state, $_.anim, [double]$_.juggle }) -join ' '))
        Assert-That ($up.Count -ge 2) "$who saw the monster lifted"
        Assert-That ($span -lt $MaxAirSec -and [double]$last.y -gt $ground - 20) "$who has it back on the ground within $MaxAirSec s"
    }
    Write-Host "host answers: $(@(Read-Events $a | Where-Object { $_.event -in @('hit_applied', 'hit_rejected', 'hit_deferred') } | ForEach-Object { "$($_.event) $($_.reason) $($_.anim)" }) -join '; ')"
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
