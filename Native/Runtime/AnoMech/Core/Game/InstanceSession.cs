using System.Linq;
using System.Numerics;
using AnoMech.Core.Map;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.Game;

// One stay in a client-side zone, from the load out of the inn to Leave. Outlives the scenario
// runs played inside it: what it sets up (zone, origin, job-gauge snapshot, spawn wall) a restart
// must not redo.
public sealed class InstanceSession
{
    private const float EntranceBarrierOpenTime = 2f;
    private const uint DirectorEObjModCategory = 0x6A;
    private const uint EntranceBarrierOpenState = 7;

    private readonly SimWorld world;
    private readonly Vector3 playerSpawnLocal;
    internal Vector3 PlayerSpawnLocal => playerSpawnLocal;
    private IEventObjectProxy? entranceBarrier;
    private float entranceBarrierOpenIn = -1f;
    private bool phaseApplied;
    private bool playerPlaced;
    private SimEnemy? entranceEnemy;
    internal SimEnemy? EntranceEnemy => entranceEnemy;
    internal bool ExpectsPlayerJob { get; set; }

    public IZone Zone { get; }

    // Also who entered the stay: a run from another mode is refused rather than played in it.
    public SessionMode Mode { get; }

    // False once the native zone went away without a Leave.
    public bool IsLoaded => Natives.Zone.IsActive;

    private InstanceSession(SimWorld world, IZone zone, Vector3 playerSpawnLocal, SessionMode mode)
    {
        this.world = world;
        this.playerSpawnLocal = playerSpawnLocal;
        Zone = zone;
        Mode = mode;
    }

    // I wish we could just return Either<string refusal, InstanceSession>
    public static InstanceSession? Enter(SimWorld world, IZone zone, SessionMode mode, out string? refusal)
    {
        // Hard gate: scenarios only ever run from an inn, and only from a state the server isn't
        // about to act on. Everything downstream (CharacterManager registration, zone load, doppel
        // spawn) assumes the inn; a deferred call may land in a state the click didn't see, and
        // ZoneControl.Enter asks once more before the firewall goes up.
        refusal = Natives.Zone.StartBlockedReason(out _)
                  ?? (Natives.BattleCharas.LocalPlayer.Exists ? null : "no local player");
        if (refusal is not null) return null;
        
        var init = zone.DutyInitData;
        if (!Natives.Zone.IsActive)
        {
            AddRsData(init);
            if (!Natives.Zone.Enter(zone.TerritoryId, init.EntranceBarrier.Position, zone.AppliesDutySync))
            {
                refusal = "the zone was not entered (see the log)";
                return null;
            }
        }
        else if (!Natives.Zone.IsReady(zone.TerritoryId))
        {
            refusal = "a different or unfinished native zone is already active";
            return null;
        }
        return new InstanceSession(world, zone, init.EntranceBarrier.Position - zone.Origin, mode);
    }

    internal bool IsInitialized { get; private set; }
    private bool actionsStarted;

    internal bool TryFinishEntry()
    {
        if (!Natives.Zone.IsReadyForEntry(Zone.TerritoryId, Zone.DutyInitData.MapEffectSnapshot.Count > 0)
            || !Natives.BattleCharas.LocalPlayer.Exists) return false;
        actionsStarted = true;
        Natives.UserActions.OnSessionStart();
        world.Map.Enter(Zone.TerritoryId);
        world.ScenarioOrigin = Zone.Origin;
        OpenEntranceBarrier(Zone.DutyInitData.EntranceBarrier);
        ShowEntranceEnemy();
        IsInitialized = true;
        return true;
    }

    internal void ShowEntranceEnemy()
    {
        if (Mode == SessionMode.Local && entranceEnemy == null && Zone.EntranceEnemy is { } config)
        {
            if (Zone.EntrancePhase is { } phase)
            {
                ApplyPhase(phase);
                if (!IsInitialized) Natives.Zone.InitializeArenaView(Zone.Origin);
            }
            entranceEnemy = world.SpawnEnemy(config) ?? throw new System.InvalidOperationException($"Could not place the entrance enemy in {Zone.Name}.");
            entranceEnemy.PrepareOpening();
        }
    }

