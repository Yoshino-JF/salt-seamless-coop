# The captain on the opening's ship (0.7.1, StabSignal). Host and guest play new characters on the ship.
#  -Who guest  the guest's talk with the captain ends in the stabbing: the guest's game makes no monster, so it asks
#              the host; the host's game makes the marauder and stabs its captain; the guest's own captain falls too
#              and is gone, so the talk cannot begin again.
#  -Who host   the host's talk ends in it: the guests are told, and the guest's own captain falls and is gone.
param([ValidateSet('guest', 'host')][string]$Who = 'guest', [int]$Port = 27693)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-captain-host'
$b = 'smoke-captain-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Count([string]$Profile, [string]$Event) { Count-Matching $Profile { $_.event -eq $Event } }
function Near([string]$Profile) {
    $n = Count $Profile 'smoke_npc_near'
    Request $Profile 'npc-near'
    [void](Wait-Until { (Count $Profile 'smoke_npc_near') -gt $n } 5 $procs)
    @(Read-Events $Profile | Where-Object { $_.event -eq 'smoke_npc_near' }) | Select-Object -Last 1
}
function Show([string]$Label) {
    $h = Near $a; $g = Near $b
    Write-Host ("{0,-10} host npc {1} dialog {2} hp {3} dying {4:N1} held by {5} marauders {6} | guest npc {7} dialog {8} hp {9} marauders {10}" -f $Label, $h.charIdx, $h.dialog, [int]$h.hp, [double]$h.dying, $h.grabbedBy, $h.marauders, $g.charIdx, $g.dialog, [int]$g.hp, $g.marauders)
    @($h, $g)
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'captain-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'the host entered the world with a new character'
    if ($script:Failed) { throw 'host not ready' }
    Start-Sleep -Seconds 3
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'captain-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count $b 'world_applied') -ge 1 } 150 $procs) 'the guest came into the host world'
    if ($script:Failed) { throw 'guest not in' }
    Start-Sleep -Seconds 6
    foreach ($each in @($a, $b)) { Request $each 'stand'; Request $each 'god-on' }
    $at = Show 'before'
    $captain = [int]$at[0].dialog
    Assert-That ($captain -ge 0 -and [int]$at[1].dialog -eq $captain) "both stand by the captain (dialog $captain)"
    $marauders = [int]$at[0].marauders
    Write-Host "marauders on the host before: $marauders"

    $talker = if ($Who -eq 'guest') { $b } else { $a }
    Request $talker 'npc-talk'
    Assert-That (Wait-Until { (Count $talker 'npc_talk_started') -ge 1 } 10 $procs) "the $Who talks with the captain"
    Start-Sleep -Seconds 2
    Request $talker 'npc-stab'
    if ($Who -eq 'guest') { Assert-That (Wait-Until { (Count $b 'stab_asked') -ge 1 } 10 $procs) 'the guest asks the host for the stabbing' }
    Assert-That (Wait-Until { (Count $a 'stab_told') -ge 1 } 10 $procs) "the host's captain is stabbed, and the guests are told"
    Assert-That (Wait-Until { (Count $b 'stab_shown') -ge 1 } 10 $procs) "the guest's own captain falls"
    Start-Sleep -Seconds 1
    $at = Show 'stabbed'
    Assert-That ([int]$at[0].marauders -eq $marauders + 1) "the host's game made one marauder for the stabbing"
    Request-Shot $a "captain-$Who-host"
    Request-Shot $b "captain-$Who-guest"
    Request $talker 'npc-end'
    foreach ($s in 1..6) { Start-Sleep -Seconds 3; $at = Show ("+{0} s" -f ($s * 3)) }
    Assert-That ((Count $b 'stab_done') -ge 1) "the guest's captain is gone once the scene has played"
    Assert-That ([int]$at[1].dialog -ne $captain) 'the guest has no captain to talk to again'
    Assert-That ([int]$at[0].dialog -ne $captain) "the host's captain is gone too"
    Assert-That ((Count-Matching $a { $_.event -eq 'smoke_npc_near' -and [int]$_.grabbedBy -ge 0 }) -eq 0) 'the marauder never held him: in a session nobody sees it drop on him'
    Assert-That ((Count $a 'stab_told') -eq 1 -and (Count-Matching $a { $_.event -eq 'smoke_npc_near' -and [int]$_.marauders -gt $marauders + 1 }) -eq 0) 'one stabbing, one marauder'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($each in @($a, $b)) {
    Assert-That (@(Read-Events $each | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$each had no frame exception"
    Assert-That (@(Read-Events $each | Where-Object { $_.event -eq 'exit_step_failed' }).Count -eq 0) "$each closed its session without a failure"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
