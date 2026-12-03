using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruPandoraSequence : IWorldEventListener, IDisposable
{
    private static readonly EnemyAction Box = new(40326) { Effects = [Damage()], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + 2.31f } };
    private static readonly EnemyAction ParadiseLost = new(40328) { Effects = [Damage(Severity.Lethal)], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .54f } };
    private readonly SimWorld world;
    private readonly SimEnemy pandora;
    private readonly EnemyAction autoAttack;
    private readonly ActionActorSnapshot original;
    private readonly FruEncounterRules rules;
    internal FruDamageReceipts Receipts { get; }
    private readonly FruMechanicActors actors;
    private readonly FruEncounterNumbers numbers = new();
    private readonly IDutyNumbers? previousNumbers;
    private readonly int? ai;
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

    internal FruPandoraSequence(SimWorld world, SimEnemy pandora, FruEncounterRules rules, int? ai)
    {
        if (rules.Phase != EdenPhase.Pandora) throw new InvalidOperationException("Pandora has not entered combat.");
        this.world = world;
        this.pandora = pandora;
        original = ActionActorSnapshot.Capture(pandora) ?? throw new InvalidOperationException("Pandora has no original actor.");
        autoAttack = FruActions.PandoraAutoAttack with { Effects = [new AutoAttackDamage(pandora)] };
        this.rules = rules;
        this.ai = ai;
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Pandora), pandora);
        firstDark = world.Stream("eden.pandora.wings").NextBool();
        actors = new(world);
        previousNumbers = world.Numbers;
        world.Numbers ??= numbers;

        actors.At(3.78f, FulgentBlade);
        actors.At(41.23f, () => ParadiseRegained(second: false));
        actors.At(100.29f, PandorasBox);
        actors.At(116.96f, FulgentBlade);
        actors.At(158.52f, () => ParadiseRegained(second: true));
        actors.At(207.77f, FulgentBlade);
        actors.At(250.65f, () =>
        {
            EndBlock();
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

    private void StrikeTank(PartyRole role)
    {
        if (!original.IsCurrent || world.Party.Get(role) is not { } tank || !tank.IsAlive()) return;
        var helper = actors.Helper(pandora.Placement(), BNpcNameId.Pandora);
        helper.Cast(autoAttack, tank);
        actors.At(2f, helper.Despawn);
    }

    // The off-tank takes the east side of Pandora while the other seven gather just west of her.
    // These are party destinations during the cast. Box still hits the entire arena.
    private static readonly Vector3[] BoxPositions =
    [
        new(-3.06f, 0, -.28f), new(1.15f, 0, -.01f), new(-3.99f, 0, .36f), new(-5.17f, 0, -.22f),
        new(-4.36f, 0, .14f), new(-4.28f, 0, .36f), new(-5.50f, 0, .08f), new(-5.59f, 0, -.10f)
    ];

    private void PandorasBox()
    {
        EndBlock();
        if (!original.IsCurrent) return;
        pandora.Cast(Box);
        if (ai.HasValue && pandora.Casting.ActionId == Box.ActionId)
            new FruPositioning(world).Move(role => BoxPositions[(int)role], arriveBy: world.Events.Elapsed + pandora.Casting.Total);
    }

    private void FulgentBlade()
    {
        EndBlock();
        block = world.Events.CreateScope();
        blades = new();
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

    internal void Tick(float delta, float elapsed) => wings?.Tick(delta, elapsed);

    public void OnActionResolved(ActionResolved resolved) => block?.Run(() => wings?.OnActionResolved(resolved));

    public void OnActionReleased(ActionReleased released)
    {
        if (disposed || released.Sequence == 0) return;
        if (ReferenceEquals(released.Caster, pandora) && released.Action.ActionId == ActionId.PandoraAttack)
        {
            actors.At(.713f, () => { StrikeTank(PartyRole.MainTank); StrikeTank(PartyRole.OffTank); });
            return;
        }
        if (!finalLimitOffered && ReferenceEquals(released.Caster, pandora) && released.Action.ActionId == 40327 &&
            enrageCaster?.Casting.ActionId == ParadiseLost.ActionId)
        {
            finalLimitOffered = true;
            // Original 40327 release to three full bars was .489, .487 and .491 s in
            // 6MaK/6, knV1/9 and myfV/8, from three different pre-grant amounts.
            actors.At(.49f, () =>
            {
                if (!disposed && original.IsCurrent && rules.Phase == EdenPhase.Pandora &&
                    enrageCaster?.Casting.ActionId == ParadiseLost.ActionId) world.Party.LimitBreak.Set(3f);
            });
            return;
        }
        if (!ReferenceEquals(released.Caster, enrageCaster) || released.Action != ParadiseLost) return;
        rules.Resolve(40328);
        // Leave the released hit alive until its damage has landed; the enclosing run owns teardown.
    }

    public void OnDamageApplied(DamageApplied hit)
    {
        if (disposed || !ReferenceEquals(hit.Target.Actor, pandora)) return;
        if (hit.HealthAfter == 0 && (!pandora.Dead || pandora.Health != 0 || pandora.LifeRevision != original.LifeRevision + 1 ||
            !ReferenceEquals(pandora.Proxy, original.Proxy) || !original.Proxy.Exists || hit.Target.EntityId != original.EntityId ||
            hit.Target.GameObjectId != original.GameObjectId)) return;
        if (Receipts.Accept(hit) && rules.Phase == EdenPhase.Clear)
        {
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
