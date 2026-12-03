using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatIncomingBatchTests
{
    private sealed class Transport : ICombatResolutionTransport
    {
        public bool IsFrameworkThread { get; set; } = true;
        public bool Ready { get; set; } = true;
        public readonly Dictionary<CombatActorToken, CombatActorState> Actors = [];
        public int Emits;
        public ActionEffectData Effect;
        public readonly List<CombatActorToken> Applications = [];
        public readonly List<(CombatActorToken Target, uint Sequence, byte Index, uint Health)> Confirmations = [];
        public CombatActorToken? ThrowConfirm;
        public bool ThrowEmit, ZeroEmit;
        public Action? AfterEmit;
        public bool TryRead(CombatActorToken token, out CombatActorState? state, out string reason)
        { var found = Actors.TryGetValue(token, out state); reason = found ? "" : "Lost owned actor"; return found; }
        public uint Emit(CombatActorToken source, ActionEffectData effect)
        { Emits++; Effect = effect; AfterEmit?.Invoke(); if (ThrowEmit) throw new InvalidOperationException("Uncertain emit"); return ZeroEmit ? 0u : 4321u; }
        public uint ApplyDamage(CombatActorToken target, uint amount, uint actionId)
        {
            Applications.Add(target); var actor = Actors[target]; var applied = actor.PracticeProtected ? 0 : Math.Min(actor.Health, amount);
            Actors[target] = actor with { Health = actor.Health - applied, Alive = actor.Health > applied }; return applied;
        }
        public uint ApplyHealing(CombatActorToken target, uint amount) => throw new AssertionException("Incoming cannot heal");
        public void Confirm(CombatActorToken target, uint sequence, byte targetIndex, uint health)
        {
            Confirmations.Add((target, sequence, targetIndex, health));
            if (target == ThrowConfirm) throw new InvalidOperationException("Target confirmation uncertain");
        }
    }

    private Transport transport = null!;
    private CombatResolutionService service = null!;
    private CombatIncomingBatchRequest request = null!;
    private CombatResolutionRequest[] targets = null!;

    private void Setup(int count = 8)
    {
        transport = new(); service = new(new CombatActionCatalog([]), transport);
        var world = Guid.NewGuid(); var source = new CombatActorToken(world, 1, Guid.NewGuid(), 0x1001, 0x1001);
        transport.Actors[source] = new(source, false, false, true, true, true, false, 100000, 100000, Vector3.Zero, 0, 1);
        var id = Guid.NewGuid(); var delivery = new CombatDeliverySpec(100, .1f, 0, 0, 1, "Synthetic reference batch delivery");
        targets = Enumerable.Range(0, count).Select(i =>
        {
            var target = new CombatActorToken(world, 1, Guid.NewGuid(), (uint)(0x1100 + i), (ulong)(0x1100 + i));
            transport.Actors[target] = new(target, i == 0, true, false, true, true, i == 3, 10000, 20000, new(i, 0, 1), 0, 1);
            var incoming = IncomingDamageCalculatorTests.Fixture(target.EntityId, target.GameObjectId);
            var stages = incoming.OrderedStages!.ToArray();
            stages[0] = stages[0] with { Numerator = 85 - (int)Math.Floor(1.5m * i) };
            stages[1] = stages[1] with { Numerator = 900 - 10 * i };
            incoming = incoming with { Target = incoming.Target! with { PhysicalDefense = 1900 + 190 * i, Tenacity = 1350 + 95 * i }, OrderedStages = stages };
            return new CombatResolutionRequest(id, source, target, 100, null, new Dictionary<uint, int>(), CombatResolutionFormula.IncomingDamage,
                null, delivery, new(false, 100, "Synthetic preselected geometry"), ExclusiveResponseOwnership: true, IncomingDamage: incoming);
        }).ToArray();
        request = new(id, source, 100, delivery, targets);
    }

    [Test]
    public void EightTargetsUseOneEmissionDifferentDefensiveAmountsAndActualConfirmationIndices()
    {
        Setup(); var plan = service.PrepareIncomingBatch(request, out var prepared);
        Assert.That(plan, Is.Not.Null, prepared.Reason); Assert.That(transport.Emits, Is.Zero); Assert.That(transport.Applications, Is.Empty);
        Assert.That(plan!.Targets.Select(target => target.Amount), Is.EqualTo(new uint[] { 1377, 1345, 1298, 1268, 1222, 1193, 1149, 1120 }));
        var result = service.ApplyIncomingBatch(plan);
        Assert.That(result.State, Is.EqualTo("applied"), result.Reason); Assert.That(transport.Emits, Is.EqualTo(1));
        Assert.That(transport.Effect.Targets!.Count, Is.EqualTo(8)); Assert.That(result.GlobalSequence, Is.EqualTo(4321));
        for (var i = 0; i < 8; i++)
        {
            var entry = result.Targets[i]; var confirmed = transport.Confirmations[i];
            Assert.That(entry.TargetIndex, Is.EqualTo(i)); Assert.That(entry.Target, Is.EqualTo(targets[i].Target));
            Assert.That(confirmed.Target, Is.EqualTo(targets[i].Target)); Assert.That(confirmed.Sequence, Is.EqualTo(4321));
            Assert.That(confirmed.Index, Is.EqualTo(i)); Assert.That(confirmed.Health, Is.EqualTo(entry.Result.HealthAfter));
            Assert.That(transport.Effect.Targets[i].Id.Id, Is.EqualTo(entry.Target.GameObjectId));
            Assert.That(entry.Result.AppliedDelta, Is.EqualTo(i == 3 ? 0 : entry.Result.NominalAmount));
        }
        Assert.That(transport.Effect.Targets[3].Effects![0].Value, Is.Zero);
        Assert.That(service.ResolveIncomingBatch(request), Is.SameAs(result)); Assert.That(transport.Emits, Is.EqualTo(1));
    }

    [Test]
    public void ConflictingParentAndSingleTargetReuseNeverRepeatOrSplitTheBatch()
    {
        Setup(); var first = service.ResolveIncomingBatch(request);
        var changed = targets.ToArray(); changed[0] = changed[0] with { TargetRules = new(false, 50, "Different input") };
        var conflict = service.ResolveIncomingBatch(request with { Targets = changed });
        Assert.That(conflict.State, Is.EqualTo("conflict")); Assert.That(conflict.Targets, Is.EqualTo(first.Targets));
        Assert.That(service.Resolve(targets[0]).State, Is.EqualTo("conflict"));
        Assert.That(transport.Emits, Is.EqualTo(1)); Assert.That(transport.Applications.Count, Is.EqualTo(8));
    }

    [Test]
    public void SingleTargetExecutedFirstAlsoOwnsTheParentId()
    {
        Setup(); Assert.That(service.Resolve(targets[0]).State, Is.EqualTo("applied"));
        Assert.That(service.ResolveIncomingBatch(request).State, Is.EqualTo("conflict"));
        Assert.That(transport.Emits, Is.EqualTo(1)); Assert.That(transport.Applications.Count, Is.EqualTo(1));
    }

    [TestCase("shield")] [TestCase("context")] [TestCase("source")] [TestCase("action")]
    [TestCase("delivery")] [TestCase("base")] [TestCase("type")] [TestCase("order")]
    [TestCase("duplicate")] [TestCase("world")] [TestCase("stage-order")]
    public void OneInvalidOrMixedTargetPreventsEveryPacketAndHpWrite(string failure)
    {
        Setup(); var last = targets[7];
        var reversed = last.IncomingDamage!.OrderedStages!.ToArray(); (reversed[0], reversed[1]) = (reversed[1], reversed[0]);
        targets[7] = failure switch
        {
            "shield" => last with { IncomingDamage = last.IncomingDamage! with { ShieldAmount = 1 } },
            "context" => last with { IncomingDamage = last.IncomingDamage! with { CompleteContext = false } },
            "source" => last with { Source = last.Source with { InstanceId = Guid.NewGuid() } },
            "action" => last with { ActionId = 101 },
            "delivery" => last with { Delivery = last.Delivery with { AnimationLock = .2f } },
            "base" => last with { IncomingDamage = last.IncomingDamage! with { Base = last.IncomingDamage.Base! with { AmountBeforeTargetDefense = 9999 } } },
            "type" => last with { IncomingDamage = last.IncomingDamage! with { DamageType = IncomingDamageType.Magical } },
            "order" => last with { IncomingDamage = last.IncomingDamage! with { OrderSource = "Another order policy" } },
            "stage-order" => last with { IncomingDamage = last.IncomingDamage! with { OrderedStages = reversed } },
            "duplicate" => targets[0],
            _ => last with { Target = last.Target with { WorldId = Guid.NewGuid() } },
        };
        Assert.That(service.ResolveIncomingBatch(request).State, Is.EqualTo("unsupported"));
        Assert.That(transport.Emits, Is.Zero); Assert.That(transport.Applications, Is.Empty); Assert.That(transport.Confirmations, Is.Empty);
    }

    [Test]
    public void AdjacentMitigationCountsMayDifferWithoutChangingTheSharedRoleOrder()
    {
        Setup(); var stages = targets[7].IncomingDamage!.OrderedStages!.ToList();
        stages.Insert(4, new(IncomingDamageStageKind.Mitigation, 1, 2, "Additional target-specific synthetic mitigation"));
        targets[7] = targets[7] with { IncomingDamage = targets[7].IncomingDamage! with { OrderedStages = stages } };
        var result = service.ResolveIncomingBatch(request);
        Assert.That(result.State, Is.EqualTo("applied"), result.Reason);
        Assert.That(result.Targets[7].Result.NominalAmount, Is.EqualTo(560)); Assert.That(transport.Emits, Is.EqualTo(1));
    }

    [TestCase("health")] [TestCase("protection")] [TestCase("ownership")] [TestCase("range")]
    public void EveryTargetIsRevalidatedBeforeTheFirstSharedEmission(string change)
    {
        Setup(); var plan = service.PrepareIncomingBatch(request, out _)!; var target = targets[7].Target;
        if (change == "ownership") transport.Actors.Remove(target);
        else transport.Actors[target] = change switch
        {
            "health" => transport.Actors[target] with { Health = 9999 },
            "protection" => transport.Actors[target] with { PracticeProtected = true },
            _ => transport.Actors[target] with { Position = new(200, 0, 0) },
        };
        Assert.That(service.ApplyIncomingBatch(plan).State, Is.EqualTo("stale"));
        Assert.That(transport.Emits, Is.Zero); Assert.That(transport.Applications, Is.Empty);
    }

    [Test]
    public void PartialConfirmationRetainsIndexedOutcomesAndProcessesOtherOwnedQueuedTargetsWithoutResend()
    {
        Setup(); transport.ThrowConfirm = targets[2].Target;
        var result = service.ResolveIncomingBatch(request);
        Assert.That(result.State, Is.EqualTo("partial")); Assert.That(result.Targets[2].Result.State, Is.EqualTo("partial"));
        Assert.That(result.Targets.Where((_, i) => i != 2).All(target => target.Result.State == "applied"), Is.True);
        Assert.That(transport.Confirmations.Count, Is.EqualTo(8)); Assert.That(transport.Applications.Count, Is.EqualTo(8));
        Assert.That(service.ResolveIncomingBatch(request), Is.SameAs(result)); Assert.That(transport.Emits, Is.EqualTo(1));
        Assert.That(transport.Confirmations.Count, Is.EqualTo(8)); Assert.That(transport.Applications.Count, Is.EqualTo(8));
    }

    [TestCase(false)] [TestCase(true)]
    public void UncertainOrKnownAbsentEmissionNeverChangesHpOrAutomaticallyRetries(bool absent)
    {
        Setup(); transport.ThrowEmit = !absent; transport.ZeroEmit = absent;
        var result = service.ResolveIncomingBatch(request);
        Assert.That(result.State, Is.EqualTo(absent ? "failed" : "partial"));
        Assert.That(result.ResponseEmissionStarted, Is.EqualTo(!absent));
        Assert.That(result.Targets.All(target => target.Result.State == (absent ? "not-emitted" : "uncertain")), Is.True);
        Assert.That(service.ResolveIncomingBatch(request), Is.SameAs(result));
        Assert.That(transport.Emits, Is.EqualTo(1)); Assert.That(transport.Applications, Is.Empty); Assert.That(transport.Confirmations, Is.Empty);
    }

    [Test]
    public void ReentrantLookupDuringEmitAlreadyRetainsEmissionResponsibility()
    {
        Setup(); CombatIncomingBatchResult? duringEmit = null;
        transport.AfterEmit = () => duringEmit = service.ResolveIncomingBatch(request);
        Assert.That(service.ResolveIncomingBatch(request).State, Is.EqualTo("applied"));
        Assert.That(duringEmit!.State, Is.EqualTo("executing")); Assert.That(duringEmit.ResponseEmissionStarted, Is.True);
        Assert.That(transport.Emits, Is.EqualTo(1));
    }

    [Test]
    public void FrozenBatchCannotBeMutatedOrAppliedByAnotherServiceAndPostEmissionMovementDoesNotCancelHits()
    {
        Setup(); var plan = service.PrepareIncomingBatch(request, out _)!;
        var stages = (IncomingDamageStage[])targets[0].IncomingDamage!.OrderedStages!;
        stages[3] = stages[3] with { Numerator = 0 }; targets[1] = targets[1] with { ActionId = 999 };
        var foreign = new CombatResolutionService(new CombatActionCatalog([]), transport);
        Assert.That(foreign.ApplyIncomingBatch(plan).State, Is.EqualTo("unsupported")); Assert.That(transport.Emits, Is.Zero);
        transport.AfterEmit = () => transport.Actors[plan.Targets[7].Target.Token] = transport.Actors[plan.Targets[7].Target.Token] with { Position = new(1000, 0, 0) };
        var result = service.ApplyIncomingBatch(plan);
        Assert.That(result.State, Is.EqualTo("applied")); Assert.That(result.Targets[0].Result.NominalAmount, Is.EqualTo(1377));
        Assert.That(transport.Emits, Is.EqualTo(1));
    }

    [TestCase(0, false)] [TestCase(32, true)] [TestCase(33, false)]
    public void BatchSizeIsBoundedByTheActualNativeTargetCapacity(int count, bool accepted)
    {
        Setup(count); var result = service.ResolveIncomingBatch(request);
        Assert.That(result.State, Is.EqualTo(accepted ? "applied" : "unsupported"), result.Reason);
        Assert.That(transport.Emits, Is.EqualTo(accepted ? 1 : 0));
        if (accepted) Assert.That(transport.Confirmations[^1].Index, Is.EqualTo(31));
    }
}
