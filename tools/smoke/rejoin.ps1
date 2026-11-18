# A guest coming back to the host world gets the host's movement runes and keys again (owner 2026-11-11). The host carries
# a rune. The guest joins, opens a sack holding a key, which the host is given too, and quits. Alone in its own world the
# key is gone, as phase 3 decided; joining again, the host's rune and that key work for the guest once more.
param([int]$Slot = 0, [int]$Port = 27549, [string]$Rune = 'rune_upside_down')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-rejoin-host'
$b = 'smoke-rejoin-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Last([string]$Profile, [string]$Event) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1 }
function Of([string]$Profile, [string]$Event, [string]$Flag) { @(Read-Events $Profile | Where-Object { $_.event -eq $Event -and $_.flag -eq $Flag }) }
function KeyCheck([string]$Key, $procs) {
    $known = Count-Matching $b { $_.event -eq 'has_key' }
    Request $b 'key-check' $Key
    if (-not (Wait-Until { (Count-Matching $b { $_.event -eq 'has_key' }) -gt $known } 20 $procs)) { return $null }
    [bool](Last $b 'has_key').value
}
$join = @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host')

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-give-item', $Rune) 'rejoin-host'
$guestGame = $null
$key = $null; $flag = $null; $soloHas = $null; $againHas = $null
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }

    # First visit: the guest finds a key in a sack.
    $guestGame = Start-Mod $join 'rejoin-guest-1'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'runes_merged' }) -ge 1 } 20 $procs) "guest borrowed the host's runes"
    if ($script:Failed) { throw 'first visit failed' }
    Request $b 'dev-near' 'KeyItem|sack'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_dev_near' }) -ge 1 } 15 $procs) 'guest looked for a key in a sack'
    $near = Last $b 'smoke_dev_near'
    if (-not [bool]$near.found) { throw 'no key in a sack left on this map' }
    $key = $near.name.Split(' ')[0]
    $flag = $near.flag
    Write-Host "key $key (flag $flag) at $($near.x),$($near.y)"
    Start-Sleep -Seconds 3
    for ($i = 0; $i -lt 4 -and @(Of $b 'items_taken_sent' $flag).Count -eq 0; $i++) {
        Request $b 'use-near'
        Start-Sleep -Seconds 2
    }
    Assert-That (@(Of $b 'items_taken_sent' $flag).Count -ge 1) "guest took $key"
    Assert-That (Wait-Until { @(Of $a 'items_granted' $flag).Count -ge 1 } 15 $procs) "the host was given $key too"
    Assert-That (Wait-Until { @(Read-Events $a | Where-Object { $_.event -eq 'abilities_sent' -and @($_.keys) -contains $key }).Count -ge 1 } 15 $procs) "the host now lends $key"
    Request $b 'quit-title'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'guest_save' -and $_.reason -eq 'game' }) -ge 1 } 20 $procs) 'guest saved by quitting to the title'
    Start-Sleep -Seconds 2
    Stop-Mod $guestGame
    $guestGame = $null

    # At home: the key found in the host world stayed there.
    $known = Count-Matching $b { $_.event -eq 'world_fingerprint' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--autoload', $Slot, '--smoke-input') 'rejoin-solo'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_fingerprint' }) -gt $known } 180 @($hostGame, $guestGame)) 'guest loaded its own world alone'
    # Loading logs the keys the save holds; a solo world runs no test requests.
    $soloKeys = @(Read-Events $b | Where-Object { $_.event -eq 'inv_keys' -and $_.phase -eq 'before' }) | Select-Object -Last 1
    $soloHas = if ($soloKeys) { @($soloKeys.keys) -contains $key } else { $null }
    Stop-Mod $guestGame
    $guestGame = $null

    # Back in the host world.
    $merged = Count-Matching $b { $_.event -eq 'runes_merged' }
    $ready = Count-Matching $b { $_.event -eq 'world_ready' }
    $guestGame = Start-Mod $join 'rejoin-guest-2'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_ready' }) -gt $ready } 180 $procs) 'guest came back to the host world'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'runes_merged' }) -gt $merged } 20 $procs) "guest borrowed the host's runes again"
    $againHas = KeyCheck $key $procs
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}

$back = @(Read-Events $b | Where-Object { $_.event -eq 'runes_merged' }) | Select-Object -Last 1
Write-Host "back in the host world: guest runes $($back.runes), host runes $($back.hostMask); key at home $soloHas, key back $againHas"
Assert-That ($null -ne $back -and [int]$back.hostMask -ne 0) 'the host had a rune to lend'
Assert-That ($null -ne $back -and ([int]$back.runes -band [int]$back.hostMask) -eq [int]$back.hostMask) "the returning guest has the host's runes ($($back.runes) includes $($back.hostMask))"
Assert-That ($soloHas -eq $false) "at home the guest has no $key (phase 3 rule)"
Assert-That ($againHas -eq $true) "back in the host world, a door would open for the guest with $key"
foreach ($p in @($a, $b)) {
    Assert-That (@(Read-Events $p | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$p had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
