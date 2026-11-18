# Phase 3 Task 5: a guest's saves keep its own world. The guest joins a host that pulled a switch, gains salt, saves on
# request and by quitting to the title; then it loads the same save alone. Its world must be exactly as before the
# session, its salt higher, and the pre-session save kept as a backup. Task 7: the host carries a key and a rune the guest
# lacks; the guest may use both while online and has neither in its own save. Design 5.6: the guest also finds a key, a
# rune and a weapon of its own in the host's world; only the weapon goes home.
param([int]$Slot = 0, [int]$Port = 27541, [int]$TimeoutSec = 60, [int]$Salt = 1234, [string]$Key = 'key_fortress', [string]$Rune = 'rune_upside_down', [string]$GuestKey = 'key_dungeon', [string]$GuestRune = 'rune_wall_jump', [string]$GuestWeapon = 'sword_dread')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-split-host'
$b = 'smoke-split-guest'
$found = "$GuestKey,$GuestRune,$GuestWeapon"

$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$saveFile = Join-Path $ModRoot "profiles\$b\savedata\dat$Slot.slv"
# The profile copies the original saves when the game first starts, so the pre-session save is the original one.
$saveHashBefore = (Get-FileHash (Join-Path $OriginalDir "savedata\dat$Slot.slv") -Algorithm SHA256).Hash
function Request-Guest([string]$Name) { New-Item -ItemType File -Force (Join-Path $ModRoot "profiles\$b\logs\$Name.request") | Out-Null }

$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-world-mark', '--smoke-give-item', "$Key,$Rune") 'split-host'
$guestGame = $null
$procs = @($hostGame)
$session = @()
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_world_mark' }) -ge 1 } 30 $procs) 'host pulled a switch'
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-give-salt', $Salt, '--smoke-give-item', $found, '--smoke-check-item', $found) 'split-guest'
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_salt_given' }) -ge 1 } 20 $procs) 'guest was given salt'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'runes_merged' }) -ge 1 } 20 $procs) "guest merged the host's runes"
    Set-Content -Path (Join-Path $ModRoot "profiles\$b\logs\key-check.request") -Value $Key -Encoding ASCII
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'has_key' }) -ge 1 } 20 $procs) 'guest asked for the key'

    Request-Guest 'guest-save'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'guest_save' -and $_.reason -eq 'request' }) -ge 1 } 20 $procs) 'guest saved on request'
    Request-Guest 'quit-title'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'guest_save' -and $_.reason -eq 'game' }) -ge 1 } 20 $procs) 'guest saved by quitting to the title'
    Start-Sleep -Seconds 3
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
$session = @(Read-Events $b)
$hostEvents = Read-Events $a

# The guest alone, on the same save. The log keeps the session's events, so wait for one more fingerprint.
$known = Count-Matching $b { $_.event -eq 'world_fingerprint' }
$soloGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--autoload', $Slot, '--smoke-input', '--smoke-check-item', $found) 'split-solo'
try {
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'world_fingerprint' }) -gt $known } 180 @($soloGame)) 'guest loaded its save alone'
}
finally {
    Stop-Mod $soloGame
}
$solo = @(Read-Events $b)

$first = @($session | Where-Object { $_.event -eq 'world_fingerprint' }) | Select-Object -First 1
$last = @($solo | Where-Object { $_.event -eq 'world_fingerprint' }) | Select-Object -Last 1
$saves = @($session | Where-Object { $_.event -eq 'guest_save' })
Write-Host "saves: $(($saves | ForEach-Object { $_.reason }) -join ', ')"
Assert-That ($saves.Count -ge 2) "guest saved at least twice in the session ($($saves.Count))"
foreach ($s in $saves) {
    Assert-That ($s.savedFingerprint -eq $s.homeFingerprint) "save ($($s.reason)) kept the home world"
}
Assert-That ($first -and $last) 'world fingerprints were logged before and after the session'
if ($first -and $last) {
    Write-Host "salt before $($first.salt), after $($last.salt); flags before $($first.flags), after $($last.flags)"
    Assert-That ($last.fingerprint -eq $first.fingerprint) 'the guest world is exactly as before the session'
    Assert-That ([int]$last.salt -eq [int]$first.salt + $Salt) "the guest kept the salt it gained ($($last.salt) = $($first.salt) + $Salt)"
}
$hasKey = @($session | Where-Object { $_.event -eq 'has_key' }) | Select-Object -First 1
Assert-That ($hasKey -and [bool]$hasKey.value) "a door would open for the guest with the host's $Key"
$merged = @($session | Where-Object { $_.event -eq 'runes_merged' }) | Select-Object -Last 1
$given = @($hostEvents | Where-Object { $_.event -eq 'smoke_item_given' })
Write-Host "host items: $(($given | ForEach-Object { "$($_.name)@$($_.slot)" }) -join ', '); guest runes $($merged.runes), host runes $($merged.hostMask)"
if ($merged) {
    Assert-That ([int]$merged.hostMask -ne 0) 'the host had a rune to lend'
    Assert-That (([int]$merged.runes -band [int]$merged.hostMask) -eq [int]$merged.hostMask) "the guest has the host's runes ($($merged.runes) includes $($merged.hostMask))"
}
$soloKeys = @($solo | Where-Object { $_.event -eq 'inv_keys' -and $_.phase -eq 'before' }) | Select-Object -Last 1
Assert-That ($null -ne $soloKeys) 'the solo load logged its keys'
if ($soloKeys) {
    Assert-That (-not (@($soloKeys.keys) -contains $Key) -and -not (@($soloKeys.runes) -contains $Rune)) "the guest's own save has neither the host's $Key nor $Rune"
}
$givenGuest = @($session | Where-Object { $_.event -eq 'smoke_item_given' })
Write-Host "guest items: $(($givenGuest | ForEach-Object { "$($_.name)@$($_.slot)" }) -join ', ')"
Assert-That ($givenGuest.Count -eq 3) 'the guest found three items in the host world'
foreach ($s in $saves) {
    $left = @($s.leftBehind)
    Assert-That (($left -contains $GuestKey) -and ($left -contains $GuestRune) -and -not ($left -contains $GuestWeapon)) "save ($($s.reason)) left behind only the key items ($($left -join ','))"
}
if ($first -and $last) {
    # Counts of key, rune and weapon, in that order, before the session and back home.
    $was = @($first.itemCounts); $now = @($last.itemCounts)
    Write-Host "key/rune/weapon before $($was -join '/'), at home $($now -join '/')"
    Assert-That ($was.Count -eq 3 -and $now.Count -eq 3) 'item counts were logged before and after the session'
    if ($was.Count -eq 3 -and $now.Count -eq 3) {
        Assert-That ([int]$now[2] -eq [int]$was[2] + 1) "the guest took the $GuestWeapon it found home"
        Assert-That ([int]$now[0] -eq [int]$was[0] -and [int]$now[1] -eq [int]$was[1]) "the guest took neither the $GuestKey nor the $GuestRune it found home"
    }
}
$backup = "$saveFile.coop-backup"
Assert-That (Test-Path $backup) 'a backup of the pre-session save exists'
if (Test-Path $backup) {
    Assert-That ((Get-FileHash $backup -Algorithm SHA256).Hash -eq $saveHashBefore) 'the backup is the pre-session save'
}
foreach ($set in @(@{ Name = 'host'; Events = $hostEvents }, @{ Name = 'guest'; Events = $solo })) {
    Assert-That (@($set.Events | Where-Object { $_.event -eq 'frame_exception' }).Count -eq 0) "$($set.Name) had no frame exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
