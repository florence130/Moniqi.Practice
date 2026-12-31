using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Text;
using System.Numerics;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Scenarios;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.SimObjects;

// Map, party and interactive waymarks last the zone stay. The children (enemies,
// tethers, ...) last one run, gone in Despawn. Spawn entry points
// (ApplyParty, SpawnEnemy, Tether, PlaceWaymarks, EnforceArenaBoundary) construct the SimObject
// and register it for teardown. Zone loading and map effects go through world.Map.
public sealed class SimWorld : ISimObject, IDisposable
{
    // Ownership
    private readonly SimChildren children = new();
    private readonly EnemyList enemyList = new();

    // Zone loading and map effects entry point.
    public MapController Map { get; } = new();

    // Scenario geometry: areas party bots steer around while moving. Empty by
    // default (straight-line movement). Scenarios mutate it over their timeline
    // (Add/Remove/Clear); bots hold this one instance across runs, cleared on Despawn.
    public ObstacleField Obstacles { get; } = new();

    // No members outside a zone stay. Ticked before the children, which reference it.
    public SimParty Party { get; } = new();
    internal SimWaymarks Waymarks { get; }
    public IEnumerable<ISimObject> Children => children;
    // Root container — Game owns its lifetime; no parent reaps it.
    public bool IsActive => true;
    public EventScheduler Events { get; }
    internal MechanicTeaching Teaching { get; }
    internal DutyVictory? Victory { get; set; }
    internal RaidbossLog Raidboss { get; }
    // The zone's origin for as long as an InstanceSession holds it; outlives the runs inside it.
    public Vector3 ScenarioOrigin { get; set; }

    // The run's mechanic randomness; engine noise draws from a named Stream instead, so it
    // can't shift these rolls. Replaced per run by Game (see Reseed).
    public Rng Rng { get; private set; } = Rng.Detached;

    // The current duty's numbers for its enemies' hits; null, every hit is a pass/fail check.
    public EnemyActions.IDutyNumbers? Numbers { get; set; }
    private readonly Dictionary<string, Rng> streams = new();

    public void Reseed(int seed)
    {
        Raidboss.Clear();
        Victory = null;
        Teaching.BeginRun();
        UnconfirmedHits = 0;
        Rng = new Rng(seed);
        streams.Clear();
        Numbers = null;
    }

    // This run's independent stream for one consumer, created on first use.
    public Rng Stream(string name)
    {
        if (!streams.TryGetValue(name, out var stream))
            streams[name] = stream = Rng.Fork(name);
        return stream;
    }

    // Converts between scenario-local coordinates (the SimXxx public API) and
    // world/global coordinates (the engine's GameObject->Position). Shared by
    // every SimCharacter (injected as a protected field) and used by spawners
    // for the pre-construction native writes. Reads ScenarioOrigin live.
    public Coordinates Coordinates { get; }

    public SimWorld(EventScheduler events)
    {
        Events = events;
        Teaching = new(this);
        Raidboss = new(this);
        SimEvents.Raidboss = Raidboss;
        Map.PracticeLog = Raidboss;
        Coordinates = new Coordinates(() => ScenarioOrigin);
        Waymarks = new SimWaymarks(Coordinates);
    }

    // A fixed end is just the character; dynamic ends are End.Passable(...) /
    // End.FarthestPlayer(). `from` hosts the channeling VFX (drawn from → to), so
    // argument order picks the visual direction. The overload pair enforces "at
    // least one fixed end" at compile time: two dynamic ends match neither overload
    // (nor the both-character convenience) and won't compile — no runtime guard.
    public SimTether Tether(SimCharacter? from, ITetherEnd to, ushort tetherId, float duration = 0f, ushort debuffStatusId = 0)
        => CreateTether(End.Fixed(from), to, tetherId, duration, debuffStatusId);
    public SimTether Tether(DynamicEnd from, SimCharacter? to, ushort tetherId, float duration = 0f, ushort debuffStatusId = 0)
        => CreateTether(from, End.Fixed(to), tetherId, duration, debuffStatusId);
    public SimTether Tether(SimCharacter? a, SimCharacter? b, ushort tetherId, float duration = 0f, ushort debuffStatusId = 0)
        => CreateTether(End.Fixed(a), End.Fixed(b), tetherId, duration, debuffStatusId);
    public SimTether TetherFarestPlayer(SimCharacter? a, ushort tetherId, float duration = 0f, ushort debuffStatusId = 0)
        => CreateTether(End.Fixed(a), End.FarthestPlayer(), tetherId, duration, debuffStatusId);


