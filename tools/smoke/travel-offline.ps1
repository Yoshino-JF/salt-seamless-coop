# Runs the mod's placement paths and the game's platform drawing step in memory.
# No game loop, Steam, save slots, or test profiles. Run after a Debug build.
param([string]$GameDir = $env:SALT_GAME_DIR)
$ErrorActionPreference = 'Stop'
if (!$GameDir) { $GameDir = 'F:\SteamLibrary\steamapps\common\Salt and Sanctuary' }
if ([Environment]::Is64BitProcess) {
    & "$env:WINDIR\SysWOW64\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File $PSCommandPath -GameDir "$GameDir"
    exit $LASTEXITCODE
}
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$bin = "$root\src\SaltCoop\bin\Debug"
foreach ($file in @("$GameDir\MonoGame.Framework.dll", "$GameDir\Steamworks.NET.dll", "$GameDir\salt.exe",
                    "$bin\0Harmony.dll", "$bin\SaltCoop.Core.dll", "$bin\SaltCoop.exe")) {
    # Match SaltCoop.exe.config's loadFromRemoteSources for this checkout.
    $assembly = [Reflection.Assembly]::UnsafeLoadFrom($file)
}
function Empty-Object([type]$Type) {
    [Runtime.Serialization.FormatterServices]::GetUninitializedObject($Type)
}
function Check([bool]$Ok, [string]$Label) {
    if (!$Ok) { $script:failed = $true; Write-Host "FAIL $Label" }
    else { Write-Host "ok $Label" }
}
$failed = $false
# Minimal in-memory catalog so the game's own CharAnim.SetAnimation can run.
$def = Empty-Object ([xCharEdit.Character.CharDef])
$def.animation = @(foreach ($name in 'idle', 'fly', 'ladder', 'ladderup', 'slided', 'run') {
    $anim = Empty-Object ([xCharEdit.Character.Animation])
    $anim.name = $name
    $anim.keyFrame = @([xCharEdit.Character.KeyFrame]::new())
    $anim.keyFrame[0].SetScriptLength(0)
    $anim
})
[ProjectTower.character.def.CharDefMgr]::charDefList = @($def)
$monster = [MonsterEdit.monsters.MonsterDef]::new()
$monster.defIdx = 0
$monster.hp = 100
[MonsterEdit.monsters.MonsterCatalog]::catalog = @($monster)
$me = [ProjectTower.character.Character]::new(0)
$me.sanctuaryIdx = -1
$me.monsterIdx = 0
$me.anim.SetAnimation('idle', $true, $false)
$me.hp = 100
$mate = [ProjectTower.character.Character]::new(1)
$mate.sanctuaryIdx = -1
$mate.monsterIdx = 0
$mate.exists = $true
$mate.playerIdx = 1
$mate.hp = 100
[ProjectTower.character.CharMgr]::character = @($me, $mate)
[ProjectTower.player.PlayerMgr]::player = @((Empty-Object ([ProjectTower.player.Player])), (Empty-Object ([ProjectTower.player.Player])))
$local = [ProjectTower.player.PlayerMgr]::player[0]
$local.challenge = Empty-Object ([ProjectTower.player.challenges.PlayerChallenges])
$local.challenge.category = [ProjectTower.player.challenges.ChallengeCategory[]]::new(7)
$local.challenge.category[6] = [ProjectTower.player.challenges.ChallengeCategory]::new()
$setBuff = [ProjectTower.character.CharBuffs].GetMethod('SetBuff', [Reflection.BindingFlags]'Instance,NonPublic', $null, [type[]]@([int], [float]), $null)
[ProjectTower.gamestate.GameStateManager]::mainPlayerIdx = 0
[ProjectTower.gamestate.GameStateManager]::gameState = 1
$map = Empty-Object ([MapEdit.map.Map])
$layer = Empty-Object ([MapEdit.map.Layer])
$seg = Empty-Object ([MapEdit.map.Seg])
$seg.loc = [Microsoft.Xna.Framework.Vector2]::new(50, 800)
$layer.seg = @($seg)
$map.layer = @($layer)
[ProjectTower.map.MapMgr]::map = $map
$lift = Empty-Object ([ProjectTower.map.entities.Platform])
$lift.segLoc = $seg.loc
$entities = Empty-Object ([ProjectTower.map.entities.MapEntityMgr])
$entities.platform = @($lift)
$entities.platformCount = 1
[ProjectTower.map.MapMgr]::entityMgr = $entities
$draw = $lift.GetType().GetMethod('UpdateCharacter', [Reflection.BindingFlags]'Instance,NonPublic')
function Draw-Platform {
    if ($me.platform -ge 0) { $draw.Invoke($lift, @($me, $me.loc, $map, $true)) }
}
$log = [SaltCoop.Core.DiagLog]::new("$root\dist\smoke\travel-offline.jsonl")
try {
    $runtime = $assembly.GetType('SaltCoop.CoopRuntime', $true)
    $travel = $assembly.GetType('SaltCoop.Game.TeammateTravel', $true)
    $bosses = $assembly.GetType('SaltCoop.Game.BossFights', $true)
    $runtime::Log = $log
    $puppets = [Activator]::CreateInstance($assembly.GetType('SaltCoop.Game.PuppetManager', $true))
    $runtime::Puppets = $puppets
    $puppets.OnPlayerJoined(0, 'host')
    $peers = $puppets.GetType().GetField('_puppets', 'Instance,NonPublic').GetValue($puppets)
    $peer = $peers[[byte]0]
    $peer.Character = $mate
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 1, 900, 14848, 0, 0, 1, 0, 'idle', 0, 0, 100, -1, 0, 0))
    $me.platform = 0
    $travel::Go(0)
    Draw-Platform
    Check ($me.loc.Y -eq 14848 -and $me.platform -eq -1) "travel leaves the old lift after draw (y=$($me.loc.Y))"
    $me.platform = 0
    $start = [SaltCoop.Core.Protocol.BossFight]::new('Start', 1, 1, 1000, 2000)
    $bosses.GetMethod('PullIn', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, @($start))
    Draw-Platform
    Check ($me.loc.Y -eq 2000 -and $me.platform -eq -1) "boss pull leaves the old lift after draw (y=$($me.loc.Y))"
    # The visible puppet still has 100 HP when its newer, fatal landing arrives.
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 2, 1500, 9000, 0, 0, 1, 0, 'hitlanddie', 0, 0, 0, -1, 0, 0))
    $before = $me.loc
    $travel::Go(0)
    Check ($me.loc -eq $before) 'a newer death report prevents travel to the pit'
    $me.platform = -1
    $runtime::Options = [SaltCoop.Core.LaunchOptions]::Parse([string[]]@())
    $world = $assembly.GetType('SaltCoop.Game.WorldApply', $true)
    $homeWorld = $assembly.GetType('SaltCoop.Game.HomeWorld', $true)
    $homeWorld.GetProperty('Active').SetValue($null, $true)
    $world.GetField('_entryPending', 'Static,NonPublic').SetValue($null, $true)
    $world::UpdateEntry()
    Check ($me.loc -eq $before) 'joining waits for a living host'
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 3, 60, 820, 0, 0, 1, 0, 'idle', 0, 0, 100, 0, 10, 0))
    $world::UpdateEntry()
    Check ($me.loc.Y -eq 800 -and $me.platform -eq 0) 'joining follows the respawned host onto the local lift'
    $me.platform = -1
    $me.loc = $before
    $travel::Go(0)
    Draw-Platform
    Check ($me.loc.X -eq 60 -and $me.loc.Y -eq 800 -and $me.platform -eq 0) 'travel attaches to the destination lift'
    $me.platform = 0
    $me.traj = [Microsoft.Xna.Framework.Vector2]::new(20, 700)
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 4, 60, 1800, 0, 0, 1, 0, 'idle', 0, 0, 100, 0, 10, 0))
    $travel::Go(0)
    Draw-Platform
    Check ($me.loc.Y -eq 1800 -and $me.platform -eq -1) 'a distant local platform cannot carry the player away'
    Check ($me.update.lastGroundedLoc -eq $me.loc -and $me.traj -eq [Microsoft.Xna.Framework.Vector2]::Zero) 'fall reference and velocity are reset'
    $me.state = 0
    $me.face = 0
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 5, 512, 1024, 0, 0, 1, 1, 'ladderup', 0, 0, 100, -1, 0, 0))
    $travel::Go(0)
    Check ($me.state -eq 1 -and $me.anim.animName -eq 'ladder' -and $me.face -eq 1) 'travel to a climbing teammate holds the ladder facing the same way'
    $me.state = 1
    $me.anim.SetAnimation('ladder', $true, $false)
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 6, 900, 14848, 0, 0, 1, 0, 'idle', 0, 0, 100, -1, 0, 0))
    $travel::Go(0)
    Check ($me.state -eq 0 -and $me.anim.animName -eq 'idle') 'a ladder does not follow the player onto dry ground'
    $puppets.Update(1.0)
    Check ($mate.anim.animName -eq 'idle' -and $mate.ethereal) 'a puppet stays non-colliding when its animation changes'
    $setBuff.Invoke($me.buffs, @(16, [float]30))
    $travel::Go(0)
    Check (!$me.buffs.GetUpsideDown()) 'normal ground clears the old inverted gravity'
    $me.update.dropFrame = 0.5
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 7, 780, 980, 0, 0, 1, 1, 'fly', 0, 0, 100, -1, 0, 0, $true))
    $travel::Go(0)
    Check ($me.buffs.GetUpsideDown() -and $me.state -eq 1 -and $me.anim.animName -eq 'fly' -and $me.update.dropFrame -eq 0) 'travel to an inverted airborne player adopts gravity and cancels drop-through'
    $capture = $assembly.GetType('SaltCoop.Game.LocalStateCapture', $true)
    $sent = $capture::Capture(1, 1)
    Check ($sent.UpsideDown -and $sent.State -eq 1 -and $sent.AnimName -eq 'fly') 'the local capture reports real gravity and motion'
    $puppets.Update(2.0)
    $patches = $assembly.GetType('SaltCoop.Patches.PuppetPatches', $true)
    $drawStart = $patches.GetMethod('DrawPrefix', [Reflection.BindingFlags]'Static,NonPublic')
    $drawEnd = $patches.GetMethod('DrawFinalizer', [Reflection.BindingFlags]'Static,NonPublic')
    $drawArgs = [object[]]@($mate, $false)
    $drawStart.Invoke($null, $drawArgs)
    Check ($puppets.LastApplied(0).UpsideDown -and $mate.buffs.GetUpsideDown()) 'remote drawing sees the inverted pose'
    $drawEnd.Invoke($null, $drawArgs)
    Check (!$mate.buffs.GetUpsideDown() -and $me.buffs.GetUpsideDown()) 'remote gravity does not stay on the puppet between frames'
    # Exercise the actual Harmony pair. This branch exits before the graphics device is needed.
    $patches::Apply([HarmonyLib.Harmony]::new('saltcoop.offline.travel'))
    $mate.bossParentIdx = 0
    $mate.grabbing = -1
    $mate.GetType().GetMethod('Draw').Invoke($mate, @($false))
    $mate.bossParentIdx = -1
    Check (!$mate.buffs.GetUpsideDown()) 'the patched game draw restores gravity even on an early return'
    $start = [SaltCoop.Core.Protocol.BossFight]::new('Start', 1, 1, 1000, 2000, $false, $false)
    $bosses.GetMethod('PullIn', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, @($start))
    Check (!$me.buffs.GetUpsideDown() -and $me.state -eq 0 -and $me.anim.animName -eq 'idle') 'pulling onto a normal arena floor resets the airborne pose'
    $start = [SaltCoop.Core.Protocol.BossFight]::new('Start', 1, 1, 1000, 2000, $true, $true)
    $bosses.GetMethod('PullIn', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, @($start))
    Check ($me.buffs.GetUpsideDown() -and $me.state -eq 1) 'a boss pull preserves an inverted airborne entrance'
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(0, 8, 512, 1024, 0, 0, 0, 1, 'slided', 0, 0, 100, -1, 0, 0))
    $world.GetField('_entryPending', 'Static,NonPublic').SetValue($null, $true)
    $world::UpdateEntry()
    Check (!$me.buffs.GetUpsideDown() -and $me.anim.animName -eq 'ladder' -and $me.face -eq 0) 'joining a sliding host holds the ladder without replaying the slide'
    # Compare with the unpatched local co-op method in the same game assembly.
    $mate.face = 1
    $mate.state = 1
    $mate.anim.SetAnimation('ladderup', $true, $false)
    $setBuff.Invoke($mate.buffs, @(16, [float]30))
    [ProjectTower.player.PlayerMgr].GetMethod('MoveCoopCharToMainChar', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, @($me, $mate))
    Check ($me.anim.animName -eq 'ladder' -and $me.face -eq 1 -and $me.buffs.GetUpsideDown()) 'local co-op reference copies ladder and gravity'
    $bosses::OnBossFight([SaltCoop.Core.Protocol.BossFight]::new('Start', 0, 1, 1000, 2000))
    $bosses::OnBossFight([SaltCoop.Core.Protocol.BossFight]::new('Start', 0, 2, 3000, 4000, $true, $true))
    $setBuff.Invoke($me.buffs, @(16, [float]30))
    $setBuff.Invoke($me.buffs, @(26, [float]5))
    $setBuff.Invoke($me.buffs, @(25, [float]5))
    $me.hp = 0
    $bosses.GetField('_localDead', 'Static,NonPublic').SetValue($null, $true)
    $bosses.GetMethod('ApplyEnd', [Reflection.BindingFlags]'Static,NonPublic').Invoke($null, @([SaltCoop.Core.Protocol.BossFightKind]::Won, 0))
    Check ($me.hp -gt 0 -and !$me.buffs.GetBloodied() -and !$me.buffs.GetUpsideDown() -and $me.buffs.GetMagicBoost()) 'winning revives without harmful effects and keeps the magic boost'
    Check ($me.loc.X -eq 1000 -and $me.loc.Y -eq 2000 -and $me.state -eq 0) 'another boss in the same fight does not replace the original entrance'
    $bosses::Reset()
    # Host view. The guest's displayed health lags behind its death and then its respawn.
    $peers.Clear()
    $puppets.OnPlayerJoined(1, 'guest')
    $peers[[byte]1].Character = $mate
    $roster = $bosses.GetMethod('FightPlayers', [Reflection.BindingFlags]'Static,NonPublic')
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(1, 1, 1500, 9000, 0, 0, 1, 0, 'hitlanddie', 0, 0, 0, -1, 0, 0))
    $players = $roster.Invoke($null, @())
    Check ($players.Count -eq 1 -and $players[0].Item1 -eq 0) 'a dead guest does not count toward boss health'
    $mate.hp = 0
    $puppets.OnState([SaltCoop.Core.Protocol.PlayerState]::new(1, 2, 2500, 5000, 0, 0, 1, 0, 'idle', 0, 0, 100, -1, 0, 0))
    $players = $roster.Invoke($null, @())
    Check ($players.Count -eq 2 -and $players[1].Item1 -eq 1 -and $players[1].Item2.Y -eq 5000) 'a revived guest counts at the reported position'
    $applyPrayer = $assembly.GetType('SaltCoop.Game.SharedPrayers', $true).GetMethod('Apply', [Reflection.BindingFlags]'Static,NonPublic')
    $local.challenge.category[4] = [ProjectTower.player.challenges.ChallengeCategory]::new()
    $me.hp = 50
    $me.hpCapDmg = 55
    $me.dyingFrame = 0
    $buffs = $me.buffs.GetType().GetField('charbuffs','Instance,NonPublic').GetValue($me.buffs)
    function Receive-Prayer([byte]$id, [float]$dx = 0) {
        $cast = [SaltCoop.Core.Protocol.PrayerCast]::new(1, $id, $me.loc.X + $dx, $me.loc.Y, 1.5)
        $applyPrayer.Invoke($null, @($me, $false, $cast))
    }
    Check (!(Receive-Prayer 4 300) -and $me.hpCapDmg -eq 55) 'prayer radius excludes exactly 300 pixels'
    Check ((Receive-Prayer 4 299) -and $buffs[15].totalVal -eq 75 -and $me.hpCapDmg -eq 47.5 -and $me.hp -eq 50) 'native fast-heal buff and immediate wound reduction use caster scale'
    Check ((Receive-Prayer 33) -and $buffs[15].totalVal -eq 75 -and $me.hpCapDmg -eq 0) 'wound-only prayer clamps damage without a second heal'
    Check ((Receive-Prayer 34) -and $me.buffs.GetWillBuff() -eq 61.5) 'will prayer applies scaled duration'
    Check ((Receive-Prayer 35) -and (Receive-Prayer 36) -and $buffs[23].totalVal -eq 60 -and $buffs[24].totalVal -eq 60) 'both defenses use native durations'
    $setBuff.Invoke($me.buffs, @(16, [float]30))
    $setBuff.Invoke($me.buffs, @(26, [float]5))
    Check ((Receive-Prayer 37) -and !$me.buffs.GetBloodied() -and $me.buffs.GetUpsideDown()) 'prayer cleanse preserves gravity'
    $me.hp = 0
    Check (!(Receive-Prayer 21)) 'dead characters receive no buffs'
    $me.hp = 10
    $me.dyingFrame = 1
    Check (!(Receive-Prayer 21)) 'dying characters receive no buffs'
    $me.dyingFrame = 0
    Check ((Receive-Prayer 21) -and $buffs[14].totalVal -eq 120) 'light prayer uses native duration'
    $map.layer = @($layer) * 20
    $mirrors = $assembly.GetType('SaltCoop.Game.MirrorManager', $true)
    $origin = $mirrors.GetMethod('TryOrigin', [Reflection.BindingFlags]'Static,NonPublic')
    $argsOrigin = @([uint16]0, [Microsoft.Xna.Framework.Vector2]::Zero)
    Check ($origin.Invoke($null, $argsOrigin) -and $argsOrigin[1] -eq $seg.loc) 'map enemy retains original location on guest'
    $argsOrigin[0] = [uint16]32768
    Check (!$origin.Invoke($null, $argsOrigin)) 'dynamic enemy cannot claim a map location'
    $recover = $mirrors.GetMethod('RecoverDebt', [Reflection.BindingFlags]'Static,NonPublic')
    $local.salt = 5
    $local.saltTiedUp = 40
    $local.saltOwnerVec = $seg.loc
    $recover.Invoke($null, @([Microsoft.Xna.Framework.Vector2]::new(1,2)))
    Check ($local.salt -eq 5 -and $local.saltTiedUp -eq 40) 'other kills leave the debt intact'
    $recover.Invoke($null, @($seg.loc))
    $recover.Invoke($null, @($seg.loc))
    Check ($local.salt -eq 45 -and $local.saltTiedUp -eq 0 -and $local.saltOwnerVec -eq [Microsoft.Xna.Framework.Vector2]::Zero) 'confirmed kill restores salt exactly once'
    $privateStatic = [Reflection.BindingFlags]'Static,NonPublic'
    $privateInstance = [Reflection.BindingFlags]'Instance,NonPublic'
    $refresh = $assembly.GetType('SaltCoop.Game.WorldRefresh', $true).GetMethod('ProtectedPlayers', $privateStatic)
    $me.loc = [Microsoft.Xna.Framework.Vector2]::new(2500,5000)
    $me.exists = $true
    $mate.hp = 100
    $mate.loc = [Microsoft.Xna.Framework.Vector2]::new(2510,5000)
    $extra = Empty-Object ([ProjectTower.player.Player])
    [ProjectTower.player.PlayerMgr]::player = @($local, [ProjectTower.player.PlayerMgr]::player[1], $extra)
    $third = [ProjectTower.character.Character]::new(2)
    $third.playerIdx = 2
    $third.exists = $true
    $third.hp = 100
    $third.loc = [Microsoft.Xna.Framework.Vector2]::new(2600,5000)
    $puppets.OnPlayerJoined(2, 'third')
    $peers[[byte]2].Character = $third
    Check ($refresh.Invoke($null,@()).Count -eq 0) 'three players resting together do not preserve local aggro'
    $third.loc = [Microsoft.Xna.Framework.Vector2]::new(7500,5000)
    Check ($refresh.Invoke($null,@()).Count -eq 1) 'rest still protects a distant player'
    $third.loc = [Microsoft.Xna.Framework.Vector2]::new(2600,5000)
    $map.triggerMgr = Empty-Object ([ProjectTower.map.triggers.TriggerMgr])
    $arena = Empty-Object ([ProjectTower.map.triggers.Arena])
    $map.triggerMgr.arena = @($arena)
    $arena.GetType().GetField('loc',$privateInstance).SetValue($arena,$me.loc)
    $arena.GetType().GetField('scale',$privateInstance).SetValue($arena,[Microsoft.Xna.Framework.Vector2]::One)
    $arena.GetType().GetField('srcScale',$privateInstance).SetValue($arena,[Microsoft.Xna.Framework.Vector2]::new(800,800))
    $runtime.GetField('_host',$privateStatic).SetValue($null,(Empty-Object ([SaltCoop.Core.Session.HostSession])))
    $bosses.GetField('State',$privateStatic).GetValue($null).Start(0,0,[byte[]]@(0,1,2))
    $enemy = [ProjectTower.character.Character]::new(3)
    $enemy.boss = $true
    $enemy.grabbing = -1
    $enemy.loc = $me.loc
    $bosses.GetField('_bosses',$privateStatic).GetValue($null).Add($enemy,[float]100)
    $choose = $bosses.GetMethod('ChooseTarget',$privateStatic)
    Check ($choose.Invoke($null,@($enemy)) -eq $me) 'boss initially prefers nearest living player'
    $bosses.GetField('Threat',$privateStatic).GetValue($null).Add($enemy,[ValueTuple[int,double]]::new(2,($runtime::Now + 2)))
    Check ($choose.Invoke($null,@($enemy)) -eq $third) 'recent 3P attack takes priority over slot order and distance'
    $third.hp = 0
    Check ($choose.Invoke($null,@($enemy)) -eq $me) 'dead attacker loses priority'
} finally { $log.Dispose() }
if ($failed) { exit 1 }
