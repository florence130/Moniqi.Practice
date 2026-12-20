using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard.DragonsongP2SanctityOfTheWardState;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;

// Sanctity of the Ward's first half on cactbot's phase 2 timeline (0 = 634.7), geometry per BossMod
// P2SanctityOfTheWard1 (knights at the middle ±5y facing north/south, rim points 112.5° apart, 9
// Brightspheres each; Sever stacks 6y for four; the eye 40y out on a spoke); charge and sphere cadence
// from the three logs. UNVERIFIED: Zephirin's spot on a diagonal, and the Sever order alternating
// first/second target.
// The opening (video 2): the eight knights of both Sanctity halves stand on a ring around Thordan as
// the cast begins, "我乃人中之神！" (13583, voice 8201187) at 98.24 as it ends, the knights leap away
// at about 101.25 and Thordan 0.3s later (untargetable 100.45), and the three of this half land on
// their spots; the other five come back in the meteor half. UNVERIFIED: the ring's radius and order.
public sealed class DragonsongP2SanctityOfTheWardScenario : IScenario
{
    public string Name => "Sanctity of the Ward";
    public IPhase Phase => DragonsongZone.Thordan;
    public float BgmSecondsAtStart => 93.42f;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP2SanctityOfTheWardMoguAi()];

    private const float RimRadius = 21f;
    private const float KnightOffset = 5f;
    // Bright Flare's cast bar (sheet and logs: 0.7s).
    private const float BrightFlareCast = 0.7f;

    private SimWorld world = null!;
    private DragonsongP2SanctityOfTheWardState state = null!;
    private SimEnemy? thordan, zephirin;
    private readonly List<SimEnemy> others = [];
    private const float SummonRadius = 9f;
    private const float ThordanRimRadius = 25f;
    private const float ThordanAtRimAt = 11.4f;
    private const float KnightsGoneAfter = 3f;
    // Block clock (P2 log - 93.42).
    public const float SummonAt = 0.05f;
    public const float GodAmongMenAt = 4.82f;
    public const float KnightsLeaveAt = 7.83f;
    public const float ThordanLeavesAt = 8.13f;
    public const float KnightsLandAt = 9.0f;
    private readonly SimEnemy?[] knights = new SimEnemy?[2];
    private readonly List<SimEnemy> spheres = [];
    private readonly DragonsongChoreography.Stage stage = new();
    private readonly DragonsongHelpers helpers = new();
    private byte? activeEyeSlot;

    public void Run(SimWorld worldParam, int? selectedAi)
    {
        world = worldParam;
        spheres.Clear();
        others.Clear();
        zephirin = null;
        knights[0] = knights[1] = null;
        state = new DragonsongP2SanctityOfTheWardState(world.Rng, DragonsongTargets.For(world));
        var strategy = selectedAi is { } idx && idx < AiStrats.Count
            ? (DragonsongP2SanctityOfTheWardMoguAi)AiStrats[idx] : null;
        strategy?.Run(state, world);

        world.Events.Add(0f, Spawn);
        // The logged actors around the mechanics (P2 log time = this block + 93.42s, up to the meteors).
        stage.Own(BNpcBaseId.KingThordan, () => thordan, 25569, 25552)
            .Own(BNpcBaseId.SerZephirin, () => zephirin, 25571)
            .Own([BNpcBaseId.SerAdelphel, BNpcBaseId.SerJanlenoux], () => knights, 25570)
            .Play(world, DragonsongChoreography.P2, offset: 93.42f, from: 93f, to: 121f, layouts: DragonsongChoreography.P2Layouts);
        DragonsongFight.Clock(world, 93.42f);
        DragonsongAutoAttack.Swings(world, () => thordan, DragonsongAutoAttack.Id.KingThordan, PartyRole.MainTank, DragonsongAutoAttack.Times.P2Thordan, offset: 93.42f, from: 93f, to: 121f);
        world.Events.Add(0f, () => thordan?.Cast(Actions.SanctityOfTheWard));
        world.Events.Add(SummonAt, Summon);
        // P2 119.4: Thordan draws Ascalon before the meteor half.
        world.Events.Add(25.98f, () => DragonsongZone.Talk(world, thordan, BattleTalkLine.AscalonDevour, BNpcNameId.KingThordan));
        world.Events.Add(GodAmongMenAt, () => world.Yell(thordan, NpcYellId.GodAmongMenP2, VoiceLineId.GodAmongMen));
        world.Events.Add(7.1f, () => thordan?.SetTargetable(false));
        world.Events.Add(KnightsLeaveAt, () => { foreach (var k in Ring) DragonsongChoreography.Stage.Hide(k); });
        world.Events.Add(ThordanLeavesAt, () => DragonsongChoreography.Stage.Hide(thordan));
        world.Events.Add(KnightsLandAt, LandKnights);
        world.Events.Add(9.44f, () =>
        {
            MarkSevers();
            var slot = MapEffectId.EyeSlotForBearing(state.EyeBearing);
            activeEyeSlot = slot;
            world.Map.AddEffect(MapEffectId.EyeReveal, slot);
        });
        // All three kills cast the Gaze from the rim (25y), so he comes back there to cast it.
        world.Events.Add(ThordanAtRimAt, () =>
        {
            var rim = Bearing(state.EyeBearing, ThordanRimRadius);
            thordan?.SetPosition(new Placement(rim, MathF.Atan2(-rim.X, -rim.Z)));
            stage.Reveal(thordan);
        });
        world.Events.Add(12.7f, () => thordan?.Cast(Actions.DragonsGaze));
        world.Events.Add(GazeAt, () => Gazes(strategy));
        world.Events.Add(GazeAt + 2.5f, HideOuterEye);
        for (var hit = 0; hit < SeverHits; hit++)
        {
            var h = hit;
            world.Events.Add(SeverAt(h), () => Sever(h));
        }
        ScheduleCharges(east: true);
        ScheduleCharges(east: false);
        // The charging knights and Zephirin warp out (their own warp_start) instead of vanishing; the
        // five that stayed away are already hidden.
        world.Events.Add(SphereAt(SpheresPerKnight - 1) + 0.6f, () =>
        {
            var leaving = knights.Append(zephirin).OfType<SimEnemy>().ToArray();
            foreach (var k in leaving) DragonsongChoreography.Stage.Hide(k);
            foreach (var k in others) k.Despawn();
            world.Events.Add(KnightsGoneAfter, () => { foreach (var k in leaving) k.Despawn(); });
        });
    }

    private void Spawn()
    {
        thordan = DragonsongPhaseActors.Spawn(world, new EnemySpawnConfig(BNpcBaseId.KingThordan, NameId: BNpcNameId.KingThordan, Level: Level,
            Targetable: true, Placement: new Placement(Vector3.Zero, MathF.PI)));
        helpers.Spawn(world, 12);
    }

    private IEnumerable<SimEnemy> Ring => knights.Concat(new[] { zephirin }).OfType<SimEnemy>().Concat(others);

    private static readonly (uint Base, uint Name)[] OtherKnights =
    [
        (BNpcBaseId.SerHermenost, BNpcNameId.SerHermenost), (BNpcBaseId.SerNoudenet, BNpcNameId.SerNoudenet),
        (BNpcBaseId.SerCharibert, BNpcNameId.SerCharibert), (BNpcBaseId.SerGrinnaux, BNpcNameId.SerGrinnaux),
        (BNpcBaseId.SerHaumeric, BNpcNameId.SerHaumeric),
    ];

    // The eight knights of both halves on an even ring around Thordan; this half's three take the
    // slots nearest their own sides.
    private void Summon()
    {
        var free = Enumerable.Range(0, 8).ToList();
        SimEnemy? Ringed(uint baseId, uint nameId, float bearing)
        {
            var slot = free.OrderBy(s => MathF.Abs(MathF.IEEERemainder(s * 45f - bearing, 360f))).First();
            free.Remove(slot);
            var at = Bearing(slot * 45f, SummonRadius);
            var knight = world.SpawnEnemy(new EnemySpawnConfig(baseId, NameId: nameId, Level: Level, EnemyList: EnemyListMode.Never,
                Visibility: SpawnVisibility.HiddenUntilShown, Placement: new Placement(at, MathF.Atan2(-at.X, -at.Z))));
            stage.Reveal(knight);
            return knight;
        }
        knights[0] = Ringed(BNpcBaseId.SerAdelphel, BNpcNameId.SerAdelphel, 90f);
        knights[1] = Ringed(BNpcBaseId.SerJanlenoux, BNpcNameId.SerJanlenoux, 270f);
        zephirin = Ringed(BNpcBaseId.SerZephirin, BNpcNameId.SerZephirin, state.ZephirinBearing);
        foreach (var (baseId, nameId) in OtherKnights)
            if (Ringed(baseId, nameId, free.Count > 0 ? free[0] * 45f : 0f) is { } other) others.Add(other);
    }

    // This half's three come down on their spots: the knights 5y either side of the middle facing
    // their first rim point, Zephirin on his diagonal.
    private void LandKnights()
    {
        void Land(SimEnemy? knight, Placement at)
        {
            if (knight is not { IsActive: true }) return;
            knight.SetPosition(at);
            stage.Reveal(knight);
        }
        var z = Bearing(state.ZephirinBearing, RimRadius);
        Land(zephirin, new Placement(z, MathF.Atan2(-z.X, -z.Z)));
        for (var i = 0; i < 2; i++)
        {
            var east = i == 0;
            var start = new Vector3(east ? KnightOffset : -KnightOffset, 0, 0);
            var first = Bearing(state.RimPoints(east)[0], RimRadius);
            Land(knights[i], new Placement(start, MathF.Atan2(first.X - start.X, first.Z - start.Z)));
        }
    }

    private void MarkSevers()
    {
        world.Party.Get(state.FirstSever)?.AttachLockonVfx(LockonId.SacredSeverFirst, "第一刀");
        world.Party.Get(state.SecondSever)?.AttachLockonVfx(LockonId.SacredSeverSecond, "第二刀");
    }

    private void Gazes(DragonsongP2SanctityOfTheWardMoguAi? strategy)
    {
        // A targeted release can turn a managed actor during the 0.6 s after the initial turn.
        if (DragonsongFight.Of(world) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true })
            strategy?.FaceAwayFromGazes(world, refreshManaged: true);
        helpers.At(Bearing(state.EyeBearing, 40f))?.Cast(Actions.DragonsGazeAoe);
        helpers.At(Vector3.Zero)?.Cast(Actions.DragonsGlory);
    }

    private void Sever(int hit)
    {
        if (world.Party.Get(hit % 2 == 0 ? state.FirstSever : state.SecondSever) is { } target && target.IsAlive())
            zephirin?.Cast(Actions.SacredSever, target);
    }

    // Path: middle -> rim point 1 -> 2 -> 3; spheres at the start, halfway out, then at each rim point
    // and the thirds of each rim leg, going off in that order.
    private void ScheduleCharges(bool east)
    {
        var knight = east ? 0 : 1;
        var rim = state.RimPoints(east).Select(b => Bearing(b, RimRadius)).ToArray();
        Vector3[] path = [new(east ? KnightOffset : -KnightOffset, 0, 0), rim[0], rim[1], rim[2]];
        for (var leg = 0; leg < 3; leg++)
        {
            var (from, to) = (path[leg], path[leg + 1]);
            world.Events.Add(ChargeAt(leg), () =>
            {
                if (knights[knight] is not { } k) return;
                k.SetPosition(new Placement(from, MathF.Atan2(to.X - from.X, to.Z - from.Z)));
                k.Cast(Actions.SanctityShiningBlade, to);
                world.Events.Add(0.6f, () => knights[knight]?.SetPosition(new Placement(to, k.Rotation)));
            });
        }
        Vector3[] spherePositions =
        [
            path[0], Vector3.Lerp(path[0], path[1], 0.5f), path[1],
            Vector3.Lerp(path[1], path[2], 1f / 3), Vector3.Lerp(path[1], path[2], 2f / 3), path[2],
            Vector3.Lerp(path[2], path[3], 1f / 3), Vector3.Lerp(path[2], path[3], 2f / 3), path[3],
        ];
        for (var i = 0; i < spherePositions.Length; i++)
        {
            // Each sphere appears as its leg's charge sets off and goes off at its logged time.
            var at = spherePositions[i];
            var dropAt = ChargeAt(i / 3) + 0.1f;
            var fuse = SphereAt(i) - dropAt;
            world.Events.Add(dropAt, () =>
            {
                var sphere = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Brightsphere, NameId: BNpcNameId.Brightsphere,
                    Level: Level, EnemyList: EnemyListMode.Never, Engaged: false, Placement: new Placement(at, 0f)));
                if (sphere is null) return;
                spheres.Add(sphere);
                world.Events.Add(fuse - BrightFlareCast, () => sphere.Cast(Actions.BrightFlare));
                world.Events.Add(fuse + 0.7f, () => { sphere.Despawn(); spheres.Remove(sphere); });
            });
        }
    }

    private void HideOuterEye()
    {
        if (activeEyeSlot is not { } slot) return;
        activeEyeSlot = null;
        world.Map.AddEffect(MapEffectId.EyeHide, slot);
    }

    public void OnRunEnd(SimWorld world)
    {
        HideOuterEye();
        helpers.Clear();
        foreach (var sphere in spheres) sphere.Despawn();
        spheres.Clear();
        stage.Clear();
    }
}
