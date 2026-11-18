# The ending is the host's (recon M4/M5).
#  guest  the guest's game tries every way into an ending and is refused each time: nothing of its character changes
#         (flags, keys, the count of its worlds), no ending music, still in the world. Dropped past the edge where the
#         good ending begins, it is put back. The host's game hears nothing of it.
#  host   the host's ending begins: the guest is told and the ending plays there too. When the host's credits begin the
#         guest is let go: a line on its screen says the host finished, it saves with its own world kept and goes back
#         to its title. (Whether the host then opens its save again and is joined is printed, not required: the smoke's
#         host opens its save only once.)
param([ValidateSet('guest', 'host')][string]$Scenario = 'guest', [int]$Slot = 0, [int]$Port = 27630)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = "smoke-ending-$Scenario-host"
$b = "smoke-ending-$Scenario-guest"
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Count([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }).Count }
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Ask([string]$Profile, [string]$Name, [string]$Text = '') {
    $n = Count $Profile 'smoke_ending_state'
    Request $Profile $Name $Text
    if (-not (Wait-Until { (Count $Profile 'smoke_ending_state') -gt $n } 10 $procs)) { return $null }
    Last $Profile 'smoke_ending_state'
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "ending-$Scenario-host"
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "ending-$Scenario-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Start-Sleep -Seconds 2
    $g0 = Ask $b 'ending-state'
    Assert-That ($null -ne $g0) 'the guest said how it stands'
    if ($Scenario -eq 'guest') {
        $g1 = Ask $b 'ending-try'
        Write-Host "guest before: flags $($g0.flags) keys $($g0.keys) worlds $($g0.playthrough); after trying: flags $($g1.flags) keys $($g1.keys) worlds $($g1.playthrough) music $($g1.music) state $($g1.gameState) nameless $($g1.nameless)"
        $refused = @(Read-Events $b | Where-Object { $_.event -eq 'ending_refused' } | ForEach-Object { $_.script })
        Write-Host "refused: $($refused -join ', ')"
        Assert-That ($refused -contains 'init' -and $refused -contains 'nameless' -and $refused -contains 'credits') 'every way into an ending was refused'
        Assert-That ($null -ne $g1 -and [double]$g1.music -eq 0 -and [int]$g1.gameState -eq 1 -and [double]$g1.nameless -eq 0) 'no ending began for the guest'
        Assert-That ([int]$g1.flags -eq [int]$g0.flags -and [int]$g1.keys -eq [int]$g0.keys -and [int]$g1.playthrough -eq [int]$g0.playthrough) "the guest's character is as it was"
        Request $b 'ending-fall'
        Assert-That (Wait-Until { (Count $b 'ending_put_back') -ge 1 } 10 $procs) 'dropped past the edge, the guest is put back'
        Start-Sleep -Seconds 1
        $g2 = Ask $b 'ending-state'
        $back = Last $b 'ending_put_back'
        Write-Host "put back ($($back.how)) from y $([int]$back.fromY) to ($([int]$back.x),$([int]$back.y)); now at y $([int]$g2.y), music $($g2.music)"
        Assert-That ($null -ne $g2 -and [double]$g2.y -lt 47500 -and [double]$g2.music -eq 0) 'it stands above the edge again, with no ending'
        $h = Ask $a 'ending-state'
        Assert-That ($null -ne $h -and [double]$h.music -eq 0 -and (Count $a 'ending_started') -eq 0) 'the host heard of no ending'
    }
    else {
        Request $a 'ending-start' 'good'
        Assert-That (Wait-Until { (Count $a 'ending_started') -ge 1 } 10 $procs) "the host's ending began"
        Assert-That (Wait-Until { (Count $b 'ending_shared') -ge 1 } 10 $procs) 'the guest was told'
        Start-Sleep -Seconds 2
        $g1 = Ask $b 'ending-state'
        Write-Host "guest in the host's ending: music $($g1.music), state $($g1.gameState), good $((Last $b 'ending_shared').good)"
        Assert-That ($null -ne $g1 -and [double]$g1.music -gt 1 -and [int]$g1.gameState -eq 1 -and (Last $b 'ending_shared').good) 'the ending plays for the guest, still in the world'
        Request-Shot $b 'ending-guest'
        Request $a 'ending-credits'
        Assert-That (Wait-Until { (Count $a 'host_left_world') -ge 1 } 15 $procs) "the host's credits began and the guests were let go"
        Assert-That (Wait-Until { (Count $b 'back_at_title') -ge 1 } 60 $procs) 'the guest saved and returned to its title'
        $said = -join ([char[]](0x623F, 0x4E3B, 0x901A, 0x5173, 0x4E86))
        Assert-That (@(Read-Events $b | Where-Object { $_.event -eq 'status_drawn' -and "$($_.text)".Contains($said) }).Count -ge 1) 'a line on its screen said the host finished'
        $save = Last $b 'guest_save'
        Assert-That ($null -ne $save -and $save.savedFingerprint -eq $save.homeFingerprint) "its save keeps its own world ($($save.reason))"
        Assert-That ((Count $b 'ending_refused') -eq 0) 'nothing had to be refused on the guest'
        $applied = Count $b 'world_applied'
        $again = Wait-Until { (Count $b 'world_applied') -gt $applied } 75 $procs
        Write-Host "host after its credits: world_ready $(Count $a 'world_ready') time(s); the guest joined again: $again"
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
