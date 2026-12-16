# Where the teammate is (recon M1; owner 2026-11-16: its head, an arrow, its name and how far). Beside each other, each
# machine shows the other's name over its head; when the guest goes far away, each shows the other at the edge of its
# picture, with the distance. Pictures of both are kept for a look.
param([int]$Slot = 0, [int]$Port = 27620)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$a = 'smoke-mate-host'
$b = 'smoke-mate-guest'
function Request([string]$Profile, [string]$Name, [string]$Text = '') {
    Set-Content -Path (Join-Path $ModRoot "profiles\$Profile\logs\$Name.request") -Value $Text -Encoding ASCII
}
function Marks([string]$Profile) { @(Read-Events $Profile | Where-Object { $_.event -eq 'teammate_mark' }) }
$before = Get-TreeHash $OriginalDir
Reset-Profile $a | Out-Null
Reset-Profile $b | Out-Null
$hostGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $a, '--host', '--port', $Port, '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-sturdy') "mate-host"
$guestGame = $null
$procs = @($hostGame)
try {
    Assert-That (Wait-Event $a 'world_ready' 180 $hostGame) 'host entered the world'
    if ($script:Failed) { throw 'host not ready' }
    $guestGame = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $b, '--join', "127.0.0.1:$Port", '--password', 'smoke', '--autoload', $Slot, '--smoke-input', '--smoke-teleport-to-host', '--smoke-sturdy') "mate-guest"
    $procs = @($hostGame, $guestGame)
    Assert-That (Wait-Event $b 'world_ready' 180 $guestGame) 'guest entered the host world'
    Assert-That (Wait-Event $b 'smoke_teleported' 60 $guestGame) 'guest stands next to the host'
    if ($script:Failed) { throw 'guest not in the world' }
    foreach ($who in @($a, $b)) {
        Assert-That (Wait-Until { @(Marks $who | Where-Object { $_.onScreen }).Count -ge 1 } 15 $procs) "$who shows its teammate's name in the picture"
    }
    Start-Sleep -Seconds 2
    Request-Shot $a 'mate-host-near'
    Request-Shot $b 'mate-guest-near'
    Request $b 'world-mark-far'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_far_switch' }) -ge 1 } 15 $procs) 'the guest went far away'
    foreach ($who in @($a, $b)) {
        Assert-That (Wait-Until { @(Marks $who | Where-Object { -not $_.onScreen }).Count -ge 1 } 15 $procs) "$who shows its teammate at the edge of the picture"
        $m = Marks $who | Where-Object { -not $_.onScreen } | Select-Object -Last 1
        Write-Host "${who}: teammate '$($m.name)' at the edge ($([int]$m.x),$([int]$m.y)), $($m.meters) m away, head drawn $($m.head)"
        Assert-That ([int]$m.meters -ge 10) "$who shows how far the teammate is"
    }
    Start-Sleep -Seconds 2
    Request-Shot $a 'mate-host-far'
    Request-Shot $b 'mate-guest-far'
    # From the altar menu the guest goes to the host.
    $n = Count-Matching $b { $_.event -eq 'wallet' }
    Request $a 'wallet'
    Request $b 'altar-travel'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_altar_travel' }) -ge 1 } 10 $procs) 'the guest opened the altar menu'
    $menu = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_altar_travel' }) | Select-Object -Last 1
    Write-Host "altar menu: $($menu.items.Count) items, the teammate at $($menu.at)"
    Assert-That ([int]$menu.at -ge 0 -and [int]$menu.at -lt $menu.items.Count - 1) 'the menu offers the teammate, before its last item'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'teammate_travel' -and -not $_.refused }) -ge 1 } 10 $procs) 'the guest went to its teammate'
    Start-Sleep -Seconds 2
    Request $b 'wallet'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'wallet' }) -gt $n } 10 $procs) 'the guest said where it is'
    $hw = @(Read-Events $a | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
    $gw = @(Read-Events $b | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
    Write-Host "host at ($([int]$hw.x),$([int]$hw.y)), guest at ($([int]$gw.x),$([int]$gw.y))"
    Assert-That ([math]::Abs([double]$hw.x - [double]$gw.x) -lt 300 -and [math]::Abs([double]$hw.y - [double]$gw.y) -lt 300) 'the guest stands beside the host again'
    Assert-That (Wait-Until { @(Marks $b | Select-Object -Last 1 | Where-Object { $_.onScreen }).Count -ge 1 } 10 $procs) 'the guest sees its teammate in the picture again'
    Request-Shot $b 'mate-guest-back'
    # From the game's system menu, anywhere: the host goes far away and the guest goes after it.
    Request $a 'world-mark-far'
    Assert-That (Wait-Until { (Count-Matching $a { $_.event -eq 'smoke_far_switch' }) -ge 1 } 15 $procs) 'the host went far away'
    Start-Sleep -Seconds 2
    Request $b 'pause-open'
    Start-Sleep -Seconds 2
    Request-Shot $b 'mate-guest-system-menu'
    Start-Sleep -Seconds 1
    $travels = Count-Matching $b { $_.event -eq 'teammate_travel' -and -not $_.refused }
    Request $b 'pause-travel'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'smoke_pause_closed' }) -ge 1 } 10 $procs) 'the guest took the item'
    $menu = @(Read-Events $b | Where-Object { $_.event -eq 'smoke_pause_travel' }) | Select-Object -Last 1
    Write-Host "system menu: $(@($menu.items) -join ' | ')"
    Assert-That ([int]$menu.at -ge 5 -and [bool]$menu.open) "the system menu offers the teammate after its own five items (at $($menu.at))"
    Assert-That (-not [bool](@(Read-Events $b | Where-Object { $_.event -eq 'smoke_pause_closed' }) | Select-Object -Last 1).open) 'the menu closed'
    Assert-That ((Count-Matching $b { $_.event -eq 'teammate_travel' -and -not $_.refused }) -gt $travels) 'the guest went to its teammate from the system menu'
    Start-Sleep -Seconds 2
    $n = Count-Matching $b { $_.event -eq 'wallet' }; $m = Count-Matching $a { $_.event -eq 'wallet' }
    Request $a 'wallet'; Request $b 'wallet'
    Assert-That (Wait-Until { (Count-Matching $b { $_.event -eq 'wallet' }) -gt $n -and (Count-Matching $a { $_.event -eq 'wallet' }) -gt $m } 10 $procs) 'both said where they are'
    $hw = @(Read-Events $a | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
    $gw = @(Read-Events $b | Where-Object { $_.event -eq 'wallet' }) | Select-Object -Last 1
    Write-Host "host at ($([int]$hw.x),$([int]$hw.y)), guest at ($([int]$gw.x),$([int]$gw.y)) body $($gw.body)"
    Assert-That ([math]::Abs([double]$hw.x - [double]$gw.x) -lt 300 -and [math]::Abs([double]$hw.y - [double]$gw.y) -lt 300) 'the guest stands beside the host, far from where it was'
    Assert-That (@(1, 4) -notcontains [int]$gw.body -and [double]$gw.hp -gt 0) "the guest is alive and not inside the ground (cell $($gw.body))"
    Request-Shot $b 'mate-guest-after-system-menu'
}
finally {
    if ($guestGame) { Stop-Mod $guestGame }
    Start-Sleep -Seconds 2
    Stop-Mod $hostGame
}
foreach ($who in @($a, $b)) {
    Assert-That (@(Read-Events $who | Where-Object { $_.event -in @('frame_exception', 'status_draw_failed') }).Count -eq 0) "$who had no frame or drawing exception"
}
Assert-That ((Get-TreeHash $OriginalDir) -ceq $before) 'original saves unchanged'
if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
