# Shared helpers for smoke scripts. Scripts only ever stop processes they started themselves.
$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
# Programs started from under D:\DeepSeek cannot write outside it on the development machine, so run a copy from TEMP.
$script:RunDir = Join-Path $env:TEMP "saltcoop-run-$PID"
Get-ChildItem $env:TEMP -Directory -Filter 'saltcoop-run*' | ForEach-Object { Remove-Item -Recurse -Force $_.FullName -ErrorAction SilentlyContinue }
Copy-Item (Join-Path $RepoRoot 'src\SaltCoop\bin\Debug') $RunDir -Recurse
$script:ModExe = Join-Path $RunDir 'SaltCoop.exe'
Copy-Item (Join-Path $RepoRoot 'tools\SaltCoop.FakeClient\bin\Debug') (Join-Path $RunDir 'fake') -Recurse
$script:FakeExe = Join-Path $RunDir 'fake\SaltCoop.FakeClient.exe'
$script:DistDir = Join-Path $RepoRoot 'dist\smoke'
$script:Docs = [Environment]::GetFolderPath('MyDocuments')
$script:OriginalDir = Join-Path $Docs 'Salt and Sanctuary'
$script:ModRoot = Join-Path $Docs 'Salt and Sanctuary Seamless'
$script:GameDir = if ($env:SALT_GAME_DIR) { $env:SALT_GAME_DIR } else { 'F:\SteamLibrary\steamapps\common\Salt and Sanctuary' }
$script:SupportedHash = 'ff5247d933b14190c62d3f1ee9a499b889a4851bb9a99cd8e5a829b1a5cd0c53'
New-Item -ItemType Directory -Force $DistDir | Out-Null
# The game windows stay hidden, so a run does not pop up over whoever is using the computer or take the keyboard. The game
# runs and draws as usual (screenshots come from its own back buffer). Set SALT_SMOKE_SHOW=1 to watch a run.
$script:ShowWindows = $env:SALT_SMOKE_SHOW -eq '1'
Add-Type -Namespace SaltSmoke -Name Win -MemberDefinition @'
[DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
[DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
[DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
delegate bool EnumProc(IntPtr h, IntPtr l);
public static int Close(int pid) {
    int n = 0;
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid) { PostMessage(h, 0x0010, IntPtr.Zero, IntPtr.Zero); n++; } return true; }, IntPtr.Zero);
    return n;
}
public static int Visible(int pid) {
    int n = 0;
    EnumWindows((h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (p == pid && IsWindowVisible(h)) n++; return true; }, IntPtr.Zero);
    return n;
}
'@

function Get-TreeHash([string]$Dir) {
    if (-not (Test-Path $Dir)) { return '' }
    (Get-ChildItem $Dir -Recurse -File | Sort-Object FullName | ForEach-Object {
        "$($_.FullName)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)|$((Get-FileHash $_.FullName -Algorithm SHA256).Hash)"
    }) -join "`n"
}

function Get-GameDirListing {
    # Hashing the 900 MB game would be slow: names, sizes and times catch any write; salt.exe is hashed in full.
    (Get-ChildItem $GameDir -Recurse -File | Sort-Object FullName | ForEach-Object {
        "$($_.FullName)|$($_.Length)|$($_.LastWriteTimeUtc.Ticks)"
    }) -join "`n"
}

function Reset-Profile([string]$Name) {
    if ($Name -notmatch '^smoke-[a-z0-9-]+$') { throw "Refusing to reset non-smoke profile: $Name" }
    $home_ = Join-Path $ModRoot "profiles\$Name"
    if (Test-Path $home_) { Remove-Item -Recurse -Force $home_ }
    $config = Join-Path $home_ 'config'
    New-Item -ItemType Directory -Force $config | Out-Null
    # Windowed and silent so a smoke run does not take over the screen or the speakers.
    "fullscreen=0`ndisplay_width=1280`ndisplay_height=720`nsfx=0`nbgm=0" | Set-Content -Encoding ascii (Join-Path $config 'config.ini')
    return $home_
}

function Start-Mod([string[]]$ModArgs, [string]$Tag) {
    $out = Join-Path $DistDir "$Tag.out.txt"
    $err = Join-Path $DistDir "$Tag.err.txt"
    $style = if ($ShowWindows) { 'Normal' } else { 'Hidden' }
    Start-Process -FilePath $ModExe -ArgumentList $ModArgs -PassThru -RedirectStandardOutput $out -RedirectStandardError $err -WorkingDirectory $RepoRoot -WindowStyle $style
}

function Read-Events([string]$Profile) {
    $path = Join-Path $ModRoot "profiles\$Profile\logs\saltcoop.jsonl"
    if (-not (Test-Path $path)) { return @() }
    $stream = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try {
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
        $text = $reader.ReadToEnd()
    } finally { $stream.Close() }
    @($text -split "`n" | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
}

function Wait-Event([string]$Profile, [string]$Event, [int]$TimeoutSec, $Process) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (@(Read-Events $Profile | Where-Object { $_.event -eq $Event }).Count -gt 0) { return $true }
        if ($Process -and $Process.HasExited) { return $false }
        Start-Sleep -Milliseconds 500
    }
    $false
}

