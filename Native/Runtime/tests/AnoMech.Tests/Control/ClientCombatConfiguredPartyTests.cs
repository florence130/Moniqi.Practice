using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Training;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class ClientCombatConfiguredPartyTests
{
    [TestCase(true)] [TestCase(false)]
    public void SelectionUsesTheDutyRosterInsteadOfTheCapturedOutsideParty(bool training)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(training?TrainingZone.Instance:DsrZone.Instance,SessionMode.Local);
        fake.Frame(.016f,game.Tick);
        using var runtime=new ClientCombatRuntime(game);
        foreach(var job in CombatJobCatalog.Jobs.Select(j=>j.JobId))
        {
            var captured=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(job) with{PartyBonusPercent=4});
            var observation=new CombatAttributeObservation(1,1,DateTimeOffset.UtcNow,captured,captured,"Offline configured party fixture");
            typeof(ClientCombatRuntime).GetField("attributeCapture",BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(runtime,observation);
            var jobs=runtime.ConfiguredAttributeParty();
            Assert.That(jobs,Has.Count.EqualTo(training?1:8),job.ToString());
            Assert.That(jobs,Does.Contain(job));
            Assert.That(CombatConfiguredPartyAttributes.Bonus(jobs),Is.EqualTo(training?0:5));
            Assert.That(observation.Dsr90.PartyBonusPercent,Is.EqualTo(4));
        }
    }

    [Test]
    public void OfflineWorldCannotSupplyAConfiguredAttributeParty()
    {
        FakeGame.Install();using var game=new Game();using var runtime=new ClientCombatRuntime(game);
        Assert.Throws<InvalidOperationException>(()=>runtime.ConfiguredAttributeParty());
    }
}
