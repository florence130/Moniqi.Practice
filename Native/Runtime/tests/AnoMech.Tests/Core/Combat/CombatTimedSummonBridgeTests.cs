using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed partial class CombatTimedSummonBridgeTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;
    private EmbeddedJobEngine engine=null!;private CombatJobModelBridge? model;private SimPartyNpc caster=null!;private SimEnemy enemy=null!;
    private CombatActorToken source=null!,target=null!;private CombatJobNativeData data=null!;private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==28);
        foreach(var a in game.World.Party.AllMembers().OfType<SimPartyNpc>())a.AiEnabled=false;
        enemy=game.World.Children.OfType<SimEnemy>().First(a=>a.SpawnConfig.IsHostile&&a.Targetable);
        caster.SetPosition(Vector3.Zero);enemy.Proxy!.SetPos(caster.Proxy!.Position,0);
        fake.BattleCharas.ActorAt(enemy.Proxy.Slot)!.Health=10000000;fake.BattleCharas.ActorAt(enemy.Proxy.Slot)!.MaxHealth=10000000;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);owned.TryBind(caster,out var bound);source=bound!;owned.TryBind(enemy,out bound);target=bound!;
        engine=new();data=CombatJobNativeData.LoadEmbedded();
    }
    [TearDown]public void Stop()
    {
        model?.Dispose();game.Dispose();for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine.Dispose();results.Clear();
    }
    private void Create(string job,uint id)
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=(byte)id;NpcCombatPresets.TryGet(id,out var preset);
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row?row with{Range=row.Range<0?25:row.Range,AttackType=row.AttackType==0?(byte)1:row.AttackType}:null;
        model=new(engine.Dispatch,owned,Metadata,results.Add,"pet-model",job,source,preset!.Profile,preset.Action.Formula,nativeData:data);
        model.SetFriendlyParty([source]);
    }
    private void Advance(double seconds)
    {
        for(var elapsed=0d;elapsed<seconds-.00001;elapsed+=.1)
        {model!.Advance(Math.Min(.1,seconds-elapsed));fake.Frame(.1f,game.World.Tick);Natives.Tick(.1f);}
    }
    private void Press(string action,string sequence,bool healing=false)
    {
        Assert.That(model!.Press(action,sequence,[healing?source:target],healing,true),Is.True,action+" "+model.Failure);
        Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);
    }
    [Test]public void ActualBahamutPawnOwnsAllFourOriginalAutosAndExpiresFromSource()
    {
        Create("SMN",27);Press("SUMMON_BAHAMUT","baha");
        var pet=model!.Summons.Single();Assert.That(pet.State,Is.EqualTo("ready"),pet.Reason);Assert.That(pet.ModelCharaId,Is.EqualTo(1930));
        var native=fake.BattleCharas.ReadOwnedPets(source.EntityId)!.Single();Assert.That(native.OwnerEntityId,Is.EqualTo(source.EntityId));Assert.That(native.SubKind,Is.EqualTo(2));
        Advance(16);Assert.That(model.Faulted,Is.False,model.Failure);
        var damage=results.Where(r=>r.ActionId==7428&&r.State=="applied").ToArray();Assert.That(damage,Has.Length.EqualTo(4));
        Assert.That(damage.All(r=>r.SourceEntityId==source.EntityId&&r.NativeEmitterEntityId==native.EntityId&&r.AppliedDelta>0),Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId==7428).All(e=>e.Source==native.EntityId&&e.Effect.SourceSequence==0),Is.True);
        Assert.That(model.Summons,Is.Empty);Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId),Is.Empty);
    }
    [Test]public void PetHelperFirstApplicationWaitsForActualNativeModelReadiness()
    {
        Create("SMN",27);fake.BattleCharas.PacketSpawnFrames=(4,4);Press("SUMMON_BAHAMUT","pending");
        Assert.That(model!.Summons.Single().State,Is.EqualTo("pending"));
        model.Advance(4);Assert.That(results.Any(r=>r.ActionId==7428),Is.False);Assert.That(model.PendingSummonEvents,Is.EqualTo(1));
        for(var frame=0;frame<5;frame++)fake.Frame(.016f,game.World.Tick);
        model.Advance(.01);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.PendingSummonEvents,Is.Zero);
        Assert.That(results.Count(r=>r.ActionId==7428&&r.State=="applied"),Is.EqualTo(1));
        model.Advance(.01);Assert.That(results.Count(r=>r.ActionId==7428&&r.State=="applied"),Is.EqualTo(1));
    }
    [Test]public void PendingSpawnSurvivesCompleteWorldLeaveAndRetiresItsLateArrival()
    {
        Create("SCH",28);fake.BattleCharas.PacketSpawnFrames=(4,4);Press("SUMMON_SERAPH","seraph",true);
        Assert.That(model!.Summons.Single().State,Is.EqualTo("pending"));
        var reservedSlot=game.World.Children.OfType<SimEnemy>().Single(p=>p.SpawnConfig.PetOwnership!=null).Proxy!.Slot;
        fake.Zone.PetRestoreGate=new(()=>NativePetRetirementState.Capture().BlockReason);
        model.Dispose();game.Leave();fake.Frame(.016f,_=>Natives.Tick(.016f));
        Assert.That(fake.Zone.IsActive,Is.True,"The common deferred native restore must not switch maps before the reserved actor drains.");
        Assert.That(fake.Zone.PetRestoreGate.Pending,Is.True);Assert.That(fake.BattleCharas.IsSlotReserved(reservedSlot),Is.True);
        Assert.That(game.ActiveScenario,Is.Null);Assert.That(fake.BattleCharas.PendingPetRetirements,Is.EqualTo(1));
        game.Dispose();for(var frame=0;frame<6;frame++)fake.Frame(.016f,_=>Natives.Tick(.016f));
        Assert.That(fake.BattleCharas.PendingPetRetirements,Is.Zero);Assert.That(fake.BattleCharas.PetRetirementFailure,Is.Null);
        Assert.That(fake.Zone.IsActive,Is.False);Assert.That(fake.Zone.PetRestoreGate!.Pending,Is.False);Assert.That(fake.BattleCharas.IsSlotReserved(reservedSlot),Is.False);
        Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId),Is.Empty);
        Assert.That(fake.Timeline.Rows.Count(r=>r["kind"]=="retire_pet"),Is.EqualTo(1));
    }
    [Test]public void CancelledUnconfirmedSummonNeverCreatesPawnOrLaterCompletesIt()
    {
        Create("SCH",28);Assert.That(model!.Press("SUMMON_SERAPH","cancel",[source],true,true),Is.True);
        Assert.That(model.Summons,Is.Empty);Assert.That(model.CancelInput("cancel"),Is.True);model.CompleteInput("cancel");Advance(2);
        Assert.That(model.Summons,Is.Empty);Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId),Is.Empty);
        Assert.That(model.Actions().Single(a=>a.Key=="SUMMON_SERAPH").Ready,Is.False,"Original cooldown spending remains.");
    }
    [Test]public void ExistingNativePetIsNeverAdoptedOrDestroyed()
    {
        Create("SCH",28);var real=game.World.SpawnEnemy(new EnemySpawnConfig(1008,NameId:408,Level:90,EnemyList:EnemyListMode.Never,IsHostile:false,ModelCharaId:407,PetOwnership:new(source.EntityId,6)));
        Assert.That(real,Is.Not.Null);var id=real!.EntityId;Press("SUMMON_SERAPH","existing",true);Advance(1);
        Assert.That(model!.Summons.Single().State,Is.EqualTo("unsupported"));Assert.That(model.SummonReason,Does.Contain("existing native pet"));
        model.Dispose();Assert.That(real.Proxy!.Exists,Is.True);Assert.That(real.EntityId,Is.EqualTo(id));
    }
    [Test]public void OwnerDeathRetiresLeaseAndRevivalCannotResurrectTheOldPet()
    {
        Create("SMN",27);Press("SUMMON_BAHAMUT","death");Advance(1);fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health=0;
        model!.Advance(.1);Assert.That(model.Summons,Is.Empty);fake.BattleCharas.ActorAt(caster.Proxy.Slot)!.Health=caster.MaxHealth;
        Advance(8);Assert.That(fake.BattleCharas.ReadOwnedPets(source.EntityId),Is.Empty);Assert.That(results.Any(r=>r.ActionId==7428),Is.False);
    }
    [Test]
    public void QueenPlaysDeploymentOnceThenApproachesBeforeTheFirstHit()
    {
        Create("MCH",31);
        foreach (var key in new[]{"AIR_ANCHOR","CHAIN_SAW","HEATED_SPLIT_SHOT","HEATED_SLUG_SHOT","HEATED_CLEAN_SHOT"})
        { Press(key, key); Advance(3); }
        results.Clear();
        enemy.SetPosition(caster.Position + Vector3.UnitX * 18);
        model!.SetAutoTarget(target);
        Press("AUTOMATON_QUEEN", "open", true);
        var emitter = model.Summons.Single().Pawn!.EntityId;
        var pawn = game.World.Children.OfType<SimEnemy>().Single(p => p.EntityId == emitter);
        int Deployments() => fake.Timeline.Rows.Count(r => r["actor"] == emitter.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(3205));
        Assert.That(Deployments(), Is.EqualTo(1));
        Assert.That(model.LocalCommandPet, Is.Null, "An NPC must never publish the player's Buddy.");
        var initial = pawn.Position;
        Advance(4.6);
        Assert.That(pawn.Position, Is.EqualTo(initial));
        Advance(.6);
        Assert.That(Vector3.Distance(pawn.Position, enemy.Position), Is.LessThan(Vector3.Distance(initial, enemy.Position)));
        Assert.That(results.Any(r => r.ActionId == 17206), Is.False);
        Advance(.4);
        Assert.That(results.Count(r => r.ActionId == 17206 && r.NativeEmitterEntityId == emitter && r.State == "applied"), Is.EqualTo(1));
        Advance(16);
        Assert.That(Deployments(), Is.EqualTo(1));
        Assert.That(model.Summons, Is.Empty);
    }
    [Test]public void QueenDashesPunchesThreeTimesAndFinishesOnTheOriginalTarget()
    {
        Create("MCH",31);
        foreach(var key in new[]{"AIR_ANCHOR","CHAIN_SAW","HEATED_SPLIT_SHOT","HEATED_SLUG_SHOT","HEATED_CLEAN_SHOT"}){Press(key,key);Advance(3);}
        Assert.That(model!.Resource("BATTERY_GAUGE"),Is.EqualTo(50));
        var second=game.World.SpawnEnemy(enemy.SpawnConfig with{Placement=new(Vector3.Zero,0),Targetable=true,MaxHealth=10000000,InitialHealth=10000000})!;
        second.Proxy!.SetPos(enemy.Proxy!.Position,0);Assert.That(owned.TryBind(second,out var secondTarget),Is.True);
        Assert.That(model.Press("DRILL","second-target",[secondTarget!],false,true),Is.True,model.Failure);Assert.That(model.CompleteInput("second-target"),Is.True);Advance(3);
        results.Clear();Press("AUTOMATON_QUEEN","queen",true);
        var pet=model.Summons.Single();Assert.That(pet.ModelCharaId,Is.EqualTo(2618));
        caster.SetPosition(new Vector3(100,0,0));Advance(22);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("BATTERY_GAUGE"),Is.Zero);
        Assert.That(results.Where(r=>r.State=="applied").Select(r=>r.ActionId),
            Is.EqualTo(new uint[]{17206,16504,16504,16504,16503,25787}));
        Assert.That(fake.Timeline.Rows.Count(r => r["actor"] == pet.Pawn!.EntityId.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(3206)), Is.EqualTo(1));
        Assert.That(results.Where(r=>r.State=="applied").All(r=>r.NativeEmitterEntityId==pet.Pawn!.EntityId&&r.TargetEntityId==secondTarget!.EntityId),Is.True);
        Assert.That(model.Summons,Is.Empty);
    }
    [TestCase(1, 0)]
    [TestCase(9, 2)]
    [TestCase(12, 4)]
    public void QueenOverdriveSkipsOnlyOutstandingStrikesAndDepartsOnce(double at, int completed)
    {
        Create("MCH",31);
        foreach(var key in new[]{"AIR_ANCHOR","CHAIN_SAW","HEATED_SPLIT_SHOT","HEATED_SLUG_SHOT","HEATED_CLEAN_SHOT"}){Press(key,key);Advance(3);}
        results.Clear();
        Press("AUTOMATON_QUEEN","queen",true);
        var emitter = model!.Summons.Single().Pawn!.EntityId;
        Advance(at);
        Assert.That(results.Count(r => r.State == "applied"), Is.EqualTo(completed));
        Press("QUEEN_OVERDRIVE","finish",true);
        Advance(.1);
        Assert.That(results.Last(r => r.State == "applied").ActionId, Is.EqualTo(16503));
        Advance(2);
        Assert.That(results.Last(r => r.State == "applied").ActionId, Is.EqualTo(25787));
        Assert.That(model.Summons.Single().Pawn!.EntityId, Is.EqualTo(emitter));
        Advance(20);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var hits = results.Where(r => r.State == "applied").ToArray();
        Assert.That(hits.Select(r => r.ActionId), Is.EqualTo(new uint[]{17206,16504,16504,16504}
            .Take(completed).Concat(new uint[]{16503,25787})));
        Assert.That(hits.All(r => r.NativeEmitterEntityId == emitter), Is.True);
        Assert.That(fake.Timeline.Rows.Count(r => r["actor"] == emitter.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(3206)), Is.EqualTo(1));
        Assert.That(model.Summons, Is.Empty);
    }
    [Test]public void PhoenixUsesItsOwnVerifiedModelAndOriginalAutoCallbacks()
    {
        Create("SMN",27);Press("SUMMON_BAHAMUT","first");Advance(16);
        model!.Advance(30);model.Advance(15);Press("SUMMON_PHOENIX","phoenix");
        var pet=model.Summons.Single();Assert.That(pet.ModelCharaId,Is.EqualTo(2620));Assert.That(pet.PetRow,Is.EqualTo(14));results.Clear();
        Advance(16);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(results.Count(r=>r.ActionId==16519&&r.State=="applied"),Is.EqualTo(4));Assert.That(model.Summons,Is.Empty);
    }
    [Test]public void DeferredNativeRestoreRemainsBlockedOnRetirementFailure()
    {
        Create("SCH",28);fake.BattleCharas.PacketSpawnFrames=(4,4);Press("SUMMON_SERAPH","failure",true);
        fake.Zone.PetRestoreGate=new(()=>NativePetRetirementState.Capture().BlockReason);model!.Dispose();game.Leave();
        fake.BattleCharas.PetManagerIdentity=2;fake.Frame(.016f,_=>Natives.Tick(.016f));
        Assert.That(fake.BattleCharas.PendingPetRetirements,Is.EqualTo(1));Assert.That(fake.BattleCharas.PetRetirementFailure,Does.Contain("manager"));
        Assert.That(fake.Zone.IsActive,Is.True);Assert.That(fake.Zone.PetRestoreGate.Pending,Is.True);
        Assert.That(fake.Zone.StartBlockedReason(out _),Does.Contain("retirement failed"));
    }
    [Test]public void QueenFirstHelperWaitsForPendingNativeSpawnWithoutReplayingTheOwnerCommand()
    {
        Create("MCH",31);
        foreach(var key in new[]{"AIR_ANCHOR","CHAIN_SAW","HEATED_SPLIT_SHOT","HEATED_SLUG_SHOT","HEATED_CLEAN_SHOT"}){Press(key,key);Advance(3);}
        fake.BattleCharas.PacketSpawnFrames=(4,4);Press("AUTOMATON_QUEEN","late-queen",true);model!.Advance(6);
        Assert.That(results.Count(r=>r.ActionId==17206),Is.Zero);Assert.That(model.PendingSummonEvents,Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16501),Is.EqualTo(1));
        for(var frame=0;frame<5;frame++)fake.Frame(.016f,game.World.Tick);model.Advance(.01);
        Assert.That(results.Count(r=>r.ActionId==17206&&r.State=="applied"),Is.EqualTo(1));
        Assert.That(fake.Timeline.Rows.Any(r => r["actor"] == model.Summons.Single().Pawn!.EntityId.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(3205)), Is.False, "Late spawn must not restart deployment over the dash.");
        model.Advance(.01);Assert.That(results.Count(r=>r.ActionId==17206&&r.State=="applied"),Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16501),Is.EqualTo(1));
    }
    [Test]
    public void QueenOverdriveDiscardsAnUndeliveredDashBeforeThePawnArrives()
    {
        Create("MCH",31);
        foreach(var key in new[]{"AIR_ANCHOR","CHAIN_SAW","HEATED_SPLIT_SHOT","HEATED_SLUG_SHOT","HEATED_CLEAN_SHOT"}){Press(key,key);Advance(3);}
        results.Clear();
        fake.BattleCharas.PacketSpawnFrames=(4,4);
        Press("AUTOMATON_QUEEN","late-queen",true);
        model!.Advance(6);
        Assert.That(model.PendingSummonEvents, Is.EqualTo(1));
        Press("QUEEN_OVERDRIVE","early-finish",true);
        Assert.That(model.PendingSummonEvents, Is.Zero);
        Advance(18);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(results.Where(r=>r.State=="applied").Select(r=>r.ActionId), Is.EqualTo(new uint[]{16503,25787}));
        Assert.That(model.Summons, Is.Empty);
    }
    [Test]public void ActualPlayerSourceSequenceIsAcknowledgedOnceAndNeverCopiedOntoPetHelpers()
    {
        var player=game.World.Party.Player!;fake.BattleCharas.Player.ClassJob=27;fake.BattleCharas.Player.Position=enemy.Proxy!.Position;
        Assert.That(owned.TryBind(player,out var local),Is.True);source=local!;NpcCombatPresets.TryGet(27,out var preset);
        model=new(engine.Dispatch,owned,data.Action,results.Add,"local-pet-model","SMN",source,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);
        Assert.That(model.Press("SUMMON_BAHAMUT","local-command",[target],false,true,nativeSequence:42),Is.True);
        Assert.That(model.CompleteInput("local-command"),Is.True);Advance(16);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var original=fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId==7427).ToArray();Assert.That(original,Has.Length.EqualTo(1));
        Assert.That(original[0].Source,Is.EqualTo(source.EntityId));Assert.That(original[0].Effect.SourceSequence,Is.EqualTo(42));
        var helpers=fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId==7428).ToArray();Assert.That(helpers,Has.Length.EqualTo(4));
        Assert.That(helpers.All(e=>e.Source!=source.EntityId&&e.Effect.SourceSequence==0),Is.True);
    }
    [Test]public void ChangedNativePetIdentityIsQuarantinedWithoutDestroyingTheForeignActor()
    {
        Create("SMN",27);Press("SUMMON_BAHAMUT","foreign");var view=model!.Summons.Single();
        var pawn=game.World.Children.OfType<SimEnemy>().Single(p=>p.EntityId==view.Pawn!.EntityId);
        var native=fake.BattleCharas.ActorAt(pawn.Proxy!.Slot)!;native.PetOwnerEntityId=999;
        model.Advance(.1);Natives.Tick(.1f);
        Assert.That(native.Health,Is.GreaterThan(0));Assert.That(fake.BattleCharas.Find(native.EntityId),Is.SameAs(native));
        Assert.That(fake.BattleCharas.PendingPetRetirements,Is.EqualTo(1));Assert.That(fake.BattleCharas.PetRetirementFailure,Does.Contain("another native identity"));
        Assert.That(NativePetRetirementState.Capture().Clear,Is.False);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void AreaPetHelperRetainsValidRecipientsWhenAnotherFrozenTargetLeavesItsRange()
    {
        Create("SMN",27);Press("SUMMON_BAHAMUT","area-summon");Advance(1);
        var second=game.World.SpawnEnemy(enemy.SpawnConfig with{Placement=new(Vector3.Zero,0),Targetable=true,MaxHealth=10000000,InitialHealth=10000000})!;
        second.Proxy!.SetPos(enemy.Proxy!.Position,0);Assert.That(owned.TryBind(second,out var other),Is.True);
        Assert.That(model!.Press("ENKINDLE_BAHAMUT","area-command",[target,other!],false,true),Is.True,model.Failure);
        Assert.That(model.CompleteInput("area-command"),Is.True);second.Proxy.SetPos(enemy.Proxy.Position+new Vector3(200,0,0),0);Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.PendingSummonEvents,Is.Zero);
        var hits=results.Where(r=>r.ActionId==7449&&r.State=="applied").ToArray();Assert.That(hits,Has.Length.EqualTo(1));
        Assert.That(hits[0].TargetEntityId,Is.EqualTo(target.EntityId));Assert.That(model.CancelledTargets,Is.GreaterThanOrEqualTo(1));
    }
    [Test]public void PetEventsCannotFollowARecycledSourceEnemyNumberOntoAnotherActor()
    {
        Create("SMN",27);var targets=new List<CombatActorToken>{target};
        for(var i=1;i<16;i++)
        {
            var next=game.World.SpawnEnemy(enemy.SpawnConfig with{Placement=new(Vector3.Zero,0),Targetable=true,MaxHealth=10000000,InitialHealth=10000000})!;
            next.Proxy!.SetPos(enemy.Proxy!.Position,0);Assert.That(owned.TryBind(next,out var binding),Is.True);targets.Add(binding!);
        }
        Assert.That(model!.Press("TRI_DISASTER","fill",targets,false,true),Is.True,model.Failure);
        Assert.That(model.CompleteInput("fill"),Is.True);Advance(3);fake.BattleCharas.PacketSpawnFrames=(4,4);
        Press("SUMMON_BAHAMUT","original-target");model.Advance(4);Assert.That(model.PendingSummonEvents,Is.EqualTo(1));
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=0;
        fake.BattleCharas.PacketSpawnFrames=(0,0);
        var replacement=game.World.SpawnEnemy(enemy.SpawnConfig with{Placement=new(Vector3.Zero,0),Targetable=true,MaxHealth=10000000,InitialHealth=10000000})!;
        replacement.Proxy!.SetPos(caster.Proxy!.Position,0);Assert.That(owned.TryBind(replacement,out var rebound),Is.True);
        Assert.That(model.Press("ENERGY_DRAIN","reuse",[rebound!],false,true),Is.True,model.Failure);
        Assert.That(model.CompleteInput("reuse"),Is.True);
        for(var frame=0;frame<5;frame++)fake.Frame(.016f,game.World.Tick);model.Advance(.01);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.CancelledTargets,Is.GreaterThan(0));
        Assert.That(results.Any(r=>r.ActionId==7428&&r.TargetEntityId==rebound!.EntityId),Is.False);
    }
    [Test]public void PetAdmissionUsesOwnerAuthorityButNeverDirectCategory()
    {
        Create("SMN",27);var calls=new List<(SimCharacter Source,CombatDamageCategory Category)>();
        owned.DamageAdmissionPolicy=(from,to,action,kind)=>{calls.Add((from,kind));return new(CombatDamageAdmissionState.Unresolved,"pet policy fixture");};
        Press("SUMMON_BAHAMUT","policy");Advance(4);
        Assert.That(calls.Any(c=>ReferenceEquals(c.Source,caster)&&c.Category==CombatDamageCategory.Pet),Is.True);
        Assert.That(results.Any(r=>r.ActionId==7428&&r.State=="applied"),Is.False);Assert.That(model!.Faulted,Is.False,model.Failure);
    }
}