    internal void HandOffEntranceEnemy(IScenario scenario)
    {
        if (entranceEnemy is not { } enemy) return;
        if (!scenario.AcceptEntranceEnemy(enemy)) enemy.Despawn();
        entranceEnemy = null;
    }

    private static void AddRsData(DutyInitData data)
    {
        foreach (var record in data.Rsv) Natives.Rsv.Add(record);
        foreach (var record in data.Rsf) Natives.Rsf.Add(record);
    }

    // Each run's phase. The first one gets retail's zone-in treatment (settled weather, zone-in
    // snapshot header), every later one the wipe-reset one.
    public void ApplyPhase(IPhase phase)
    {
        var zoneIn = !phaseApplied;
        phaseApplied = true;
        world.Map.SetPhaseWeather(phase.Weather, zoneIn);
        if (Zone.DutyInitData.MapEffectSnapshot.Count > 0)
            world.Map.SetEffectSnapshot(ArenaMapEffects(phase), zoneIn);
    }

    // Entering the zone always starts at spawn; later runs only recenter a player standing outside
    // the arena ring.
    public void PlacePlayer()
    {
        if (playerPlaced)
        {
            ReturnPlayerIfOutsideArena();
            return;
        }
        playerPlaced = true;
        TeleportPlayerToSpawn();
    }

    // No-op when the run enforces no boundary, so it must run before the run's teardown drops it.
    // Reads the live game-object position: a SimPlayer created this frame hasn't ticked yet.
    public void ReturnPlayerIfOutsideArena()
    {
        var lp = Natives.BattleCharas.LocalPlayer;
        if (!lp.Exists) return;
        if (!world.IsOutsideArena(world.Coordinates.ToLocal(lp.Position))) return;
        TeleportPlayerToSpawn();
    }

    // Waiting at a chosen checkpoint must also reposition a player who died inside
    // the arena. Do not leave Fatebreaker in a later Eden practice arena.
    internal void PrepareOpening(IPhase phase)
    {
        if (Zone.EntrancePhase == phase) ShowEntranceEnemy();
        else
        {
            entranceEnemy?.Despawn();
            entranceEnemy = null;
        }
        ApplyPhase(phase);
        phase.PrepareArena(world);
        playerPlaced = true;
        TeleportPlayerToSpawn();
        if (Zone.FaceArenaOnFirstStart) Natives.Zone.InitializeArenaView(Zone.Origin);
    }

    private void TeleportPlayerToSpawn() => world.Party.Player?.SetPosition(playerSpawnLocal);

    // True when the player was below FallFloor and has been put back at the centre, with
    // retail's answer to the client's own fall report. Caught early on purpose: moving a corpse back
    // after a long fall (2.45s in) left the client unable to fall or act again. Retail's own
    // placement (ActorSetPos type 25 or 5) starts a client load, and with it the zone guard's trip
    // and a desync with the real server ("too far" after leaving).
    public bool CatchFall()
    {
        if (fallCloseIn >= 0f) return false;
        var lp = Natives.BattleCharas.LocalPlayer;
        if (!lp.Exists || world.Coordinates.ToLocal(lp.Position).Y >= FallFloor) return false;
        playerControl.FellOutOfArena();
        lp.SetPos(world.Coordinates.ToGlobal(Vector3.Zero), lp.Rotation);
        fallCloseIn = FallCloseDelay;
        return true;
    }

