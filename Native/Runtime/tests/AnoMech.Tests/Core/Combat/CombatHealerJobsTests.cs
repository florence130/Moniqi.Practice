using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatHealerJobsTests
{
    private static CombatActionCatalog Catalog()
    {
        using var source = typeof(CombatActionCatalog).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json")!;
        using var reader = new StreamReader(source);
        return CombatActionCatalog.FromJson(reader.ReadToEnd());
    }

    [TestCase(24u, 26u)] [TestCase(28u, 69u)] [TestCase(33u, 125u)] [TestCase(40u, 369u)]
    public void ExplicitInstalledHealerDefinitionBuildsCurrentAndProjectedProfile(uint job, uint trait)
    {
        var definition = CombatHealerJobs.Find(job)!;
        Assert.That(definition.TraitId, Is.EqualTo(trait));
        var input = new CombatProfileInput("CN", job, 90, false,
            new Dictionary<uint, int> { [5] = 2769, [44] = 1754, [19] = 400 }, 122, 120, 115, 1.3m,
            "Test supplied typed trait evidence", new(true, new Dictionary<uint, int> { [5] = -17 },
                new Dictionary<string, IReadOnlyDictionary<uint, int>>(), []), true, [], JobDefinition: definition);
        var result = CombatProfileBuilder.Build(input);
        Assert.That(result.CurrentCoverage && result.ProjectedCoverage, Is.True);
        Assert.That(result.Current!.MainStat, Is.EqualTo(2769));
        Assert.That(result.Projected605!.MainStat, Is.EqualTo(2752));
        Assert.That(CombatProfileBuilder.Build(input with { JobDefinition = definition with { TraitId = 999 } }).Current, Is.Null);
        Assert.That(CombatProfileBuilder.Build(input with { JobId = 25 }).Current, Is.Null);
        Assert.That(CombatProfileBuilder.Build(input with { CurrentAttributes = new Dictionary<uint, int> { [44] = 1754, [19] = 400 } }).Current, Is.Null);
        Assert.That(CombatHealerJobs.CanProject605(job, job, 90, 605), Is.True);
        Assert.That(CombatHealerJobs.CanProject605(job, 27, 90, 605), Is.False);
        Assert.That(CombatHealerJobs.CanProject605(job, job, 90, 600), Is.False);
    }

    [TestCase(24u, 25859u, 310)] [TestCase(24u, 135u, 800)]
    [TestCase(28u, 190u, 450)] [TestCase(33u, 3596u, 150)]
    [TestCase(33u, 3610u, 800)] [TestCase(40u, 24284u, 450)]
    public void CommonDispatchUsesInstalledCatalogExpressionAndExactJobGlobals(uint job, uint action, int expectedPotency)
    {
        Catalog().TryGet(action, out var spec);
        var globals = new Dictionary<uint, int> { [68] = (int)job, [72] = 90 };
        Assert.That(CombatHealerJobs.ActionRejection(job, job, 90, true, true, 90, spec, globals), Is.Null);
        Assert.That(spec!.Effects[0].TryResolvePotency(globals, out var potency, out _), Is.True);
        Assert.That(potency, Is.EqualTo(expectedPotency));
        Assert.That(CombatHealerJobs.ActionRejection(job, job, 90, true, false, 90, spec, globals), Is.Not.Null);
        Assert.That(CombatHealerJobs.ActionRejection(job, job, 90, true, true, 91, spec, globals), Is.Not.Null);
        Assert.That(CombatHealerJobs.ActionRejection(job, job == 28 ? 24u : 28u, 90, true, true, 90, spec, globals), Is.Not.Null);
        globals[68] = 27;
        Assert.That(CombatHealerJobs.ActionRejection(job, job, 90, true, true, 90, spec, globals), Is.Not.Null);
    }

    [TestCase(24u, 120u)] [TestCase(24u, 124u)] [TestCase(24u, 16532u)]
    [TestCase(24u, 16531u)] [TestCase(33u, 3594u)] [TestCase(40u, 24312u)] [TestCase(40u, 999999u)]
    public void ProcAoeDotGaugeAndKardiaActionsCannotBecomePartialDirectResponses(uint job, uint action)
    {
        Catalog().TryGet(action, out var spec);
        Assert.That(CombatHealerJobs.ActionRejection(job, job, 90, true, true, 90, spec,
            new Dictionary<uint, int> { [68] = (int)job, [72] = 90 }), Is.Not.Null);
    }

    [Test]
    public void CurePrimaryRequiresExactExplicitCompanionCoverage()
    {
        Catalog().TryGet(120, out var cure);
        var globals = new Dictionary<uint, int> { [68] = 24, [72] = 90 };
        Assert.That(cure!.Effects, Has.Length.EqualTo(1));
        Assert.That(CombatHealerJobs.ActionRejection(24, 24, 90, true, true, 2, cure, globals,
            [CombatSecondaryEffects.CureFreecure]), Is.Null);
        Assert.That(CombatHealerJobs.ActionRejection(24, 24, 90, true, true, 2, cure, globals), Is.Not.Null);
        var unknown = cure with { SecondaryEffects = [cure.SecondaryEffects![0] with { Key = CombatSecondaryEffects.UnknownDescription }] };
        Assert.That(CombatHealerJobs.ActionRejection(24, 24, 90, true, true, 2, unknown, globals,
            [CombatSecondaryEffects.CureFreecure, CombatSecondaryEffects.UnknownDescription]), Is.Not.Null);
    }

    [Test]
    public void LegacySchInputCannotBeRelabelledAsAnotherJob()
    {
        Assert.That(CombatHealerJobs.Matches(24, CombatHealerJobs.Find(28)), Is.False);
        Assert.That(CombatHealerJobs.Find(27), Is.Null);
        Assert.That(CombatHealerJobs.CanProject605(27, 27, 90, 605), Is.False);
    }
}
