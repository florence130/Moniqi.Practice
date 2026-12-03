using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatPeriodicDefinitionsTests
{
    private static JsonDocument Sources()
    {
        for (DirectoryInfo? directory = new(TestContext.CurrentContext.TestDirectory); directory != null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, CombatPeriodicDefinitions.Evidence);
            if (File.Exists(path)) return JsonDocument.Parse(File.ReadAllText(path));
        }
        throw new FileNotFoundException("Pinned CN periodic source data must be present.");
    }

    [TestCase(16540u,28u,1895u,70,30,0)]
    [TestCase(16532u,24u,1871u,65,30,65)]
    [TestCase(137u,24u,158u,250,18,0)]
    public void ReviewedLevel90DefinitionsMatchTypedCnActionStatusAndCompleteDescription(uint id, uint job, uint status, int potency, int duration, int initial)
    {
        using var source = Sources(); var root = source.RootElement;
        Assert.That(root.GetProperty("NativeValidated").GetBoolean(), Is.False);
        Assert.That(CombatPeriodicDefinitions.TryGet(id, job, 90, out var definition, out var reason), Is.True, reason);
        var d = definition!;
        var row = root.GetProperty("Actions").EnumerateArray().Single(row => row.GetProperty("Id").GetUInt32() == id);
        var fields = row.GetProperty("Fields");
        var statusRow = root.GetProperty("Statuses").EnumerateArray().Single(row => row.GetProperty("Id").GetUInt32() == status).GetProperty("Fields");
        Assert.That(d.Source.RawExpression, Is.EqualTo(row.GetProperty("DescriptionMacro").GetString()));
        Assert.That(d.Source.RowId, Is.EqualTo(id));
        Assert.That(d.Source.GameVersion, Is.EqualTo(root.GetProperty("GameVersion").GetString()));
        Assert.That(d.Name, Is.EqualTo(row.GetProperty("Name").GetString()));
        Assert.That(d.Name, Is.EqualTo(statusRow.GetProperty("Name").GetString()));
        Assert.That(d.StatusId, Is.EqualTo(status));
        Assert.That(d.TickPotency, Is.EqualTo(potency));
        Assert.That(d.DurationSeconds, Is.EqualTo(duration));
        Assert.That(d.InitialPotency, Is.EqualTo(initial));
        Assert.That(d.BaseCastMilliseconds, Is.EqualTo(fields.GetProperty("Cast100ms").GetInt32() * 100));
        Assert.That(d.BaseRecastMilliseconds, Is.EqualTo(fields.GetProperty("Recast100ms").GetInt32() * 100));
        Assert.That(d.CooldownGroup, Is.EqualTo(fields.GetProperty("CooldownGroup").GetInt32()));
        Assert.That(d.Range, Is.EqualTo(fields.GetProperty("Range").GetInt32()));
        Assert.That(d.PrimaryCostType, Is.EqualTo(fields.GetProperty("PrimaryCostType").GetInt32()));
        Assert.That(d.PrimaryCostValue, Is.EqualTo(fields.GetProperty("PrimaryCostValue").GetInt32()));
        Assert.That(CombatPeriodicDefinitions.TryManaCost(d,10000,out var mana), Is.True);
        Assert.That(mana, Is.EqualTo(400));
        Assert.That(CombatPeriodicDefinitions.TryManaCost(d,5000,out _), Is.False);
        Assert.That(d.StatusSource, Does.Contain("aa70fc3"));
        Assert.That(CombatPeriodicDefinitions.NativeValidated, Is.False);
    }

    [Test]
    public void WrongJobLevelUnknownActionAndForgedDefinitionCannotBecomeReviewedPeriodicAction()
    {
        Assert.That(CombatPeriodicDefinitions.TryGet(16540,24,90,out _,out _), Is.False);
        Assert.That(CombatPeriodicDefinitions.TryGet(16532,24,94,out _,out _), Is.False);
        Assert.That(CombatPeriodicDefinitions.TryGet(137,33,90,out _,out _), Is.False);
        Assert.That(CombatPeriodicDefinitions.TryGet(190,28,90,out _,out _), Is.False);
        Assert.That(CombatPeriodicDefinitions.TryGet(16540,28,90,out var known,out _), Is.True);
        Assert.That(CombatPeriodicDefinitions.IsReviewed(known! with { TickPotency = 85 }), Is.False);
        Assert.That(CombatPeriodicDefinitions.TryManaCost(known! with { PrimaryCostValue=3 },10000,out _), Is.False);
    }
}
