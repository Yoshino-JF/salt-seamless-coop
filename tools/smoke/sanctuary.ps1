# The sanctuary's own characters (merchants, the sellsword) are local on every machine and only let players walk through
# them while they idle. Host and guest both stand in the first sanctuary and a monster of the host's comes in. The host's
# sellsword fights it; the guest sees it as a mirror, and the guest's sellsword must stay idle the whole time.
param([int]$Slot = 0, [int]$Port = 27546, [int]$WatchSec = 15, [string]$Monster = 'dog')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-sanct-host'
$b = 'smoke-sanct-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Summary([string]$Profile) {
    @(Read-Events $Profile | Where-Object { $_.event -eq 'sanctuary_char' }) |
        Group-Object { "$($_.name) slot $($_.slot) job $($_.job) alert $($_.alert) attack $($_.attackType) target $($_.targetName) mirror $($_.targetMirror) aggro $($_.aggrod) layer $($_.layer)" } |
        ForEach-Object { Write-Host ("  {0,4}x {1}" -f $_.Count, $_.Name) }
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'sanct-host'
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'sanct-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'sanctuary_char' -and $_.job -eq 4 }) -ge 3 } 30 $procs) 'guest sanctuary characters settled'
    Request $a "devspawn-$Monster"
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'dev_spawn' }) -ge 1 } 15 $procs) "host spawned a $Monster in the sanctuary"
    # Either the guest's own sellsword sees the mirror first, or the host's goes for it first and the guest's plays that.
    Assert-That (Wait-Until { (Count-Matching $b { ($_.event -eq 'local_targeted_mirror' -and $_.sanctuary -ge 0) -or $_.event -eq 'guard_follow_started' }) -ge 1 } 15 $procs) "guest's sanctuary character noticed the mirrored $Monster, or played the host's fight with it"
    Start-Sleep -Seconds $WatchSec
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
Write-Host 'host:'; Summary $a
Write-Host 'guest:'; Summary $b
Write-Host 'guest timeline (not idle):'
@(Read-Events $b | Where-Object { ($_.event -eq 'sanctuary_char' -and $_.job -ne 4) -or $_.event -in @('local_targeted_mirror', 'sanctuary_char_blocking', 'mirror_spawned', 'mirror_removed') }) |
    Select-Object -First 60 | ForEach-Object { Write-Host ("  {0,7} {1} {2} job {3} alert {4} frame {5} target {6} dist {7}" -f $_.t, $_.event, $_.name, $_.job, $_.alert, $_.alertFrame, $_.targetName, $_.dist) }
# Since 0.5.9 the guest's sellsword plays the host's fight (guard_follow_started .. _ended): busy then, and in the way
# as the host's own is on the host. On its own it must stay idle next to the mirror and never block the guest.
$guestEvents = @(Read-Events $b)
$windows = @()
foreach ($s in @($guestEvents | Where-Object { $_.event -eq 'guard_follow_started' })) {
    $e = @($guestEvents | Where-Object { $_.event -eq 'guard_follow_ended' -and $_.slot -eq $s.slot -and [double]$_.t -gt [double]$s.t }) | Select-Object -First 1
    $windows += , @([double]$s.t, $(if ($e) { [double]$e.t + 1.5 } else { [double]::MaxValue }))
}
function Following([double]$t) { foreach ($w in $windows) { if ($t -ge $w[0] -and $t -le $w[1]) { return $true } }; return $false }
Write-Host "guest's sellsword followed the host's fight $($windows.Count) time(s)"
$guestChars = @($guestEvents | Where-Object { $_.event -eq 'sanctuary_char' })
$busy = @($guestChars | Where-Object { $_.job -ne 4 -and -not (Following ([double]$_.t)) })
Assert-That ($guestChars.Count -ge $WatchSec) "guest's sanctuary characters were watched ($($guestChars.Count) samples)"
Assert-That ($busy.Count -eq 0) "guest's sanctuary characters stayed idle next to the mirror on their own ($($busy.Count) samples were not)"
$blocking = @($guestEvents | Where-Object { $_.event -eq 'sanctuary_char_blocking' -and -not (Following ([double]$_.t)) })
Assert-That ($blocking.Count -eq 0) "no sanctuary character blocked the guest on its own ($($blocking.Count))"
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
