# Test-build keys: a guest goes to the test field, marks it, asks the host for a monster (spawned next to the guest and
# mirrored), dies, and comes back to life at the test field.
param([int]$Slot = 0, [int]$Port = 27538, [int]$TimeoutSec = 60)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-devspawn-host'
$b = 'smoke-devspawn-guest'

function Request-Dev([string]$Name) { New-Item -ItemType File -Force (Join-Path $ModRoot "profiles\$b\logs\$Name.request") | Out-Null }

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'devspawn-host'
$guestGame = $null
$procs = @()
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input') 'devspawn-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'puppet_spawned' 180 $guestGame) 'guest joined'

    Request-Dev 'devfield-go'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_field_go' }) -ge 1 } 20 $procs) 'guest went to the test field'
    Start-Sleep -Seconds 2
    Request-Dev 'devfield-mark'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_field_marked' }) -ge 1 } 20 $procs) 'guest marked the test field'

    Request-Dev 'devspawn-ogre'
    $goal = { (Count-Matching $a { $_.event -eq 'dev_spawn' -and $_.forPlayer -eq 1 -and $_.monster -eq 'ogre' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'mirror_spawned' -and $_.name -eq 'ogre' -and $_.netId -ge 32768 }) -ge 1 }
    Assert-That (Wait-Until $goal $TimeoutSec $procs) 'the host spawned an ogre at the field for the guest and the guest mirrored it'
    Request-Shot $b 'devspawn-guest-field'

    # NumPad4: an eyeball, which wards the monster next to it; it hovers, and must still be mirrored.
    Request-Dev 'devspawn-eyeball'
    $goal = { (Count-Matching $a { $_.event -eq 'dev_spawn' -and $_.forPlayer -eq 1 -and $_.monster -eq 'eyeball' }) -ge 1 -and (Count-Matching $b { $_.event -eq 'mirror_spawned' -and $_.name -eq 'eyeball' -and $_.netId -ge 32768 }) -ge 1 }
    Assert-That (Wait-Until $goal $TimeoutSec $procs) 'the host spawned an eyeball for the guest and the guest mirrored it'

    Request-Dev 'dev-die'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_died' }) -ge 1 } 20 $procs) 'guest died'
    Start-Sleep -Seconds 12
    Request-Dev 'dev-where'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'dev_where' }) -ge 1 } 20 $procs) 'guest reported where it is'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$hostEvents = Read-Events $a
$guestEvents = Read-Events $b
$mark = @($guestEvents | Where-Object { $_.event -eq 'dev_field_marked' }) | Select-Object -First 1
$where = @($guestEvents | Where-Object { $_.event -eq 'dev_where' }) | Select-Object -Last 1
if ($mark -and $where) {
    $d = [Math]::Abs([double]$where.x - [double]$mark.x) + [Math]::Abs([double]$where.y - [double]$mark.y)
    Write-Host "respawned at $($where.x),$($where.y) hp $($where.hp); field $($mark.x),$($mark.y)"
    Assert-That ($d -lt 400 -and [double]$where.hp -gt 0) "the guest came back to life at the test field (off by $([int]$d) px)"
}
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $guestEvents })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
