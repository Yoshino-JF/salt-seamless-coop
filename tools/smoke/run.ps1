# Runs smoke scenarios one after another and reports each one's result and time.
#   changed : (default) only the scenarios the changed files can affect; the owner's rule: test what a change touches,
#             not everything. Changed = uncommitted files, plus commits since -Since if given.
#   quick / combat / world : fixed sets, when a specific area needs a look
#   full    : every scenario, at the end of a phase
param([ValidateSet('changed', 'quick', 'combat', 'world', 'full')][string]$Tier = 'changed', [string]$Since = '', [switch]$List)
$ErrorActionPreference = 'Stop'

$tiers = @{
    quick  = @(
        @('combat.ps1', '-Scenario', 'lethal'),
        @('combat.ps1', '-Scenario', 'idle'),
        @('mirror.ps1'),
        @('mirror.ps1', '-Spawn', 'zombie:3', '-Tag', 'rising'),
        @('puppet-rejoin.ps1'),
        @('look.ps1'))
    combat = @(
        @('combat.ps1', '-Scenario', 'lethal'),
        @('combat.ps1', '-Scenario', 'attack'),
        @('combat.ps1', '-Scenario', 'idle'),
        @('combat.ps1', '-Scenario', 'execute'),
        @('combat.ps1', '-Scenario', 'stomp'),
        @('combat.ps1', '-Scenario', 'death'),
        @('combat.ps1', '-Scenario', 'giant'),
        @('combat.ps1', '-Scenario', 'guard'), @('combat.ps1', '-Scenario', 'guard', '-Side', 'right'), @('combat.ps1', '-Scenario', 'ward'), @('combat.ps1', '-Scenario', 'sanctuary'))
    full   = @(
        @('combat.ps1', '-Scenario', 'lethal'),
        @('combat.ps1', '-Scenario', 'attack'),
        @('combat.ps1', '-Scenario', 'idle'),
        @('combat.ps1', '-Scenario', 'execute'),
        @('combat.ps1', '-Scenario', 'stomp'),
        @('combat.ps1', '-Scenario', 'death'),
        @('combat.ps1', '-Scenario', 'giant'),
        @('combat.ps1', '-Scenario', 'guard'), @('combat.ps1', '-Scenario', 'guard', '-Side', 'right'), @('combat.ps1', '-Scenario', 'ward'), @('combat.ps1', '-Scenario', 'sanctuary'),
        @('mirror.ps1'),
        @('mirror.ps1', '-Spawn', 'zombie:3', '-Tag', 'rising'),
        @('mirror.ps1', '-Far', '-Tag', 'mirror-far'),
        @('mirror.ps1', '-DelayMs', '75', '-JitterMs', '5', '-Loss', '0.02', '-Tag', 'mirror-impaired'),
        @('far-monsters.ps1'),
        @('far-monsters.ps1', '-Spread'),
        @('devspawn.ps1'),
        @('puppet-rejoin.ps1'),
        @('look.ps1'),
        @('world-join.ps1'),
        @('save-split.ps1'),
        @('two-sessions.ps1'),
        @('sanctuary-team.ps1', '-Scenario', 'hire'), @('sanctuary-team.ps1', '-Scenario', 'merchants'), @('sanctuary-team.ps1', '-Scenario', 'overwrite'), @('sanctuary-team.ps1', '-Scenario', 'apostate'),
        @('sanctuary-team.ps1', '-Scenario', 'supplies'), @('sanctuary-team.ps1', '-Scenario', 'altar'),
        @('join.ps1', '-Scenario', 'overlay'), @('join.ps1', '-Scenario', 'menu-pick'), @('join.ps1', '-Scenario', 'new-char'), @('prologue.ps1'), @('join.ps1', '-Scenario', 'midfight'), @('join.ps1', '-Scenario', 'midfight-title'),
        @('prologue.ps1', '-Scenario', 'apart'), @('menu.ps1'), @('menu-steam.ps1'), @('captain.ps1', '-Who', 'guest'), @('captain.ps1', '-Who', 'host'), @('sailors.ps1'),
        @('disconnect.ps1', '-Scenario', 'blackout-short'), @('disconnect.ps1', '-Scenario', 'blackout-long'), @('disconnect.ps1', '-Scenario', 'host-quit'), @('disconnect.ps1', '-Scenario', 'host-quit', '-Dying'), @('disconnect.ps1', '-Scenario', 'host-title'), @('disconnect.ps1', '-Scenario', 'guest-freeze'), @('disconnect.ps1', '-Scenario', 'solo-after'),
        @('air.ps1'), @('hit-window.ps1'), @('salt-bat.ps1'), @('teammate.ps1'), @('ending.ps1'), @('thorns.ps1'), @('harm.ps1'),
        @('npc.ps1', '-Scenario', 'lock'), @('npc.ps1', '-Scenario', 'leave'), @('npc.ps1', '-Scenario', 'helm'), @('npc.ps1', '-Scenario', 'personal'),
        @('world-live.ps1'),
        @('refresh.ps1'),
        @('guest-guard.ps1'),
        @('devconsole.ps1'),
        @('devjump.ps1'),
        @('devkit.ps1'),
        @('sanctuary.ps1'),
        @('loot.ps1', '-Scenario', 'kill'),
        @('loot.ps1', '-Scenario', 'kill-far'),
        @('loot.ps1', '-Scenario', 'far-guest'),
        @('shared-items.ps1', '-Scenario', 'retake'),
        @('both-take.ps1'),
        @('shared-items.ps1', '-Scenario', 'npc'),
        @('shared-items.ps1', '-Scenario', 'sack'),
        @('shared-items.ps1', '-Scenario', 'chest'),
        @('shared-items.ps1', '-Scenario', 'carried'),
        @('rejoin.ps1'),
        @('boss.ps1', '-Scenario', 'enter'),
        @('boss.ps1', '-Scenario', 'enter-host'),
        @('boss.ps1', '-Scenario', 'fight'),
        @('boss.ps1', '-Scenario', 'die'),
        @('boss.ps1', '-Scenario', 'god'),
        @('boss.ps1', '-Scenario', 'wipe'),
        @('boss.ps1', '-Scenario', 'win'),
        @('boss.ps1', '-Scenario', 'spectate'),
        @('boss.ps1', '-Scenario', 'die-before'),
        @('boss.ps1', '-Scenario', 'host-quits'),
        @('boss-solo.ps1', '-Boss', 'ruinaxe'),
        @('boss-solo.ps1', '-Boss', 'ruinaxe', '-Hop'),
        @('boss-solo.ps1', '-Boss', 'ruinaxe', '-Swap', '-Hop'),
        @('boss-solo.ps1', '-Boss', 'deadking'),
        @('boss-solo.ps1', '-Boss', 'torturetree'),
        @('boss-together.ps1'),
        @('boss-tour.ps1', '-Boss', 'torturetree'),
        @('boss-tour.ps1', '-Boss', 'gasbag'),
        @('boss-tour.ps1', '-Boss', 'nameless'),
        @('boss-tour.ps1', '-Boss', 'deadking'),
        @('boss-tour.ps1', '-Boss', 'monster'),
        @('boss-tour.ps1', '-Boss', 'ruinaxe'),
        @('boss-tour.ps1', '-Boss', 'alchemist'),
        @('boss-tour.ps1', '-Boss', 'dragon'),
        @('boss-tour.ps1', '-Boss', 'inquisitor'),
        @('grab-tour.ps1', '-Kind', 'arms'),
        @('grab-tour.ps1', '-Kind', 'cult'),
        @('grab-tour.ps1', '-Kind', 'dog'),
        @('grab-tour.ps1', '-Kind', 'fiend'),
        @('grab-tour.ps1', '-Kind', 'spider'),
        @('grab-tour.ps1', '-Kind', 'spider_blue'),
        @('grab-tour.ps1', '-Kind', 'littlecorn'),
        @('grab-tour.ps1', '-Kind', 'eyescorpion'),
        @('grab-tour.ps1', '-Kind', 'squidface'),
        @('grab-tour.ps1', '-Kind', 'doll'),
        @('grab-tour.ps1', '-Kind', 'birdy'),
        @('grab-tour.ps1', '-Kind', 'horseman', '-Mode', 'split', '-Trigger', 'kill', '-Expect', 'horseknight'),
        @('grab-tour.ps1', '-Kind', 'horsehead', '-Mode', 'split', '-Trigger', 'stagger', '-Expect', 'headhorse'),
        @('grab-tour.ps1', '-Kind', 'squidmimic', '-Mode', 'open'),
        @('steam-retry.ps1'))
    world  = @(
        @('world-join.ps1'),
        @('save-split.ps1'),
        @('two-sessions.ps1'),
        @('world-live.ps1'),
        @('refresh.ps1'),
        @('guest-guard.ps1'),
        @('devconsole.ps1'),
        @('devjump.ps1'),
        @('devkit.ps1'))
}

