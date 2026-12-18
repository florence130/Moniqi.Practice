using System.Numerics;using System.Text.Json;using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatShieldRetirementTests
{
 private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private EmbeddedJobEngine engine=null!;private CombatJobNativeData data=null!;private readonly List<CombatJobModelBridge> models=[];private readonly List<CombatResolutionResult> results=[];private readonly List<CombatActorToken> party=[];
 [SetUp]public void Start(){fake=FakeGame.Install();fake.BattleCharas.Player.ClassJob=28;game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);foreach(var actor in game.World.Party.AllMembers()){if(actor is SimPartyNpc npc)npc.AiEnabled=false;actor.SetPosition(Vector3.Zero);var n=fake.BattleCharas.Find(actor.EntityId)!;n.MaxHealth=100000;n.Health=40000;n.Mana=10000;}
  owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false});engine=new();data=CombatJobNativeData.LoadEmbedded();foreach(var actor in game.World.Party.AllMembers()){owned.TryBind(actor,out var token);party.Add(token!);}}
 [TearDown]public void Stop(){foreach(var model in models)model.Dispose();game?.Dispose();if(fake!=null)for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine?.Dispose();models.Clear();results.Clear();party.Clear();}
 private CombatActorToken Token(SimCharacter actor)=>party.Single(t=>t.EntityId==actor.EntityId);
 private SimPartyNpc Actor(int job)=>game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==job);
 private FakeCharacter Native(CombatActorToken token)=>fake.BattleCharas.Find(token.EntityId)!;
 private CombatJobModelBridge Model(int job,SimCharacter? actor=null,int level=90){actor??=Actor(job);NpcCombatPresets.TryGet((uint)job,out var preset);var source=Token(actor);var model=new CombatJobModelBridge(engine.Dispatch,owned,data.Action,results.Add,"life"+models.Count,CombatJobCatalog.Find((uint)job)!.Key,source,preset!.Profile with{Level=level},preset.Action.Formula,localPlayer:actor is SimPlayer,nativeData:data);model.SetFriendlyParty(party);models.Add(model);return model;}
 private string Shields()=>JsonSerializer.Serialize(owned.CaptureExactShields().Select(v=>JsonSerializer.SerializeToElement(v).EnumerateObject().Where(p=>p.Name!="NativeHud").ToDictionary(p=>p.Name,p=>p.Value.Clone())));
 private void Step(double seconds){for(var time=0d;time<seconds-1e-6;time+=.1){var dt=Math.Min(.1,seconds-time);fake.Frame((float)dt,game.World.Tick);foreach(var model in models)model.Advance(dt);}fake.Frame(0,game.World.Tick);}
 private void Press(CombatJobModelBridge model,string action,string seq,CombatActorToken target,ushort native=0){Assert.That(model.Press(action,seq,[target],true,true,[target],nativeSequence:native),Is.True,model.Failure);Assert.That(model.CompleteInput(seq),Is.True,model.Failure);}

 private CombatJobModelBridge ShieldedPlayer()
 {var model=Model(28,game.Player);var token=Token(game.Player!);Press(model,"ADLOQUIUM","owned-shield",token,1);Step(3);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Native(token).ShieldPercent,Is.GreaterThan(0));Assert.That(owned.CaptureExactShields(),Is.Not.Empty);return model;}
 [Test]public void PositiveOwnedShieldRetiresImmediatelyBeforeNewRunAndFreshVitalAdmission()
 {
  ShieldedPlayer();var player=Token(game.Player!);var native=Native(player);game.Leave();fake.Frame(.1f,game.Tick);Assert.That(native.ShieldPercent,Is.Zero,"The previous run cannot leave a HUD-only owned shield");Assert.That(native.Statuses.Values.Any(s=>s.StatusId is 297 or 1918),Is.False);foreach(var model in models)model.Dispose();models.Clear();owned.ClearExactShields();
  game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);foreach(var actor in game.World.Party.AllMembers())if(actor is SimPartyNpc npc)npc.AiEnabled=false;
  owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false});party.Clear();foreach(var actor in game.World.Party.AllMembers()){owned.TryBind(actor,out var token);party.Add(token!);}var fresh=Model(28,game.Player);var current=Token(game.Player!);var maximum=Native(current).MaxHealth;
  Press(fresh,"PROTRACTION","fresh-vital",current,2);Step(1);Assert.That(fresh.Faulted,Is.False,fresh.Failure);Assert.That(Native(current).MaxHealth,Is.EqualTo(maximum*110/100));Assert.That(Native(current).VitalLease.Active,Is.True);
 }
 [Test]public void ActiveVitalRetiresMaximumBeforeOwnedShieldHudIsClearedOnLeave()
 {
  var model=ShieldedPlayer();var player=Token(game.Player!);var native=Native(player);var baseline=native.MaxHealth;var exact=Shields();Press(model,"PROTRACTION","active-vital",player,2);Step(1);Assert.That(native.MaxHealth,Is.GreaterThan(baseline));Assert.That(Shields(),Is.EqualTo(exact));Assert.That(native.ShieldPercent,Is.GreaterThan(0));game.Leave();fake.Frame(.1f,game.Tick);Assert.That(native.MaxHealth,Is.EqualTo(baseline));Assert.That(native.VitalLease.Active,Is.False);Assert.That(native.ShieldPercent,Is.Zero);Assert.That(native.Statuses,Is.Empty);
 }
 [Test]
 public void OwnedShieldRepairsDisplayOnlyAfterMatchingNativeStatusCensus()
 {
  ShieldedPlayer();
  var player = Token(game.Player!);
  var native = Native(player);
  var shield = native.ShieldPercent;
  var exact = Shields();
  var total = owned.ExactShieldHp(player);
  native.ShieldPercent = 0;
  Assert.That(owned.TryPrepareShield(player, total, 90, null, "", out var plan, out var reason, reconcileDisplay: true), Is.True, reason);
  Assert.That(plan!.Preview.Absorbed, Is.EqualTo(90));
  Assert.That(native.ShieldPercent, Is.EqualTo(shield));
  Assert.That(Shields(), Is.EqualTo(exact));
 }

 [Test]
 public void UnknownHudOnlyShieldStillRefusesVitalWithoutChangingItsMaximum()
 {
  var model = Model(28, game.Player);
  var player = Token(game.Player!);
  Native(player).ShieldPercent = 21;
  var baseline = Native(player).MaxHealth;
  Press(model, "PROTRACTION", "unknown-hud", player, 1);
  model.Advance(1);
  Assert.That(model.Faulted, Is.False, model.Failure);
  Assert.That(results.Single(r => r.State == "rejected").Reason, Does.Contain("Unknown exact shield context"));
  Assert.That(model.VitalReason, Does.Contain("Unknown exact shield context"));
  Assert.That(Native(player).MaxHealth, Is.EqualTo(baseline));
  Assert.That(Native(player).VitalLease.Active, Is.False);
  Assert.That(Native(player).ShieldPercent, Is.EqualTo(21));
  Assert.That(owned.TryPrepareShield(player, 0, 90, null, "", out _, out _, reconcileDisplay: true), Is.False);
  Assert.That(Native(player).ShieldPercent, Is.EqualTo(21));
  Step(2);
  Assert.That(model.Faulted, Is.False, model.Failure);
 }

}
