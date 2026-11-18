# Task 10: what one machine can verify about Steam: a room is created, and a missing password is refused.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'common.ps1')
$script:Failed = $false
$profileName = 'smoke-steam'

$noPassword = Start-Process -FilePath $ModExe -ArgumentList @('--game-dir', "`"$GameDir`"", '--host', '--transport', 'steam', '--smoke-input') -PassThru -Wait -RedirectStandardError (Join-Path $DistDir 'steam-nopw.err.txt') -RedirectStandardOutput (Join-Path $DistDir 'steam-nopw.out.txt')
Assert-That ($noPassword.ExitCode -eq 2) "steam without a password exits with 2 (got $($noPassword.ExitCode))"

if (-not (Get-Process steam -ErrorAction SilentlyContinue)) {
    Write-Host 'Steam is not running: checking the refusal path only'
    Reset-Profile $profileName | Out-Null
    $off = Start-Process -FilePath $ModExe -ArgumentList @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--host', '--transport', 'steam', '--password', 'smoke', '--smoke-input') -PassThru -Wait -RedirectStandardError (Join-Path $DistDir 'steam-off.err.txt') -RedirectStandardOutput (Join-Path $DistDir 'steam-off.out.txt')
    Assert-That ($off.ExitCode -eq 5) "steam not running exits with 5 (got $($off.ExitCode))"
}
else {
    Reset-Profile $profileName | Out-Null
    $password = "smoke-$([guid]::NewGuid().ToString('N'))"
    $game = Start-Mod @('--game-dir', "`"$GameDir`"", '--profile', $profileName, '--host', '--transport', 'steam', '--password', $password, '--autoload', 0, '--smoke-input') 'steam-host'
    try {
        Assert-That (Wait-Event $profileName 'steam_lobby_created' 60 $game) 'Steam room created'
        Assert-That (Wait-Event $profileName 'session_host_started' 10 $game) 'host session started on Steam transport'
        Assert-That (Wait-Event $profileName 'world_ready' 180 $game) 'host entered the world'
        Start-Sleep -Seconds 10
        Assert-That (-not $game.HasExited) 'host still running'
    }
    finally {
        Stop-Mod $game
    }
    $events = Read-Events $profileName
    Assert-That (@($events | Where-Object { $_.event -eq 'steam_error' -or $_.event -eq 'steam_unavailable' }).Count -eq 0) 'no Steam errors'
    Write-Host 'Steam-not-running refusal is NOT exercised here because Steam is running.'
}

if ($script:Failed) { Write-Host 'FAIL'; exit 1 }
Write-Host 'PASS'
