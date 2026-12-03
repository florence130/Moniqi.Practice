using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class IncomingDamageCalculatorTests
{
    internal static IncomingDamageInput Fixture(uint entity = 0x1002, ulong gameObjectId = 0x1002) => new(
        new(100, 10000, "fixture-only", "Explicit synthetic pre-target-defense HP base; not a DSR value"),
        new(entity, gameObjectId, 90, 1900, 3800, 1350, true, "Explicit synthetic target attributes", "fixture-only"),
        IncomingDamageType.Physical,
        new IncomingDamageStage[]
        {
            new(IncomingDamageStageKind.Defense, 85, 100, "Reference level90 defense relation"),
            new(IncomingDamageStageKind.Tenacity, 900, 1000, "Reference incoming TEN relation, not outgoing TEN"),
            new(IncomingDamageStageKind.Passive, 80, 100, "Explicit synthetic passive factor"),
            new(IncomingDamageStageKind.Mitigation, 90, 100, "Explicit synthetic mitigation snapshot"),
            new(IncomingDamageStageKind.Variance, 1, 1, "Explicit non-random fixture outcome"),
            new(IncomingDamageStageKind.Split, 1, 2, "Explicit fixture two-way split"),
            new(IncomingDamageStageKind.Falloff, 1, 2, "Explicit fixture target falloff"),
        }, true, "Fixture explicitly declares sequential floors in this order; not calibrated native order", 0, "Explicit absence of shields");

    [Test]
    public void TargetDefenseIncomingTenacityPassiveAndMitigationAreIndependentStages()
    {
        var result = IncomingDamageCalculator.Calculate(Fixture());
        Assert.That(result.Supported, Is.True, result.Reason);
        Assert.That(result.Steps["Defense:1"], Is.EqualTo(8500));
        Assert.That(result.Steps["Tenacity:1"], Is.EqualTo(7650));
        Assert.That(result.Steps["Passive:1"], Is.EqualTo(6120));
        Assert.That(result.Steps["Mitigation:1"], Is.EqualTo(5508));
        Assert.That(result.HealthDamage, Is.EqualTo(1377));
        Assert.That(result.NativeValidated, Is.False);
    }

    [Test]
    public void MagicUsesMagicDefenseAndNonTankTenacityCannotReduceDamage()
    {
        var input = Fixture(); var stages = input.OrderedStages!.ToArray();
        stages[0] = stages[0] with { Numerator = 70 };
        stages[1] = stages[1] with { Numerator = 1000 };
        var result = IncomingDamageCalculator.Calculate(input with { DamageType = IncomingDamageType.Magical,
            Target = input.Target! with { TenacityApplies = false }, OrderedStages = stages });
        Assert.That(result.Supported, Is.True, result.Reason);
        Assert.That(result.HealthDamage, Is.EqualTo(1260));
        Assert.That(IncomingDamageCalculator.Calculate(input with { DamageType = IncomingDamageType.Magical }).Supported, Is.False);
    }

    [Test]
    public void ExplicitOrderFloorsEachStageAndShieldIsAnHpAmountAfterMitigation()
    {
        var input = Fixture();
        var small = IncomingDamageCalculator.Calculate(input with { Base = input.Base! with { AmountBeforeTargetDefense = 103 } });
        Assert.That(small.HealthDamage, Is.EqualTo(13));
        var shield = IncomingDamageCalculator.Calculate(input with { ShieldAmount = 1000, ShieldSource = "Synthetic exact remaining shield HP" });
        Assert.That(shield.BeforeShield, Is.EqualTo(1377));
        Assert.That(shield.ShieldAbsorbed, Is.EqualTo(1000));
        Assert.That(shield.HealthDamage, Is.EqualTo(377));
        var full = IncomingDamageCalculator.Calculate(input with { ShieldAmount = 2000 });
        Assert.That(full.HealthDamage, Is.Zero); Assert.That(full.ShieldAbsorbed, Is.EqualTo(1377));
    }

    [TestCase(IncomingDamageStageKind.Defense)] [TestCase(IncomingDamageStageKind.Tenacity)]
    [TestCase(IncomingDamageStageKind.Passive)] [TestCase(IncomingDamageStageKind.Mitigation)]
    [TestCase(IncomingDamageStageKind.Variance)] [TestCase(IncomingDamageStageKind.Split)] [TestCase(IncomingDamageStageKind.Falloff)]
    public void MissingStageNeverDefaultsToNoReduction(IncomingDamageStageKind missing)
    {
        var input = Fixture();
        Assert.That(IncomingDamageCalculator.Calculate(input with { OrderedStages = input.OrderedStages!.Where(stage => stage.Kind != missing).ToArray() }).Supported, Is.False);
    }

    [Test]
    public void MissingBaseUnknownContextWrongLevelAndUnestablishedFactorsAreRejected()
    {
        var input = Fixture();
        foreach (var invalid in new[] { input with { Base = null }, input with { CompleteContext = false }, input with { OrderSource = "" },
                     input with { Target = null }, input with { Target = input.Target! with { Level = 100 } },
                     input with { Target = input.Target! with { GameVersion = "other-build" } },
                     input with { ShieldSource = "" }, input with { DamageType = (IncomingDamageType)99 } })
            Assert.That(IncomingDamageCalculator.Calculate(invalid).Supported, Is.False);
        var stages = input.OrderedStages!.ToArray();
        stages[1] = stages[1] with { Numerator = 888 };
        Assert.That(IncomingDamageCalculator.Calculate(input with { OrderedStages = stages }).Supported, Is.False);
        stages = input.OrderedStages!.ToArray(); stages[4] = stages[4] with { Numerator = 2 };
        Assert.That(IncomingDamageCalculator.Calculate(input with { OrderedStages = stages }).Supported, Is.False);
        stages = input.OrderedStages!.ToArray(); stages[3] = stages[3] with { Source = "" };
        Assert.That(IncomingDamageCalculator.Calculate(input with { OrderedStages = stages }).Supported, Is.False);
    }
}
