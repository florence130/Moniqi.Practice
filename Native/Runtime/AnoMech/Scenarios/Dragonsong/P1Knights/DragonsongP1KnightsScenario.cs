using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using Actions = AnoMech.Scenarios.Dragonsong.P1Knights.DragonsongP1Actions;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

// Independent mechanic rehearsal; the HP-gated transition belongs to a whole-duty controller.
public sealed partial class DragonsongP1KnightsScenario : IScenario
{
    public string Name => "Knights";
    public IPhase Phase => DragonsongZone.Knights;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP1KnightsMoguAi()];

    public void DrawSettings() => settingsWindow.Draw();
    public object SettingsOverrides => settingsWindow.Overrides;
    private readonly DragonsongP1KnightsSettingsWindow settingsWindow = new();

    private const int BladedanceHits = 6;
    private const float BladedanceInterval = 0.45f;
    private const float FirstChargeAt = 63.09f;
    private const float ChargeInterval = 1.07f;
    private static readonly float[] FlareCastAt = [64.47f, 64.79f, 65.14f, 65.59f, 65.90f, 66.26f, 66.66f, 66.97f, 67.72f, 68.04f, 68.39f];
    private const float TearRadius = 9f;
    // UNVERIFIED exact threshold. It is absolute, not extra length after attachment.
    private const float ChainBreakDistance = 32f;

    private SimWorld world = null!;
    private DragonsongP1KnightsState state = null!;
    private SimEnemy? adelphel, grinnaux, charibert;
    private SimTether? shieldBash;
    private SimCharacter? bashed;
    private readonly DragonsongHelpers helpers = new();
    private readonly List<SimEnemy> tears = [];
    private readonly Dictionary<SimEnemy, (ObstacleField Field, CircleObstacle Shape)> tearObstacles = [];
    private readonly HashSet<SimCharacter> tornApart = [];
    private readonly List<SimTether> chains = [];
    private readonly List<SimEnemy> spheres = [];

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        ResetProgression();
        mechanics = world.Events.CreateScope();
        StartAfterPreparation(selectedAi);
    }

    private void Schedule(SimWorld worldParam, int? selectedAi, bool actorsReady = false)
    {
        world = worldParam;
        DragonsongFight.Clock(world, 0f);
        state = new DragonsongP1KnightsState(world.Rng, settingsWindow.Overrides, DragonsongTargets.For(world));
        bashed = null;
        shieldBash = null;
        ClearTearObstacles();
        tears.Clear();
        tornApart.Clear();
        chains.Clear();
        spheres.Clear();
        if (selectedAi is { } idx && idx < AiStrats.Count)
            ((IScenarioAi<DragonsongP1KnightsState>)AiStrats[idx]).Run(state, world);

        if (!actorsReady) world.Events.Add(0f, SpawnActors);
        world.Events.Add(0f, () => world.Voice(grinnaux, VoiceLineId.GrinnauxPull));
        world.Events.Add(6.15f, () => world.YellBalloon(adelphel, NpcYellId.AdelphelOpening));
        world.Events.Add(18.27f, () => world.YellBalloon(adelphel, NpcYellId.AdelphelFollowup));
        world.Events.Add(25.4f, () => world.YellBalloon(grinnaux, NpcYellId.GrinnauxOpening));
        world.Events.Add(44.64f, () => world.Voice(grinnaux, VoiceLineId.GrinnauxFirstSlash));
        world.Events.Add(49.6f, () => world.Voice(grinnaux, VoiceLineId.GrinnauxSecondSlash));
        world.Events.Add(FirstChargeAt, () => world.YellBalloon(adelphel, NpcYellId.AdelphelCharge));
        world.Events.Add(76.82f, () => world.Voice(charibert, VoiceLineId.CharibertChains));
        world.Events.Add(85.88f, () => world.Voice(charibert, VoiceLineId.CharibertFlame));
        world.Events.Add(6.15f, () => adelphel?.Cast(Actions.HoliestOfHoly));

        // Empty Dimension + Holy Shield Bash + Holy Bladedance + Heavensblaze.
        world.Events.Add(18.27f, () => grinnaux?.Cast(Actions.EmptyDimension));
        world.Events.Add(18.27f, TetherShieldBash);
        world.Events.Add(23.31f, ShieldBash);
        world.Events.Add(23.31f, () => charibert?.Cast(Actions.Heavensblaze, world.Party.Get(state.HeavensblazeTarget)));
        world.Events.Add(24.02f, () =>
        {
            if (adelphel is { } knight) Helper(knight.Position, knight.Rotation)?.Cast(ActionId.HolyShieldBashVisual);
        });
        world.Events.Add(25.40f, () => adelphel?.Cast(ActionId.HolyBladedance, animationLock: 2.6f));
        for (var hit = 0; hit < BladedanceHits; hit++)
            world.Events.Add(26.35f + hit * BladedanceInterval, Bladedance);

        // Hyperdimensional Slash.
        world.Events.Add(36.5f, () => Teleport(grinnaux, Vector3.Zero));
        world.Events.Add(38.4f, () => Depart(adelphel));
        world.Events.Add(38.4f, () => Mark(state.FirstSlashMarked, LockonId.HyperdimensionalSlash));
        world.Events.Add(38.72f, () => grinnaux?.Cast(ActionId.HyperdimensionalSlash, animationLock: 1.1f));
        world.Events.Add(44.87f, () => Slash(state.FirstSlashMarked, state.FirstConeTarget));
        world.Events.Add(45.6f, () => Mark(state.SecondSlashMarked, LockonId.HyperdimensionalSlash));
        world.Events.Add(50.79f, () => grinnaux?.Cast(ActionId.HyperdimensionalSlashSecond, animationLock: 1.1f));
        world.Events.Add(51.95f, () => Slash(state.SecondSlashMarked, state.SecondConeTarget));

        // Shining Blade: Faith Unmoving knocks the party out, Ser Adelphel charges the walls.
        world.Events.Add(54.8f, AdelphelToTheWall);
        world.Events.Add(55.87f, () => grinnaux?.Cast(Actions.FaithUnmoving));
        world.Events.Add(56.94f, () => adelphel?.Cast(Actions.HoliestOfHoly));
        ScheduleShiningBlade();
        world.Events.Add(67.5f, () => Depart(adelphel));
        world.Events.Add(68.84f, Execution);
        world.Events.Add(70.8f, () =>
        {
            adelphel?.SetTargetable(true);
            adelphel?.SetTarget(world.Party.Get(DragonsongFight.P1ExecutionTank(world)), follow: true);
        });
        world.Events.Add(70.8f, CloseTears);

        Hallowing(72.09f);

        // Heavensflame.
        world.Events.Add(81.0f, MarkPlaystation);
        world.Events.Add(81.0f, () => charibert?.Cast(Actions.Heavensflame));
        world.Events.Add(82.02f, () => grinnaux?.Cast(Actions.FaithUnmoving));
        world.Events.Add(84.92f, LinkPlaystation);
        world.Events.Add(87.99f, ChainDamage);
        world.Events.Add(88.62f, Heavensflame);

        Hallowing(90.17f);

        world.Events.Add(98.19f, () => adelphel?.Cast(Actions.HoliestOfHoly));
        world.Events.Add(99.21f, () => grinnaux?.Cast(state.FullDimension ? Actions.FullDimension : Actions.EmptyDimension));

        Hallowing(109.24f);

        world.Events.Add(118.27f, () => adelphel?.Cast(Actions.HoliestOfHoly));
        ScheduleAutoAttacks();
        if (healthGated) world.Events.Add(124.4f, BeginSteel);
    }

    // UNVERIFIED placements: the knights side by side in the middle, Ser Charibert untargetable at
    // the north wall.
    private void SpawnActors()
    {
        SpawnKnights(true);
        FinishSpawn();
    }

    private void SpawnKnights(bool active)
    {
        adelphel = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerAdelphel, NameId: BNpcNameId.SerAdelphel, Level: Level,
            Targetable: active, Engaged: active, Placement: new Placement(new Vector3(-5, 0, 0), MathF.PI)));
        grinnaux = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerGrinnaux, NameId: BNpcNameId.SerGrinnaux, Level: Level,
            Targetable: active, Engaged: active, Placement: new Placement(new Vector3(5, 0, 0), MathF.PI)));
    }

    internal static void ActivateOpeningBoss(SimEnemy? actor)
    {
        if (actor == null) return;
        actor.WhenSpawned(() =>
        {
            actor.SetTargetable(true);
            actor.ActorControl.SetWeaponDrawn(true);
            actor.ActorControl.SetInCombat(true);
        });
    }

    private void FinishSpawn()
    {
        charibert = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerCharibert, NameId: BNpcNameId.SerCharibert, Level: Level,
            EnemyList: EnemyListMode.Never, Placement: new Placement(new Vector3(0, 0, -24), 0f)));
        adelphel?.SetTarget(world.Party.Get(DragonsongFight.P1ExecutionTank(world)), follow: false);
        grinnaux?.SetTarget(world.Party.Get(DragonsongFight.P1BashTank(world)), follow: false);
        // Heavensflame needs one per player plus one per chain end.
        helpers.Spawn(world, 16);
    }

    private SimEnemy? Helper(Vector3 at, float rotation = 0f) => helpers.At(at, rotation);

    private static void Depart(SimEnemy? knight)
    {
        if (knight is null) return;
        knight.StopMoving();
        knight.SetTargetable(false);
        knight.PlayActionTimeline(7737);
    }

    private void Bladedance()
    {
        if (adelphel is not { } knight || bashed is not { } target || !target.IsAlive()) return;
        Helper(knight.Position, knight.Placement().Face(target.Position).Rotation)?.Cast(Actions.HolyBladedanceHit);
    }

    private static readonly float[] AxeSwings = [4.01f, 7.04f, 10.07f, 13.10f, 16.13f, 24.20f, 27.23f, 30.25f, 33.28f, 36.31f, 61.94f, 64.96f, 67.99f, 71.02f, 74.05f, 77.08f, 80.11f, 89.20f, 92.22f, 95.25f, 98.28f, 106.35f, 109.37f, 112.40f, 115.43f, 118.49f, 121.53f];

    // Use the same scheduled swings as the encounter and the live cast bar of the original knight.
    internal bool TryForecastLateHoliest(out float remaining, out int pendingAxeSwings)
    {
        remaining = 0;
        pendingAxeSwings = 0;
        if (StartedAt is not { } start || world.Events.Elapsed - start < 115 || adelphel is not { IsActive: true } sword ||
            !sword.IsAlive() || sword.Casting.ActionId != ActionId.HoliestOfHoly || sword.Casting.ActionExecutionId == null ||
            sword.Proxy is not { Exists: true, IsCasting: true, CastActionId: ActionId.HoliestOfHoly } bar ||
            bar.EntityId != sword.EntityId) return false;
        remaining = bar.TotalCastTime - bar.CurrentCastTime;
        if (!float.IsFinite(remaining) || remaining <= 0) return false;
        if (grinnaux is { Targetable: true } axe && axe.IsAlive())
            pendingAxeSwings = CountAxeSwings(world.Events.Elapsed - start, remaining);
        return true;
    }

    internal bool LiveAxe => grinnaux is { Targetable: true } axe && axe.IsAlive();

    internal static int CountAxeSwings(float now, float remaining)
        => AxeSwings.Count(at => at > now && at <= now + remaining);

    internal float NextAxeImpactIn(float now)
    {
        if (!LiveAxe) return float.PositiveInfinity;
        foreach (var at in AxeSwings)
        {
            var remaining = at + Actions.GrinnauxAttack.Timing.DamageDelay - now;
            if (remaining > 0) return remaining;
        }
        return float.PositiveInfinity;
    }

    private void ScheduleAutoAttacks()
    {
        float[] sword = [4.01f, 11.05f, 14.08f, 30.43f, 33.46f, 36.49f, 78.06f, 81.09f, 84.12f, 88.17f, 96.14f, 103.18f, 106.21f, 115.21f];
        foreach (var at in sword)
            world.Events.Add(at, () => AutoAttack(adelphel, DragonsongFight.P1ExecutionTank(world), Actions.AdelphelAttack));
        foreach (var at in AxeSwings)
            world.Events.Add(at, () => AutoAttack(grinnaux, DragonsongFight.P1BashTank(world), Actions.GrinnauxAttack));
    }

    internal SimCharacter? Holder(SimEnemy knight)
    {
        if (StartedAt == null) return null;
        if (knight == adelphel) return world.Party.Get(DragonsongFight.P1ExecutionTank(world));
        if (knight == grinnaux) return world.Party.Get(DragonsongFight.P1BashTank(world));
        return null;
    }

    private void AutoAttack(SimEnemy? knight, PartyRole role, Core.EnemyActions.EnemyAction action)
    {
        if (knight is not { Targetable: true } || !knight.IsAlive() || knight.IsCasting || knight.AnimationLock
            || world.Party.Get(role) is not { } target || !target.IsAlive()) return;
        knight.SetTarget(target, follow: false);
        knight.SetRotation(knight.Placement().Face(target.Position).Rotation);
        knight.TryResolveAndReleaseNow(action, target);
    }

    private static void Teleport(SimEnemy? who, Vector3 to)
    {
        if (who is null) return;
        who.Cast(ActionId.GrinnauxTeleport, to, animationLock: 0.6f);
        who.SetPosition(new Placement(to, who.Rotation));
    }

    private IEnumerable<SimCharacter> Alive(IEnumerable<PartyRole> roles)
        => roles.Select(world.Party.Get).Where(m => m != null && m.IsAlive())!;

    private void Mark(IEnumerable<PartyRole> roles, uint lockon)
    {
        foreach (var member in Alive(roles)) member.AttachLockonVfx(lockon, "天穹超维斩，直线");
    }

    // The tether starts on a non-tank; standing in the beam between them and Ser Adelphel takes it.
    private void TetherShieldBash()
    {
        if (adelphel is null || world.Party.Get(state.ShieldBashFirstHolder) is not { } first) return;
        shieldBash = world.Tether(adelphel, End.Passable(first), TetherId.HolyShieldBash);
    }

    private void ShieldBash()
    {
        bashed = shieldBash?.B;
        shieldBash?.Despawn();
        shieldBash = null;
        if (adelphel is null || bashed is null || !bashed.IsAlive()) return;
        var target = bashed;
        adelphel.Cast(Actions.HolyShieldBash, target);
        // The charge ends at the target's side, still facing the way it went.
        var from = adelphel.Position;
        var to = target.Position;
        var heading = to - from;
        if (heading.LengthSquared() > 1e-4f)
            world.Events.Add(0.3f, () => adelphel?.SetPosition(new Placement(to - Vector3.Normalize(heading) * 2f, MathF.Atan2(heading.X, heading.Z))));
    }

    private void Slash(IReadOnlyList<PartyRole> marked, PartyRole coneTarget)
    {
        var lasers = Alive(marked).ToList();
        foreach (var target in lasers)
        {
            var direction = Flat(target.Position);
            if (direction.LengthSquared() < 1e-4f) direction = new Vector3(0, 0, -1);
            Helper(Vector3.Zero, MathF.Atan2(direction.X, direction.Z))?.Cast(Actions.HyperdimensionalSlashLaser);
            OpenTear(SquareWall(direction));
        }
        if (world.Party.Get(coneTarget) is { } unmarked && unmarked.IsAlive())
            Helper(Vector3.Zero, MathF.Atan2(unmarked.Position.X, unmarked.Position.Z))?.Cast(Actions.HyperdimensionalSlashCone);
        if (TearsTooClose()) tears.FirstOrDefault()?.Cast(Actions.DimensionalPurgation);
    }

    private void OpenTear(Vector3 at)
    {
        if (world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.AetherialTear, NameId: BNpcNameId.AetherialTear, Level: Level,
                EnemyList: EnemyListMode.Never, Engaged: false, Placement: new Placement(at, 0f))) is { } tear)
        {
            tears.Add(tear);
            SynchronizeTearObstacles();
        }
    }

    private void SynchronizeTearObstacles()
    {
        var selected = DragonsongFight.Of(world) is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true };
        foreach (var tear in tears)
        {
            if (!selected || !tear.IsActive || !tear.IsAlive())
            {
                if (tearObstacles.Remove(tear, out var retired)) retired.Field.Remove(retired.Shape);
                continue;
            }
            var center = new Vector2(tear.Position.X, tear.Position.Z);
            if (tearObstacles.TryGetValue(tear, out var current)) current.Shape.Center = center;
            else tearObstacles.Add(tear, (world.Obstacles, world.Obstacles.Add(new CircleObstacle(center, TearRadius))));
        }
    }

    private void ClearTearObstacles()
    {
        // Remove our exact shapes even if the source selection or world has changed.
        foreach (var owned in tearObstacles.Values) owned.Field.Remove(owned.Shape);
        tearObstacles.Clear();
    }

    private bool TearsTooClose()
    {
        for (var i = 0; i < tears.Count; i++)
            for (var j = i + 1; j < tears.Count; j++)
                if (Vector3.Distance(Flat(tears[i].Position), Flat(tears[j].Position)) < TearRadius) return true;
        return false;
    }

    private void CloseTears()
    {
        ClearTearObstacles();
        foreach (var tear in tears) tear.Despawn();
        tears.Clear();
    }

    private void AdelphelToTheWall()
    {
        if (adelphel is null) return;
        var wall = SquareWall(Bearing(state.AdelphelBearing, 1));
        adelphel.SetPosition(new Placement(wall, MathF.Atan2(-wall.X, -wall.Z)));
        adelphel.PlayActionTimeline(7747);
        adelphel.SetTargetable(true);
        state.AdelphelAtWall = adelphel.IsAlive() && adelphel.Targetable;
    }

    // Charges Adelphel -> first end -> its opposite -> Adelphel's opposite -> Adelphel; a sphere
    // between each pair of walls bursts in order behind him (BossMod ShiningBladeFlares).
    private void ScheduleShiningBlade()
    {
        var a = SquareWall(Bearing(state.AdelphelBearing, 1));
        var b = SquareWall(Bearing(state.FirstChargeBearing, 1));
        Vector3[] path = [a, b, -b, -a, a];
        for (var i = 0; i < path.Length - 1; i++)
        {
            var from = path[i];
            var to = path[i + 1];
            world.Events.Add(FirstChargeAt + i * ChargeInterval, () =>
            {
                if (adelphel is null) return;
                adelphel.SetPosition(new Placement(from, MathF.Atan2(to.X - from.X, to.Z - from.Z)));
                adelphel.Cast(Actions.ShiningBlade, to);
                world.Events.Add(0.6f, () => adelphel?.SetPosition(new Placement(to, adelphel.Rotation)));
            });
        }
        const float frac = 7.5f / SquareHalfSize;
        Vector3[] flares = [a, (a + b) / 2, b, b * frac, -b * frac, -b, (-b - a) / 2, -a, -a * frac, a * frac, a];
        for (var i = 0; i < flares.Length; i++)
        {
            var at = flares[i];
            var castAt = FlareCastAt[i];
            world.Events.Add(castAt - 1f, () =>
            {
                var sphere = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Brightsphere, NameId: BNpcNameId.Brightsphere,
                    Level: Level, EnemyList: EnemyListMode.Never, Engaged: false, Placement: new Placement(at, 0f)));
                if (sphere is null) return;
                spheres.Add(sphere);
                world.Events.Add(1f, () => sphere.Cast(Actions.BrightFlare));
                world.Events.Add(2.7f, () => { sphere.Despawn(); spheres.Remove(sphere); });
            });
        }
    }

    private void Execution()
    {
        if (adelphel is null || world.Party.Get(DragonsongFight.P1ExecutionTank(world)) is not { } tank || !tank.IsAlive()) return;
        adelphel.SetPosition(new Placement(tank.Position, adelphel.Rotation));
        adelphel.PlayActionTimeline(7747);
        adelphel.Cast(Actions.Execution, tank.Position);
    }

    private void Hallowing(float at)
    {
        world.Events.Add(at, () => adelphel?.Cast(Actions.HoliestHallowing, grinnaux));
    }

    public void OnPlayerAction(PlayerAction action)
    {
        if (action.Step == PlayerActionStep.Resolved && action.ActionId is 7538 or 7551
            && adelphel is { IsCasting: true } && adelphel.Casting.ActionId == ActionId.HoliestHallowing
            && action.TargetId == adelphel.GameObjectId.Id)
            adelphel.CancelCast(CastCancelReason.Interrupted);
    }

    private static readonly Dictionary<PlaystationShape, uint> PlaystationLockons = new()
    {
        [PlaystationShape.Circle] = LockonId.HeavensflameCircle,
        [PlaystationShape.Triangle] = LockonId.HeavensflameTriangle,
        [PlaystationShape.Square] = LockonId.HeavensflameSquare,
        [PlaystationShape.Cross] = LockonId.HeavensflameCross,
    };

    private void MarkPlaystation()
    {
        foreach (var entry in state.Playstation)
            world.Party.Get(entry.Key)?.AttachLockonVfx(PlaystationLockons[entry.Value], entry.Value switch { PlaystationShape.Circle => "圆圈", PlaystationShape.Triangle => "三角", PlaystationShape.Square => "方块", _ => "叉号" });
    }

    private void LinkPlaystation()
    {
        foreach (var shape in Enum.GetValues<PlaystationShape>())
        {
            var pair = Alive(state.Playstation.Where(p => p.Value == shape).Select(p => p.Key)).ToList();
            if (pair.Count == 2)
            {
                chains.Add(world.Tether(pair[0], pair[1], TetherId.HolyChain, duration: 15f, debuffStatusId: Actions.BurningChains)
                    .BreaksWhen(t => t.StretchGt(ChainBreakDistance)));
            }
        }
    }

    private void Heavensflame()
    {
        foreach (var member in world.Party.ActiveMembers().Where(m => m.IsAlive()))
            Helper(member.Position)?.Cast(Actions.HeavensflameAoe, member);
    }

    private void ChainDamage()
    {
        foreach (var chain in chains.Where(c => c.IsActive))
        {
            foreach (var end in new[] { chain.A, chain.B })
                if (end is { } member && member.IsAlive()) Helper(member.Position)?.Cast(Actions.HolyChain, member);
        }
    }

    public void Tick(float delta, float elapsed)
    {
        SynchronizeTearObstacles();
        if (tears.Count == 0) return;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (!member.IsAlive() || tornApart.Contains(member)) continue;
            foreach (var tear in tears)
                if (Vector3.Distance(Flat(member.Position), Flat(tear.Position)) < TearRadius)
                {
                    tornApart.Add(member);
                    tear.Cast(Actions.DimensionalTorsion, member);
                    break;
                }
        }
    }

    public void OnRunEnd(SimWorld world)
    {
        CancelPreparation();
        mechanics?.Dispose();
        mechanics = null;
        ending?.Dispose();
        ending = null;
        shieldBash = null;
        bashed = null;
        ClearTearObstacles();
        tears.Clear();
        chains.Clear();
        spheres.Clear();
        helpers.Clear();
    }

    private static Vector3 Flat(Vector3 v) => DragonsongHelpers.Flat(v);
}
