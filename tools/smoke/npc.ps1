# Story NPCs in a session (phase 6B, decisions N1-N3). NPCs are each machine's own; a test NPC (the jester) is put
# beside each player and talked to as the Use key does.
#  lock      an NPC talks with one player at a time: while the host talks with the jester the guest's Use opens no
#            dialog and its screen says a teammate is talking; once the host is done the guest can, and then the host
#            cannot.
#  leave     the guest's game is closed while it talks: the NPC is free for the host again.
#  helm      the guest asks for the bad ending (the scarecrow's "take the helm"): refused, nothing ends.
#  personal  a creed choice the guest makes (the dark gatekeeper's answer) stays its own; a world flag set beside it
#            reaches the host as ever.
param([ValidateSet('lock', 'leave', 'helm', 'personal')][string]$Scenario = 'lock', [int]$Slot = 0, [int]$Port = 27599)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-npc-host'
$b = 'smoke-npc-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Count([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }).Count }
function Ask([string]$Profile, [string]$Name, [string]$Event, $Procs, [string]$Text = '') {
    $n = Count $Profile $Event
    Request $Profile $Name $Text
    [void](Wait-Until { (Count $Profile $Event) -gt $n } 10 $Procs)
    Last $Profile $Event
}
# Use at the NPC: what the talk came to (the dialog open or not), after the mod had its say.
function Talk([string]$Profile, $Procs) {
    [void](Ask $Profile 'npc-talk' 'smoke_npc_talk' $Procs)
    Start-Sleep -Milliseconds 700
    Ask $Profile 'npc-state' 'smoke_npc_state' $Procs
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') "npc-$Scenario-host"
$guestGame = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    Request $a 'stand'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host') "npc-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Until { (Count $a 'puppet_spawned') -ge 1 } 30 $procs) 'the host sees the guest'
    Start-Sleep -Seconds 3

    if ($Scenario -in @('lock', 'leave')) {
        foreach ($who in @($a, $b)) {
            $made = Ask $who 'npc-spawn' 'smoke_npc_spawned' $procs 'jester'
            Assert-That ($null -ne $made -and [int]$made.npc -ge 0 -and [int]$made.dialog -ge 0) "$who has a jester beside it (dialog $($made.dialog))"
        }
        if ($script:Failed) { throw 'no test NPC' }
    }
    if ($Scenario -eq 'lock') {
        $s = Talk $a $procs
        Assert-That ([bool]$s.talking) 'the host talks with the jester'
        Assert-That ((Count $a 'npc_talk_started') -eq 1) 'and holds it'
        Start-Sleep -Seconds 1
        $s = Talk $b $procs
        Assert-That (-not [bool]$s.talking) "the guest's Use opens no dialog meanwhile"
        Assert-That ((Count $b 'npc_talk_refused') -ge 1) 'it was refused'
        Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'status_drawn' -and $_.kind -eq 'notice' }).Count -ge 1) 'and its screen says why'
        Request $a 'npc-end'
        Assert-That (Wait-Until { (Count $a 'npc_talk_ended') -ge 1 } 10 $procs) 'the host is done talking'
        Start-Sleep -Seconds 1
        $s = Talk $b $procs
        Assert-That ([bool]$s.talking -and (Count $b 'npc_talk_started') -eq 1) 'now the guest talks with the jester'
        Start-Sleep -Seconds 1
        $s = Talk $a $procs
        Assert-That (-not [bool]$s.talking -and (Count $a 'npc_talk_refused') -ge 1) 'and the host cannot'
        Request $b 'npc-end'
        Assert-That (Wait-Until { (Count $b 'npc_talk_ended') -ge 1 } 10 $procs) 'the guest is done talking'
        Assert-That ((Count $b 'npc_talk_denied') -eq 0 -and (Count $a 'npc_talk_denied') -eq 0) 'nobody had an open dialog closed under it'
    }
    if ($Scenario -eq 'leave') {
        $s = Talk $b $procs
        Assert-That ([bool]$s.talking) 'the guest talks with the jester'
        Start-Sleep -Seconds 1
        $s = Talk $a $procs
        Assert-That (-not [bool]$s.talking) 'the host cannot meanwhile'
        Stop-Mod $guestGame
        $guestGame = $null
        Assert-That (Wait-Until { (Count $a 'puppet_removed') -ge 1 } 20 @($hostGame)) 'the guest left'
        Start-Sleep -Seconds 1
        $s = Talk $a @($hostGame)
        Assert-That ([bool]$s.talking) 'the jester is free for the host again'
        Request $a 'npc-end'
    }
    if ($Scenario -eq 'helm') {
        $w0 = Ask $b 'wallet' 'wallet' $procs
        Request $b 'npc-store' 'takehelm'
        Assert-That (Wait-Until { (Count $b 'ending_refused') -ge 1 } 10 $procs) "the guest's bad ending is refused"
        Start-Sleep -Seconds 5
        $w1 = Ask $b 'wallet' 'wallet' $procs
        Assert-That ($null -ne $w1 -and [double]$w1.t -gt [double]$w0.t -and [double]$w1.hp -gt 0) "the guest is still in the world (hp $([int]$w1.hp))"
        $s = Ask $b 'npc-state' 'smoke_npc_state' $procs
        Assert-That ($null -ne $s -and -not [bool]$s.ending) 'no ending began on the guest'
        Assert-That (-not $hostGame.HasExited -and (Count $a 'puppet_removed') -eq 0) 'the host still has the guest'
    }
    if ($Scenario -eq 'personal') {
        Request $b 'flag-set' 'dark_talk_bad'
        # (One request file per name: the second would overwrite the first before it is read.)
        Start-Sleep -Seconds 2
        Request $b 'flag-set' 'smoke_npc_world_mark'
        Assert-That (Wait-Until { @(Read-Events $a | Where-Object { $_.event -eq 'world_flags_applied' -and @($_.flags) -contains 'smoke_npc_world_mark' }).Count -ge 1 } 15 $procs) 'a world flag the guest set reached the host'
        Start-Sleep -Seconds 2
        $mine = Ask $b 'flag-check' 'smoke_flag_check' $procs 'dark_talk_bad'
        $theirs = Ask $a 'flag-check' 'smoke_flag_check' $procs 'dark_talk_bad'
        Assert-That ([bool]$mine.present) 'the guest has its answer to the dark gatekeeper'
        Assert-That (-not [bool]$theirs.present) "the host's world does not"
        $sent = @(Read-Events $b | Where-Object { $_.event -eq 'world_flags_sent' } | ForEach-Object { @($_.flags) })
        Assert-That ($sent -notcontains 'dark_talk_bad') 'it was never sent'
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
