using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using Actions = AnoMech.Scenarios.Dragonsong.DragonsongActions;

namespace AnoMech.Scenarios.Dragonsong.P45Rescue;

// The second Haurchefant intermission (P4.5): Pure of Heart's prison, Brightwing and Skyblind on the
// first's clock, plus what the FFLogs kills add 14.03s ahead of it: Ser Adelphel's Brightwinged
// Flight onto Ser Charibert and Ser Zephirin's Spear of the Fury (10s, at Haurchefant) as Planar
// Prison closes, then the spear's 40y Shockwave every 1.068s from 15.39s to 43.16s (27). Mogu (P4 07m54s):
// the same bait order as P1.5, the main tank's limit break covering Haurchefant.
// Then the spear itself (FFLogs: it casts the Shockwaves from (1, 0)) turns targetable at 41.63s and
// begins Pierce (10.7s) at 44.21s; real-number practice requires the party's actual kill. Haurchefant
// plays his relief (25367) and, 3.8s later, "You...you are
// unharmed? Thank goodness..."; the rewind cutscene runs 57.74-64.78s (P5 -9.31 to -2.27, every kill
// within 0.05s), where this block ends and P5's opens.
// UNVERIFIED: Haurchefant's incoming/healing contract, the knights' spots beyond the logged casters,
// the music and weather. The clock uses the original camera-bound world-division VFX;
// cutscene 2867 is the final clear ending and must not be used for this transition.
public sealed partial class DragonsongP45RescueScenario : DragonsongPureOfHeartScenarioBase
{
    public override string Name => "Haurchefant";
    public override IPhase Phase => DragonsongZone.Rescue;
    public override IReadOnlyList<IScenarioAi> AiStrats => [new DragonsongP45RescueMoguAi()];

    private const float SpearAt = 3.6f;
    private const float SpearCast = 10f;
    private const float FirstShockwaveAt = 15.39f;
    private const float ShockwaveInterval = 1.068f;
    // 27 Shockwaves in every kill, the last at P4.5 57.2 (here 43.16).
    private const float LastShockwaveAt = 43.2f;
    // This block's time = P5 log time + 67.05 (P4.5 log = this + 14.03, P4.5 lasting 81.08s).
    private const float SpearTargetableAt = 41.63f;
    private const float PierceAt = 44.21f;
    private const float PierceCast = 10.7f;
    private const float SpearDownAt = 51.75f;
    private const float ReliefAt = 51.82f;
    private const float UnharmedAt = 55.6f;
    private const float RewindAt = 57.74f;
    private const float RewindEndsAt = 64.78f;
    private const uint WorldDivisionVfx = 1286;
    private const ushort Silence = 1;
    private static readonly Vector3 SpearSpot = new(1, 0, 0);
    private static readonly Vector3 HaurchefantSpot = new(0, 0, 0);
    private static readonly Vector3 ZephirinSpot = new(22, 0, 0);
    private static readonly Vector3 AdelphelSpot = new(-11, 0, 11);

    private SimEnemy? zephirin;
    private SimEnemy? haurchefant;
    private SimEnemy? adelphel;
    private SimEnemy? spear;
    private readonly DragonsongChoreography.Stage stage = new();
    private bool healthGated, rescued, finished, failed;
    private long spearLife;
    private DragonsongLimitBreak? practiceLimitBreak;
    private Action? bindRescueRecipient;
    public override bool CanComplete => !healthGated || finished;
    internal bool RescueComplete => healthGated && finished;
    internal bool ObservesFinalPierce => healthGated && !rescued && !failed
        && DragonsongFight.Of(world)?.RescueRecipient is { IsCurrent: true }
        && spear is { IsActive: true, Dead: false, Targetable: true } && spear.LifeRevision == spearLife
        && spear.Casting.ActionId == ActionId.Pierce && spear.Casting.ActionExecutionId != null
        && spear.Proxy is { Exists: true, IsCasting: true, TotalCastTime: > 0 } proxy
        && proxy.EntityId == spear.EntityId && proxy.CastActionId == ActionId.Pierce
        && float.IsFinite(proxy.CurrentCastTime) && proxy.CurrentCastTime >= 0
        && proxy.CurrentCastTime < proxy.TotalCastTime;

    internal float? PierceTimeRemaining(uint target) => ObservesFinalPierce && spear!.EntityId == target
        ? spear.Proxy!.TotalCastTime - spear.Proxy.CurrentCastTime : null;

