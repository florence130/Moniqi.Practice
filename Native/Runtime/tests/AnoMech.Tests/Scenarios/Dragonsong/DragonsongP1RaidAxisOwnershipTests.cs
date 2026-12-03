using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed class DragonsongP1RaidAxisOwnershipTests
{
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();
        internal readonly Game Game=new(){GodMode=true};
        internal DragonsongFight Fight=>DragonsongFight.Of(Game.World)!;
        internal Fixture()
        {
            Fake.BattleCharas.Player.ClassJob=22;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration{DragonsongRealDamage=true});
            DalamudServices.Install(nameof(Plugin.Game),Game);
            var scenario=new DragonsongP1KnightsScenario();
            Game.ZoneIn(scenario.Phase.Zone,SessionMode.Local);
            Game.StartScenario(new(scenario,new LocalPartyProvider{RoleOverride=PartyRole.MeleeDpsB},null,0,2026));
            Fake.Frame(.05f,Game.Tick);
            Fight.SourceOwnsActions=true;Fight.SourceOwnsP1Support=true;
        }
        internal JsonElement Entry(string key)=>JsonSerializer.SerializeToElement(Fight.P1SupportSnapshot).GetProperty("Entries")
            .EnumerateArray().Single(e=>e.GetProperty("Key").GetString()==key);
        internal void Observe()=>Fight.PlannedP1Support(Game.World,Game.World.Party.Player!,out _);
        internal void Until(float t){while(Fight.LogTime(Game.World)<t){Fake.Frame(.05f,Game.Tick);Observe();}}
        public void Dispose()=>Game.Dispose();
    }

    [TestCase(PartyRole.MeleeDpsA, 20)]
    [TestCase(PartyRole.MeleeDpsA, 34)]
    [TestCase(PartyRole.MeleeDpsB, 20)]
    [TestCase(PartyRole.MeleeDpsB, 34)]
    public void HeavensflamePairsInterventionWithTheOtherMeleesPersonal(PartyRole dragoonSeat, int partnerJob)
    {
        using var f = new Fixture();
        var partnerSeat = dragoonSeat == PartyRole.MeleeDpsA ? PartyRole.MeleeDpsB : PartyRole.MeleeDpsA;
        var roster = new LocalPartyProvider { RoleOverride = dragoonSeat }.Roster(22).ToArray();
        roster[(int)partnerSeat] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == partnerJob).Member);
        f.Game.World.SeatParty(roster);
        f.Fake.Frame(.05f, f.Game.Tick);
        Assert.That(DragonsongFight.HeavensflameInterventionRole(f.Game.World), Is.EqualTo(dragoonSeat));
        f.Fight.SetP1PlayerSupportOwner(f.Game.World, f.Game.World.Party.Player);
        f.Until(1);
        var entry = f.Entry(partnerJob == 20 ? "p1-heavensflame-earth" : "p1-heavensflame-tengentsu");
        Assert.That(entry.GetProperty("Owner").GetUInt32(), Is.EqualTo(f.Game.World.Party.Get(partnerSeat)!.EntityId));
    }

    [Test]
    public void P1ResistanceAllowsAFullGcdOffsetAndStillCoversTheLastKnockback()
    {
        var steps = DragonsongFight.P1SupportSteps.Where(s => s.Key.StartsWith("p1-faith-immunity-")).ToArray();
        Assert.That(steps.Length, Is.EqualTo(8));
        foreach (var step in steps)
        {
            Assert.That(step.Until - step.From, Is.GreaterThanOrEqualTo(2.5f));
            Assert.That(step.From + 6f, Is.GreaterThan(61.1f));
            Assert.That(step.Until, Is.LessThan(58.4f));
        }
    }

    [Test]
    public void SinglePlayerDragoonOwnsOpenerLitanyWithoutASecondReservation()
    {
        using var f = new Fixture();
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsB }.Roster(22).ToArray();
        roster[(int)PartyRole.MeleeDpsA] = new BotSlot(AllJobPartyPresets.All.First(p => p.Member.ClassJob == 34).Member);
        f.Game.World.SeatParty(roster);
        f.Fake.Frame(.05f, f.Game.Tick);
        f.Fight.SetP1PlayerSupportOwner(f.Game.World, f.Game.World.Party.Player);
        f.Until(1);
        Assert.That(f.Entry("p1-litany-first").GetProperty("Owner").GetUInt32(), Is.EqualTo(f.Game.World.Party.Player!.EntityId));
        Assert.That(f.Entry("p1-litany-second").GetProperty("Owner").ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [TestCase(false)][TestCase(true)]
    public void P1DuplicateLitanyKeepsSeparateNpcAndLocalProvidersWhenEligibilityArrivesLate(bool localFirst)
    {
        using var f=new Fixture();f.Until(1);
        var npc=f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==22);
        npc.AiEnabled=!localFirst;
        f.Fight.SetP1PlayerSupportOwner(f.Game.World,localFirst?f.Game.World.Party.Player:null);
        f.Observe();
        Assert.That(f.Entry(localFirst?"p1-litany-first":"p1-litany-second").GetProperty("Owner").ValueKind,Is.EqualTo(JsonValueKind.Null));
        npc.AiEnabled=true;f.Fight.SetP1PlayerSupportOwner(f.Game.World,f.Game.World.Party.Player);f.Observe();
        Assert.That(f.Entry("p1-litany-first").GetProperty("Owner").GetUInt32(),Is.EqualTo(npc.EntityId));
        Assert.That(f.Entry("p1-litany-second").GetProperty("Owner").GetUInt32(),Is.EqualTo(f.Game.World.Party.Player!.EntityId));
        Assert.That(f.Entry("p1-litany-first").GetProperty("Owner").GetUInt32(),Is.Not.EqualTo(f.Entry("p1-litany-second").GetProperty("Owner").GetUInt32()));
    }

    [Test]
    public void P1RaidAxisCannotReserveSecondLitanyOverAnActualExistingRecipientStatus()
    {
        using var f=new Fixture();f.Fight.SetP1PlayerSupportOwner(f.Game.World,f.Game.World.Party.Player);f.Until(29);
        var player=f.Game.World.Party.Player!;
        var first=f.Game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==22);
        var entry=f.Fight.PlannedP1Support(f.Game.World,player,out _).Single(e=>e.Step.Key=="p1-litany-second");
        first.AddStatus(786,5,sourceObject:first.GameObjectId);
        Assert.That(f.Fight.ReserveP1Support(f.Game.World,entry,()=>true,player),Is.Null);
        Assert.That(entry.State,Is.EqualTo(DragonsongFight.P1SupportState.Planned));
        first.RemoveStatus(786,first.GameObjectId);
        var reserved=f.Fight.ReserveP1Support(f.Game.World,entry,()=>true,player);
        Assert.That(reserved,Is.Not.Null);
        Assert.That(entry.AxisRecipients.Length,Is.EqualTo(8),"Full-health recipients must not block the fixed raid-buff route");
        player.OnKilled(false);
        Assert.That(reserved!.Current(),Is.False);
        f.Observe();
        Assert.That(entry.State,Is.EqualTo(DragonsongFight.P1SupportState.Missed));
    }
}
