using AnoMech.Control;

namespace AnoMech.Tests;

public sealed class CombatSourceActionGraphTests
{
    [TestCase(70)]
    [TestCase(80)]
    [TestCase(90)]
    [TestCase(100)]
    public void EveryStandardJobHasAReachableActionCatalogAtEachSupportedLevel(int level)
    {
        using var engine = new EmbeddedJobEngine();
        var jobs = engine.Dispatch(new { op = "catalog" }).GetProperty("jobs").EnumerateArray()
            .Select(j => j.GetProperty("job").GetString()!).ToArray();
        Assert.That(jobs, Has.Length.EqualTo(21));
        Assert.That(jobs, Does.Not.Contain("BLU"));
        foreach (var job in jobs)
        {
            engine.Dispatch(new { op = "create", id = job, job, level });
            var actions = engine.Dispatch(new { op = "actions", id = job }).GetProperty("actions").EnumerateArray().ToArray();
            var keys = actions.Select(a => a.GetProperty("key").GetString()).ToHashSet();
            Assert.That(keys, Has.Count.EqualTo(actions.Length), job);
            Assert.That(keys, Is.Not.Empty, job);
            foreach (var action in actions)
                Assert.That(keys, Does.Contain(action.GetProperty("levelResolvedAction").GetString()),
                    $"{job}{level}:{action.GetProperty("key").GetString()}");
            if (job == "SMN")
                Assert.That(engine.Dispatch(new { op = "resolveAction", id = job, action = "RUBY_RITE" })
                    .GetProperty("action").GetString(), Is.EqualTo(level == 70 ? "RUBY_RUIN_III" : "RUBY_RITE"));
            engine.Dispatch(new { op = "dispose", id = job });
        }
    }
}
