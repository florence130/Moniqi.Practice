using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatAllJobNumericalReferenceTests
{
    public static IEnumerable<TestCaseData> Profiles => CombatAttributeRules.Embedded.Jobs
        .SelectMany(job => new[] { 90, 100 }.Select(level => new TestCaseData(job.JobId, level)));

    [TestCaseSource(nameof(Profiles))]
    public void ExportActualCalculatorVectorsForIndependentReferences(uint job, int level)
    {
        var request = CombatAttributeProfileTests.Request(job);
        if (level == 100) request = request with { Profile = CombatAttributeProfile.Unsynced100 };
        var a = CombatAttributeProfile.Compose(request);
        var rule = CombatAttributeRules.Embedded.Jobs.Single(j => j.JobId == job);
        var caster = rule.PrimaryStat is 4 or 5;
        var formula = caster ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage;
        var profile = level == 90 ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100;
        var vectors = new List<object>();
        var inputs = new List<CombatHitInput>();
        foreach (var potency in new[] { 50m, 100m, 160m, 300m, 400m, 1300m })
            inputs.Add(new(profile, 1, "direct", potency, 0, potency, [new("reference-self", 1.1m), new("reference-party", 1.06m)],
                potency == 300 ? .5m : 1, 0, 0, false, false, true, true, false, false, false, 0, 1, 2, a.HitAttributes));
        foreach (var speedName in new[] { "sks", "sps", "unscaled" })
        {
            var stat = speedName == "sks" ? a.HitAttributes.SkillSpeed : speedName == "sps" ? a.HitAttributes.SpellSpeed : a.Numeric.BaseSub;
            var speed = (1000 + decimal.Floor(130m * (stat - a.Numeric.BaseSub) / a.Numeric.LevelDiv)) / 1000;
            inputs.Add(inputs[0] with { Component = "periodic", BasePotency = 45 * speed, EffectivePotency = 45 * speed, Periodic = new(45, speedName) });
        }
        inputs.Add(CombatAutoSettlementTests.Input(a));
        foreach (var input in inputs)
        foreach (var outcome in new[] { "N", "C", "D", "CD", "forcedC", "forcedCD" })
        foreach (var variance in new[] { .95m, 1m, 1.05m })
        {
            var forced = outcome.StartsWith("forced");
            var crit = outcome.Contains('C');
            var direct = outcome.Contains('D');
            var n = input with { ForceCritical = forced, ForceDirect = forced && direct,
                CriticalRateBonus = forced ? .1m : crit ? 1 : 0, DirectRateBonus = forced ? .2m : direct ? 1 : 0 };
            var rolls = new CombatHitRolls(crit && !forced ? 0 : .999m, direct && !forced ? 0 : .999m, variance);
            var hit = n.Component switch
            {
                "auto" => CombatAutoSettlement.Damage(level == 90 ? CombatAutoSettlement.Level90 : CombatAutoSettlement.Level100, a.Numeric, a, n, rolls),
                "periodic" => CombatPeriodicSettlement.Damage(level == 90 ? CombatPeriodicSettlement.Level90 : CombatPeriodicSettlement.Level100, a.Numeric, formula, n, rolls),
                _ => CombatHitSettlement.Direct(a.Numeric, formula, n, rolls)
            };
            Assert.That(hit.Critical, Is.EqualTo(crit));
            Assert.That(hit.Direct, Is.EqualTo(direct));
            vectors.Add(new { job, level, component = n.Component, outcome, forcedCritical = n.ForceCritical,
                forcedDirect = n.ForceDirect, critBonus = n.CriticalRateBonus, dhBonus = n.DirectRateBonus,
                steps = hit.Steps, amount = hit.Amount });
        }
        var directory = Environment.GetEnvironmentVariable("MONIQI_NUMERICAL_REFERENCE_EXPORT");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, $"job-{job}-{level}.json");
            using var stream = new FileStream(path, FileMode.CreateNew);
            JsonSerializer.Serialize(stream, new { origin = "synthetic-native-calculator; no game actors or HP observations", job, level, vectors });
        }
        Assert.That(vectors, Has.Count.EqualTo(180));
    }
}