    private SimTether CreateTether(ITetherEnd from, ITetherEnd to, ushort tetherId, float duration, ushort debuffStatusId)
    {
        var context = new TetherContext(Party.Find, tetherId, Rng) { ReceivesPassableTether = ReceivesPassableTether };
        var tether = new SimTether(from, to, context, debuffStatusId, duration, SimEvents);
        children.Add(tether);
        Events.CurrentScope?.Track(tether);
        return tether;
    }

    private bool ReceivesPassableTether(SimCharacter member, ushort id)
    {
        foreach (var child in children)
            if (child is SimTether beam && beam.IsPassableReceiver(member, id)) return true;
        return false;
    }

    
    // The selected entry owns these lives until its ordinary spawn requests adopt them.
    private readonly Dictionary<uint, SimEnemy> staged = [];
    internal bool HasStagedEnemy(uint id) => staged.ContainsKey(id);
    internal SimEnemy? StagedEnemy(uint id) => staged.GetValueOrDefault(id);
    internal void StageEnemy(EnemySpawnConfig config)
    {
        var enemy = SpawnEnemy(config with { Engaged = false, Visibility = SpawnVisibility.Visible })
            ?? throw new InvalidOperationException($"Could not place opening actor {config.BNpcBaseId}.");
        enemy.PrepareOpening();
        staged.Add(config.BNpcBaseId, enemy);
    }

    internal void ClearStagedEnemies()
    {
        foreach (var enemy in staged.Values) enemy.Despawn();
        staged.Clear();
    }

    // A replay packet can precede StartMessage. Only the host's native actor
    // may back the replay mirror, even if the preview has identical stats.
    internal void RetireOpeningPreview(EnemySpawnConfig config)
    {
        if (config.IsHostile && config.PetOwnership == null &&
            staged.Remove(config.BNpcBaseId, out var preview)) preview.Despawn();
    }

    public SimEnemy? SpawnEnemy(EnemySpawnConfig config)
    {
        if (config.MaxHealth == null && Numbers?.MaxHealth(config.BNpcBaseId) is { } health)
            config = config with { MaxHealth = health, InitialHealth = health };
        if (staged.TryGetValue(config.BNpcBaseId, out var opening) &&
            config.PetOwnership == null && opening.SpawnConfig.IsHostile == config.IsHostile &&
            opening.SpawnConfig.NameId == config.NameId && opening.SpawnConfig.Level == config.Level &&
            opening.SpawnConfig.ModelCharaId == config.ModelCharaId && opening.SpawnConfig.LayoutId == config.LayoutId)
        {
            staged.Remove(config.BNpcBaseId);
            if (opening.IsActive && !opening.PacketSpawnFailed && !opening.Dead &&
                opening.SpawnConfig.MaxHealth == config.MaxHealth &&
                (opening.SpawnConfig.InitialHealth ?? config.MaxHealth) == (config.InitialHealth ?? config.MaxHealth))
            {
                opening.HealthFloor = Numbers?.HealthFloor(config.BNpcBaseId) ?? 0;
                opening.AdoptOpening(config);
                Events.CurrentScope?.Track(opening);
                return opening;
            }
            opening.Despawn();
        }
        var enemy = SimEnemy.Spawn(config, this);
        if (enemy == null) return null;
        enemy.HealthFloor = Numbers?.HealthFloor(config.BNpcBaseId) ?? 0;
        children.Add(enemy);
        Events.CurrentScope?.Track(enemy);
        return enemy;
    }