    protected override void Stage()
    {
        healthGated = DragonsongFight.Of(world) != null;
        practiceLimitBreak = healthGated && Plugin.Game.ActiveScenario is not DragonsongRun ? new(world) : null;
        practiceLimitBreak?.Enter(Phase);
        rescued = finished = failed = false;
        initialSpearObserved = false;
        impalement = null;
        bindRescueRecipient = null;
        // The knights around Pure of Heart as logged (P4.5 log time = this block + 14.03s); Ser Charibert
        // is the base's.
        stage.Ignore(BNpcBaseId.SerCharibert)
            .Own(BNpcBaseId.SerGrinnaux, () => grinnaux, ActionId.PlanarPrison)
            .Own(BNpcBaseId.SerZephirin, () => zephirin, ActionId.SpearOfTheFury)
            .Own(BNpcBaseId.SerAdelphel, () => adelphel, ActionId.BrightwingedFlight)
            .Own(BNpcBaseId.Haurchefant, () => haurchefant, ActionId.HaurchefantRelief)
            .Play(world, DragonsongChoreography.P4_5, offset: 14.03f, from: 14f, to: 70f);
        DragonsongFight.Clock(world, 14.03f);
        world.Events.Add(0f, () =>
        {
            haurchefant = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Haurchefant, NameId: BNpcNameId.Haurchefant, Level: Level,
                EnemyList: EnemyListMode.Never, IsHostile: false, MaxHealth: healthGated ? AnoMech.Core.Combat.CombatDsrRescueRules.Embedded.MaximumHealth : null,
                Placement: new Placement(HaurchefantSpot, MathF.PI / 2), ProtectWithParty: healthGated));
            if (healthGated) AwaitOriginalRescueRecipient();
            zephirin = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerZephirin, NameId: BNpcNameId.SerZephirin, Level: Level,
                Placement: new Placement(ZephirinSpot, -MathF.PI / 2)));
            adelphel = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SerAdelphel, NameId: BNpcNameId.SerAdelphel, Level: Level,
                EnemyList: EnemyListMode.Never, Placement: new Placement(AdelphelSpot, MathF.PI)));
        });
        world.Events.Add(P1PureOfHeart.DragonsongP1PureOfHeartState.ReleaseAt, () =>
        {
            foreach (var knight in new[] { adelphel, grinnaux, zephirin }) knight?.Despawn();
        });
        world.Events.Add(41.6f, () => charibert?.Despawn());
        if (healthGated) world.Events.Add(12.69f, () =>
        {
            if (DragonsongFight.Of(world)?.RescueRecipient is { IsCurrent: true, Actor: SimEnemy ally }) ally.SetTargetable(true);
        });
        world.Events.Add(SpearAt, () =>
        {
            if (haurchefant != null) zephirin?.Cast(Actions.SpearOfTheFury, haurchefant);
            adelphel?.Cast(Actions.BrightwingedFlight);
        });
        world.Events.Add(SpearAt + SpearCast + 0.5f, () => zephirin?.SetTargetable(false));
        world.Events.Add(SpearAt + SpearCast, () =>
        {
            spear = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SpearOfTheFury,
                NameId: BNpcNameId.SpearOfTheFury, Level: Level, EnemyList: EnemyListMode.Manual, Placement: new Placement(SpearSpot, -MathF.PI / 2)));
            if (spear != null)
            {
                spearLife = spear.LifeRevision;
                if (healthGated) spear.HealthFloor = 0;
            }
        });
        for (var t = FirstShockwaveAt; t <= LastShockwaveAt; t += ShockwaveInterval)
            world.Events.Add(t, () =>
            {
                if (spear is { IsActive: true } s && s.IsAlive()) s.Cast(ShockwaveAction);
                else if (!healthGated) helpers.At(HaurchefantSpot)?.Cast(Actions.Shockwave);
            });
        world.Events.Add(SpearTargetableAt, () => { spear?.SetTargetable(true); spear?.SetVisibleInEnemyList(true); });
        world.Events.Add(PierceAt, () =>
        {
            if (spear is { IsActive: true } s && s.IsAlive() && haurchefant != null)
                s.Cast(new EnemyAction(ActionId.Pierce) { Cast = new() { CastSecondsOverride = PierceCast }, Effects = [] }, haurchefant);
        });
        if (healthGated) return;
        world.Events.Add(SpearDownAt, () => { if (spear is { IsActive: true } s && s.IsAlive()) s.Defeat(corpseFadeDelay: 2f); });
        world.Events.Add(ReliefAt, () => { if (haurchefant != null) haurchefant.Cast(Actions.Shown(ActionId.HaurchefantRelief, 1f), haurchefant); });
        world.Events.Add(UnharmedAt, () => world.Yell(haurchefant, NpcYellId.HaurchefantUnharmed));
        world.Events.Add(RewindAt, () =>
        {
            world.PlaceGroundVfx(WorldDivisionVfx, Vector3.Zero);
            if (!Plugin.Config.SuppressBgm) world.PlayBgm(Silence);
            DragonsongZone.Narrate(world, BattleTalkLine.RewindNarration);
            foreach (var actor in new[] { haurchefant, zephirin, adelphel }) if (actor is { IsActive: true }) actor.FadeOut();
        });
        // Holds the block open through the rewind: P5 takes over as it ends.
        world.Events.Add(RewindEndsAt, () => { });
    }

    public override void OnDamageApplied(DamageApplied damage)
    {
        if (healthGated && !rescued && !failed && DragonsongFight.Of(world)?.RescueRecipient is { } recipient
            && ReferenceEquals(damage.Target.Actor, recipient.Actor) && damage.Target.EntityId == recipient.EntityId
            && damage.Target.GameObjectId == recipient.GameObjectId && ReferenceEquals(recipient.Actor.Proxy, recipient.Proxy)
            && recipient.Proxy.Exists && recipient.Actor.LifeRevision == recipient.LifeRevision + 1
            && recipient.Actor is { Dead: true, Health: 0 } && world.DamageContext == damage.Context
            && damage.HealthBefore > 0 && damage.HealthAfter == 0 && damage.ActualDelta == damage.HealthBefore)
        {
            failed = true;
            world.Fail("Haurchefant was defeated before the spear was destroyed.", freeze: true);
            return;
        }
        if (!healthGated || rescued || failed || spear is not { IsActive: true, Dead: true, Health: 0 } actor
            || DragonsongFight.Of(world)?.RescueRecipient is not { IsCurrent: true }
            || actor.LifeRevision != spearLife + 1 || world.DamageContext != damage.Context
            || !ReferenceEquals(damage.Target.Actor, actor) || damage.HealthBefore == 0 || damage.HealthAfter != 0
            || damage.ActualDelta != damage.HealthBefore || actor.Proxy is not { Exists: true } proxy
            || proxy.EntityId != damage.Target.EntityId || proxy.GameObjectId.Id != damage.Target.GameObjectId
            || damage.Source is not { } source || !world.Party.AllMembers().Any(member => ReferenceEquals(member, source.Actor)
                && member.Proxy is { Exists: true } owner && owner.EntityId == source.EntityId && owner.GameObjectId.Id == source.GameObjectId)) return;
        rescued = true;
        world.Events.Add(.04f, () => { impalement?.Despawn(); impalement = null; });
        actor.CancelCast(CastCancelReason.Interrupted);
        world.Events.Add(.13f, () => { if (haurchefant != null) haurchefant.Cast(Actions.Shown(ActionId.HaurchefantRelief, 1f), haurchefant); });
        world.Events.Add(3.85f, () => world.Yell(haurchefant, NpcYellId.HaurchefantUnharmed));
        world.Events.Add(6.05f, () =>
        {
            world.PlaceGroundVfx(WorldDivisionVfx, Vector3.Zero);
            if (!Plugin.Config.SuppressBgm) world.PlayBgm(Silence);
            DragonsongZone.Narrate(world, BattleTalkLine.RewindNarration);
            foreach (var ally in new[] { haurchefant, zephirin, adelphel }) if (ally is { IsActive: true }) ally.FadeOut();
        });
        world.Events.Add(13.08f, () => finished = true);
    }

    public override void OnActionReleased(ActionReleased release)
    {
        ObserveInitialSpear(release);
        if (healthGated && !rescued && !failed && release.Sequence != 0 && ReferenceEquals(release.Caster, spear)
            && release.Action.ActionId == ActionId.Pierce && spear?.Casting.ActionExecutionId == release.ExecutionId)
        {
            failed = true;
            haurchefant?.Defeat();
            world.Fail("Pierce: the spear was not defeated before Haurchefant was pierced.", freeze: true);
        }
    }

    public override void Tick(float delta, float elapsed)
    {
        base.Tick(delta, elapsed);
        bindRescueRecipient?.Invoke();
        practiceLimitBreak?.Tick();
    }

    private void AwaitOriginalRescueRecipient()
    {
        var original = haurchefant;
        var proxy = original?.Proxy;
        var life = original?.LifeRevision;
        var entityId = original?.ExpectedPacketEntityId;
        var context = world.DamageContext;
        var fight = DragonsongFight.Of(world)!;
        var deadline = world.Events.Elapsed + 10f;
        fight.RescueRecipient = null;
        bindRescueRecipient = () =>
        {
            if (world.DamageContext == context && ReferenceEquals(DragonsongFight.Of(world), fight)
                && original is { Dead: false, PacketSpawnFailed: false } && original.LifeRevision == life
                && ReferenceEquals(original.Proxy, proxy) && world.Children.Contains(original))
            {
                if (!original.PacketSpawnPending && ActionActorSnapshot.Capture(original) is { } snapshot
                    && snapshot.EntityId == entityId)
                {
                    fight.RescueRecipient = snapshot;
                    fight.ActiveRescue = this;
                    bindRescueRecipient = null;
                    return;
                }
                if (original.PacketSpawnPending && world.Events.Elapsed < deadline) return;
            }
            bindRescueRecipient = null;
            failed = true;
            world.Fail("Haurchefant's original spawn did not become available for rescue.", freeze: true);
        };
        bindRescueRecipient();
    }

    public override void OnRunEnd(SimWorld worldParam)
    {
        bindRescueRecipient = null;
        if (DragonsongFight.Of(worldParam) is { } fight && ReferenceEquals(fight.RescueRecipient?.Actor, haurchefant))
        {
            if (ReferenceEquals(fight.ActiveRescue, this)) fight.ActiveRescue = null;
            fight.RescueRecipient = null;
            fight.RescueRecovery = null;
        }
        base.OnRunEnd(worldParam);
        practiceLimitBreak = null;
        stage.Clear();
        spear?.Despawn();
        zephirin = haurchefant = adelphel = spear = null;
    }
}
