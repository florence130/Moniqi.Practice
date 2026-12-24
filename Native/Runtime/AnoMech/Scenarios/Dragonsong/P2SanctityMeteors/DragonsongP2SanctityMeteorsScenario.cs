using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Core.EnemyActions.Severity;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2SanctityMeteors.DragonsongP2SanctityMeteorsState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;

// Sanctity of the Ward's meteor half on the FFLogs timeline (see the state). UNVERIFIED: the knights
// casting it are not shown (invisible helpers cast from the spots the logs give), and the void zones'
// end time.
public sealed class DragonsongP2SanctityMeteorsScenario : IScenario
{
    public string Name => "Sanctity of the Ward II";
    public IPhase Phase => DragonsongZone.Thordan;
    public float BgmSecondsAtStart => 120.03f;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP2SanctityMeteorsMoguAi()];

    private const float VoidzoneRadius = 7f;
    private const float TowerSize = 3f;
    private const float CometLink = 5f;

    // Standing in a lingering fire or ice zone.
    private static readonly EnemyAction FireZone = new(ActionId.HeavensStakeAoe)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood in a Heavens' Stake fire zone",
    };
    private static readonly EnemyAction IceZone = new(ActionId.HiemalStormAoe)
    {
        Area = new() { CastTypeOverride = CastType.SingleTarget },
        Effects = [Damage(Lethal)],
        DeathExplanation = "stood in a Hiemal Storm ice zone",
    };
    private static readonly EnemyAction EmptyTower = new(ActionId.EternalConviction)
    {
        Effects = [Damage(Lethal)],
        DeathExplanation = "a Conviction tower was left empty",
    };

    private SimWorld world = null!;
    private DragonsongP2SanctityMeteorsState state = null!;
    private readonly DragonsongHelpers helpers = new();
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly DragonsongGroundEffects zoneEffects = new();
    private readonly List<Vector3> fire = [];
    private readonly List<Vector3> ice = [];
    private readonly List<CircleObstacle> obstacles = [];
    private readonly List<Vector3> comets = [];
    private readonly Dictionary<(int Drop, PartyRole Role), SimEnemy> cometActors = [];
    private readonly HashSet<SimCharacter> burnt = [];
    private bool zonesUp;
    private DragonsongP2SanctityMeteorsMoguAi? selectedStrategy;

    public static IEnumerable<Vector3> FirstTowerSpots(DragonsongP2SanctityMeteorsState s)
        => s.OuterTowers.Select(b => Bearing(b, OuterTower)).Concat(s.InnerTowers.Select(b => Bearing(b, InnerTower)));
    public static IEnumerable<Vector3> LastTowerSpots() => Enumerable.Range(0, 8).Select(i => Bearing(i * 45f, OuterTower));

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        state = new DragonsongP2SanctityMeteorsState(world.Rng, DragonsongTargets.For(world));
        fire.Clear(); ice.Clear(); comets.Clear(); burnt.Clear(); zonesUp = false;
        ClearComets();
        zoneEffects.Clear();
        selectedStrategy?.End();
        selectedStrategy = selectedAi is 0 ? new DragonsongP2SanctityMeteorsMoguAi() : null;
        selectedStrategy?.Run(state, world);

        // Continuous Sanctity already owns Thordan. A direct meteor entry hands
        // the selected life to the same phase registry for Ultimate End.
        if (world.HasStagedEnemy(BNpcBaseId.KingThordan))
            DragonsongPhaseActors.Spawn(world, new(BNpcBaseId.KingThordan, BNpcNameId.KingThordan, Level,
                Targetable: true, Placement: new(Vector3.Zero, MathF.PI)));
        world.Events.Add(0f, () => helpers.Spawn(world, 24));
        world.Events.Add(0f, PrepareComets);
        // The knights casting it all, as logged (P2 log time = this block + 120.03s).
        stage.CastsItself(BNpcBaseId.SerGrinnaux, ActionId.FaithUnmoving)
            .Play(world, DragonsongChoreography.P2, offset: 120.03f, from: 121f, to: 150f, layouts: DragonsongChoreography.P2Layouts);
        DragonsongFight.Clock(world, 120.03f);
        world.Events.Add(PreyAt, MarkPrey);
        world.Events.Add(FirstTowersAt - 12f, () => { foreach (var at in FirstTowerSpots(state)) helpers.At(at)?.Cast(Actions.ConvictionMeteorAoe); });
        world.Events.Add(StakeAt - 7.5f, Stake);
        world.Events.Add(StormAt, Storms);
        world.Events.Add(FirstTowersAt, () => ReserveUltimateEndSoil(world));
        world.Events.Add(FirstTowersAt + 0.05f, () => SoakCheck(FirstTowerSpots(state)));
        for (var drop = 0; drop < CometDrops; drop++)
        {
            var d = drop;
            world.Events.Add(CometAt(d) - CometPlaceLead, () => Comets(d));
        }
        world.Events.Add(LastTowersAt - 11f, () => { foreach (var at in LastTowerSpots()) helpers.At(at)?.Cast(Actions.ConvictionFinalAoe); });
        world.Events.Add(KnockbackAt - 4f, () => stage.Actor(BNpcBaseId.SerGrinnaux)?.Cast(Actions.FaithUnmoving));
        world.Events.Add(VoidzonesEndAt, () => { zonesUp = false; ClearObstacles(); zoneEffects.Clear(); });
        world.Events.Add(LastTowersAt + 0.05f, () =>
        {
            if (SoakCheck(LastTowerSpots()) && !zonesUp && DragonsongFight.Of(world) is
                { SourceOwnsActions: true, SourceOwnsP1Support: true, Progression.IsCurrent: true })
                selectedStrategy?.FinishFinalTowers();
        });
    }

    internal static void ReserveUltimateEndSoil(SimWorld world)
    {
        // Protect the last stack of the meteor refill until the next block takes over the reservation.
        if (DragonsongFight.Of(world) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true, Progression.IsCurrent: true } &&
            DragonsongFight.AutomaticPartyMember(world, PartyRole.ShieldHealer) is SimPartyNpc { ClassJob: 28 })
            DragonsongFight.ReserveSoil(world, LastTowersAt - FirstTowersAt + 3f);
    }

    private void MarkPrey()
    {
        foreach (var role in state.Prey)
            if (world.Party.Get(role) is { } member && member.IsAlive())
            {
                member.AttachLockonVfx(LockonId.Prey, "陨石");
                member.AddStatus(StatusId.Prey, 23f);
            }
    }

    private void Stake()
    {
        for (var i = 0; i < 4; i++)
        {
            var at = Bearing(45f + i * 90f, StakeRadius);
            fire.Add(at);
            helpers.At(at)?.Cast(Actions.HeavensStakeAoe);
        }
        helpers.At(Vector3.Zero)?.Cast(Actions.HeavensStakeDonut);
    }

    private void Storms()
    {
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive() && m is ISimPartyMember p && state.StormTarget(p.Role)))
        {
            var at = DragonsongHelpers.Flat(member.Position);
            ice.Add(at);
            helpers.At(at)?.Cast(Actions.HiemalStormAoe, member);
        }
        // UNVERIFIED delay: the logs show every pair walking off its storm spot, so the zones form after.
        foreach (var at in fire) zoneEffects.Add(world, DragonsongConstants.EObjId.Fire, at, 1.6f);
        foreach (var at in ice) zoneEffects.Add(world, DragonsongConstants.EObjId.Ice, at, 1.6f);
        foreach (var at in fire.Concat(ice))
            obstacles.Add(world.Obstacles.Add(new CircleObstacle(new Vector2(at.X, at.Z), VoidzoneRadius + .15f)));
        world.Events.Add(1.6f, () => zonesUp = true);
    }

    private bool SoakCheck(IEnumerable<Vector3> towers)
    {
        var alive = world.Party.ActiveMembers().Where(m => m.IsAlive()).ToList();
        if (towers.All(t => alive.Any(m => Vector3.Distance(DragonsongHelpers.Flat(m.Position), t) <= TowerSize))) return true;
        helpers.At(Vector3.Zero)?.Cast(EmptyTower);
        return false;
    }

    private void PrepareComets()
    {
        for (var drop = 0; drop < CometDrops; drop++)
            foreach (var role in state.Prey)
                if (world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.HolyComet, NameId: BNpcNameId.HolyComet,
                        Level: Level, EnemyList: EnemyListMode.Never, Engaged: false, Visibility: SpawnVisibility.HiddenUntilPopIn,
                        Placement: new Placement(new Vector3(0, -1000, 0), 0f))) is { } actor)
                    cometActors[(drop, role)] = actor;
    }

    private const float CometPlaceLead = .2f;

    // Models stream offstage before the drop. Only the live Prey holder fixes the impact position.
    private void Comets(int drop)
    {
        foreach (var role in state.Prey)
        {
            if (world.Party.Get(role) is not { } member || !member.IsAlive()) continue;
            if (!cometActors.TryGetValue((drop, role), out var actor) || actor is not { IsActive: true, Proxy.Exists: true })
            {
                world.Fail("Holy Comet's original actor is unavailable.");
                continue;
            }
            var at = DragonsongHelpers.Flat(member.Position);
            var linked = comets.Any(c => Vector3.Distance(c, at) < CometLink);
            comets.Add(at);
            actor.SetPosition(new Placement(at, 0f));
            // Cast once the model stands there: its fall (mon_sp003, the falling-meteor effect at 0.47s)
            // plays where the model is, and in the same tick it was still offstage (Codex, 2026-11-12: only
            // the landed comet showed).
            world.Events.Add(CometPlaceLead, () =>
            {
                if (actor is not { IsActive: true }) return;
                actor.Cast(Actions.HolyCometAoe, actor);
                actor.ActorControl.PopIn(0);
                if (linked) helpers.At(at)?.Cast(Actions.HolyImpact);
            });
        }
    }

    private void ClearObstacles()
    {
        foreach (var obstacle in obstacles) world.Obstacles.Remove(obstacle);
        obstacles.Clear();
    }

    private void ClearComets()
    {
        foreach (var actor in cometActors.Values) actor.Despawn();
        cometActors.Clear();
    }

    public void Tick(float delta, float elapsed)
    {
        selectedStrategy?.Tick(state, world, delta);
        if (!zonesUp) return;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (!member.IsAlive() || burnt.Contains(member)) continue;
            var p = DragonsongHelpers.Flat(member.Position);
            var zone = fire.Any(f => Vector3.Distance(p, f) < VoidzoneRadius) ? FireZone
                : ice.Any(i => Vector3.Distance(p, i) < VoidzoneRadius) ? IceZone : null;
            if (zone is null) continue;
            burnt.Add(member);
            helpers.At(p)?.Cast(zone, member);
        }
    }

    public void OnActionResolved(ActionResolved resolved) => selectedStrategy?.Observe(resolved);
    public void OnActionReleased(ActionReleased released) => selectedStrategy?.Observe(released);

    public void OnRunEnd(SimWorld world)
    {
        selectedStrategy?.End();
        selectedStrategy = null;
        zoneEffects.Clear();
        ClearObstacles();
        ClearComets();
        helpers.Clear();
        stage.Clear();
    }
}