    // Scenario-local Y below which the player has fallen off the arena. The whole stay puts them
    // straight back at the centre, and a running scenario also kills them.
    private const float FallFloor = -5f;
    private const float FallCloseDelay = 2f;
    // Below the platform but not yet caught: the client has (or is about to have) reported the fall.
    private const float FallingBelow = -0.5f;
    private float fallCloseIn = -1f;
    private readonly ActorControl playerControl = new(() => Natives.BattleCharas.LocalPlayer);

    public void Tick(float deltaSeconds)
    {
        if (fallCloseIn >= 0f && (fallCloseIn -= deltaSeconds) < 0f) CloseFall();
        if (entranceBarrierOpenIn < 0 || (entranceBarrierOpenIn -= deltaSeconds) >= 0) return;
        entranceBarrier?.ActorControl(DirectorEObjModCategory, EntranceBarrierOpenState);
    }

    // Back to the inn.
    public void Exit()
    {
        var cleanup = new CleanupSteps();
        if (IsInitialized) cleanup.Run(world.DespawnParty);
        EndSession(cleanup);
        cleanup.Run(() => Natives.Zone.Revert());
        cleanup.Run(world.Map.Unload);
        world.ScenarioOrigin = default;
        cleanup.ThrowIfFailed();
    }

    // Plugin unload has no further frames for the normal zone transition.
    public void Dispose()
    {
        var cleanup = new CleanupSteps();
        EndSession(cleanup);
        cleanup.ThrowIfFailed();
    }

    private void EndSession(CleanupSteps cleanup)
    {
        cleanup.Run(() => entranceEnemy?.Despawn());
        entranceEnemy = null;
        if (IsInitialized) cleanup.Run(SettleFall);
        IsInitialized = false;
        if (actionsStarted)
        {
            actionsStarted = false;
            cleanup.Run(() => Natives.UserActions.OnSessionEnd());
        }
        cleanup.Run(() => entranceBarrier?.Despawn());
        entranceBarrier = null;
        entranceBarrierOpenIn = -1f;
    }

    private void CloseFall()
    {
        playerControl.FallRecovered();
        Natives.PlayerConditions.EndClientLoad();
        fallCloseIn = -1f;
    }

    // Leaving mid-fall: the client would carry the fall into the inn, still falling (the inn restore
    // only moves the character) and with its fall report unanswered (no falling, "too far" at every
    // interaction until a real zone change). Judged by height, not by the report itself: its
    // outbound opcode moves every patch and nothing keeps it current.
    private void SettleFall()
    {
        var lp = Natives.BattleCharas.LocalPlayer;
        var falling = lp.Exists && world.Coordinates.ToLocal(lp.Position).Y < FallingBelow;
        if (falling)
        {
            if (fallCloseIn < 0f) playerControl.FellOutOfArena();
            lp.SetPos(world.Coordinates.ToGlobal(Vector3.Zero), lp.Rotation);
        }
        if (falling || fallCloseIn >= 0f) CloseFall();
    }

    // As retail's zone-in spawn: LayoutId binds the EObj to its layout placement, GimmickId to the
    // wall SharedGroup. Retail sends the open state at commence, seconds after zone-in; here it
    // only has to come after the SharedGroup attaches (~1s after the spawn). Lives outside
    // SimWorld so a run's teardown doesn't despawn it.
    private void OpenEntranceBarrier(EntranceBarrier entrance)
    {
        var config = new EventObjectSpawnConfig
        {
            EObjId = entrance.EObjId,
            LayoutId = entrance.EObjLayoutId,
            GimmickId = entrance.WallLayoutId,
            TargetableStatus = 5,
        };
        entranceBarrier = Natives.EventObjects.Spawn(config, new Placement(entrance.Position, entrance.Rotation));
        entranceBarrierOpenIn = EntranceBarrierOpenTime;
    }

    internal static ushort[] ArenaMapEffects(IPhase phase)
    {
        var states = phase.Zone.DutyInitData.MapEffectSnapshot.ToArray();
        foreach (var (slot, state) in phase.ArenaMapEffectOverrides)
            states[slot] = state;
        return states;
    }
}
