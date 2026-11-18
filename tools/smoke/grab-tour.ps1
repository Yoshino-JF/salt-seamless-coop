# Small monsters with grabs or splits, across machines. The host spawns one beside itself; both players are sturdy.
#  -Mode grab   the monster grabs a player: the guest is grabbed and freed (on its own or, at worst, by the 6 s release),
#               or the guest sees the host held. Then the host kills it and the guest's mirror dies with it.
#  -Mode split  the monster brings out another when it dies (-Trigger kill: the horseman's horse) or when staggered
#               (-Trigger stagger: the horse head's knight): the newcomer shows on the guest as a mirror.
#  -Mode open   a monster hiding as a chest (a mimic): the guest opens it, and the host's monster wakes as it would for
#               the host.
param([Parameter(Mandatory)][string]$Kind, [ValidateSet('grab', 'split', 'open')][string]$Mode = 'grab', [ValidateSet('kill', 'stagger')][string]$Trigger = 'kill',
      [string]$Expect = '', [int]$Slot = 0, [int]$Port = 27556, [int]$DurationSec = 150)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
# Profile names allow letters, digits and dashes only (common.ps1 refuses to reset anything else).
$tag = $Kind.ToLower() -replace '[^a-z0-9]', '-'
$a = "smoke-grab-$tag-host"
$b = "smoke-grab-$tag-guest"
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostScene = @('--smoke-spawn', $Kind, '--smoke-sturdy')
if ($Mode -eq 'split' -and $Trigger -eq 'stagger') { $hostScene += '--smoke-stagger' }
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $hostScene) "grab-$Kind-host"
$guestGame = $null
$id = -1
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "grab-$Kind-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $a 'smoke_spawned' 90 $hostGame) "host spawned a $Kind"
    if ($script:Failed) { throw 'no monster' }
    $id = [int](@(Read-Events $a | Where-Object { $_.event -eq 'smoke_spawned' }) | Select-Object -First 1).netId
    # A monster staggered at once may split before the guest sees it whole.
    $seen = Wait-Until { (Count-Matching $b { $_.event -eq 'mirror_spawned' -and [int]$_.netId -eq $id }) -ge 1 } 15 $procs
    if ($Mode -ne 'split') { Assert-That $seen "the guest sees the $Kind" }

    if ($Mode -eq 'open') {
        Start-Sleep -Seconds 2
        $asleep = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_anim' -and $_.who -eq 'monster' }) | Select-Object -Last 1
        Write-Host "the $Kind on the host before: $($asleep.anim)"
        Request $b 'use-near'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_use' }) -ge 1 } 10 $procs) 'the guest pressed Use beside it'
        $use = Last $b 'smoke_use'
        Write-Host "guest used $($use.target): $($use.used)"
        Assert-That (Wait-Until { @(Read-Events $a | Where-Object { $_.event -eq 'smoke_anim' -and $_.who -eq 'monster' -and $_.anim -ne 'chest' -and [double]$_.t -gt [double]$asleep.t }).Count -ge 1 } 10 $procs) "the host's $Kind woke when the guest opened it"
        # Woken, it comes out and fights: an animation past opening.
        Assert-That (Wait-Until { @(Read-Events $a | Where-Object { $_.event -eq 'smoke_anim' -and $_.who -eq 'monster' -and $_.anim -notin @('chest', 'open') -and [double]$_.t -gt [double]$asleep.t }).Count -ge 1 } 15 $procs) "the $Kind came out after opening"
        $woke = @(Read-Events $a | Where-Object { $_.event -eq 'smoke_anim' -and $_.who -eq 'monster' -and [double]$_.t -gt [double]$asleep.t } | ForEach-Object { $_.anim }) | Select-Object -Unique
        Write-Host "the $Kind on the host after: $($woke -join ',')"
        Start-Sleep -Seconds 3
        Request-Shot $b "open-$Kind-guest"
    }
    elseif ($Mode -eq 'grab') {
        # The monster goes for the guest (test request) and the host walks off, so the guest is the one grabbed.
        Request $a 'target-guest'
        Request $a 'walk' 'right 3'
        $grabbed = { (Count-Matching $b { $_.event -eq 'local_player_grabbed' -and [int]$_.netId -eq $id }) -ge 1 }
        Assert-That (Wait-Until $grabbed $DurationSec $procs) "the $Kind grabbed the guest within $DurationSec s"
        Start-Sleep -Milliseconds 400
        Request-Shot $b "grab-$Kind-guest"
        Request-Shot $a "grab-$Kind-host"
        # Every grab of the guest ends: freed by the game, or by the release after 6 s.
        Start-Sleep -Seconds 8
        Request $a 'kill-spawned'
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'mirror_removed' -and [int]$_.netId -eq $id -and $_.reason -eq 'Died' }) -ge 1 } 15 $procs) "the $Kind died on the guest too"
        Start-Sleep -Seconds 2
    }
    else {
        if ($Trigger -eq 'kill') { Request $a 'kill-spawned' }
        $want = $Expect
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'mirror_spawned' -and $_.name -eq $want }) -ge 1 } $DurationSec $procs) "the $want it brought out shows on the guest"
        Start-Sleep -Seconds 3
        Request-Shot $b "split-$Kind-guest"
        Request $a 'kill-near' '0'
        Start-Sleep -Seconds 4
    }
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$ga = @(Read-Events $a); $gb = @(Read-Events $b)
$held = @($gb | Where-Object { $_.event -eq 'local_player_grabbed' })
$freed = @($gb | Where-Object { $_.event -eq 'local_player_released' })
$forced = @($gb | Where-Object { $_.event -eq 'grab_force_released' })
Write-Host "guest grabbed $($held.Count) time(s) ($(@($held | ForEach-Object { $_.anim }) -join ',')); freed by the game $($freed.Count) ($(@($freed | ForEach-Object { [math]::Round([double]$_.seconds, 1) }) -join ',') s), by the 6 s release $($forced.Count)"
Write-Host "host seen held on the guest: $(@($gb | Where-Object { $_.event -eq 'remote_grab_shown' }).Count)"
Write-Host "mirrors the guest saw near: $(@($gb | Where-Object { $_.event -eq 'mirror_spawned' } | Group-Object name | ForEach-Object { "$($_.Name) x$($_.Count)" }) -join ', ')"
if ($Mode -eq 'grab') { Assert-That ($freed.Count + $forced.Count -ge $held.Count) 'every grab of the guest ended' }
if ($Mode -eq 'grab') {
    # The host's monster holds the guest's puppet meanwhile (recon C1), and lets it go again.
    $took = @($ga | Where-Object { $_.event -eq 'puppet_grabbed' })
    $let = @($ga | Where-Object { $_.event -eq 'puppet_released' })
    $refused = @($ga | Where-Object { $_.event -eq 'puppet_grab_refused' })
    Write-Host "on the host: puppet held $($took.Count) time(s) ($(@($took | ForEach-Object { "$($_.anim)$(if (-not $_.shown) { '?' })" }) -join ',')), let go $($let.Count) ($(@($let | ForEach-Object { "$($_.why) $([math]::Round([double]$_.seconds, 1)) s" }) -join ', ')), refused $($refused.Count)"
    Assert-That ($took.Count + $refused.Count -ge $held.Count -and $took.Count -ge 1) "the host's $Kind held the guest's puppet"
    Assert-That ($let.Count -ge $took.Count) 'and let it go every time'
}
foreach ($who in @($a, $b)) {
    $bad = @(Read-Events $who | Where-Object { $_.event -in @('frame_exception', 'mirror_error', 'mirror_spawn_failed') })
    if ($bad.Count) { $bad | Select-Object -First 3 | ForEach-Object { Write-Host "  $who $($_.event): $($_ | ConvertTo-Json -Compress -Depth 3)" } }
    Assert-That (@($bad | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
