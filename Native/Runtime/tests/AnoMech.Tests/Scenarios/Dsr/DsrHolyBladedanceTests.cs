using AnoMech.Core.Combat;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class DsrHolyBladedanceTests
{
    private static readonly float[] Hits=[61.35f,61.81f,62.26f,62.70f,63.16f,63.60f];

    [TestCase(1,.05f,false)] [TestCase(19,.05f,true)] [TestCase(19,.7f,false)]
    public void TwoOriginalKnightsWindUpAndTwoOriginalHelpersOwnAllTwelveRealConeResponses(int seed,float step,bool own)
    {
        var resolver=new Incoming(own);using var f=new Fixture(seed,step,resolver);f.Advance(24.3f);
        var bodies=new[]{f.Guide(0x3139),f.Guide(0x3158)};var bodyIds=bodies.Select(b=>b.EntityId).ToArray();
        f.Advance(57);f.PlaceParty();f.Advance(59.1f);Assert.That(f.Scenario.Encounter.Party.Take(2).All(p=>p.StatusStacks.ContainsKey(3165)),Is.True);var plans=f.Scenario.Encounter.StrengthBladedanceHazards.ToArray();
        Assert.That(plans,Has.Length.EqualTo(12));Assert.That(f.Rows("ability",25299),Is.Empty);
        Assert.That(f.Rows("ability",25298),Is.Empty);
        f.Advance(60.95f);Assert.That(f.Rows("ability",25298),Has.Length.EqualTo(2));
        for(var i=0;i<2;i++)
        {
            var row=f.Rows("ability",25298).Single(r=>r["actor"]==Id(bodyIds[i]));
            Assert.That(row["target"],Is.EqualTo(Id(bodyIds[i])));Assert.That(row["targets"],Is.EqualTo(Id(bodyIds[i])));
            Assert.That(row["damage_type"],Is.Empty);
        }
        f.Advance(64.1f);
        var helpers=f.Helpers();Assert.That(helpers,Has.Length.EqualTo(2));Assert.That(resolver.Preparations,Has.Count.EqualTo(12));
        Assert.That(resolver.Releases,Is.EqualTo(12));Assert.That(f.Rows("ability",25299),Has.Length.EqualTo(12));
        for(var i=0;i<2;i++)
        {
            var oid=i==0?0x3139u:0x3158u;var hs=plans.Where(h=>h.FollowStrengthSource==oid).ToArray();
            Assert.That(hs.Select(h=>h.Resolve),Is.EqualTo(Hits).Within(.001f));
            Assert.That(hs.All(h=>h.Shape==Shape.Cone&&h.Radius==16&&Math.Abs(h.HalfAngle-MathF.PI/4)<.0001f&&h.TargetSlot==i),Is.True);
            Assert.That(hs.All(h=>h.ResolvedHitSlots!.SequenceEqual(new[]{i})),Is.True);
            var helper=helpers.Single(h=>h.SpawnConfig.NameId==DsrActorSources.NameId(oid));
            Assert.That(helper.BNpcBaseId,Is.EqualTo(0x233C));Assert.That(helper.SpawnConfig.Visibility,Is.EqualTo(SpawnVisibility.InvisibleHelper));
            Assert.That(helper.Targetable,Is.False);Assert.That(helper.Position,Is.EqualTo(bodies[i].Position));
            var rows=f.Rows("ability",25299).Where(r=>r["actor"]==Id(helper.EntityId)).ToArray();Assert.That(rows,Has.Length.EqualTo(6));
            for(var hit=0;hit<6;hit++)
            {
                Assert.That(rows[hit]["target"],Is.EqualTo(Id(helper.EntityId)),"The original25299source animates itself; the tank is a real hit recipient.");
                Assert.That(rows[hit]["targets"].Split(' ',StringSplitOptions.RemoveEmptyEntries),Is.EquivalentTo(hs[hit].ResolvedHitSlots!.Select(s=>Id(f.Game.World.Party.Get(s)!.EntityId))));
                Assert.That(rows[hit]["damage_type"],Is.Empty);
            }
        }
        Assert.That(f.Scenario.Encounter.Failures.Any(failure=>failure.Reason.Contains("圣光剑舞")),Is.False);
        f.Advance(65.4f);Assert.That(bodies.All(b=>!b.IsActive),Is.True);
        var before=f.Fake.Timeline.Rows.Count;_ = JsonSerializer.Serialize(f.Scenario.StrengthFinaleSceneSnapshot);
        Assert.That(f.Fake.Timeline.Rows.Count,Is.EqualTo(before));
        f.Game.Leave();f.Frame();Assert.That(helpers.All(h=>!h.IsActive),Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void EveryActualCollateralConeHitFailsNormallyOrIsRecordedWithoutControlOrDeathInProtectedPractice(bool protectedPractice)
    {
        var e=RulesFixture();e.ProtectedPractice=protectedPractice;
        e.Party[2].Position=new(-2,0);
        var before=e.Party[2].HP;
        Advance(e,64);
        var failures=e.Failures.Where(f=>f.Slot==2&&f.Reason.Contains("圣光剑舞")).ToArray();
        Assert.That(failures,Has.Length.EqualTo(protectedPractice?6:1));
        Assert.That(e.Failed,Is.EqualTo(!protectedPractice));Assert.That(e.Paused,Is.EqualTo(!protectedPractice));
        Assert.That(e.Party[2].Alive,Is.EqualTo(protectedPractice));Assert.That(e.Party[2].HP,Is.EqualTo(protectedPractice?before:0));
        foreach(var cue in e.Cues.Where(c=>c.ActionId==25299&&c.TargetSlot==0))Assert.That(cue.ResolvedHitSlots,Is.EquivalentTo(new[]{0,2}));
    }

    [Test]
    public void ConeUsesTheOriginalObserverNinetyDegreeFullAngleAndTracksEachActualTargetAndSource()
    {
        var e=RulesFixture();var first=e.StrengthBladedanceHazards.Where(h=>h.TargetSlot==0).ToArray();
        e.Party[2].Position=new(-10+10*MathF.Cos(40*MathF.PI/180),10*MathF.Sin(40*MathF.PI/180));
        e.Party[3].Position=new(-10+10*MathF.Cos(50*MathF.PI/180),10*MathF.Sin(50*MathF.PI/180));
        Advance(e,61.4f);Assert.That(first[0].ResolvedHitSlots,Does.Contain(2));Assert.That(first[0].ResolvedHitSlots,Does.Not.Contain(3));
        e.Party[0].Position=new(-10,5);e.Party[2].Position=new(-10,10);e.Party[3].Position=new(-2,0);
        Advance(e,61.86f);Assert.That(first[1].Facing,Is.EqualTo(0).Within(.001f));
        Assert.That(first[1].ResolvedHitSlots,Does.Contain(2));Assert.That(first[1].ResolvedHitSlots,Does.Not.Contain(3));
        e.ObserveStrengthSource(0x3139,new(-8,0),true);e.Party[0].Position=new(-8,5);
        Advance(e,62.3f);Assert.That(first[2].Origin,Is.EqualTo(new Vec2(-8,0)));
    }

    [TestCase("source")] [TestCase("target")]
    public void DeadOriginalSourceOrOriginalTargetDoesNotRetargetOrProduceTheRemainingHits(string dead)
    {
        var e=RulesFixture();Advance(e,61.4f);
        if(dead=="source")e.ObserveStrengthSource(0x3139,new(-10,0),false);else e.Party[0].Alive=false;
        Advance(e,64);Assert.That(e.Cues.Count(c=>c.ActionId==25299&&c.TargetSlot==0),Is.EqualTo(1));
        Assert.That(e.Cues.Count(c=>c.ActionId==25299&&c.TargetSlot==1),Is.EqualTo(6));
        Assert.That(e.StrengthBladedanceHazards.Where(h=>h.TargetSlot==0).All(h=>h.Resolved),Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void TankMitigationIsCheckedAtEachHitInsteadOfInventingARepeatedDamageNumber(bool reduction)
    {
        var e=RulesFixture();e.Party[0].ObservedDamageReduction=reduction;Advance(e,64);
        Assert.That(e.Failures.Count(f=>f.Slot==0&&f.Reason.Contains("圣光剑舞")),Is.EqualTo(reduction?0:6));
        Assert.That(e.Party[0].HP,Is.EqualTo(100),"Protected practice keeps HP and still records each actual defense failure.");
    }

    [TestCase(false)] [TestCase(true)]
    public void RealBashRecipientsGetTheTypedActionAndMovementLockWhileProtectedPracticeIgnoresItsControl(bool protectedPractice)
    {
        using var f=new Fixture();f.Advance(57);f.PlaceParty();f.Advance(58.9f);
        var target=(SimPartyNpc)f.Game.World.Party.Get(0)!;
        Assert.That(f.Scenario.Encounter.Party[0].StatusStacks.ContainsKey(3165),Is.True);
        Assert.That(target.ActiveStatuses.Any(s=>s.StatusId==3165),Is.False,"Protected practice refuses control statuses at the native boundary.");
        Assert.That(Natives.Data.Status(3165),Is.EqualTo(new StatusRow(3165,"击倒",true,true,false,0)).Using<StatusRow>((a,b)=>a.Id==b.Id&&a.LockActions==b.LockActions&&a.LockMovement==b.LockMovement));
        f.Game.GodMode=protectedPractice;f.Frame();
        Assert.That(target.ActiveStatuses.Any(s=>s.StatusId==3165&&s.RemainingTime>5),Is.EqualTo(!protectedPractice));
        var position=target.Position;target.MoveTo(position+new Vector3(-2,0,0));
        for(var i=0;i<4;i++)f.Frame();
        Assert.That(target.MovementLocked,Is.EqualTo(!protectedPractice));Assert.That(target.ActionsLocked,Is.EqualTo(!protectedPractice));
        Assert.That(Vector3.Distance(target.Position,position)>0,Is.EqualTo(protectedPractice));
        f.Game.GodMode=true;f.Advance(64.5f);Assert.That(target.ActiveStatuses.Any(s=>s.StatusId==3165),Is.False);
    }

    [TestCase("guide")] [TestCase("helper")]
    public void NativeOriginalSourceDeathCancelsItsRemainingResponsesWithoutInventingAReplacement(string dying)
    {
        using var f=new Fixture();f.Advance(57);f.PlaceParty();f.Advance(62.2f);
        var helper=f.Helpers().Single(h=>h.SpawnConfig.NameId==3634);var id=helper.EntityId;
        Assert.That(f.Rows("ability",25299).Count(r=>r["actor"]==Id(id)),Is.EqualTo(2));
        var killed=dying=="guide"?f.Guide(0x3139):helper;killed.ApplyDamage(killed.Health,7,"original native source exits between hits");
        f.Advance(64.2f);
        Assert.That(f.Helpers(),Has.Length.EqualTo(2));Assert.That(f.Helpers().Any(h=>ReferenceEquals(h,helper)),Is.True);
        Assert.That(f.Rows("ability",25299).Count(r=>r["actor"]==Id(id)),Is.EqualTo(2));
        Assert.That(f.Rows("ability",25299),Has.Length.EqualTo(8));
        Assert.That(f.Scenario.Encounter.Cues.Count(c=>c.ActionId==25299&&c.TargetSlot==0),Is.EqualTo(dying=="guide"?2:6));
    }

    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")] [TestCase("natural")]
    public void OriginalInstantResponsesNeverQueueBehindTheirActualOwnedRunAndAllFutureHitsAreCancelled(string operation)
    {
        using var f=new Fixture();f.Advance(57);f.PlaceParty();f.Advance(operation=="natural"?64.3f:61.4f);var helpers=f.Helpers();
        var count=f.Rows("ability",25299).Length;
        Assert.That(helpers,Has.Length.EqualTo(2));Assert.That(count,Is.EqualTo(operation=="natural"?12:2));
        var bodies=new[]{f.Guide(0x3139),f.Guide(0x3158)};
        if(operation=="leave")f.Game.Leave();
        else if(operation=="natural")f.Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==0x313C).ApplyDamage(uint.MaxValue,7,"natural targetable P2 completion");
        else f.Game.StartScenario(new(new DsrScenario(operation=="restart"?DsrStart.P2Thordan:DsrStart.P3Nidhogg,()=>true),new LocalPartyProvider(),null,0,19));
        for(var i=0;i<50;i++)f.Frame();
        Assert.That(helpers.Concat(bodies).All(h=>!h.IsActive),Is.True);Assert.That(f.Rows("ability",25299),Has.Length.EqualTo(count));
        Assert.That(f.Game.World.Party.AllMembers().All(m=>m.ActiveStatuses.All(s=>s.StatusId!=3165)),Is.True);
    }

    private static DsrEncounter RulesFixture()
    {
        var e=new DsrEncounter(19){ProtectedPractice=true,TrainingAssist=false,EnableNominalAutoAttacks=false};e.SelectPhase(Phase.P2Thordan);e.SetPaused(false);Advance(e,59);
        for(var i=0;i<8;i++){e.Party[i].Position=new(0,-18);e.Party[i].Alive=true;}
        e.Party[0].Position=new(-5,0);e.Party[1].Position=new(15,0);
        e.Party[0].ObservedDamageReduction=e.Party[1].ObservedDamageReduction=true;
        e.ObserveStrengthSource(0x3139,new(-10,0),true);e.ObserveStrengthSource(0x3158,new(10,0),true);
        return e;
    }
    private static void Advance(DsrEncounter e,float time){while(e.Time<time&&!e.Paused)e.Advance(.025f);}
    private static string Id(uint id)=>id.ToString("X8");

    private sealed class Incoming(bool own):IDsrNpcCombatResolver,IDsrEncounterIncomingResolver
    {
        internal readonly List<(uint Source,int Sequence)> Preparations=new();internal int Releases;
        public bool TryPrepare(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,out DsrNpcCastPlan? plan){plan=null;return false;}
        public bool Resolve(SimWorld w,SimPartyNpc s,SimEnemy t,NpcCombatPreset p,Guid id)=>false;
        public void PrepareEncounterIncoming(DsrScenario scenario,Cue cue,EnemyActionContext context)
        {
            if(cue.ActionId!=25299)return;
            Assert.That(context.Caster,Is.TypeOf<SimEnemy>());Assert.That(((SimEnemy)context.Caster).BNpcBaseId,Is.EqualTo(0x233C));
            Assert.That(context.Hits.Select(h=>h.EntityId),Is.EquivalentTo(cue.ResolvedHitSlots!.Select(s=>context.Party.Get(s)!.EntityId)));
            Preparations.Add((context.Caster.EntityId,cue.Sequence));
            context.RegisterExternalResponse(()=>
            {
                Releases++;if(!own)return EnemyActionResponseDisposition.Fallback;
                context.Caster.Casting.NativeActionEffect(25299,.6f,25299,0,ActionType.Action,0,
                    position:context.Caster.Position,animationTargetId:context.Caster.GameObjectId,
                    targets:context.Hits.Select(t=>new ActionEffectTarget(t.GameObjectId,[ActionEffectEntry.ActionMarker(25299)])).ToArray());
                return EnemyActionResponseDisposition.Owned;
            });
        }
    }

    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};
        internal readonly DsrScenario Scenario;private readonly float step;
        internal Fixture(int seed=19,float step=.05f,IDsrNpcCombatResolver? resolver=null)
        {
            this.step=step;Scenario=new(DsrStart.P2Thordan,()=>Game.GodMode,resolver);Fake.Timeline.Clock=()=>Game.Events.Elapsed;
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=28;Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
            Game.StartScenario(new(Scenario,new LocalPartyProvider(),null,0,seed));Frame();
        }
        internal void PlaceParty()
        {
            for(var i=0;i<8;i++)Game.World.Party.Get(i)!.SetPosition(new Vector3(0,0,0));
            Game.World.Party.Get(0)!.SetPosition(new Vector3(10,0,16));Game.World.Party.Get(1)!.SetPosition(new Vector3(-10,0,16));
            Game.World.Party.Get(0)!.AddStatus(1191,30);Game.World.Party.Get(1)!.AddStatus(1191,30);
        }
        internal SimEnemy Guide(uint oid)=>Game.World.Children.OfType<SimEnemy>().Single(a=>a.BNpcBaseId==oid);
        internal SimEnemy[] Helpers()
        {
            using var doc=JsonDocument.Parse(JsonSerializer.Serialize(Scenario.StrengthFinaleSceneSnapshot));
            var ids=doc.RootElement.GetProperty("Helpers").EnumerateArray().Where(h=>h.GetProperty("Action").GetInt32()==25299).Select(h=>h.GetProperty("EntityId").GetUInt32()).ToArray();
            return Game.World.Children.OfType<SimEnemy>().Where(a=>ids.Contains(a.EntityId)).ToArray();
        }
        internal Dictionary<string,string>[] Rows(string kind,uint action)=>Fake.Timeline.Rows.Where(r=>r["kind"]==kind&&r["id"]==action.ToString()).ToArray();
        internal void Frame()
        {
            foreach(var a in Game.World.Children.OfType<SimEnemy>())if(a.Proxy is{} p&&Fake.BattleCharas.ActorAt(p.Slot) is{} n)n.IsModelReady=true;
            Fake.Frame(step,Game.Tick);
        }
        internal void Advance(float time){while(Scenario.Encounter.Time<time&&!Scenario.Encounter.Paused)Frame();}
        public void Dispose()=>Game.Dispose();
    }
}

