using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;
using static AnoMech.Scenarios.Fru.P5ParadiseRegained.FruP5ParadiseRegainedState;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruPandoraSequence : IWorldEventListener, IDisposable
{
    private static readonly EnemyAction Box = new(40326) { Effects = [Damage()], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + 2.31f } };
    private static readonly EnemyAction ParadiseLost = new(40328) { Effects = [Damage(Severity.Lethal)], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .54f } };
    private readonly SimWorld world;
    private readonly SimEnemy pandora;
    private readonly Func<SimCharacter?>? provokedTarget;
    private readonly EnemyAction autoAttack;
    private ActionActorSnapshot? original;
    private readonly FruEncounterRules rules;
    internal FruDamageReceipts Receipts { get; }
    private readonly FruMechanicActors actors;
    private readonly FruEncounterNumbers numbers = new();
    private readonly IDutyNumbers? previousNumbers;
    private readonly int? ai;
    private readonly FruPositioning? movement;
    private readonly bool firstDark;
    private SimEnemy? enrageCaster;
    private bool finalLimitOffered;
    internal SimEnemy? DefeatedBoss { get; private set; }
    internal float? TimeUntilFinalRelease => enrageCaster is { } helper && helper.Casting.ActionId == ParadiseLost.ActionId
        ? MathF.Max(0, helper.Casting.Total * (1 - helper.Casting.Progress)) : null;
    private EventScheduler.Scope? block;
    private FruP5FulgentBladeScenario? blades;
    private FruP5ParadiseRegainedScenario? wings;
    private bool disposed;
    private const float FirstWingsAt = 41.23f, SecondWingsAt = 158.52f;
    internal const float EnrageCastAt = 250.65f;

    internal static bool HealerCastFitsWings(float elapsed, float stationary)
    {
        var second = elapsed >= SecondWingsAt;
        var at = elapsed - (second ? SecondWingsAt : FirstWingsAt);
        var setup = LineSetupAt(EncounterLineShift(second));
        return at >= setup || at + stationary <= (at < SecondWingMoveAt ? SecondWingMoveAt : setup);
    }

    internal FruPandoraSequence(SimWorld world, SimEnemy pandora, FruEncounterRules rules, int? ai, Func<SimCharacter?>? provokedTarget = null)
    {
        if (rules.Phase != EdenPhase.Pandora) throw new InvalidOperationException("Pandora has not entered combat.");
        this.world = world;
        this.pandora = pandora;
        this.provokedTarget = provokedTarget;
        pandora.WhenSpawned(() => original = ActionActorSnapshot.Capture(pandora));
        autoAttack = FruActions.PandoraAutoAttack with { Effects = [new AutoAttackDamage(pandora)] };
        this.rules = rules;
        this.ai = ai;
        movement = ai != null ? new(world) : null;
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Pandora), pandora);
        firstDark = world.Stream("eden.pandora.wings").NextBool();
        actors = new(world);
        previousNumbers = world.Numbers;
        world.Numbers ??= numbers;

        actors.At(.04f, () => Talk(36));
        actors.At(3.78f, FulgentBlade);
        actors.At(FirstWingsAt, () => { Talk(35); ParadiseRegained(second: false); });
        actors.At(100.29f, PandorasBox);
        actors.At(116.96f, FulgentBlade);
        actors.At(116.96f + 26.35f, () => Talk(37));
        actors.At(SecondWingsAt, () => ParadiseRegained(second: true));
        actors.At(207.77f, FulgentBlade);
        actors.At(207.77f + 26.35f, () => FruZone.BattleTalk(world, 45, GaiaBattleTalk));
        actors.At(207.77f + 31.35f, () => FruZone.BattleTalk(world, 46, RyneBattleTalk));
        actors.At(245.65f, () => Talk(47));
        actors.At(EnrageCastAt, () =>
        {
            EndBlock();
            Talk(48);
            actors.At(5f, () => FruZone.BattleTalk(world, 49, GaiaBattleTalk));
            enrageCaster = actors.Helper(new(pandora.Position, pandora.Rotation), BNpcNameId.Pandora);
            pandora.Cast(40327);
            enrageCaster.Cast(ParadiseLost);
        });
        // 6MaK1w4hXbt3cZvQ/6, relative to the first targetable frame of 17839.
        foreach (float swing in new[] { 3.15f, 14.43f, 17.59f, 20.76f, 23.92f, 27.08f, 41.37f, 66.15f, 69.31f,
            93.96f, 97.12f, 127.60f, 130.77f, 133.93f, 137.06f, 140.22f, 154.51f, 157.68f, 206.15f,
            218.41f, 221.57f, 224.73f, 227.89f, 231.06f, 245.34f, 248.47f })
            actors.At(swing, () => pandora.Cast(ActionId.PandoraAttack, animationLock: .2f));
    }

    // The helper delivers the physical hit. Pandora owns its outgoing damage at the helper snapshot.
    private sealed class AutoAttackDamage(SimEnemy owner) : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
            => FruSharedDamage.Solo.Apply(ctx, hits, owner);
    }

    private void StrikePair()
    {
        if (original?.IsCurrent != true || disposed) return;
        var holder = provokedTarget?.Invoke();
        var targets = PartyEnmity.Ordered(world, holder, pandora).Take(2).OrderBy(slot => slot.role).ToArray();
        foreach (var (_, member) in targets)
        {
            var helper = actors.Helper(pandora.Placement(), BNpcNameId.Pandora);
            helper.Cast(autoAttack, member);
            actors.At(2f, helper.Despawn);
        }
    }

    // The off-tank takes the east side of Pandora while the other seven gather just west of her.
    // These are party destinations during the cast. Box still hits the entire arena.
    private static readonly Vector3[] BoxPositions =
    [
        new(-3.06f, 0, -.28f), new(1.15f, 0, -.01f), new(-3.99f, 0, .36f), new(-5.17f, 0, -.22f),
        new(-4.36f, 0, .14f), new(-4.28f, 0, .36f), new(-5.50f, 0, .08f), new(-5.59f, 0, -.10f)
    ];

    private void Talk(uint line) => FruZone.BattleTalk(world, line, BNpcNameId.Pandora, pandora);

    private void PandorasBox()
    {
        EndBlock();
        if (original?.IsCurrent != true) return;
        world.Teaching.Explain(0, 7f, "潘多拉之匣", "全队受到伤害。", _ => "集合，开减伤。");
        pandora.Cast(Box);
        Talk(34);
        actors.At(5f, () => Talk(38));
        if (ai.HasValue && pandora.Casting.ActionId == Box.ActionId)
            new FruPositioning(world).Move(role => BoxPositions[(int)role], arriveBy: world.Events.Elapsed + pandora.Casting.Total);
    }

    private int bladeNumber;
    private void FulgentBlade()
    {
        EndBlock();
        block = world.Events.CreateScope();
        blades = new() { BladeNumber = ++bladeNumber };
        block.Run(() => blades.Start(world, ai, pandora));
    }

    private void ParadiseRegained(bool second)
    {
        EndBlock();
        block = world.Events.CreateScope();
        wings = new();
        block.Run(() => wings.Start(world, ai, pandora, second, second ? !firstDark : firstDark));
    }

    private void EndBlock()
    {
        block?.Dispose();
        block = null;
        blades?.EndEncounterBlock();
        blades = null;
        wings?.EndEncounterBlock();
        wings = null;
    }

    internal void Tick(float delta, float elapsed)
    {
        if (!disposed && (elapsed is >= .22f and < 3.78f || enrageCaster != null)) movement?.RecoverMelee(pandora);
        blades?.TrackTankFacing();
        wings?.Tick(delta, elapsed);
    }

    public void OnActionResolved(ActionResolved resolved) => block?.Run(() => wings?.OnActionResolved(resolved));

    public void OnActionReleased(ActionReleased released)
    {
        if (disposed || released.Sequence == 0) return;
        if (ReferenceEquals(released.Caster, pandora) && released.Action.ActionId == ActionId.PandoraAttack)
        {
            actors.At(.713f, StrikePair);
            return;
        }
        if (ReferenceEquals(released.Caster, pandora) && released.Action == Box)
        {
            FruZone.BattleTalk(world, 43, RyneBattleTalk);
            actors.At(5f, () => FruZone.BattleTalk(world, 44, GaiaBattleTalk));
        }
        if (!finalLimitOffered && ReferenceEquals(released.Caster, pandora) && released.Action.ActionId == 40327 &&
            enrageCaster?.Casting.ActionId == ParadiseLost.ActionId)
        {
            finalLimitOffered = true;
            FruZone.BattleTalk(world, 50, RyneBattleTalk);
            // Original 40327 release to three full bars was .489, .487 and .491 s in
            // 6MaK/6, knV1/9 and myfV/8, from three different pre-grant amounts.
            actors.At(.49f, () =>
            {
                if (!disposed && original?.IsCurrent == true && rules.Phase == EdenPhase.Pandora &&
                    enrageCaster?.Casting.ActionId == ParadiseLost.ActionId) world.Party.LimitBreak.Set(3f);
            });
            return;
        }
        if (!ReferenceEquals(released.Caster, enrageCaster) || released.Action != ParadiseLost || rules.Phase != EdenPhase.Pandora) return;
        rules.Resolve(40328);
        Talk(52);
        // Leave the released hit alive until its damage has landed; the enclosing run owns teardown.
    }

    public void OnDamageApplied(DamageApplied hit)
    {
        if (disposed || !ReferenceEquals(hit.Target.Actor, pandora)) return;
        if (original == null) return;
        if (hit.HealthAfter == 0 && (!pandora.Dead || pandora.Health != 0 || pandora.LifeRevision != original.LifeRevision + 1 ||
            !ReferenceEquals(pandora.Proxy, original.Proxy) || !original.Proxy.Exists || hit.Target.EntityId != original.EntityId ||
            hit.Target.GameObjectId != original.GameObjectId)) return;
        if (Receipts.Accept(hit) && rules.Phase == EdenPhase.Clear)
        {
            if (finalLimitOffered && LimitBreakHandler.IsMeleeThree(hit.ActionId))
                FruZone.BattleTalk(world, 51, BNpcNameId.RyneAndGaia);
            DefeatedBoss = pandora;
            Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        EndBlock();
        pandora.CancelCast(CastCancelReason.Cancelled);
        actors.Dispose();
        if (ReferenceEquals(world.Numbers, numbers)) world.Numbers = previousNumbers;
    }
}
