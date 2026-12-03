using System.Numerics;
using System.Text.Json;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP7TransitionTests
{
    [TestCase(.05f,1)] [TestCase(.7f,3)]
    public void DragonKingCannotExistDuringTheOriginalHumanAndEyeIntroOrBeCreatedByEarlyRaidwides(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);
        Assert.That(f.Live(0x3148),Is.Empty,"The original rule actor remains, but its physical dragon body must not appear at phase zero.");
        Assert.That(f.Scenario.Encounter.Actors.Single(a=>a.Key=="BossP7").Targetable,Is.False);
        f.Advance(44);Assert.That(f.Live(0x3148),Is.Empty,"Early raidwides must not allocate a fallback Dragon King.");
        Assert.That(f.Fake.BattleCharas.ActionEffects.Where(p=>p.Effect.ActionId is 26810 or 29156 or 29752).Count(),Is.EqualTo(3));
        f.Advance(53);Assert.That(f.Live(0x3148),Has.Length.EqualTo(1));Assert.That(f.Live(0x3148)[0].Targetable,Is.True);
    }

    [TestCase(.05f,1)] [TestCase(.7f,3)]
    public void OriginalHumanAndEyesAreSeparateUntargetablePresentationOwnersAndNeverRuleCombatants(float dt,int frames)
    {
        using var f=new Fixture(dt,frames);f.Advance(5);Assert.That(f.Live(0x3141),Is.Empty);Assert.That(f.Live(0x3142),Is.Empty);
        f.Advance(9);var eyes=f.Live(0x3141).Concat(f.Live(0x3142)).ToArray();Assert.That(eyes,Has.Length.EqualTo(2));
        Assert.That(f.Live(0x3143),Is.Empty);f.Advance(22);var human=f.Live(0x3143).Single();
        var intro=eyes.Append(human).Concat(f.Live(0x333F)).ToArray();Assert.That(intro,Has.Length.EqualTo(4));
        Assert.That(intro.All(a=>a.Proxy is{Exists:true,IsModelReady:true}&&!a.Targetable&&!a.InEnemyList),Is.True);
        Assert.That(f.Scenario.Encounter.Actors.Select(a=>a.OID),Is.EqualTo(new uint[]{0x3148}));
        Assert.That(f.Scenario.FriendlyCombatActors,Is.Empty);Assert.That(human.Position,Is.EqualTo(new Vector3(0,0,-8)));
        f.Advance(44);Assert.That(intro.All(a=>!a.IsActive),Is.True);Assert.That(f.Live(0x3148),Is.Empty);
        f.Advance(54);Assert.That(f.Live(0x233C),Is.Empty);var dragon=f.Live(0x3148).Single();Assert.That(dragon.Position,Is.EqualTo(Vector3.Zero));
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.ActionId is 25587 or 29365 or 25588),Is.Zero,"Unidentified absorption AE anchors must stay open.");
    }

    [TestCase(false)] [TestCase(true)]
    public void DeadOrUnreadyOriginalEstinienCannotSpawnFallbackOrReplayItsRaidwide(bool killed)
    {
        using var f=new Fixture();f.Advance(8);var actor=f.Live(0x333F).Single();
        if(killed){f.Game.GodMode=false;actor.ApplyDamage(actor.Health,9);f.Game.GodMode=true;}
        else f.LoadModels=false;
        f.Advance(12);Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p=>p.Effect.ActionId==26810),Is.False);
        f.LoadModels=true;f.Advance(44);Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p=>p.Effect.ActionId==26810),Is.False);
        Assert.That(f.Snapshot.GetProperty("Attempts").EnumerateArray().Single(a=>a.GetProperty("ActionId").GetInt32()==26810).GetProperty("ReadyAtOriginalCue").GetBoolean(),Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Count(p=>p.Effect.ActionId is 29156 or 29752),Is.EqualTo(2));
        Assert.That(f.Live(0x3148),Is.Empty);
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("phase-state")]
    public void AllPendingIntroOwnersAreRetiredByRunAndPhaseBoundaries(string operation)
    {
        using var f=new Fixture();f.Advance(22);var owners=f.Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive).ToArray();
        Assert.That(owners,Has.Length.EqualTo(5));var before=f.Fake.BattleCharas.ActionEffects.Count;
        if(operation=="leave")f.Game.Leave();
        else if(operation=="phase-state"){f.Scenario.Encounter.SelectPhase(AnoMech.Scenarios.Dsr.Rules.Phase.P6Dragons);f.Scenario.Encounter.SetPaused(false);}
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P7DragonKing:DsrStart.P6Dragons,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<30;i++)f.Frame();Assert.That(owners.All(a=>!a.IsActive),Is.True);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Skip(before).Any(p=>p.Effect.ActionId is 26810 or 29156 or 29752),Is.False);
    }

    [Test]
    public void OriginalResentmentDuringPendingNativeArrivalCannotAllocateAReplacementOrReplayAfterBinding()
    {
        using var f=new Fixture(.7f);f.Advance(5);f.Fake.BattleCharas.PacketSpawnFrames=(18,18);
        f.Advance(12);Assert.That(f.Live(0x333F),Has.Length.EqualTo(1));Assert.That(f.Live(0x333F)[0].Proxy?.Exists,Is.False);
        Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p=>p.Effect.ActionId==26810),Is.False);
        f.Advance(33);Assert.That(f.Live(0x333F)[0].Proxy?.Exists,Is.True);Assert.That(f.Fake.BattleCharas.ActionEffects.Any(p=>p.Effect.ActionId==26810),Is.False);
        Assert.That(f.Live(0x3148),Is.Empty);Assert.That(f.Snapshot.GetProperty("Attempts").EnumerateArray()
            .Single(a=>a.GetProperty("ActionId").GetInt32()==26810).GetProperty("ReadyAtOriginalCue").GetBoolean(),Is.False);
    }

    [Test]
    public void EarlyRaidwidesUseActualOriginalEstinienAndHelperSourcesWithSelfAnimationAndPartyHitsets()
    {
        using var f=new Fixture();f.Advance(8);var estinien=f.Live(0x333F).Single();var helper=f.Live(0x233C).Single();
        var ids=new[]{estinien.EntityId,helper.EntityId};Assert.That(ids.All(id=>id!=0),Is.True);
        f.Advance(44);
        foreach(var action in new uint[]{26810,29156,29752})
        {
            var packet=f.Fake.BattleCharas.ActionEffects.Single(p=>p.Effect.ActionId==action);
            Assert.That(packet.Source,Is.EqualTo(action==26810?ids[0]:ids[1]));
            Assert.That(packet.Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(packet.Source));
            Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(f.Game.World.Party.AllMembers().Select(p=>p.EntityId)));
        }
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly DsrScenario Scenario;
        private readonly float dt;internal bool LoadModels=true;
        internal JsonElement Snapshot{get{using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.P7TransitionSceneSnapshot));return doc.RootElement.Clone();}}
        internal Fixture(float dt=.05f,int frames=1)
        {
            this.dt=dt;Fake.BattleCharas.PacketSpawnFrames=(frames,frames);
            Fake.BattleCharas.Player.ClassJob=28;DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();Scenario=new(DsrStart.P7DragonKing,()=>true);
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,19));Frame();
        }
        internal SimEnemy[] Live(uint oid)=>Game.World.Children.OfType<SimEnemy>().Where(a=>a.IsActive&&a.BNpcBaseId==oid).ToArray();
        internal void Advance(float t){var budget=3000;while(Scenario.Encounter.Time<t){Assert.That(budget--,Is.GreaterThan(0));Frame();}}
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot)is{} n)
            {n.IsModelReady=a.BNpcBaseId!=0x233C&&LoadModels;n.HoldCastUntilResponse=true;}
            Fake.Frame(dt,Game.Tick);
        }
        public void Dispose()=>Game.Dispose();
    }
}
