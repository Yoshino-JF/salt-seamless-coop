# The salt a guest loses when it dies in the host's world (2026-11-16, owner: after dying as a guest the salt could not
# be found anywhere). A guest's monsters are the host's, and none of them has a place of its own, so the game ties the
# salt to where the guest last stood and makes a salt bat there. Checked: the guest dies, comes back at its sanctuary
# owing what it carried, the bat that holds it is in the guest's own game (not a mirror), killing it gives the salt
# back, and the host never hears of it.
param([int]$Slot = 0, [int]$Port = 27610, [int]$Salt = 777)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-saltbat-host'
$b = 'smoke-saltbat-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Ask([string]$Profile, [string]$Name, [string]$Event, [string]$Text = '') {
    $n = Count-Matching $Profile { $_.event -eq $Event }
    Request $Profile $Name $Text
    if (-not (Wait-Until { (Count-Matching $Profile { $_.event -eq $Event }) -gt $n } 10 $procs)) { return $null }
    @(Read-Events $Profile | Where-Object { $_.event -eq $Event }) | Select-Object -Last 1
}
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "saltbat-host"
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host') "saltbat-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    Start-Sleep -Seconds 2
    Assert-That ($null -ne (Ask $b 'salt-set' 'smoke_salt_set' "$Salt")) "the guest carries $Salt salt"
    $w0 = Ask $b 'wallet' 'wallet'
    Request $b 'dev-key' 'F10'
    # The game brings a dead player back after its death screen (about 8 s). Asked every second from then on: the test
    # dies beside a sanctuary, whose guard kills the bat within seconds (which gives the salt back as well), at times
    # in the very moment the guest is back: what it owed is then read from while it lay dead.
    $w1 = $null
    $owing = $null
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 700
        $w1 = Ask $b 'wallet' 'wallet'
        if ($null -ne $w1 -and [int]$w1.owed -gt 0) { $owing = $w1 }
        if ($null -ne $w1 -and [double]$w1.hp -gt 0 -and $null -ne $owing) { break }
    }
    Write-Host "guest before: salt $($w0.salt) at ($([int]$w0.x),$([int]$w0.y)); after dying: salt $($w1.salt) owed $($w1.owed) holder x $([int]$w1.ownerX) hp $([int]$w1.hp) at ($([int]$w1.x),$([int]$w1.y))"
    Assert-That ($null -ne $w1 -and [double]$w1.hp -gt 0) 'the guest is alive again'
    Assert-That ($null -ne $owing -and [int]$owing.owed -eq $Salt -and [int]$owing.salt -eq 0 -and [double]$owing.ownerX -ne 0) "the guest owes the $Salt salt it carried"
    $h = Ask $b 'salt-holder' 'smoke_salt_holder'
    Write-Host "holder: found $($h.found) name $($h.name) mirror $($h.mirror) at ($([int]$h.x),$([int]$h.y)); salt tied to ($([int]$h.ownerX),$([int]$h.ownerY))"
    $gone = @(Read-Events $b | Where-Object { $_.event -eq 'salt_holder_died' -and $_.name -eq 'saltbat' -and [int]$_.owed -eq $Salt })
    if ($gone.Count) { Write-Host "the bat died already, to $($gone[0].byName)" }
    Assert-That (($null -ne $h -and $h.found -and $h.name -eq 'saltbat' -and -not $h.mirror) -or $gone.Count -ge 1) 'a salt bat of the guest''s own holds the salt'
    $k = Ask $b 'salt-holder' 'smoke_salt_holder' 'kill'
    Write-Host "killed by the guest: $($k.killed) (otherwise the sanctuary's guard got to it first)"
    Start-Sleep -Seconds 4
    $w2 = Ask $b 'wallet' 'wallet'
    Write-Host "guest after the bat died: salt $($w2.salt) pending $($w2.pendingSalt) owed $($w2.owed)"
    Assert-That ($null -ne $w2 -and [int]$w2.owed -eq 0 -and ([int]$w2.salt + [int]$w2.pendingSalt) -ge $Salt) 'the salt is back with the guest'
    Assert-That ((Count-Matching $a { $_.event -eq 'loot_salt' }) -eq 0) 'the host settled no kill for it'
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
