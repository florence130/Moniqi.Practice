using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
using RulesPhase=AnoMech.Scenarios.Dsr.Rules.Phase;

namespace AnoMech.Tests;

public sealed class DsrPinnedDevelopmentRouteTests
{
    [Test]
    public void CatalogAddsExactlyNineClearlyUncalibratedEntriesWithoutReplacingAnyOriginalId()
    {
        var presets=DsrDuty.Starts;var development=presets.Where(p=>p.ProfileSet==DsrProfileSet.PinnedDevelopment).ToArray();
        Assert.That(development,Has.Length.EqualTo(9));Assert.That(presets.Select(p=>p.Id).Distinct().Count(),Is.EqualTo(22));
        Assert.That(development.Select(p=>p.Start),Is.EquivalentTo(Enum.GetValues<DsrStart>()));
        Assert.That(development.All(p=>p.Name.Contains("未校准开发")&&p.Id==p.Start+":PinnedDevelopment"),Is.True);
        foreach(var start in Enum.GetValues<DsrStart>())
        {
            var legacy=presets.Single(p=>p.Id==start.ToString());Assert.That(legacy.ProfileSet,Is.EqualTo(DsrProfileSet.Independent));
            Assert.That(legacy.Profile,Is.EqualTo(SanctityRouteProfile.LegacyPractice));Assert.That(legacy.SoulProfile,Is.EqualTo(SoulTetherProfile.LegacyPractice));
            Assert.That(legacy.WrathProfile,Is.EqualTo(WrathProfile.LegacyPractice));Assert.That(legacy.WrothProfile,Is.EqualTo(WrothFlameProfile.LegacyPractice));
        }
    }
    [TestCaseSource(nameof(AllStarts))]
    public void EveryDevelopmentCatalogEntryActuallyStartsTheSelectedPhaseAndReportsASeparatePlainDamagePhase(DsrStart start)
    {
        using var f=new Fixture();var id=start+":PinnedDevelopment";var advertised=f.Duty.Describe().phases.Single(p=>p.id==id);
        Assert.That(advertised.available,Is.True);Assert.That(advertised.validation,Does.Contain("未校准开发集合"));
        f.Start(id);var s=f.Scenario;Assert.That(s.Encounter.Time,Is.GreaterThan(0));
        Assert.That(s.Encounter.Phase,Is.EqualTo((RulesPhase)start));Assert.That(f.Duty.CurrentPhaseId,Is.EqualTo(id));
        Assert.That(s.CurrentPhaseId,Is.EqualTo(start.ToString()));Assert.That(f.Game.World.DamageContext.Phase,Is.EqualTo(start.ToString()));
        AssertPinned(s);Assert.That(s.Name,Does.Contain("PinnedDevelopment"));AssertStamp(f,id,start);
    }
    [TestCaseSource(nameof(AllStarts))]
    public void JumpAndRestartKeepTheChosenCollectionAndSelectedStartingPhase(DsrStart start)
    {
        using var f=new Fixture();f.Start("P1Knights:PinnedDevelopment");var first=f.Scenario;
        f.Duty.Jump(start+":PinnedDevelopment",73,result=>Assert.That(result.Succeeded,Is.True));f.Frames(3);
        Assert.That(f.Scenario,Is.Not.SameAs(first));Assert.That(f.Duty.CurrentPhaseId,Is.EqualTo(start+":PinnedDevelopment"));AssertPinned(f.Scenario);
        var selected=f.Scenario;var referenceSeed=selected.Encounter.Seed;
        f.Duty.Restart(73,result=>Assert.That(result.Succeeded,Is.True));f.Frames(3);
        Assert.That(f.Scenario,Is.Not.SameAs(selected));Assert.That(f.Scenario.Encounter.Seed,Is.EqualTo(referenceSeed));
        Assert.That(f.Scenario.Encounter.Phase,Is.EqualTo((RulesPhase)start));AssertPinned(f.Scenario);AssertStamp(f,start+":PinnedDevelopment",start);
    }
    [TestCase(DsrStart.P1Knights,DsrStart.P1PureHeart)]
    [TestCase(DsrStart.P2Thordan,DsrStart.P3Nidhogg)]
    [TestCase(DsrStart.P6Dragons,DsrStart.P7DragonKing)]
    public void NaturalCompletionUsesTheSameEncounterPartyAndCollectionButTheNextPlainDamageKey(DsrStart from,DsrStart to)
    {
        using var f=new Fixture();f.Start(from+":PinnedDevelopment");var s=f.Scenario;
        if(from==DsrStart.P6Dragons)f.Advance(18);
        var encounter=s.Encounter;var members=encounter.Party.ToArray();var native=f.Game.World.Party.AllMembers().ToArray();
        if(from==DsrStart.P1Knights){encounter.DamageBoss("SerAdelphel",100);encounter.DamageBoss("SerGrinnaux",100);}
        else if(from==DsrStart.P2Thordan)encounter.DamageBoss("BossP2",100);
        else{encounter.DamageBoss("NidhoggP6",100);encounter.DamageBoss("HraesvelgrP6",100);}
        Assert.That(encounter.PhaseComplete,Is.True,"Use the real existing phase completion conditions, not a forced phase flag.");
        f.Frames(2);Assert.That(f.Scenario,Is.SameAs(s));Assert.That(s.Encounter,Is.SameAs(encounter));
        Assert.That(s.Encounter.Phase,Is.EqualTo((RulesPhase)to));Assert.That(s.Encounter.Party,Is.EqualTo(members));
        Assert.That(f.Game.World.Party.AllMembers(),Is.EqualTo(native));AssertPinned(s);
        Assert.That(f.Duty.CurrentPhaseId,Is.EqualTo(to+":PinnedDevelopment"));Assert.That(f.Game.World.DamageContext.Phase,Is.EqualTo(to.ToString()));
        AssertStamp(f,to+":PinnedDevelopment",to);
        f.Duty.Restart(19,r=>Assert.That(r.Succeeded,Is.True));f.Frames(3);
        Assert.That(f.Scenario.Encounter.Phase,Is.EqualTo((RulesPhase)from));AssertPinned(f.Scenario);
    }
    [TestCase("P2Thordan:PinnedAsuRoutes",DsrStart.P2Thordan)]
    [TestCase("P3Nidhogg:PinnedSoulTether",DsrStart.P3Nidhogg)]
    [TestCase("P5Thordan:PinnedFirstTrio",DsrStart.P5Thordan)]
    [TestCase("P6Dragons:PinnedWrothFlames",DsrStart.P6Dragons)]
    [TestCase("P1Knights",DsrStart.P1Knights)]
    [TestCase("P4Eyes",DsrStart.P4Eyes)]
    [TestCase("P7DragonKing",DsrStart.P7DragonKing)]
    public void JumpingOutOfTheCollectionRestoresEachOldIndependentPresetWithoutLeakingOtherPinnedProfiles(string id,DsrStart start)
    {
        using var f=new Fixture();f.Start("P1Knights:PinnedDevelopment");f.Duty.Jump(id,19,r=>Assert.That(r.Succeeded,Is.True));f.Frames(3);
        var s=f.Scenario;var e=s.Encounter;Assert.That(s.ProfileSet,Is.EqualTo(DsrProfileSet.Independent));
        Assert.That(e.Phase,Is.EqualTo((RulesPhase)start));Assert.That(f.Duty.CurrentPhaseId,Is.EqualTo(id));
        Assert.That(e.SanctityProfile,Is.EqualTo(id.EndsWith(":PinnedAsuRoutes")?SanctityRouteProfile.PinnedAsuRoutes:SanctityRouteProfile.LegacyPractice));
        Assert.That(e.SoulProfile,Is.EqualTo(id.EndsWith(":PinnedSoulTether")?SoulTetherProfile.PinnedSoulTether:SoulTetherProfile.LegacyPractice));
        Assert.That(e.WrathProfile,Is.EqualTo(id.EndsWith(":PinnedFirstTrio")?WrathProfile.PinnedFirstTrio:WrathProfile.LegacyPractice));
        Assert.That(e.WrothProfile,Is.EqualTo(id.EndsWith(":PinnedWrothFlames")?WrothFlameProfile.PinnedWrothFlames:WrothFlameProfile.LegacyPractice));
        f.Duty.Restart(19,r=>Assert.That(r.Succeeded,Is.True));f.Frames(3);Assert.That(f.Duty.CurrentPhaseId,Is.EqualTo(id));
        Assert.That(f.Scenario.ProfileSet,Is.EqualTo(DsrProfileSet.Independent));
    }
    [Test]
    public void LowerArityParsersCannotSilentlyEraseCollectionIdentityAndFactoryUsesTheCatalogSelection()
    {
        const string id="P1Knights:PinnedDevelopment";
        Assert.That(DsrDuty.TryParsePreset(id,out _,out _,out _,out _,out _),Is.False);
        Assert.That(DsrDuty.TryParsePreset(id,out _,out _,out _,out _),Is.False);
        Assert.That(DsrDuty.TryParsePreset(id,out _,out _,out _),Is.False);
        Assert.That(DsrDuty.TryParsePreset(id,out _,out _),Is.False);
        Assert.That(DsrDuty.TryParsePreset(id,out var start,out var routes,out var wrath,out var soul,out var wroth,out var set),Is.True);
        Assert.That(start,Is.EqualTo(DsrStart.P1Knights));Assert.That(set,Is.EqualTo(DsrProfileSet.PinnedDevelopment));
        Assert.That(routes,Is.EqualTo(SanctityRouteProfile.PinnedAsuRoutes));Assert.That(wrath,Is.EqualTo(WrathProfile.PinnedFirstTrio));
        Assert.That(soul,Is.EqualTo(SoulTetherProfile.PinnedSoulTether));Assert.That(wroth,Is.EqualTo(WrothFlameProfile.PinnedWrothFlames));
        using var f=new Fixture();var scenario=DsrDuty.Create(DsrDuty.Starts.Single(p=>p.Id==id));
        f.Game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,19));f.Frames(3);AssertPinned(scenario);
        Assert.That(f.Duty.CurrentPhaseId,Is.EqualTo(id));
    }
    [Test]
    public void CombinedP3ActuallyRunsTheExistingPinnedTetherMechanismRatherThanOnlyStampingAnEnum()
    {
        using var f=new Fixture();f.Start("P3Nidhogg:PinnedDevelopment");f.Advance(85);
        Assert.That(f.Scenario.Encounter.SoulPlan,Is.Not.Null);Assert.That(f.Scenario.Encounter.SoulTethers,Has.Count.EqualTo(2));
        Assert.That(f.Scenario.Encounter.SoulTethers.All(t=>t.InitialTarget>=2),Is.True);
        Assert.That(f.Game.World.DamageContext.Phase,Is.EqualTo("P3Nidhogg"));AssertPinned(f.Scenario);
    }
    private static IEnumerable<DsrStart> AllStarts()=>Enum.GetValues<DsrStart>();
    private static void AssertPinned(DsrScenario s)
    {
        Assert.That(s.ProfileSet,Is.EqualTo(DsrProfileSet.PinnedDevelopment));
        Assert.That(s.Encounter.SanctityProfile,Is.EqualTo(SanctityRouteProfile.PinnedAsuRoutes));
        Assert.That(s.Encounter.SoulProfile,Is.EqualTo(SoulTetherProfile.PinnedSoulTether));
        Assert.That(s.Encounter.WrathProfile,Is.EqualTo(WrathProfile.PinnedFirstTrio));
        Assert.That(s.Encounter.WrothProfile,Is.EqualTo(WrothFlameProfile.PinnedWrothFlames));
    }
    private static void AssertStamp(Fixture f,string route,DsrStart phase)
    {
        using var doc=JsonDocument.Parse(JsonSerializer.Serialize(f.Scenario.ChainSnapshot));var snapshot=doc.RootElement;
        Assert.That(snapshot.GetProperty("Phase").GetString(),Is.EqualTo(phase.ToString()));Assert.That(snapshot.GetProperty("Route").GetString(),Is.EqualTo(route));
        var config=snapshot.GetProperty("Configuration");Assert.That(config.GetProperty("Collection").GetString(),Is.EqualTo("PinnedDevelopment"));
        Assert.That(config.GetProperty("Sanctity").GetString(),Is.EqualTo("PinnedAsuRoutes"));Assert.That(config.GetProperty("Soul").GetString(),Is.EqualTo("PinnedSoulTether"));
        Assert.That(config.GetProperty("Wrath").GetString(),Is.EqualTo("PinnedFirstTrio"));Assert.That(config.GetProperty("Wroth").GetString(),Is.EqualTo("PinnedWrothFlames"));
        Assert.That(config.GetProperty("Calibrated").GetBoolean(),Is.False);
    }
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrControlDuty Duty;
        internal DsrScenario Scenario=>(DsrScenario)Game.ActiveScenario!;
        internal Fixture()
        {
            Fake.BattleCharas.Player.ClassJob=28;DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frames(1);Duty=new(Game,()=>true,()=>true);
        }
        internal void Start(string id){Duty.Start(id,19,r=>Assert.That(r.Succeeded,Is.True));Frames(3);}
        internal void Frames(int n){for(var i=0;i<n;i++)Fake.Frame(.05f,Game.Tick);}
        internal void Advance(float time){var budget=10000;while(Scenario.Encounter.Time<time&&!Scenario.Encounter.Paused){Assert.That(budget--,Is.GreaterThan(0));Frames(1);}}
        public void Dispose()=>Game.Dispose();
    }
}

