using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatPetRuleTests
{
    private static CombatPetCommandDocument Commands => PetRuleDocument.Read<CombatPetCommandDocument>("PetCommands");
    private static CombatPetCommandDocument Effects => PetRuleDocument.Read<CombatPetCommandDocument>("PetCommandEffects");

    [Test]
    public void SummonLookupIncludesMergedPersistentAndTimedCommandsOnlyForTheirJob()
    {
        var catalog = CombatTimedSummonRules.Embedded;
        foreach (var rule in catalog.Rules)
        {
            Assert.That(catalog.SupportsJob(rule.Job), Is.True);
            foreach (var helper in rule.Helpers)
            {
                Assert.That(catalog.Helper(rule.Job, helper.Key), Is.True);
                var follows = catalog.Rules.Any(r => r.Job == rule.Job && r.FollowTarget && r.Helpers.Any(h => h.Key == helper.Key));
                Assert.That(catalog.FollowsTarget(rule.Job, helper.Key), Is.EqualTo(follows));
                Assert.That(catalog.Helper("WAR", helper.Key), Is.False);
            }
        }
        Assert.That(catalog.SupportsJob("WAR"), Is.False);
    }

    [Test]
    public void OnlyCounterBasedSummonsCanOutliveTheFinalAttack()
    {
        var rules = CombatTimedSummonRules.Embedded;
        foreach (var rule in rules.Rules)
        {
            Assert.That(rules.Find(rule.Job, rule.Resource, 0), Is.Null);
            Assert.That(rules.FindActive(rule.Job, rule.Resource, -1, timerActive: true), Is.Null);
            var active = rules.FindActive(rule.Job, rule.Resource, 0, timerActive: true);
            Assert.That(active, Is.EqualTo(rule.Value == 0 ? rule : null));
            Assert.That(rules.Find(rule.Job, rule.Resource, Math.Max(1, rule.Value)), Is.SameAs(rule));
        }
    }

    [TestCase(6u, 803u, 805u)]
    [TestCase(15u, 16550u, 16551u)]
    public void SameButtonResolvesOnTheCurrentFairyOnly(uint pet, uint dawn, uint illumination)
    {
        var commands = CombatPetCommandRules.Embedded;
        var summon = CombatTimedSummonRules.Embedded.Rules.Single(r => r.Job == "SCH" && r.PetRow == pet);
        foreach (var (key, action) in new[] { ("WHISPERING_DAWN", dawn), ("FEY_ILLUMINATION", illumination) })
        {
            var variant = commands.FindVariant("SCH", key, 90, pet, summon.Resource);
            Assert.That(variant?.EffectActionId, Is.EqualTo(action));
            Assert.That(commands.FindVariant("SCH", key, 90, pet, "other"), Is.Null);
            Assert.That(summon.Helpers.Count(h => h.ActionId == action && h.Key == key), Is.EqualTo(1));
        }
    }

    [Test]
    public void ChannelHasOneRecipientAndOneEmitterWithIndependentStatusIds()
    {
        var rules = CombatPetCommandRules.Embedded;
        var channel = rules.FindAction("SCH", 7437, 70)!;
        Assert.That(rules.FindAction("SCH", 7437, 69), Is.Null);
        Assert.That(rules.FindVariant("SCH", "AETHERPACT", 100, 15), Is.Null);
        Assert.That((channel.EffectActionId, channel.CancelActionId, channel.ContinuousRange), Is.EqualTo((7438u, 7869u, 30f)));
        Assert.That(channel.Statuses!.Select(s => (s.Placement, s.StatusId)),
            Is.EquivalentTo(new[] { ("recipient", (ushort)1223), ("pet", (ushort)1222) }));
    }

    [Test]
    public void BrokenChannelsAndDuplicateVariantsAreRejectedBeforeProjection()
    {
        var effects = Effects;
        var rule = effects.Rules.Single(r => r.EffectKind == "channel");
        var target = rule.Statuses!.Single(s => s.Placement == "recipient");
        foreach (var invalid in new[] { rule with { CancelActionId = 0 }, rule with { ContinuousRange = 0 },
            rule with { PartyArea = true }, rule with { Statuses = [target, target] }, rule with { Statuses = [] } })
            Assert.Throws<InvalidDataException>(() => new CombatPetCommandRules(Commands, effects with { Rules = [invalid] }));
        Assert.Throws<InvalidDataException>(() => new CombatPetCommandRules(Commands, effects with { Rules = [rule, rule] }));
        Assert.Throws<ArgumentException>(() => new CombatPetCommandRules(JsonSerializer.Serialize(Commands with { SourceCommit = "other" })));
    }
}
