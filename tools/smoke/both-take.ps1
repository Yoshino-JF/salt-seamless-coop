# Both players open the same sack at the same moment. The result must be the simplest one: each has one more of the item,
# nobody has two. A 100 ms delay on the link makes sure neither machine has heard of the other's take when it takes.
param([int]$Slot = 0, [int]$Port = 27550, [double]$DelayMs = 100)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-both-host'
$b = 'smoke-both-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Of([string]$Profile, [string]$Event, [string]$Flag) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event -and $_.flag -eq $Flag }) }
$impair = @('--delay-ms', $DelayMs)

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') + $impair) 'both-host'
$guestGame = $null
$flag = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod (@('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host') + $impair) 'both-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    foreach ($p in @($a, $b)) { Request $p 'dev-near' 'GearItem|sack' }
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_dev_near' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'smoke_dev_near' }) -ge 1 } 15 $procs) 'both jumped to the nearest sack'
    $flag = (Last $a 'smoke_dev_near').flag
    Assert-That ($flag -and $flag -eq (Last $b 'smoke_dev_near').flag) "both stand at the same sack ($flag)"
    Start-Sleep -Seconds 3
    foreach ($p in @($a, $b)) { Request $p 'use-near' }
    Assert-That (Wait-Until { @(Of $a 'items_taken_sent' $flag).Count -ge 1 -and @(Of $b 'items_taken_sent' $flag).Count -ge 1 } 15 $procs) 'both opened it'
    # Long enough for each machine to hear of the other's take.
    Start-Sleep -Seconds 4
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

foreach ($p in @($a, $b)) {
    $took = @(Of $p 'items_taken_sent' $flag)
    $given = @(Of $p 'items_granted' $flag)
    $use = Last $p 'smoke_use'
    Write-Host "$p pressed at t=$($use.t): took $($took.Count) time(s) $(@($took | ForEach-Object { "$(@($_.before) -join ',') -> $(@($_.after) -join ',')" }) -join '; '), given $($given.Count) time(s)"
    Assert-That ($took.Count -eq 1) "$p took the item once"
    if ($took.Count -ge 1) { Assert-That (([int]@($took[0].after)[0] - [int]@($took[0].before)[0]) -eq 1) "$p has one more of it" }
    Assert-That ($given.Count -eq 0) "$p was not given a second one"
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