# Which scenarios each kind of change can affect. Plumbing every scenario relies on (protocol, sessions, the runtime,
# an unknown source file) gets one scenario per area instead of everything.
$combatAll = @(
    @('combat.ps1', '-Scenario', 'lethal'), @('combat.ps1', '-Scenario', 'attack'), @('combat.ps1', '-Scenario', 'idle'),
    @('combat.ps1', '-Scenario', 'execute'), @('combat.ps1', '-Scenario', 'stomp'), @('combat.ps1', '-Scenario', 'death'),
    @('combat.ps1', '-Scenario', 'giant'),
    @('combat.ps1', '-Scenario', 'guard'), @('combat.ps1', '-Scenario', 'guard', '-Side', 'right'), @('combat.ps1', '-Scenario', 'ward'), @('combat.ps1', '-Scenario', 'sanctuary'))
$mirrorAll = @(
    @('mirror.ps1'), @('mirror.ps1', '-Spawn', 'zombie:3', '-Tag', 'rising'), @('mirror.ps1', '-Far', '-Tag', 'mirror-far'),
    @('mirror.ps1', '-DelayMs', '75', '-JitterMs', '5', '-Loss', '0.02', '-Tag', 'mirror-impaired'),
    @('far-monsters.ps1'), @('far-monsters.ps1', '-Spread'))
