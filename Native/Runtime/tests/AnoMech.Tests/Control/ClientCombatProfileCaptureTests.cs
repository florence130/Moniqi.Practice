using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios.Training;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class ClientCombatProfileCaptureTests
{
    private static void Set(ClientCombatRuntime runtime,string name,object value)=>
        typeof(ClientCombatRuntime).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(runtime,value);

    [Test]
    public void AllStandardJobsReportCapturedPreviewWithoutEnablingLegacyCombat()
    {
        FakeGame.Install();using var game=new Game();using var runtime=new ClientCombatRuntime(game);
        foreach(var job in CombatJobCatalog.Jobs.Select(j=>j.JobId))
        {
            var request=CombatAttributeProfileTests.Request(job);
            var dsr=CombatAttributeProfile.Compose(request);
            var current=CombatAttributeProfile.Compose(request with{Profile=CombatAttributeProfile.Unsynced100});
            Set(runtime,"attributeCapture",new CombatAttributeObservation(1,2,DateTimeOffset.UtcNow,current,dsr,"test",new string('a',64)));
            Set(runtime,"attributeCaptureReason","Panel cross-check succeeded.");
            Set(runtime,"reason","Only unsynced healer profiles supported");
            Assert.That(runtime.CapturedProfileOutcome.Succeeded,Is.True,job.ToString());
            Assert.That(runtime.CapturedProfileOutcome.Message,Does.Contain("not an active"));
            Assert.That(runtime.ProfileReady,Is.False);
            Assert.That(runtime.Capture().reason,Is.EqualTo("Panel cross-check succeeded."));
            Assert.That(runtime.Capture().numericProfile,Is.Empty);
            Assert.That(ClientCombatRuntime.NumericalTrainingLevel,Is.EqualTo(100));
        }
    }

    [Test]
    public void RefreshInsidePracticeClearsOldCaptureAndCannotReportItAsFresh()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        using var runtime=new ClientCombatRuntime(game);
        var attrs=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(23));
        Set(runtime,"attributeCapture",new CombatAttributeObservation(1,2,DateTimeOffset.UtcNow,attrs,attrs,"old",new string('a',64)));
        game.ZoneIn(TrainingZone.Instance,SessionMode.Local);fake.Frame(.016f,game.Tick);
        var result=runtime.RefreshProfile();
        Assert.That(result.Succeeded,Is.False);
        Assert.That(result.Message,Does.Contain("before entering a local world"));
        Assert.That(runtime.HasActualDsrCapture,Is.False);
        Assert.That(runtime.Capture().state,Is.EqualTo("unavailable"));
    }

    [Test]
    public void MissingCaptureIsNotSuccessful()
    {
        FakeGame.Install();using var game=new Game();using var runtime=new ClientCombatRuntime(game);
        Assert.That(runtime.CapturedProfileOutcome.Succeeded,Is.False);
        Assert.That(runtime.ProfileReady,Is.False);
    }
}