# Waits until $Condition returns true, or until the timeout or any of the given processes exits. Returns whether it held.
function Wait-Until([scriptblock]$Condition, [int]$TimeoutSec, [object[]]$Processes = @()) {
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (& $Condition) { return $true }
        foreach ($p in $Processes) { if ($p -and $p.HasExited) { return $false } }
        Start-Sleep -Milliseconds 500
    }
    [bool](& $Condition)
}

function Count-Matching([string]$Profile, [scriptblock]$Filter) { @(Read-Events $Profile | Where-Object $Filter).Count }

function Stop-Mod($Process, [int]$GraceSec = 10) {
    if ($Process.HasExited) { return }
    # A hidden window is not the process's "main window", so every top-level window of the process is asked to close.
    [void][SaltSmoke.Win]::Close($Process.Id)
    if (-not $Process.WaitForExit($GraceSec * 1000)) { $Process.Kill(); [void]$Process.WaitForExit(5000) }
}

function Request-Shot([string]$Profile, [string]$Name, [int]$TimeoutSec = 10) {
    # The mod reads the back buffer itself (only under --smoke-input); screen capture cannot see this window.
    $logs = Join-Path $ModRoot "profiles\$Profile\logs"
    New-Item -ItemType File -Force (Join-Path $logs "shot-$Name.request") | Out-Null
    $png = Join-Path $logs "shot-$Name.png"
    $deadline = (Get-Date).AddSeconds($TimeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path $png) {
            Start-Sleep -Milliseconds 200
            Copy-Item $png (Join-Path $DistDir "$Name.png") -Force
            return
        }
        Start-Sleep -Milliseconds 200
    }
    Write-Host "no shot for $Name"
}

function Assert-That([bool]$Condition, [string]$What) {
    if (-not $Condition) { Write-Host "FAIL: $What"; $script:Failed = $true } else { Write-Host "ok: $What" }
}

# The guest shows its own blows on a monster at once; the host must take at least as much, or a kill the guest showed ahead
# of the host stands up again (2026-11-13: the gas faces and the alchemist's blobs, whose defense the guest left out). Each
# guest blow pairs with the host's answer to it, in order, per monster. -MinKills: kills the guest must have shown ahead.
function Assert-Predictions([string]$Guest, [string]$HostProfile, [int]$MinKills = 0) {
    $sent = @(Read-Events $Guest | Where-Object { $_.event -eq 'hit_sent' })
    $answers = @(Read-Events $HostProfile | Where-Object { $_.event -in @('hit_applied', 'hit_rejected') })
    $compared = 0; $over = 0
    foreach ($g in ($sent | Group-Object { [string]$_.netId })) {
        $h = @($answers | Where-Object { [string]$_.netId -eq $g.Name })
        for ($i = 0; $i -lt [math]::Min($g.Count, $h.Count); $i++) {
            $s = $g.Group[$i]; $a = $h[$i]
            if ($null -eq $s.loss -or [double]$s.loss -le 0 -or $a.event -ne 'hit_applied' -or $null -eq $a.hpBefore) { continue }
            $compared++
            $took = [double]$a.hpBefore - [double]$a.hpAfter
            if ($took -lt [double]$s.loss * 0.99 - 0.01) {
                $over++
                if ($over -le 5) { Write-Host "  monster $($g.Name): the guest showed $([math]::Round([double]$s.loss, 2)), the host took $([math]::Round($took, 2))" }
            }
        }
    }
    $kills = @(Read-Events $Guest | Where-Object { $_.event -eq 'kill_feedback' -and $_.predicted }).Count
    $undone = @(Read-Events $Guest | Where-Object { $_.event -eq 'kill_prediction_undone' }).Count
    Write-Host "guest blows shown ahead of the host: $compared compared, $over more than the host took; kills shown ahead: $kills, undone: $undone"
    Assert-That ($over -eq 0) 'no guest blow showed more than the host took'
    Assert-That ($undone -eq 0) 'no kill the guest showed ahead of the host was undone'
    if ($MinKills -gt 0) {
        # Only where the guest killed something: the test input swings at whatever is nearest, and a boss can fall before
        # any monster it called up came within reach.
        $killed = @(Read-Events $Guest | Where-Object { $_.event -eq 'kill_feedback' }).Count
        # (The boss's own death is one kill, never shown ahead.)
        if ($killed -le 1 -and $kills -eq 0) { Write-Host "note: the guest killed no called-up monster in this fight ($killed kill(s) in all); nothing to show ahead" }
        else { Assert-That ($kills -ge $MinKills) "the guest showed at least $MinKills kill(s) ahead of the host" }
    }
}