$worldAll = @(@('world-join.ps1'), @('save-split.ps1'), @('two-sessions.ps1'), @('world-live.ps1'), @('refresh.ps1'), @('guest-guard.ps1'))
$killLoot = @(@('loot.ps1', '-Scenario', 'kill'), @('loot.ps1', '-Scenario', 'kill-far'), @('loot.ps1', '-Scenario', 'far-guest'), @('shared-items.ps1', '-Scenario', 'carried'))
$itemLoot = @(@('shared-items.ps1', '-Scenario', 'sack'), @('shared-items.ps1', '-Scenario', 'chest'), @('shared-items.ps1', '-Scenario', 'carried'), @('shared-items.ps1', '-Scenario', 'retake'), @('both-take.ps1'), @('shared-items.ps1', '-Scenario', 'npc'), @('rejoin.ps1'))
$lootAll = $killLoot[0..2] + $itemLoot
$npcAll = @(@('npc.ps1', '-Scenario', 'lock'), @('npc.ps1', '-Scenario', 'leave'), @('npc.ps1', '-Scenario', 'helm'), @('npc.ps1', '-Scenario', 'personal'))
$discAll = @(@('disconnect.ps1', '-Scenario', 'blackout-short'), @('disconnect.ps1', '-Scenario', 'blackout-long'), @('disconnect.ps1', '-Scenario', 'host-quit'), @('disconnect.ps1', '-Scenario', 'host-quit', '-Dying'), @('disconnect.ps1', '-Scenario', 'host-title'), @('disconnect.ps1', '-Scenario', 'guest-freeze'), @('disconnect.ps1', '-Scenario', 'solo-after'))
$joinAll = @(@('join.ps1', '-Scenario', 'overlay'), @('join.ps1', '-Scenario', 'menu-pick'), @('join.ps1', '-Scenario', 'new-char'), @('prologue.ps1'), @('join.ps1', '-Scenario', 'midfight'), @('join.ps1', '-Scenario', 'midfight-title'))
$teamAll = @(@('sanctuary-team.ps1', '-Scenario', 'hire'), @('sanctuary-team.ps1', '-Scenario', 'merchants'), @('sanctuary-team.ps1', '-Scenario', 'overwrite'), @('sanctuary-team.ps1', '-Scenario', 'apostate'), @('sanctuary-team.ps1', '-Scenario', 'supplies'), @('sanctuary-team.ps1', '-Scenario', 'altar'))
$sanity = @(@('world-join.ps1'), @('world-live.ps1'), @('mirror.ps1'), @('combat.ps1', '-Scenario', 'attack'), @('puppet-rejoin.ps1'), @('devconsole.ps1'))
$rules = @(
    @{ Match = '^(tests|docs)/|\.md$|\.txt$|\.cmd$|^tools/smoke/(package|run)\.ps1$|^\.superpowers/'; Runs = @() },
    @{ Match = 'Game/(HitBridge|LocalStateCapture)\.cs$|Patches/(HitPatches|PuppetPatches)\.cs$|Core/World/HitValidator\.cs$|tools/smoke/combat\.ps1$'; Runs = $combatAll },
    @{ Match = 'Game/HitBridge\.cs$|tools/smoke/hit-window\.ps1$'; Runs = @(,@('hit-window.ps1')) },
    @{ Match = 'Patches/MirrorPatches\.cs$|tools/smoke/salt-bat\.ps1$'; Runs = @(,@('salt-bat.ps1')) },
    @{ Match = 'Game/Endings\.cs$|Patches/EndingPatches\.cs$|World/EndingRules\.cs$|tools/smoke/ending\.ps1$'; Runs = @(,@('ending.ps1')) },
    @{ Match = 'tools/smoke/thorns\.ps1$'; Runs = @(,@('thorns.ps1')) },
    @{ Match = 'Game/MonsterDebuffs\.cs$|World/DebuffSignal\.cs$|tools/smoke/harm\.ps1$'; Runs = @(,@('harm.ps1')) },
    @{ Match = 'Game/PuppetGrabs\.cs$|World/GrabSignal\.cs$'; Runs = @(,@('grab-tour.ps1', '-Kind', 'dog')) },
    @{ Match = 'Game/Teammate(Marks|Travel)\.cs$|World/TeammateMarkers\.cs$|tools/smoke/teammate\.ps1$'; Runs = @(,@('teammate.ps1')) },
    # A guest's blows shown ahead of the host: only monsters with defense, wards or a boss's toughness tell (2026-11-13).
    @{ Match = 'Game/(HitBridge|MirrorManager|MonsterCapture)\.cs$|Patches/HitPatches\.cs$|Core/World/HitHealthLoss\.cs$|Core/Protocol/Messages\.cs$'; Runs = @(@('boss-together.ps1'), @('boss-solo.ps1', '-Boss', 'gasbag'), @('boss-solo.ps1', '-Boss', 'alchemist'), @('boss-tour.ps1', '-Boss', 'gasbag'), @('boss-tour.ps1', '-Boss', 'alchemist'), @('combat.ps1', '-Scenario', 'guard'), @('combat.ps1', '-Scenario', 'guard', '-Side', 'right'), @('combat.ps1', '-Scenario', 'ward'), @('combat.ps1', '-Scenario', 'sanctuary')) },
    @{ Match = 'Game/(MirrorManager|MonsterCapture|ActiveAreaDiagnostics)\.cs$|Patches/(MirrorPatches|ActiveAreaPatches)\.cs$|Core/World/(MonsterReplicator|MonsterSlot|NetIdTable|ActiveArea)\.cs$|Core/Sync/MonsterSnapshotBuffer\.cs$';
        Runs = $mirrorAll + @(@('combat.ps1', '-Scenario', 'lethal'), @('combat.ps1', '-Scenario', 'idle'), @('combat.ps1', '-Scenario', 'death')) },
    @{ Match = 'Game/SanctuaryDiagnostics\.cs$|Patches/MirrorPatches\.cs$|tools/smoke/sanctuary\.ps1$'; Runs = @(, @('sanctuary.ps1')) },
    @{ Match = 'tools/smoke/mirror\.ps1$'; Runs = $mirrorAll[0..3] },
    @{ Match = 'tools/smoke/far-monsters\.ps1$'; Runs = $mirrorAll[4..5] },
    @{ Match = 'Game/PuppetManager\.cs$|Core/Sync/(SnapshotBuffer|SendPacer)\.cs$|tools/smoke/puppet-rejoin\.ps1$'; Runs = @(@('puppet-rejoin.ps1'), @('look.ps1'), @('mirror.ps1')) },
    @{ Match = 'Game/LookCapture\.cs$|tools/smoke/look\.ps1$'; Runs = @(, @('look.ps1')) },
    @{ Match = 'Game/DevSpawn\.cs$|tools/smoke/devspawn\.ps1$'; Runs = @(@('devspawn.ps1'), @('devjump.ps1')) },
    @{ Match = 'Game/(WorldApply|WorldCapture|WorldEntry|WorldSync|HomeWorld|GuestSaves|SharedAbilities)\.cs$|Patches/WorldPatches\.cs$|Core/World/(WorldFlags|WorldSnapshotStore|KeyItems)\.cs$|tools/smoke/(world-join|save-split|world-live|guest-guard)\.ps1$'; Runs = $worldAll },
    @{ Match = 'Game/WorldRefresh\.cs$|Core/World/RefreshFilter\.cs$|tools/smoke/refresh\.ps1$'; Runs = @(, @('refresh.ps1')) },
    @{ Match = 'Game/CoopMenu\.cs$|Patches/MenuPatches\.cs$|Core/Session/(RoomCode|JoinList)\.cs$|tools/smoke/menu\.ps1$'; Runs = @(, @('menu.ps1')) },
    @{ Match = 'Game/NpcTalks\.cs$|Core/World/StabSignal\.cs$|tools/smoke/captain\.ps1$'; Runs = @(@('captain.ps1', '-Who', 'guest'), @('captain.ps1', '-Who', 'host'), @('npc.ps1')) },
    @{ Match = 'Game/MonsterHolds\.cs$|Core/World/HoldSignal\.cs$|tools/smoke/sailors\.ps1$'; Runs = @(@('sailors.ps1'), @('mirror.ps1')) },
    @{ Match = 'Game/Prologue\.cs$|Core/World/PrologueRules\.cs$|tools/smoke/prologue\.ps1$'; Runs = @(@('prologue.ps1'), @('prologue.ps1', '-Scenario', 'apart')) },
    @{ Match = 'Game/(DevConsole|DevFixtures)\.cs$|Core/Dev/FixtureCursor\.cs$|tools/smoke/(devconsole|devjump)\.ps1$'; Runs = @(@('devconsole.ps1'), @('devjump.ps1'), @('world-live.ps1')) },
    @{ Match = 'Game/(DevKit|HomeWorld|GuestSaves)\.cs$|Core/Dev/DevKit\.cs$|tools/smoke/devkit\.ps1$'; Runs = @(@('devkit.ps1'), @('save-split.ps1')) },
    @{ Match = 'Game/SmokeWorld\.cs$|Patches/WorldPatches\.cs$'; Runs = $worldAll + @(@('devconsole.ps1'), @('devkit.ps1')) },
    @{ Match = 'Game/WorldSync\.cs$|Core/World/(WorldFlags|WorldSnapshotStore)\.cs$'; Runs = @(, @('devconsole.ps1')) },
    @{ Match = 'tools/smoke/common\.ps1$'; Runs = $sanity + @(@('devkit.ps1'), @('devjump.ps1')) },
    @{ Match = 'Game/SanctuaryGuards\.cs$|Game/SanctuaryDiagnostics\.cs$|Patches/MirrorPatches\.cs$|SaltCoop/CoopRuntime\.cs$'; Runs = @(@('combat.ps1', '-Scenario', 'sanctuary'), @('mirror.ps1')) },
    @{ Match = 'Game/(SmokeDriver|SmokeShot)\.cs$'; Runs = $combatAll + $mirrorAll[0..1] },
    @{ Match = 'Game/PuppetManager\.cs$'; Runs = $mirrorAll[4..5] },
    @{ Match = 'Patches/KillPatches\.cs$|Game/(MirrorLoot|MirrorManager|FarShare)\.cs$'; Runs = $killLoot + @(@('combat.ps1', '-Scenario', 'lethal'), @('combat.ps1', '-Scenario', 'death')) },
    @{ Match = 'Patches/LootPatches\.cs$|Game/SharedPickups\.cs$'; Runs = $itemLoot },
    @{ Match = 'Game/SharedAbilities\.cs$'; Runs = @(, @('rejoin.ps1')) },
    @{ Match = 'Game/WorldSync\.cs$'; Runs = @(, @('shared-items.ps1', '-Scenario', 'retake')) },
    @{ Match = 'Core/World/SharedLoot\.cs$|Core/Protocol/LootMessages\.cs$|tools/smoke/(loot|shared-items|rejoin|both-take)\.ps1$'; Runs = $lootAll },
    @{ Match = 'Core/Session/(HostSession|ClientSession)\.cs$|Core/Protocol/PacketCodec\.cs$'; Runs = $sanity + @(@('shared-items.ps1', '-Scenario', 'sack'), @('shared-items.ps1', '-Scenario', 'carried')) },
    @{ Match = 'Game/(SmokeWorld|DevFixtures)\.cs$'; Runs = $lootAll },
    @{ Match = 'Game/SmokeDriver\.cs$'; Runs = @(@('loot.ps1', '-Scenario', 'kill-far'), @('shared-items.ps1', '-Scenario', 'carried')) },
    @{ Match = 'tools/smoke/boss-(solo|together)\.ps1$|Game/DevConsole\.cs$'; Runs = @(@('boss-solo.ps1', '-Boss', 'ruinaxe'), @('boss-solo.ps1', '-Boss', 'monster'), @('boss-solo.ps1', '-Boss', 'torturetree'), @('boss-together.ps1')) },
    @{ Match = 'Game/BossFights\.cs$|Patches/BossPatches\.cs$|Core/World/BossFightState\.cs$|tools/smoke/boss\.ps1$'; Runs = @(@('boss.ps1', '-Scenario', 'enter'), @('boss.ps1', '-Scenario', 'enter-host'), @('boss.ps1', '-Scenario', 'fight'), @('boss.ps1', '-Scenario', 'die'), @('boss.ps1', '-Scenario', 'god'), @('boss.ps1', '-Scenario', 'wipe'), @('boss.ps1', '-Scenario', 'win'), @('boss.ps1', '-Scenario', 'spectate'), @('boss.ps1', '-Scenario', 'die-before'), @('boss.ps1', '-Scenario', 'host-quits'), @('boss-solo.ps1', '-Boss', 'ruinaxe', '-Hop'), @('boss-solo.ps1', '-Boss', 'ruinaxe', '-Swap', '-Hop')) },
    # Bosses other than the first: phases, helpers, grabs, several bosses in one arena, a boss that changes form.
    @{ Match = 'Game/BossFights\.cs$|Game/MonsterCapture\.cs$|Core/World/MonsterSlot\.cs$|Patches/MirrorPatches\.cs$|tools/smoke/boss-tour\.ps1$'; Runs = @(@('boss-tour.ps1', '-Boss', 'torturetree'), @('boss-tour.ps1', '-Boss', 'gasbag'), @('boss-tour.ps1', '-Boss', 'nameless'), @('boss-tour.ps1', '-Boss', 'deadking'), @('boss-tour.ps1', '-Boss', 'monster'), @('boss-tour.ps1', '-Boss', 'ruinaxe'), @('boss-tour.ps1', '-Boss', 'alchemist')) },
    # Small monsters that grab, split or hide as chests.
    @{ Match = 'Game/(Mimics|MirrorManager)\.cs$|Patches/MirrorPatches\.cs$|tools/smoke/grab-tour\.ps1$'; Runs = @(@('grab-tour.ps1', '-Kind', 'arms'), @('grab-tour.ps1', '-Kind', 'cult'), @('grab-tour.ps1', '-Kind', 'dog'), @('grab-tour.ps1', '-Kind', 'fiend'), @('grab-tour.ps1', '-Kind', 'spider'), @('grab-tour.ps1', '-Kind', 'spider_blue'), @('grab-tour.ps1', '-Kind', 'littlecorn'), @('grab-tour.ps1', '-Kind', 'eyescorpion'), @('grab-tour.ps1', '-Kind', 'squidface'), @('grab-tour.ps1', '-Kind', 'doll'), @('grab-tour.ps1', '-Kind', 'birdy'), @('grab-tour.ps1', '-Kind', 'horseman', '-Mode', 'split', '-Trigger', 'kill', '-Expect', 'horseknight'), @('grab-tour.ps1', '-Kind', 'horsehead', '-Mode', 'split', '-Trigger', 'stagger', '-Expect', 'headhorse'), @('grab-tour.ps1', '-Kind', 'squidmimic', '-Mode', 'open')) },
    # Test hooks and traces the boss and grab scenarios read: arena states, boss kills and wallets, a monster aimed at the guest.
    @{ Match = 'Game/(ArenaDiagnostics|SmokeWorld)\.cs$'; Runs = @(@('boss.ps1', '-Scenario', 'enter'), @('boss.ps1', '-Scenario', 'die'), @('boss.ps1', '-Scenario', 'win'), @('boss-tour.ps1', '-Boss', 'deadking')) },
    @{ Match = 'Game/SmokeDriver\.cs$'; Runs = @(@('grab-tour.ps1', '-Kind', 'cult'), @('grab-tour.ps1', '-Kind', 'dog'), @('boss-solo.ps1', '-Boss', 'gasbag')) },
    # A co-op save stays saved: the next session starts where the last one ended (owner 2026-11-14).
    @{ Match = 'Core/ProfileStore\.cs$|Game/(GuestSaves|WorldEntry)\.cs$|tools/smoke/two-sessions\.ps1$'; Runs = @(, @('two-sessions.ps1')) },
    @{ Match = 'Game/TeamSanctuaries\.cs$|Patches/SanctuaryPatches\.cs$|tools/smoke/sanctuary-team\.ps1$'; Runs = $teamAll },
    @{ Match = 'Game/(StatusOverlay|NewCharacterJoin)\.cs$|Patches/FramePatches\.cs$|tools/smoke/join\.ps1$'; Runs = $joinAll },
    # Leaving a session: the host silent, lost, back at its title; a guest dropped (phase 6A).
    @{ Match = 'Game/NpcTalks\.cs$|Patches/NpcPatches\.cs$|Core/World/(NpcTalkBook|WorldFlags)\.cs$|tools/smoke/npc\.ps1$'; Runs = $npcAll + @(, @('shared-items.ps1', '-Scenario', 'npc')) },
    @{ Match = 'Game/Disconnects\.cs$|Core/Session/(HostSession|ClientSession)\.cs$|Core/Transport/BlackoutTransport\.cs$|tools/smoke/disconnect\.ps1$'; Runs = $discAll },
    @{ Match = 'Game/WorldEntry\.cs$'; Runs = $joinAll + @(@('disconnect.ps1', '-Scenario', 'host-quit'), @('two-sessions.ps1')) },
    @{ Match = '/Steam/|tools/smoke/steam-retry\.ps1$'; Runs = @(, @('steam-retry.ps1')) },
    @{ Match = 'CoopRuntime\.cs$'; Runs = $sanity + @(, @('steam-retry.ps1')) }
)

