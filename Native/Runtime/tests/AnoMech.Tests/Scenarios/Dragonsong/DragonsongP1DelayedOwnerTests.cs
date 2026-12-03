using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed class DragonsongP1DelayedOwnerTests
{
    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();
        internal readonly Game Game=new(){GodMode=true};
        internal DragonsongFight Fight=>DragonsongFight.Of(Game.World)!;
        internal Fixture(bool continuous=false,int packetFrames=0)
        {
            Fake.BattleCharas.Player.ClassJob=22;
            Fake.BattleCharas.PacketSpawnFrames=(packetFrames,packetFrames);
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration{DragonsongRealDamage=true});
            DalamudServices.Install(nameof(Plugin.Game),Game);
            IScenario scenario=continuous?new DragonsongRun():new DragonsongP1KnightsScenario();
            Game.ZoneIn(scenario.Phase.Zone,SessionMode.Local);
            Game.StartScenario(new(scenario,new LocalPartyProvider{RoleOverride=PartyRole.MeleeDpsB},null,0,2026));
            Fake.Frame(.05f,Game.Tick);
            Fight.SourceOwnsActions=true;Fight.SourceOwnsP1Support=true;
            Assert.That(Fight.LogTime(Game.World),Is.Not.Null,"Use the actual scenario entry, never a fixture Clock");
        }
        internal void Observe()=>Fight.PlannedP1Support(Game.World,Game.World.Party.Player!,out _);
        internal JsonElement Entry(string key)
            =>JsonSerializer.SerializeToElement(Fight.P1SupportSnapshot).GetProperty("Entries").EnumerateArray().Single(e=>e.GetProperty("Key").GetString()==key);
        internal void Until(float time)
        {
            for(var i=0;Fight.LogTime(Game.World)<time&&i<4000;i++){Fake.Frame(.05f,Game.Tick);Observe();}
            Assert.That(Fight.LogTime(Game.World),Is.GreaterThanOrEqualTo(time));
        }
        public void Dispose()=>Game.Dispose();
    }

    [TestCase(false)] [TestCase(true)]
    public void ActualDelayedDoppelPacketsCanClaimUnsubmittedP1Windows(bool continuous)
    {
        // Remain below the real SimNpc 20-frame packet timeout. The bug needs arrival
        // after the first observation, not an artificially timed-out native packet.
        using var f=new Fixture(continuous,12);
        f.Observe();
        foreach(var key in new[]{"p1-opener-chain","p1-ref-sch-lucid1","p1-slash-ranged"})
            Assert.That(f.Entry(key).GetProperty("Owner").ValueKind,Is.EqualTo(JsonValueKind.Null));
        f.Until(3.2f);
        foreach(var (key,role) in new[]{("p1-opener-chain",PartyRole.ShieldHealer),("p1-ref-sch-lucid1",PartyRole.ShieldHealer),("p1-slash-ranged",PartyRole.PhysRangedDps)})
        {
            var actor=f.Game.World.Party.Get(role)!;
            Assert.That(actor.Proxy is {Exists:true},Is.True,"The original delayed packet must actually arrive");
            var entry=f.Entry(key);
            Assert.That(entry.GetProperty("Owner").GetUInt32(),Is.EqualTo(actor.EntityId));
            Assert.That(entry.GetProperty("State").GetString(),Is.EqualTo("Planned"));
            Assert.That(entry.GetProperty("SubmittedAt").ValueKind,Is.EqualTo(JsonValueKind.Null));
        }
        Assert.That(DragonsongFight.P1SupportSteps.Any(e=>e.PreparationGcd),Is.False,
            "Actual Eos/Succor preparation precedes this phase clock; no in-combat preparation replay row");
        f.Until(5.1f);
        var sch=f.Game.World.Party.Get(PartyRole.ShieldHealer)!;
        Assert.That(f.Fight.PlannedP1Support(f.Game.World,sch,out _).Any(e=>e.Step.Key=="p1-opener-chain"),Is.True);
        f.Until(40.1f);
        var brd=f.Game.World.Party.Get(PartyRole.PhysRangedDps)!;
        Assert.That(f.Fight.PlannedP1Support(f.Game.World,brd,out _).Any(e=>e.Step.Key=="p1-slash-ranged"),Is.True);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(f.Fight.P1SupportSnapshot));
    }

    [Test]
    public void OwnerArrivingAfterOriginalDeadlineCannotResurrectAMissedWindow()
    {
        using var f=new Fixture();
        var scholar=(SimPartyNpc)f.Game.World.Party.Get(PartyRole.ShieldHealer)!;
        scholar.AiEnabled=false;
        f.Observe();f.Until(8.6f);
        var missed=f.Entry("p1-opener-chain");
        Assert.That(missed.GetProperty("State").GetString(),Is.EqualTo("Missed"));
        Assert.That(missed.GetProperty("Owner").ValueKind,Is.EqualTo(JsonValueKind.Null));
        scholar.AiEnabled=true;f.Until(8.8f);
        Assert.That(f.Game.World.Party.Get(PartyRole.ShieldHealer)!.Proxy is {Exists:true},Is.True);
        Assert.That(f.Entry("p1-opener-chain").GetProperty("State").GetString(),Is.EqualTo("Missed"));
        Assert.That(f.Entry("p1-opener-chain").GetProperty("Owner").ValueKind,Is.EqualTo(JsonValueKind.Null));
    }

    [TestCase(false)] [TestCase(true)]
    public void SubmittedOwnerIsNeverReassignedWhenEligibilityChanges(bool confirmed)
    {
        using var f=new Fixture();f.Until(3.3f);
        var healer=(SimPartyNpc)f.Game.World.Party.Get(PartyRole.RegenHealer)!;
        var entry=f.Fight.PlannedP1Support(f.Game.World,healer,out _).Single(e=>e.Step.Key=="p1-ref-assize1");
        var reservation=f.Fight.ReserveP1Support(f.Game.World,entry,()=>true)!;
        Assert.That(reservation,Is.Not.Null);
        if(confirmed)f.Fight.ResolveP1Support(f.Game.World,reservation,true,()=>true,()=>false);
        var submitted=entry.SubmittedAt;
        healer.AiEnabled=false;f.Observe();
        healer.AiEnabled=true;f.Until(3.5f);
        Assert.That(entry.Owner!.Actor,Is.SameAs(healer));
        Assert.That(entry.SubmittedAt,Is.EqualTo(submitted));
        Assert.That(entry.State,Is.EqualTo(confirmed?DragonsongFight.P1SupportState.CommandConfirmed:DragonsongFight.P1SupportState.Missed));
        Assert.That(f.Fight.PlannedP1Support(f.Game.World,healer,out _).Any(e=>e.Step.Key==entry.Step.Key),Is.False);
        Assert.That(f.Entry(entry.Step.Key).GetProperty("SubmittedAt").GetSingle(),Is.EqualTo(submitted));
    }

    [Test]
    public void ExistingPendingReservationSurvivesAnUnrelatedNewlyEligibleOwner()
    {
        using var f=new Fixture();
        var scholar=(SimPartyNpc)f.Game.World.Party.Get(PartyRole.ShieldHealer)!;scholar.AiEnabled=false;
        f.Until(3.3f);
        var healer=f.Game.World.Party.Get(PartyRole.RegenHealer)!;
        var bell=f.Fight.PlannedP1Support(f.Game.World,healer,out _).Single(e=>e.Step.Key=="p1-ref-assize1");
        var reservation=f.Fight.ReserveP1Support(f.Game.World,bell,()=>true)!;
        Assert.That(reservation.Current(),Is.True);
        scholar.AiEnabled=true;f.Observe();
        Assert.That(f.Entry("p1-opener-chain").GetProperty("Owner").GetUInt32(),Is.EqualTo(scholar.EntityId));
        Assert.That(reservation.Current(),Is.True,"Rebinding an unrelated never-submitted step must not invalidate the whole plan revision");
        Assert.That(bell.State,Is.EqualTo(DragonsongFight.P1SupportState.Pending));
    }
}
