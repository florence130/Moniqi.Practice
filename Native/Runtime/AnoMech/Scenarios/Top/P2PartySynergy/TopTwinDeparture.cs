using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

// M can fall considerably earlier than F. This scope owns only the two
// departures, so cancelling the remaining combat events cannot cut them off.
internal sealed class TopTwinDeparture(SimWorld world, SimEnemy? male, SimEnemy? female)
{
    private const ushort Liquid = 493;
    private const uint LiquidModel = 2323; // Transformation 493, skeleton m0516
    private const uint FemaleModel = 3773; // Transformation 491, skeleton m0514
    private readonly EventScheduler.Scope cues = world.Events.CreateScope();
    private readonly List<SimEnemy> emitters = [];

    internal static TopTwinDeparture Checkpoint(SimWorld world)
    {
        // The original actors have exchanged forms. At the reference F
        // defeat, M has already been liquid for 30s.
        var m = world.SpawnEnemy(TopP2PartySynergyScenario.Twin(false, false) with
        {
            Placement = new(Vector3.Zero, 0), EnemyList = EnemyListMode.Never,
            ModelCharaId = LiquidModel, ModelState = 0x0B, InitialModeAttributeFlags = null
        });
        var f = world.SpawnEnemy(TopP2PartySynergyScenario.Twin(true, false) with
        {
            Placement = new(new Vector3(0, 0, -10), 0), EnemyList = EnemyListMode.Never,
            ModelCharaId = FemaleModel, ModelState = 0x0B
        });
        m?.WhenSpawned(() => m.AddStatusParam(StatusId.Superfluid, Liquid));
        f?.WhenSpawned(() => f.AddStatusParam(StatusId.OmegaF, 491));
        var departure = new TopTwinDeparture(world, m, f);
        departure.StartFemale();
        return departure;
    }

    private static void Self(SimEnemy actor, uint id) =>
        actor.Cast(new EnemyAction(id) { Cast = new() { ListSelf = true } }, actor);

    internal void StartMale() => cues.Run(() => Dissolve(male, true));

    private void Dissolve(SimEnemy? actor, bool isMale)
    {
        if (actor == null) return;
        actor.SetEnemyListMode(EnemyListMode.Never);
        actor.SetTarget(null);
        actor.WhenSpawned(() => Self(actor, isMale ? ActionId.RetireM : ActionId.RetireF));
        if (TopRun.SpawnHelper(world) is { } helper)
        {
            emitters.Add(helper);
            world.Events.Add(isMale ? .99f : 1.48f, () => helper.WhenSpawned(() =>
            {
                helper.SetPosition(actor.Placement());
                Self(helper, isMale ? ActionId.SuperfluidAnimationM : ActionId.SuperfluidAnimationF);
            }));
            world.Events.Add(5, helper.Despawn);
        }
        world.Events.Add(isMale ? 1.08f : 1.66f, () => actor.WhenSpawned(() =>
        {
            actor.SetModelState(isMale ? (byte)0x06 : (byte)0x05);
            actor.RemoveStatus(isMale ? StatusId.OmegaM_D7E : StatusId.OmegaF);
            actor.AddStatusParam(StatusId.Superfluid, Liquid)?.ShownAsFrom(actor);
        }));
        world.Events.Add(2.06f, () => actor.WhenSpawned(() =>
            Self(actor, isMale ? ActionId.SubjectSimulationFWarpDown : ActionId.Unknown7b17)));
        world.Events.Add(2.64f, () => actor.SetModelState(0x0B));
    }

    internal void StartFemale() => cues.Run(() =>
    {
        Dissolve(female, false);
        world.Events.Add(9.43f, () =>
        {
            // 31562 resolves to a short hide on m0516, but to the P6 camera
            // on m0514. Do not submit it to an untransformed live model.
            if (male is { IsActive: true, Proxy: { IsModelReady: true, ModelSkeletonId: 516 } })
                male.Cast(ActionId.SuperfluidRetireM);
            if (female is { IsActive: true })
                female.Cast(new EnemyAction(ActionId.SuperfluidReturn) { Cast = new() { ListSelf = true } },
                    CastTarget.GroundMovement(female, Vector3.Zero));
        });
        world.Events.Add(10.7f, () => male?.Despawn());
        world.Events.Add(12.47f, () =>
        {
            if (female is not { IsActive: true }) return;
            female.SetPosition(new Placement(Vector3.Zero, 0));
            Self(female, ActionId.SuperfluidRetireF);
        });
        world.Events.Add(17.65f, () => female?.Despawn());
    });

    internal void Retire()
    {
        cues.Dispose();
        male?.Despawn();
        female?.Despawn();
        foreach (var helper in emitters) helper.Despawn();
        emitters.Clear();
    }
}
