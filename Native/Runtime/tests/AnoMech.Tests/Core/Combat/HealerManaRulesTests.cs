using AnoMech.Core.Combat;
using System.Text.Json.Nodes;

namespace AnoMech.Tests;

public sealed class HealerManaRulesTests
{
    private static string Imported()
    {
        using var stream = typeof(HealerManaRules).Assembly.GetManifestResourceStream("Moniqi.Combat.HealerMana.json")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Test]
    public void FourJobImportRetainsNativeVersionOverridesAndItsLicense()
    {
        var rules = new HealerManaRules(Imported());
        Assert.That(rules.Count, Is.EqualTo(50));
        foreach (var (job, action) in new[] { (24u, 25859u), (28u, 25865u), (33u, 3594u), (40u, 24283u) })
            Assert.That(rules.TryGet(job, action, 90, out _), Is.True);
        foreach (var action in new[] { 190u, 16540u })
        {
            Assert.That(rules.TryGet(28, action, 90, out var local), Is.True);
            Assert.That((local!.BaselineCost, local.ExternalBaselineCost, local.CnCostOverridesExternal), Is.EqualTo((400u, 300u, true)));
            Assert.That(HealerManaRules.MatchesNativeCost(local, 300, 300, false), Is.False);
        }
        using var license = typeof(HealerManaRules).Assembly.GetManifestResourceStream("Moniqi.Licenses.XIVInTheShell.txt");
        Assert.That(license, Is.Not.Null);
        using var reader = new StreamReader(license!);
        Assert.That(reader.ReadToEnd(), Does.Contain("Copyright (c) 2022 miyehn"));
    }

    [Test]
    public void ImportedCostsDoNotGrantOtherJobsLevelsUnknownModifiersOrEffectCoverage()
    {
        var rules = new HealerManaRules(Imported());
        Assert.That(rules.TryGet(28, 135, 90, out _), Is.False);
        Assert.That(rules.TryGet(24, 135, 100, out _), Is.False);
        Assert.That(rules.TryGet(24, 999999, 90, out _), Is.False);
        Assert.That(rules.TryGet(24, 135, 90, out var cureII), Is.True);
        Assert.That(HealerManaRules.MatchesNativeCost(cureII!, 1000, 0, true), Is.True);
        Assert.That(HealerManaRules.MatchesNativeCost(cureII!, 1000, 0, false), Is.False);
        rules.TryGet(28, 190, 90, out var physick);
        Assert.That(HealerManaRules.MatchesNativeCost(physick!, 400, 0, true), Is.False);
        Assert.That(HealerManaRules.MatchesNativeCost(physick!, 400, -1, false), Is.False);
        Assert.That(rules.TryGet(28,185,90,out var adlo),Is.True);
        Assert.That(HealerManaRules.MatchesNativeCost(adlo!,900,900,false),Is.True);
        Assert.That(HealerManaRules.MatchesNativeCost(adlo!,900,0,false),Is.False);
    }

    [TestCase("version")]
    [TestCase("duplicate")]
    [TestCase("modifier")]
    [TestCase("override")]
    public void CorruptOrUnadaptedImportsCannotBeAdmitted(string change)
    {
        var json = JsonNode.Parse(Imported())!;
        var rules = json["Rules"]!.AsArray();
        switch (change)
        {
            case "version": json["Commit"] = "unreviewed"; break;
            case "duplicate": rules.Add(rules[0]!.DeepClone()); break;
            case "modifier": rules[0]!["CostModifier"] = "anything-free"; break;
            default: rules[0]!["CnCostOverridesExternal"] = true; break;
        }
        Assert.Throws<ArgumentException>(() => new HealerManaRules(json.ToJsonString()));
    }
}
