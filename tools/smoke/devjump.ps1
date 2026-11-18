# Test console jumps: the player lands where the fixture is and is still alive and standing a few seconds later.
param([int]$Slot = 0, [int]$Port = 27544, [int]$SettleSec = 4)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-jump-host'
function Request([string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$a\logs\$Name.request") -Value $Text -Encoding ASCII
}
# The places the owner died at on 2026-11-09, one of each other kind, and a mimic.
# The Unskinned's spawn point lies 23 px inside the floor: the jump must stand the player on top of it (2026-11-12).
$targets = @('Sanctuary:#1', 'Chest:forest_redmage_13008', 'Chest:sanc1salt', 'Door:castledoor', 'Switch:cavedoorswitch1', 'Boss:monster monster')

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') 'jump-host'
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    Start-Sleep -Seconds 2
    # Monsters hiding as chests are a kind of their own; the one nearest the start is jumped to like the rest.
    $fx = @(Read-Events $a | Where-Object { $_.event -eq 'dev_fixtures' }) | Select-Object -Last 1
    Assert-That ($fx -and [int]$fx.mimics -gt 0) "the console found mimics on the map ($($fx.mimics))"
    Request 'dev-kind' 'Mimic'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'dev_selected' -and $_.kind -eq 'Mimic' }) -ge 1 } 10 @($hostGame)) 'selected the nearest mimic'
    $mimic = @(Read-Events $a | Where-Object { $_.event -eq 'dev_selected' -and $_.kind -eq 'Mimic' }) | Select-Object -Last 1
    Assert-That ($mimic -and $mimic.name) "nearest mimic: $($mimic.name)"
    if ($mimic.name) { $targets += "Mimic:$($mimic.name)" }
    foreach ($t in $targets) {
        $jumps = Count-Matching $a { $_.event -eq 'dev_jump' }
        Request 'dev-select' $t
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'dev_jump' }) -gt $jumps } 10 @($hostGame)) "jumped to $t"
        $jump = @(Read-Events $a | Where-Object { $_.event -eq 'dev_jump' }) | Select-Object -Last 1
        if ($t -eq 'Boss:monster monster') { Assert-That ([double]$jump.landedY -lt [double]$jump.y) "lifted out of the floor at $t ($($jump.y) -> $($jump.landedY))" }
        Start-Sleep -Seconds $SettleSec
        $wheres = Count-Matching $a { $_.event -eq 'dev_where' }
        Request 'dev-where'
        Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'dev_where' }) -gt $wheres } 10 @($hostGame)) "asked where after $t"
        $w = @(Read-Events $a | Where-Object { $_.event -eq 'dev_where' }) | Select-Object -Last 1
        $dx = [math]::Abs([double]$w.x - [double]$jump.x); $dy = [math]::Abs([double]$w.y - [double]$jump.y)
        Write-Host "$t : jump ($($jump.x), $($jump.y)) -> now ($($w.x), $($w.y)) hp $($w.hp) state $($w.state) dying $($w.dying) anim $($w.anim)"
        Assert-That ([double]$w.hp -gt 0 -and [double]$w.dying -le 0) "alive $SettleSec s after jumping to $t"
        # The smoke input keeps the player running about, so a few hundred pixels are normal; a rescue after a deadly fall
        # puts the player thousands of pixels away.
        Assert-That ($dx -lt 1200 -and $dy -lt 800) "still near $t ($([int]$dx), $([int]$dy) px away)"
    }
}
finally {
    Stop-Mod $hostGame
}
Assert-That (@(Read-Events $a | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) 'no frame exception'
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
