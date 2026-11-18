# Two sessions in a row on the same saves (owner 2026-11-14: "a co-op save must not go back next time"). Session one:
# the host pulls a switch and is given salt, the guest is given salt in the host's world; both quit to the title, which
# saves. Session two, without resetting anything: both start again, the guest joins; the host's switch is still pulled on
# both machines and each one's salt is what it had at the end of session one.
param([int]$Slot = 0, [int]$Port = 27592, [int]$HostSalt = 1111, [int]$GuestSalt = 2222)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-twice-host'
$b = 'smoke-twice-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Wallet([string]$Profile, $Procs) {
    $n = Count-Matching $Profile { $_.event -eq 'wallet' }
    Request $Profile 'wallet'
    [void](Wait-Until { (Count-Matching $Profile { $_.event -eq 'wallet' }) -gt $n } 10 $Procs)
    Last $Profile 'wallet'
}
function Session([string]$Tag, [string[]]$HostExtra, [string[]]$GuestExtra, [scriptblock]$Body) {
    $readyH = Count-Matching $a { $_.event -eq 'world_ready' }
    $hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $HostExtra) "twice-$Tag-host"
    $guestGame = $null
    try {
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'world_ready' }) -gt $readyH } 180 @($hostGame)) "host entered the world ($Tag)"
        $readyG = Count-Matching $b { $_.event -eq 'world_ready' }
        $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $GuestExtra) "twice-$Tag-guest"
        $procs = @($hostGame, $guestGame)
        Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_ready' }) -gt $readyG } 180 $procs) "guest entered the host world ($Tag)"
        & $Body $procs
    }
    finally {
        if ($guestGame) { Stop-Mod $guestGame }
        Start-Sleep -Seconds 2
        Stop-Mod $hostGame
    }
}

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$flag = $null; $sequences = ''; $end1 = @{}

Session 'one' @('--smoke-world-mark', '--smoke-give-salt', $HostSalt) @('--smoke-give-salt', $GuestSalt) {
    param($procs)
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_world_mark' }) -ge 1 } 30 $procs) 'session one: the host pulled a switch'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_salt_given' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'smoke_salt_given' }) -ge 1 } 30 $procs) 'session one: both were given salt'
    $mark = Last $a 'smoke_world_mark'
    $script:flag = $mark.flag
    $script:sequences = @($mark.sequences) -join ','
    # Salt given arrives a moment later (the game counts it in).
    Start-Sleep -Seconds 4
    foreach ($who in @($a, $b)) { $end1[$who] = Wallet $who $procs }
    Write-Host "session one ends: host salt $($end1[$a].salt)+$($end1[$a].pendingSalt), guest salt $($end1[$b].salt)+$($end1[$b].pendingSalt); switch $script:flag"
    Request $b 'quit-title'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'guest_save' -and $_.reason -eq 'game' }) -ge 1 } 20 $procs) 'session one: the guest saved by quitting to the title'
    Request $a 'quit-title'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_quit_title' }) -ge 1 } 20 $procs) 'session one: the host saved by quitting to the title'
    Start-Sleep -Seconds 3
}

$checks = @{}
Session 'two' @() @() {
    param($procs)
    # Let both settle in the world before asking.
    Start-Sleep -Seconds 5
    foreach ($who in @($a, $b)) {
        $n = Count-Matching $who { $_.event -eq 'smoke_flag_check' }
        Request $who 'flag-check' "$flag|$sequences"
        [void](Wait-Until { (Count-Matching $who { $_.event -eq 'smoke_flag_check' }) -gt $n } 10 $procs)
        $checks[$who] = @{ Flag = (Last $who 'smoke_flag_check'); Wallet = (Wallet $who $procs) }
    }
}

foreach ($who in @($a, $b)) {
    $w0 = $end1[$who]; $w1 = $checks[$who].Wallet; $f = $checks[$who].Flag
    $had = [int]$w0.salt + [int]$w0.pendingSalt
    $has = if ($w1) { [int]$w1.salt + [int]$w1.pendingSalt } else { -1 }
    Write-Host "${who}: salt at the end of session one $had, at the start of session two $has; switch $flag present: $($f.present)"
    Assert-That ($null -ne $w1 -and $has -eq $had) "$who kept its salt into the next session ($has = $had)"
    Assert-That ($null -ne $f -and [bool]$f.present) "$who sees the host's switch still pulled in the next session"
}
Assert-That ([int]$end1[$a].salt + [int]$end1[$a].pendingSalt -gt 0 -and [int]$end1[$b].salt + [int]$end1[$b].pendingSalt -gt 0) 'both had salt to keep'
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$who had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
