using System.Text.Json;
using AnoMech.Core.Combat;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class CombatAiBonusTests
{
    [Test]
    public void PreviousConfigsGetDefaultsAndAnExplicitZeroSurvivesSaveAndReload()
    {
        var config = JsonSerializer.Deserialize<Configuration>("{}")!;
        var initial = config.ReadAiBonuses();
        Assert.That((initial.damagePercent, initial.healingPercent), Is.EqualTo((15, 15)));
        config.SaveAiBonuses(new() { damagePercent = 0, healingPercent = 39 });
        var reloaded = JsonSerializer.Deserialize<Configuration>(JsonSerializer.Serialize(config))!;
        var saved = reloaded.ReadAiBonuses();
        Assert.That((saved.damagePercent, saved.healingPercent), Is.EqualTo((0, 39)));
        reloaded.SaveAiBonuses(new() { damagePercent = 100, healingPercent = 0 });
        Assert.That((reloaded.AiDamageBonusPercent, reloaded.AiHealingBonusPercent), Is.EqualTo((100, 0)));
    }

    [TestCase(-1, 12)]
    [TestCase(1, -1)]
    [TestCase(101, 10)]
    [TestCase(0, 101)]
    public void InvalidOrIncompleteSettingsDoNotPartiallyReplaceThePair(int damage, int healing)
    {
        var config = new Configuration { AiDamageBonusPercent = 12, AiHealingBonusPercent = 8 };
        Assert.Throws<InvalidOperationException>(() =>
            config.SaveAiBonuses(new() { damagePercent = damage, healingPercent = healing }));
        Assert.Throws<InvalidOperationException>(() => config.SaveAiBonuses(new() { healingPercent = 5 }));
        Assert.Throws<InvalidOperationException>(() => config.SaveAiBonuses(null!));
        Assert.That((config.AiDamageBonusPercent, config.AiHealingBonusPercent), Is.EqualTo((12, 8)));
    }

    [Test]
    public void CorruptSavedFieldsFallBackIndependently()
    {
        var config = JsonSerializer.Deserialize<Configuration>("""{"AiDamageBonusPercent":-7,"AiHealingBonusPercent":0}""")!;
        Assert.That((config.AiDamageBonusPercent, config.AiHealingBonusPercent), Is.EqualTo((AiBonusSettings.DefaultDamage, 0)));
        config.AiHealingBonusPercent = int.MaxValue;
        Assert.That(config.AiHealingBonusPercent, Is.EqualTo(AiBonusSettings.DefaultHealing));
    }

    [Test]
    public void BonusIsAppliedOnceToTheFinalRollAndRetainsHitFlagsAndOriginalEvidence()
    {
        var hit = new CombatHitResult(12345, true, true, new Dictionary<string, decimal> { ["finalAmount"] = 12345, ["variance"] = .99m });
        var bonus = new CombatAiBonus(2, 15);
        var damage = bonus.Apply(hit);
        var healing = bonus.Apply(hit, healing: true);
        Assert.That((damage.Amount, healing.Amount), Is.EqualTo((12591u, 14196u)));
        Assert.That(damage.EffectFlags, Is.EqualTo(hit.EffectFlags));
        Assert.That(damage.Steps["beforeAiBonus"], Is.EqualTo(hit.Amount));
        Assert.That(damage.Steps["aiDamageBonusPercent"], Is.EqualTo(2));
        Assert.That(healing.Steps["aiHealingBonusPercent"], Is.EqualTo(15));
        Assert.That(healing.Steps["finalAmount"], Is.EqualTo(healing.Amount));
        Assert.That(healing.Steps["variance"], Is.EqualTo(.99m));
        Assert.That(hit.Steps["finalAmount"], Is.EqualTo(12345));
        Assert.That(new CombatAiBonus(0, 15).Apply(hit), Is.SameAs(hit));
        Assert.That(new CombatAiBonus(5, 0).Apply(hit, healing: true), Is.SameAs(hit));
        Assert.That(bonus.Damage(0), Is.Zero);
        Assert.That(bonus.Healing(0), Is.Zero);
        Assert.Throws<InvalidOperationException>(() => bonus.Healing(0xFFFFFF));
    }
}