    // Allocates an EventObject actor in EventObjectManager's 40-slot pool and
    // wires it to the given EObj sheet row. Mirror of SpawnEnemy for the EObj
    // side of the engine — see SimEventObject / EventObjectSpawn for details.
    public SimEventObject? SpawnEventObject(EventObjectSpawnConfig config)
    {
        var eo = SimEventObject.Spawn(config, Coordinates, Events);
        if (eo != null && Raidboss.Enabled) Raidboss.SceneObject(eo);
        if (eo != null)
        {
            children.Add(eo);
            Events.CurrentScope?.Track(eo);
        }
        return eo;
    }

    // EventObject tower variant — picks `states[count]` each tick based on how
    // many party members stand within `radius` of the EObj (counts past the
    // array length clamp to the last entry). Bound to the current Party so AI
    // and scenario movement drive the visual.
    public SimTower? SpawnTower(EventObjectSpawnConfig config, ushort[] states, uint stateUnk, float radius,
        Func<SimCharacter, bool>? eligible = null)
    {
        var tower = SimTower.Spawn(config, Coordinates, Events, states, stateUnk, radius, Party, eligible);
        if (tower != null && Raidboss.Enabled) Raidboss.SceneObject(tower);
        if (tower != null)
        {
            children.Add(tower);
            Events.CurrentScope?.Track(tower);
        }
        return tower;
    }

    // Places the scenario's waymark layout (scenario-local offsets), replacing any markers already
    // placed.
    public void PlaceWaymarks(IReadOnlyList<Waymark> layout)
        => Waymarks.Place(layout);

    // Per-frame arena fence at `radius` from ScenarioOrigin. Kills any active
    // party member (player included) who leaves the ring.
    public void EnforceArenaBoundary(float radius, string cause = "Walked out of arena", bool checkClientContact = false)
        => children.SetSingleton(new SimArenaBoundary(Party, radius, cause, checkClientContact));

    internal void ClearArenaBoundary() => children.RemoveSingleton<SimArenaBoundary>();

    // Where the server stops an NPC a knockback pushes: a circle this far from ScenarioOrigin. Set by
    // the zone for the run; without it a push goes its full distance.
    public float? NpcKnockbackStopRadius { get; private set; }

    public void StopNpcKnockbacksAt(float radius) => NpcKnockbackStopRadius = radius;

    // How far an NPC at `position` (scenario-local) pushed away from `from` goes, at most `distance`.
    public float NpcPushDistance(Vector3 position, Vector3 from, float distance)
    {
        if (NpcKnockbackStopRadius is not { } radius) return distance;
        var start = new Vector2(position.X, position.Z);
        var away = start - new Vector2(from.X, from.Z);
        if (away == Vector2.Zero) return distance;
        var direction = Vector2.Normalize(away);
        var along = Vector2.Dot(start, direction);
        var discriminant = along * along - (start.LengthSquared() - radius * radius);
        var toCircle = discriminant <= 0f ? 0f : MathF.Max(0f, -along + MathF.Sqrt(discriminant));
        return MathF.Min(distance, toCircle);
    }

    // Plays for the rest of the run, replacing any track already playing. A negative `secondsIn`
    // starts the track that many seconds from now, silent meanwhile.
    public void PlayBgm(ushort bgmId, float secondsIn = 0f)
        => (bgmId is 1 or 907 or >= 920 and <= 926
            ? children.GetOrAdd(() => new SimBgm()) : children.SetSingleton(new SimBgm())).Play(bgmId, secondsIn);

    // Natural phase changes retain the outgoing stream until the playback backend finishes its fade.
    public void PlayPhaseBgm(ushort bgmId, float secondsIn = 0f)
        => children.GetOrAdd(() => new SimBgm()).Play(bgmId, secondsIn, phase: true);

    // Turns the playing track down to silence over `seconds`.
    public void FadeOutBgm(float seconds) => Natives.Bgm.FadeOut(seconds);
    // A track still waiting on a negative start counts sim time and needs nothing.
    public void HoldBgm(float seconds) => Natives.Bgm.Hold(seconds);

    // An NPC line the way the server sends one (an NpcYell row): the client shows it as the row says
    // (balloon, log, BattleTalk). The row carries no voice: retail's comes with it from sound/voice/
    // vo_line, here `voiceLineId` (0 = none).
    // A speech box (InstanceContentTextData row) in the client's BattleTalk window.
    public void Talk(uint textRow, uint nameRow, bool residentName, float duration, byte style)
    {
        if (!residentName && Raidboss.Enabled) Raidboss.Talk(nameRow, textRow);
        if (!Natives.Director.ShowBattleTalk(textRow, nameRow, residentName, duration, style))
            DiagnosticLog.Warn($"[SimWorld] BattleTalk {textRow} not shown.");
    }

