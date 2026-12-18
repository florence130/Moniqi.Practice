using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatTimedSummonBridgeTests
{
    [TestCase(90, 17915u)]
    [TestCase(100, 36933u)]
    public void EsteemRetainsOneEmitterThroughTheSourceTimer(int level, uint finisher)
    {
        var rolls = 0;
        NumericalPet("DRK", level, () => { rolls++; return new(.999m, .999m, 1); });
        SummonNumerical("DRK");
        var shadow = model!.Summons.Single();
        Assert.That(shadow.State, Is.EqualTo("ready"), shadow.Reason);
        Assert.That(shadow.PetRow, Is.EqualTo(17));
        Assert.That(shadow.ModelCharaId, Is.EqualTo(2621));
        var pawn = shadow.Pawn!;
        Assert.That(pawn.EntityId, Is.Not.EqualTo(source.EntityId));
        Advance(20);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Resource("ESTEEM_TRACKER"), Is.Zero);
        Assert.That(model.Summons.Single().Pawn, Is.EqualTo(pawn));
        var hits = results.Where(r => r.FormulaRevision == CombatPetSettlement.Revision).ToArray();
        Assert.That(hits.Select(r => r.ActionId), Is.EqualTo(new uint[] { 17904, 25881, 17908, 17909, finisher }));
        Assert.That(hits.All(r => r.SourceEntityId == source.EntityId && r.NativeEmitterEntityId == pawn.EntityId &&
            r.TargetEntityId == target.EntityId && r.State == "applied"), Is.True);
        Assert.That(rolls, Is.EqualTo(5));
        var step = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 38512);
        Assert.That(step.Source, Is.EqualTo(pawn.EntityId));
        Assert.That(step.Effect.SourceSequence, Is.Zero);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 16472), Is.EqualTo(1));
        Advance(2.1);
        Assert.That(model.Summons, Is.Empty);
        Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId), Is.Empty);
        Assert.That(rolls, Is.EqualTo(5));
    }

    [Test]
    public void CancelledLivingShadowNeverClaimsAnEmitter()
    {
        NumericalPet("DRK", 90, () => throw new InvalidOperationException("Cancelled shadow rolled damage."));
        Assert.That(model!.Press("LIVING_SHADOW", "cancel-shadow", [source], true, true), Is.True);
        Assert.That(model.Summons, Is.Empty);
        Assert.That(model.CancelInput("cancel-shadow"), Is.True);
        Assert.That(model.CompleteInput("cancel-shadow"), Is.False);
        Advance(23);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Summons, Is.Empty);
        Assert.That(model.PendingSummonEvents, Is.Zero);
        Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId), Is.Empty);
    }

    [Test]
    public void SourceDeathClearsPendingShadowWithoutAnotherModelTick()
    {
        NumericalPet("DRK", 90, () => throw new InvalidOperationException("Unready shadow rolled damage."));
        fake.BattleCharas.PacketSpawnFrames = (4, 4);
        SummonNumerical("DRK");
        model!.Advance(7);
        Assert.That(model.PendingSummonEvents, Is.EqualTo(1));
        Assert.That(caster.Die(27974), Is.True);
        Assert.That(model.Summons, Is.Empty);
        Assert.That(model.PendingSummonEvents, Is.Zero);
    }
}
