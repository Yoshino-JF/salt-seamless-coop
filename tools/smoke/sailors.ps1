# The upper deck of the opening's ship in a session (0.7.5): the game makes each sailor with a marauder that fences
# with him and kills him, a scene drawn through the link of the pair. In a session the host sends the sailors away and
# the marauders stand free, ordinary enemies, the same on every machine. Host and guest play new characters.
param([int]$Port = 27694)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-sailors-host'
$b = 'smoke-sailors-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Count([string]$Profile, [string]$Event) { Count-Matching $Profile { $_.event -eq $Event } }
function Wallet([string]$Profile) {
    $n = Count $Profile 'wallet'
    Request $Profile 'wallet'
    [void](Wait-Until { (Count $Profile 'wallet') -gt $n } 5 $procs)
    @(Read-Events $Profile | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
}
function Go([int]$X, [int]$Y) {
    foreach ($each in @($a, $b)) {
        $w = Wallet $each
        Request $each 'hop' ("{0},{1},900" -f [int]($X - [double]$w.x), [int]($Y - [double]$w.y))
    }
    Start-Sleep -Seconds 5
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'sailors-host'
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'the host entered the world with a new character'
    if ($script:Failed) { throw 'host not ready' }
    Start-Sleep -Seconds 3
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--smoke-input', '--smoke-new-character') 'sailors-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count $b 'world_applied') -ge 1 } 150 $procs) 'the guest came into the host world'
    if ($script:Failed) { throw 'guest not in' }
    Assert-That ((Count $a 'sailor_sent_away') -ge 4) "the host's ship has the marauders without their sailors ($(Count $a 'sailor_sent_away') sailors sent away)"
    Start-Sleep -Seconds 3
    $names = @(Read-Events $b | Where-Object { $_.event -eq 'mirror_spawned' } | ForEach-Object { $_.name })
    Assert-That (@($names | Where-Object { $_ -eq 'sailor' }).Count -eq 0) 'the guest sees no sailor'
    Assert-That (@($names | Where-Object { $_ -eq 'marauder' }).Count -ge 5) "the guest sees the marauders ($(@($names | Where-Object { $_ -eq 'marauder' }).Count))"
    Assert-That ((Count $b 'mirror_hold') -eq 0) 'and no pair of monsters to link'
    # The opening's words stand on the guest's screen for some seconds more.
    Start-Sleep -Seconds 26
    foreach ($each in @($a, $b)) { Request $each 'stand'; Request $each 'god-on' }
    Start-Sleep -Seconds 1
    Go 3700 4470
    Request-Shot $a 'sailors-none-host'
    Request-Shot $b 'sailors-none-guest'
    # The guest strikes the first marauder as any enemy: its blows land on the host.
    Request $b 'attack-on'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'hit_applied' -and $_.landed }) -ge 1 } 40 $procs) "the guest's blows land on a marauder on the host"
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($each in @($a, $b)) {
    Assert-That (@(Read-Events $each | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$each had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