    // An NpcYell row in the speaker's own balloon and the log, opened directly (see
    // IInstanceContentDirector.OpenYellBalloon). False when the speaker has no character to carry it.
    public bool YellBalloon(SimCharacter? speaker, uint npcYellId)
    {
        if (speaker is not { IsActive: true } || !Natives.Director.OpenYellBalloon(speaker.EntityId, npcYellId)) return false;
        if (speaker is SimEnemy enemy && Raidboss.Enabled) Raidboss.Yell(enemy, npcYellId);
        return true;
    }

    public void Yell(SimCharacter? speaker, uint npcYellId, uint voiceLineId = 0)
    {
        if (speaker is not { IsActive: true } || !Natives.Director.ProcessNpcYell(speaker.EntityId, npcYellId))
        {
            DiagnosticLog.Info($"[SimWorld.Yell] NpcYell {npcYellId} not queued (speaker {(speaker?.IsActive == true ? "present" : "gone")}).");
            return;
        }
        if (speaker is SimEnemy enemy && Raidboss.Enabled) Raidboss.Yell(enemy, npcYellId);
        if (voiceLineId != 0) Voice(speaker, voiceLineId);
    }

    public void Voice(SimCharacter? speaker, uint voiceLineId)
    {
        if (speaker is not { IsActive: true, Dead: false }) return;
        if (Natives.Director is IEncounterPresentationRecorder recorder)
            recorder.RecordVoice(speaker is SimNpc { PacketSpawnPending: true } pending ? pending.ExpectedPacketEntityId : speaker.EntityId, voiceLineId);
        if (!Plugin.Config.SuppressBgm && !Party.MutedBot(speaker)) Natives.Bgm.PlayVoice(voiceLineId);
    }

    internal void LinkedTimelines(SimCharacter requiredModel, float latestStart, Action submit, bool requireAllModels = false)
    {
        if (Natives.Director is IEncounterPresentationRecorder recorder)
            recorder.LinkedTimelines(requiredModel.EntityId, Events.Elapsed, latestStart, submit, requireAllModels);
        else submit();
    }

    // True when `local` (scenario-local) is outside the active arena fence; false
    // when the current scenario enforces no boundary.
    public bool IsOutsideArena(Vector3 local)
        => children.Singleton<SimArenaBoundary>()?.IsOutside(local) ?? false;

    // A scenario message the whole party should see (which arrow was missed, why everyone just
    // died). Printed here and mirrored to peers, which have no other channel for mid-run text.
    public event Action<string>? Announced;

    public void Announce(string text)
    {
        DiagnosticLog.Info(text);
        Announced?.Invoke(text);
    }

    // The run failed without anyone dying, e.g. a puzzle retail only punishes minutes later. Play
    // the mechanic out as retail does; `freeze` when the scenario can't go on from here, which
    // freezes the run 5s later as a death does.
    public event Action<string, bool>? Failed;

    public void Fail(string reason, bool freeze = false) => Failed?.Invoke(reason, freeze);

    // A missing native receipt is a simulation diagnostic, never a failed mechanic.
    internal int UnconfirmedHits { get; private set; }
    internal void ReportUnconfirmedHit(uint action, SimCharacter target, string reason)
    {
        UnconfirmedHits++;
        DiagnosticLog.Warn($"[Incoming] action={action} target={target.EntityId:X} phase={DamageContext.Phase} " +
            $"unconfirmed={UnconfirmedHits} reason={reason}. No retry.");
    }

