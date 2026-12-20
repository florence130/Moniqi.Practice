using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P1PureOfHeart.DragonsongP1PureOfHeartState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P1PureOfHeart;

// Both Haurchefant intermissions (template method): Planar Prison pulls the party in, Ser Charibert casts Pure of
// Heart while four waves of Brightwing hit the two players nearest him, each dropping a Skyblind
// puddle where the debuff runs out. Times are cactbot's phase 1.5; the second (P4.5) runs on the same clock in the
// FFLogs kills (Planar Prison 17.63s into the phase = 3.6s here) and stages its own extras. The prison is the
// same in both (FFLogs P4.5 18.08s = 4.05s here): Ser Grinnaux at its centre stuns and tethers everyone in
// (Planar Imprisonment), the prison's circle (EObj 0x1EB681) rises, and its wall pulses every 0.356s from
// 5.56s until the release, killing whoever stands outside. The attract parameters remain unverified.
public abstract class DragonsongPureOfHeartScenarioBase : IScenario
{
    public abstract string Name { get; }
    public abstract IPhase Phase { get; }
    public bool SupportsSolo => true;
    public virtual bool CanComplete => true;
    public virtual void OnActionReleased(ActionReleased release) { }
    public virtual void OnDamageApplied(DamageApplied damage) { }
    public virtual IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP1PureOfHeartMoguAi()];

    // UNVERIFIED retail speed/distance: native AttractCustom1, bounded to the arena and a 2y stop.
    private static readonly EnemyAction ImprisonAction = Actions.PlanarPrison with
    {
        Effects = [EnemyActionEffects.Damage(), EnemyActionEffects.Attract(70, 50, 2)],
    };
    private const float SkyblindCastSeconds = 2.5f;

    protected SimWorld world = null!;
    private DragonsongP1PureOfHeartState state = null!;
    protected SimEnemy? charibert;
    protected readonly DragonsongHelpers helpers = new();
    protected SimEnemy? grinnaux;
    private SimEnemy? prisonWall;
    private SimEventObject? circle;
    private readonly List<SimStatus> prisonStatuses = [];
    private readonly List<SimTether> prisonTethers = [];
    private bool prisonUp;
    private readonly HashSet<SimCharacter> escaped = [];

    private const uint PrisonCircleEObjId = 0x1EB681;
    private const ushort PrisonTetherId = 53;
    private const ushort PrisonStun = 149;
    private const ushort PlanarImprisonment = 2662;
    private const float PrisonPulseInterval = .356f;
    private static readonly EnemyAction PrisonWallPulse = Actions.PlanarPrisonWall with
    {
        Area = new() { CastTypeOverride = CastType.Donut, Size = PrisonRadius, Range = 100f },
    };

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        state = new DragonsongP1PureOfHeartState(DragonsongTargets.For(world).BaitPairs(Phase == DragonsongZone.Rescue ? "p45.wing" : "p15.wing"));
        prisonUp = false;
        escaped.Clear();
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<DragonsongP1PureOfHeartState>)AiStrats[idx]).Run(state, world);

        prisonStatuses.Clear();
        prisonTethers.Clear();
        world.Events.Add(0f, SpawnActors);
        world.Events.Add(1.34f, () => grinnaux = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerGrinnaux, NameId: BNpcNameId.SerGrinnaux,
            Level: Level, Targetable: false, EnemyList: EnemyListMode.Never, Engaged: false, Placement: new(PrisonCenter, MathF.PI / 2))));
        world.Events.Add(1.34f, () => world.Voice(grinnaux, VoiceLineId.GrinnauxPrison));
        world.Events.Add(5.58f, () => world.Voice(charibert, VoiceLineId.CharibertPrison));
        world.Events.Add(PrisonAt, Imprison);
        world.Events.Add(3.88f, () => circle = world.SpawnEventObject(new EventObjectSpawnConfig
        {
            EObjId = PrisonCircleEObjId, Placement = new Placement(PrisonCenter, MathF.PI / 2),
        }));
        world.Events.Add(3.97f, Bind);
        for (var at = 5.563f; at < ReleaseAt; at += PrisonPulseInterval)
            world.Events.Add(at, () => prisonWall?.Cast(PrisonWallPulse));
        world.Events.Add(6.54f, () => circle?.EObjSetState(1, 0));
        world.Events.Add(38.9f, () => circle?.EObjSetState(0, 0));
        world.Events.Add(39.4f, () => { circle?.Despawn(); circle = null; });
        world.Events.Add(PrisonAt + 1.9f, () => prisonUp = true);
        world.Events.Add(4.0f, RevealCharibert);
        world.Events.Add(PureOfHeartCastAt, () => charibert?.Cast(PureOfHeartAction));
        for (var wave = 0; wave < BrightwingWaves; wave++)
            world.Events.Add(WingAt(wave), Brightwing);
        world.Events.Add(ReleaseAt, () => { prisonUp = false; ReleasePrison(); });
        world.Events.Add(41.6f, () => grinnaux?.FadeOut());
        world.Events.Add(41.6f, () => charibert?.SetTargetable(false));
        // Holds the run open until the last Skyblind puddle (34.5 + 7.9s) has gone off.
        world.Events.Add(43.5f, () => { });
        Stage();
    }

    private void SpawnActors()
    {
        charibert = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerCharibert, NameId: BNpcNameId.SerCharibert, Level: Level,
            Targetable: false, Visibility: CharibertVisibility, Placement: new Placement(Charibert, MathF.PI)));
        // Two cones and two puddles a wave, overlapping by at most one wave.
        helpers.Spawn(world, 8);
        prisonWall = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Helper, Level: Level, EnemyList: EnemyListMode.Never,
            Visibility: SpawnVisibility.InvisibleHelper, Placement: new(PrisonCenter, MathF.PI / 2)));
    }

    // Ser Grinnaux's hold: a tether, a moment's stun and Planar Imprisonment on everyone.
    private void Bind()
    {
        if (grinnaux is not { } captor) return;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (!member.IsAlive()) continue;
            prisonTethers.Add(world.Tether(captor, member, PrisonTetherId, duration: 2f));
            member.AddStatus(PrisonStun, 1f, sourceObject: captor.GameObjectId);
            if (member.AddStatus(PlanarImprisonment, 0, sourceObject: captor.GameObjectId) is { } token) prisonStatuses.Add(token);
        }
    }

    private void ReleasePrison()
    {
        foreach (var token in prisonStatuses) token.Despawn();
        foreach (var tether in prisonTethers) tether.Despawn();
        prisonStatuses.Clear();
        prisonTethers.Clear();
    }

    private void Imprison()
    {
        PrisonCaster()?.Cast(ImprisonAction);
    }

    private void Brightwing()
    {
        if (charibert is null) return;
        foreach (var bait in world.Party.ActiveMembers().Where(m => m.IsAlive())
                     .OrderBy(m => Vector3.DistanceSquared(DragonsongHelpers.Flat(m.Position), Charibert)).Take(2).ToList())
        {
            var toward = bait.Position - Charibert;
            helpers.At(Charibert, MathF.Atan2(toward.X, toward.Z))?.Cast(BrightwingAction, bait);
        }
    }

    // The puddle drops where Skyblind ran out on its holder.
    public void OnStatusLost(StatusLost lost)
    {
        if (lost.StatusId != StatusId.Skyblind || lost.Reason != StatusLossReason.Expired || !lost.Holder.IsAlive()) return;
        helpers.At(DragonsongHelpers.Flat(lost.Holder.Position))?.Cast(SkyblindAction);
    }

    public virtual void Tick(float delta, float elapsed)
    {
        if (!prisonUp || !ContinuousPrisonBoundary) return;
        foreach (var member in world.Party.ActiveMembers())
            if (member.IsAlive() && !escaped.Contains(member)
                && Vector3.Distance(DragonsongHelpers.Flat(member.Position), PrisonCenter) > PrisonRadius)
            {
                escaped.Add(member);
                helpers.At(PrisonCenter)?.Cast(Actions.PlanarPrisonWall, member);
            }
    }

    // Hook for what one intermission adds to the shared timeline.
    protected virtual void Stage() { }
    // The wall pulses do the killing; a subclass may also kill the moment someone steps out.
    protected virtual bool ContinuousPrisonBoundary => false;
    // P1 supplies its measured timings/presentation without changing P4.5's contract.
    protected virtual float WingAt(int wave) => BrightwingAt(wave);
    protected virtual EnemyAction PureOfHeartAction => Actions.PureOfHeart;
    protected virtual EnemyAction BrightwingAction => Actions.Brightwing;
    protected virtual EnemyAction SkyblindAction => Actions.Skyblind;
    protected virtual SimEnemy? PrisonCaster() => grinnaux;
    protected virtual SpawnVisibility CharibertVisibility => SpawnVisibility.Visible;
    protected virtual void RevealCharibert() => charibert?.SetTargetable(true);

    public virtual void OnRunEnd(SimWorld world)
    {
        ReleasePrison();
        if (circle is { IsActive: true }) { circle.EObjSetState(0, 0); circle.Despawn(); }
        grinnaux?.Despawn();
        prisonWall?.Despawn();
        circle = null;
        grinnaux = prisonWall = null;
        helpers.Clear();
    }
}
