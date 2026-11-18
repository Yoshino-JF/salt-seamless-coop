# What eats at a monster, on the guest (recon C3). The host's test monster is set on fire, then poisoned, as a burning
# or poisoned blow does it. The host tells the guest what takes its health; the guest shows it on its mirror (the glow,
# the numbers) while it lasts and stops when the host says it is over. Pictures of the guest are kept for a look.
param([string]$Spawn = 'knight', [int]$Slot = 0, [int]$Port = 27650)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-harm-host'
$b = 'smoke-harm-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Heard([string]$Profile, [string]$Event, [int]$Id) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event -and [int]$_.netId -eq $Id }) }
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-spawn', $Spawn, '--smoke-sturdy') "harm-host"
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "harm-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the world'
    Assert-That (Wait-Event $a 'smoke_spawned' 90 $hostGame) 'host spawned the test monster'
    if ($script:Failed) { throw 'no monster' }
    $id = [int](@(Read-Events $a | Where-Object { $_.event -eq 'smoke_spawned' }) | Select-Object -First 1).netId
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'mirror_spawned' -and [int]$_.netId -eq $id }) -ge 1 } 15 $procs) 'the guest sees it'
    foreach ($harm in @(@{ Kind = 1; Name = 'fire' }, @{ Kind = 4; Name = 'poison' })) {
        $k = $harm.Kind
        $told = (Heard $a 'monster_debuffs' $id).Count
        $shown = (Heard $b 'mirror_debuffs' $id).Count
        Request $a 'harm-spawned' "$k|40"
        Assert-That (Wait-Until { @(Heard $a 'monster_debuffs' $id | Select-Object -Skip $told | Where-Object { @($_.ticks).Count -gt $k -and [double]@($_.ticks)[$k] -gt 0 }).Count -ge 1 } 10 $procs) "the host says $($harm.Name) eats at its monster"
        Assert-That (Wait-Until { @(Heard $b 'mirror_debuffs' $id | Select-Object -Skip $shown | Where-Object { @($_.ticks).Count -gt $k -and [double]@($_.ticks)[$k] -gt 0 }).Count -ge 1 } 10 $procs) "the guest shows $($harm.Name) on its mirror"
        Start-Sleep -Milliseconds 700
        Request-Shot $b "harm-$($harm.Name)-guest"
        # It burns out on the host; the guest stops showing it.
        Assert-That (Wait-Until { $last = Heard $b 'mirror_debuffs' $id | Select-Object -Last 1; $null -ne $last -and @($last.ticks).Count -eq 0 } 60 $procs) "and stops when the $($harm.Name) is over"
        $h = Heard $a 'monster_debuffs' $id | Select-Object -Skip $told
        Write-Host "$($harm.Name): the host spoke $(@($h).Count) time(s): $(@($h | ForEach-Object { if (@($_.ticks).Count) { '{0:N1}' -f [double]@($_.ticks)[$k] } else { 'over' } }) -join ', ')"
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
