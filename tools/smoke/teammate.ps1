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