if ($Tier -eq 'changed') {
    $root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    $files = @(git -C $root diff --name-only HEAD) + @(git -C $root ls-files --others --exclude-standard)
    if ($Since) { $files += @(git -C $root diff --name-only $Since HEAD) }
    $picked = New-Object System.Collections.Generic.List[string]
    $runs = @()
    foreach ($f in ($files | Where-Object { $_ } | Sort-Object -Unique)) {
        $hits = @($rules | Where-Object { $f -match $_.Match })
        # foreach, not the pipeline: a rule with a single scenario must stay one scenario, not be unrolled into strings.
        $use = @()
        if ($hits.Count) { foreach ($h in $hits) { foreach ($r in $h.Runs) { $use += , $r } } }
        elseif ($f -like 'src/*' -or $f -like 'tools/*') { foreach ($r in $sanity) { $use += , $r } }
        $names = @($use | ForEach-Object { $_ -join ' ' })
        Write-Host ("{0} -> {1}" -f $f, $(if ($names.Count) { ($names | Sort-Object -Unique) -join '; ' } else { '(none)' }))
        foreach ($u in $use) {
            if (-not $picked.Contains(($u -join ' '))) { $picked.Add(($u -join ' ')); $runs += , $u }
        }
    }
    $tiers['changed'] = $runs
    if ($List) { Write-Host "$($runs.Count) scenarios would run"; exit 0 }
    if ($runs.Count -eq 0) { Write-Host 'No scenario is affected by the changes.'; exit 0 }
}

