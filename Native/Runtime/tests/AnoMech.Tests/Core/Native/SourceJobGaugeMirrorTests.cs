using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed unsafe class SourceJobGaugeMirrorTests
{
    [TestCase(0, false)] [TestCase(1, true)]
    public void SamuraiFollowUpGaugeProjectsOnlyActiveNamikiri(int ready, bool armed)
    {
        var state = JsonSerializer.SerializeToElement(new { job = "SAM", level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1", resources =
                new[] { "KENKI", "MEDITATION", "SETSU", "GETSU", "KA_SEN", "KAESHI_OGI_READY" }
                    .Select(key => new { key, value = key == "KAESHI_OGI_READY" ? ready : 0 }) });
        var gauge = new JobGaugeManager();
        gauge.Samurai.Kaeshi = FFXIVClientStructs.FFXIV.Client.Game.Gauge.KaeshiAction.Namikiri;
        SourceJobGaugeMirror.Project(&gauge, 34, state, samuraiFollowUps: true);
        Assert.That(gauge.Samurai.Kaeshi.ToString() == "Namikiri", Is.EqualTo(armed));
    }

    [TestCase(0, 0xe0)]
    [TestCase(1, 0xe4)]
    public void SummonerDemiGaugeMatchesRecordedResourceFlagsAndReturnPet(int cycle, int expectedFlags)
    {
        var resources = new Dictionary<string, int> { ["AETHERFLOW"] = 0, ["NEXT_DEMI_CYCLE"] = cycle,
            ["RUBY_ARCANUM"] = 1, ["TOPAZ_ARCANUM"] = 1, ["EMERALD_ARCANUM"] = 1,
            ["FIRE_ATTUNEMENT"] = 0, ["EARTH_ATTUNEMENT"] = 0, ["WIND_ATTUNEMENT"] = 0, ["ACTIVE_DEMI"] = 1 };
        var state = JsonSerializer.SerializeToElement(new { job = "SMN", level = 90,
            ruleProfile = "cn-2026.10.06-shell7.5-additions-v1",
            resources = resources.Select(pair => new { key = pair.Key, value = pair.Value, remaining = pair.Key == "ACTIVE_DEMI" ? 15 : 0 }) });
        var gauge = new JobGaugeManager();
        gauge.Summoner.ReturnSummon = 7;
        SourceJobGaugeMirror.Project(&gauge, 27, state);
        Assert.That(gauge.Summoner.ReturnSummon, Is.EqualTo(7));
        SourceJobGaugeMirror.Project(&gauge, 27, state, returnPet: 23);
        Assert.That((int)gauge.Summoner.AetherFlags, Is.EqualTo(expectedFlags));
        Assert.That(gauge.Summoner.SummonTimer, Is.EqualTo(15000));
        Assert.That(gauge.Summoner.ReturnSummon, Is.EqualTo(23));
        SourceJobGaugeMirror.Project(&gauge, 27, state, returnPet: 0);
        Assert.That(gauge.Summoner.ReturnSummon, Is.Zero);
    }

    [Test]
    public void ViperNativeGaugeDecodesTheFinisherAndBothCoilBranches()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "viper-native-followups";
        engine.Dispatch(new { op = "create", id, job = "VPR", level = 90 });
        var native = new JobGaugeManager();
        void Press(string action, double elapsed)
        {
            Assert.That(engine.Dispatch(new { op = "press", id, action, sequence = action }).GetProperty("accepted").GetBoolean(), Is.True, action);
            var state = engine.Dispatch(new { op = "advance", id, seconds = elapsed });
            Project(ref native, 41, state);
        }
        Press("STEEL_FANGS", 3);
        Press("HUNTERS_STING", 3);
        Press("FLANKSTING_STRIKE", 1);
        Assert.That(native.Viper.SerpentCombo.ToString(), Is.EqualTo("DeathRattle"));
        Press("DEATH_RATTLE", 3);
        Assert.That((int)native.Viper.SerpentCombo, Is.Zero);
        Press("VICEWINDER", 3.2);
        Assert.That(native.Viper.DreadCombo.ToString(), Is.EqualTo("Dreadwinder"));
        Press("HUNTERS_COIL", 3.2);
        Assert.That(native.Viper.DreadCombo.ToString(), Is.EqualTo("HuntersCoil"));
    }

    [TestCase(24u,"WHM","LILLIES","LILY_TIMER")]
    [TestCase(40u,"SGE","ADDERSGALL","ADDERSGALL")]
    public void RefillGaugesDisplaySourceElapsedTimeAndStopAtCap(uint job,string key,string amount,string timer)
    {
        JsonElement State(int value) => JsonSerializer.SerializeToElement(new{job=key,level=90,ruleProfile="cn-2026.10.06-shell7.5-additions-v1",
            resources=(amount==timer?new[]{new{key=amount,value,timerDuration=20d,remaining=13d}}:
                new[]{new{key=amount,value,timerDuration=0d,remaining=0d},new{key=timer,value=1,timerDuration=20d,remaining=13d}})
                .Concat(job==24?new[]{new{key="BLOOD_LILY",value=0,timerDuration=0d,remaining=0d}}:
                    new[]{new{key="ADDERSTING",value=0,timerDuration=0d,remaining=0d},new{key="EUKRASIA",value=0,timerDuration=0d,remaining=0d}})});
        var native=new JobGaugeManager();Project(ref native,job,State(1));
        Assert.That(job==24?native.WhiteMage.LilyTimer:native.Sage.AddersgallTimer,Is.EqualTo(7000));
        Project(ref native,job,State(3));
        Assert.That(job==24?native.WhiteMage.LilyTimer:native.Sage.AddersgallTimer,Is.Zero);
    }

    [TestCase(24u,"WHM","AFFLATUS_SOLACE",6470)]
    [TestCase(40u,"SGE","DRUOCHOLE",7000)]
    public void ActualSourceRefillEventsDriveTheNativeElapsedRing(uint job,string key,string spender,int expected)
    {
        using var engine=new EmbeddedJobEngine();var id="refill-"+key;
        engine.Dispatch(new{op="create",id,job=key,level=90});
        if(job==24)
        {
            Assert.That(engine.Dispatch(new{op="press",id,action="GLARE_III",sequence="combat"}).GetProperty("accepted").GetBoolean(),Is.True);
            engine.Dispatch(new{op="advance",id,seconds=3});
        }
        Assert.That(engine.Dispatch(new{op="press",id,action=spender,sequence="spend"}).GetProperty("accepted").GetBoolean(),Is.True);
        var state=engine.Dispatch(new{op="advance",id,seconds=7});
        var native=new JobGaugeManager();Project(ref native,job,state);
        Assert.That(job==24?native.WhiteMage.LilyTimer:native.Sage.AddersgallTimer,Is.EqualTo(expected));
    }

    [Test]
    public void EveryActualSourceJobSnapshotProjectsBeforeAndAfterAnActionWithoutChangingItsRules()
    {
        using var engine=new EmbeddedJobEngine();
        var sourceJobs=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray().ToArray();
        Assert.That(sourceJobs,Has.Length.EqualTo(21));
        foreach(var job in CombatJobCatalog.Jobs)
        {
            var id="gauge-"+job.Key;
            var state=engine.Dispatch(new{op="create",id,job=job.Key,level=90});
            var native=new JobGaugeManager();
            Assert.DoesNotThrow(()=>Project(ref native,job.JobId,state),job.Key);
            var input=sourceJobs.Single(j=>j.GetProperty("job").GetString()==job.Key).GetProperty("probeAction").GetString();
            Assert.That(engine.Dispatch(new{op="press",id,action=input,sequence="gauge-action"}).GetProperty("accepted").GetBoolean(),Is.True,job.Key);
            state=engine.Dispatch(new{op="advance",id,seconds=5});
            Assert.DoesNotThrow(()=>Project(ref native,job.JobId,state),job.Key);
            Assert.That(state.GetProperty("job").GetString(),Is.EqualTo(job.Key));
            engine.Dispatch(new{op="dispose",id});
        }
    }

    private static void Project(ref JobGaugeManager value,uint job,JsonElement state)
    { fixed(JobGaugeManager* pointer=&value) SourceJobGaugeMirror.Project(pointer,job,state); }

    [Test]
    public void ChangedSourceIdentityOrInvalidResourcesCannotPartiallyWriteTheGauge()
    {
        var native=new JobGaugeManager(); native.Warrior.BeastGauge=37;
        var state=JsonSerializer.SerializeToElement(new{job="WAR",level=90,ruleProfile="cn-2026.10.06-shell7.5-additions-v1",resources=new[]{new{key="BEAST_GAUGE",value=101}}});
        Assert.Throws<InvalidOperationException>(()=>Project(ref native,21,state));
        Assert.That(native.Warrior.BeastGauge,Is.EqualTo(37));
        var other=JsonSerializer.SerializeToElement(new{job="PLD",level=90,resources=Array.Empty<object>()});
        Assert.Throws<InvalidOperationException>(()=>Project(ref native,21,other));
        Assert.That(native.Warrior.BeastGauge,Is.EqualTo(37));
    }
}