    internal SimEvents SimEvents { get; } = new();
    public DamageEventContext DamageContext => SimEvents.DamageContext;
    public void SetDamageContext(string phase, string? meterPhase = null) 
    {
        Victory = null;
        Teaching.Clear();
        SimEvents.SetDamageContext(phase, meterPhase);
    }
    internal event Action<IReadOnlyList<EnemyActions.EnemyDamageConfirmation>>? EnemyDamageConfirmed;
    internal Func<SimCharacter, uint, EnemyActions.EnemyDamageAbsorption?>? PrepareEnemyDamageAbsorption { get; set; }
    internal void ConfirmEnemyDamage(IReadOnlyList<EnemyActions.EnemyDamageConfirmation> confirmations)
        => EnemyDamageConfirmed?.Invoke(confirmations);

    // A one-shot VFX sheet row at a scenario-local point, e.g. FRU's Return marker (1013) under each
    // player. Shown on this client only.
    public void PlaceGroundVfx(uint vfxId, Vector3 position)
        => Party.Player?.ActorControl.PlaceGroundVfx(vfxId, Coordinates.ToGlobal(position));

    // Seats the run's roster, spawning only the seats that changed since the last run. Must be
    // called after ScenarioOrigin is set and the run reseeded: the spawn ring draws from it.
    public void ApplyParty(IReadOnlyList<PartySlot?> roster)
    {
        Party.Apply(roster, this, adopting: true);
        Party.SetInCombat(true);
    }

    // ApplyParty without entering combat: the party standing in the zone before a run starts.
    public void SeatParty(IReadOnlyList<PartySlot?> roster) => Party.Apply(roster, this);

    private readonly Dictionary<SimCharacter, CombatPassageChannel> passages = [];
    internal void BeginPassage(SimCharacter caster, float radius)
    {
        var channel = new CombatPassageChannel(this);
        channel.BeginPassage(caster, radius);
        if (channel.Active) passages[caster] = channel;
    }

    public void Tick(float deltaSeconds)
    {
        Map.Tick();
        Party.Tick(deltaSeconds);
        children.Update(deltaSeconds);
        UpdatePassages();
        enemyList.Tick(children, deltaSeconds);
        SimEvents.Dispatch();
    }

    // A status callback can replace the caster's channel during a pulse. Only retire the
    // channel we advanced, and release the snapshot even when a native callback fails.
    private readonly List<KeyValuePair<SimCharacter, CombatPassageChannel>> passageBatch = [];

    private void UpdatePassages()
    {
        if (passages.Count == 0) return;
        foreach (var entry in passages) passageBatch.Add(entry);
        try
        {
            foreach (var (caster, channel) in passageBatch)
            {
                if (passages.GetValueOrDefault(caster) != channel) continue;
                channel.UpdatePassage(Events.Elapsed);
                if (!channel.Active && passages.GetValueOrDefault(caster) == channel)
                    passages.Remove(caster);
            }
        }
        finally
        {
            passageBatch.Clear();
        }
    }

    // The run's teardown; the party stays. The listener goes first, so the teardown raises nothing.
    public void Despawn() => EndRun(interactive: false);

    internal void EndRun(bool interactive)
    {
        var cleanup = new CleanupSteps();
        ClearRunObjects(cleanup, interactive);
        cleanup.Run(Party.EndRun);
        cleanup.ThrowIfFailed();
    }

    private void ClearRunObjects(CleanupSteps cleanup, bool interactive)
    {
        Victory = null;
        passages.Clear();
        cleanup.Run(Raidboss.Clear);
        cleanup.Run(Teaching.Clear);
        cleanup.Run(SimEvents.Clear);
        staged.Clear();
        cleanup.Run(children.Despawn);
        // Interactive reset leaves the player in a marked arena until the next phase or exit.
        if (!interactive) cleanup.Run(Waymarks.EndRun);
        cleanup.Run(enemyList.Clear);
        Obstacles.Clear();
        NpcKnockbackStopRadius = null;
    }

    public void DespawnParty()
    {
        var cleanup = new CleanupSteps();
        cleanup.Run(Waymarks.Despawn);
        cleanup.Run(Party.Despawn);
        cleanup.ThrowIfFailed();
    }

    public void Dispose()
    {
        var cleanup = new CleanupSteps();
        ClearRunObjects(cleanup, interactive: false);
        cleanup.Run(Waymarks.Despawn);
        cleanup.Run(Party.RetireAndDespawn);
        cleanup.ThrowIfFailed();
    }
}