# -List never starts a game, whichever tier is asked for.
if ($List) {
    foreach ($t in $tiers[$Tier]) { Write-Host ($t -join ' ') }
    Write-Host "$($tiers[$Tier].Count) scenarios would run"
    exit 0
}

$all = [Diagnostics.Stopwatch]::StartNew()
$failed = @()
foreach ($t in $tiers[$Tier]) {
    $name = $t -join ' '
    $script = Join-Path $PSScriptRoot $t[0]
    $rest = @($t | Select-Object -Skip 1)
    $sw = [Diagnostics.Stopwatch]::StartNew()
    # A scenario writing to stderr must fail alone, not stop the batch.
    $ErrorActionPreference = 'Continue'
    $out = & powershell -NoProfile -ExecutionPolicy Bypass -File $script @rest 2>&1
    $ErrorActionPreference = 'Stop'
    $ok = $LASTEXITCODE -eq 0
    $status = if ($ok) { 'PASS' } else { 'FAIL' }
    Write-Host ('{0,-4} {1,5:N0}s  {2}' -f $status, $sw.Elapsed.TotalSeconds, $name)
    if (-not $ok) {
        $failed += $name
        $out | Where-Object { "$_" -like 'FAIL*' } | ForEach-Object { Write-Host "       $_" }
        # The whole output of a failed scenario, and its profiles' logs, kept before the next scenario resets them.
        $keep = Join-Path $PSScriptRoot ('..\..\dist\smoke\failed\' + ($name -replace '[^\w.-]+', '_'))
        New-Item -ItemType Directory -Force $keep | Out-Null
        $out | ForEach-Object { "$_" } | Set-Content -Path (Join-Path $keep 'output.txt') -Encoding UTF8
        $since = (Get-Date).AddSeconds(-$sw.Elapsed.TotalSeconds - 5)
        Get-ChildItem (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Salt and Sanctuary Seamless\profiles') -Directory | Where-Object { $_.Name -like 'smoke-*' } | ForEach-Object {
            $log = Join-Path $_.FullName 'logs\saltcoop.jsonl'
            if ((Test-Path $log) -and (Get-Item $log).LastWriteTime -ge $since) { Copy-Item $log (Join-Path $keep "$($_.Name).jsonl") }
        }
        Write-Host "       full output and logs: $keep"
    }
}
Write-Host ('{0} scenarios in {1:N0}s, {2} failed' -f $tiers[$Tier].Count, $all.Elapsed.TotalSeconds, $failed.Count)
if ($failed.Count) { exit 1 }
