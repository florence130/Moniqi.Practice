using AnoMech.Core.EnemyActions;
using AnoMech.Core.UserActions;
using AnoMech.Tests.Core.Combat;using System.Numerics;using System.Text.Json;using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatResurrectionBridgeTests
{
 private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private EmbeddedJobEngine engine=null!;private CombatJobNativeData data=null!;private SimPartyNpc corpse=null!,caster=null!;private CombatActorToken target=null!,source=null!,enemy=null!;private CombatJobModelBridge targetModel=null!;private readonly List<CombatJobModelBridge> models=[];private readonly List<CombatResolutionResult> results=[];private readonly List<CombatConfirmedResurrection> raises=[];private int modelSequence;private bool uncertain;private bool observeExisting=true;
 private TraceLog log=null!;
 private FakeCharacter Native=>fake.BattleCharas.Find(target.EntityId)!;
 [SetUp]public void Start(){modelSequence=0;fake=FakeGame.Install();game=new();log=TraceLog.Create(()=>game.Events.Elapsed);DalamudServices.Install(nameof(Plugin.Log),log);DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);foreach(var a in game.World.Party.AllMembers()){if(a is SimPartyNpc npc)npc.AiEnabled=false;a.SetPosition(Vector3.Zero);}corpse=(SimPartyNpc)game.World.Party.Get(0)!;caster=(SimPartyNpc)game.World.Party.Get(1)!;var n=fake.BattleCharas.Find(corpse.EntityId)!;n.ClassJob=21;n.MaxHealth=n.Health=100003;n.MaxMana=n.Mana=10000;owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false});owned.TryBind(corpse,out var token);target=token!;owned.TryBind(caster,out token);source=token!;var boss=game.World.Children.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);boss.SetPosition(Vector3.Zero);owned.TryBind(boss,out token);enemy=token!;engine=new();data=CombatJobNativeData.LoadEmbedded();targetModel=Model(21,corpse);owned.ResurrectionConfirmed+=r=>{raises.Add(r);if(observeExisting && r.Target==target)targetModel.ObserveResurrection(r);};corpse.OnKilled(false);}
 [TearDown]public void Stop(){try{if(uncertain){Assert.Throws<InvalidOperationException>(()=>game.Dispose());}else{targetModel.Dispose();foreach(var m in models)m.Dispose();game.Dispose();}}finally{engine.Dispose();models.Clear();results.Clear();raises.Clear();uncertain=false;observeExisting=true;}}
 private CombatJobActionMetadata? Metadata(uint id)=>data.Action(id) is{} d?d with{Range=d.Range<0?3:d.Range,AttackType=d.CanTargetHostile&&d.AttackType==0?(byte)1:d.AttackType}:null;
 private CombatJobModelBridge Model(uint job,SimCharacter actor){fake.BattleCharas.Find(actor.EntityId)!.ClassJob=(byte)job;owned.TryBind(actor,out var token);NpcCombatPresets.TryGet(job,out var p);var m=new CombatJobModelBridge(engine.Dispatch,owned,Metadata,results.Add,"raise"+modelSequence++,CombatJobCatalog.Find(job)!.Key,token!,p!.Profile,p.Action.Formula,nativeData:data);m.SetFriendlyParty(new[]{token!,target}.Distinct().ToArray());models.Add(m);return m;}
 private void Step(double time){for(var t=0d;t<time-1e-6;t+=.1){var dt=Math.Min(.1,time-t);fake.Frame((float)dt,d=>{game.Events.Advance(d);game.World.Tick(d);});foreach(var m in models)m.Advance(dt,false);}}
 private static string Key(uint job)=>job==24?"RAISE":job==28||job==27?"RESURRECTION":job==33?"ASCEND":job==40?"EGEIRO":"VERRAISE";
 private CombatJobModelBridge Raise(uint job=24,string sequence="raise"){var m=Model(job,caster);Assert.That(m.Press(Key(job),sequence,[target],true,true,[target]),Is.True);Assert.That(m.CompleteInput(sequence),Is.True);Step(job==35 ? 14 : 12);Assert.That(m.Faulted,Is.False,m.Failure);return m;}
 [TestCase(false)]
 [TestCase(true)]
 public void RaiseSkipsDistantFirstDeathAndRestoresPriorityWhenInRange(bool delegated)
 {
  var healer=(SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
  var proxy=fake.BattleCharas.Find(healer.EntityId)!;
  proxy.ClassJob=24;
  proxy.MaxMana=proxy.Mana=10000;
  var player=game.Player!;
  player.SetPosition(new Vector3(60,0,0));
  player.OnKilled(false);
  SimCharacter? Pick()=>AnoMech.Scenarios.PartyHealerRaise.FirstReachable(game.World,healer,delegated ? Metadata(125)! : null);
  Assert.That(AnoMech.Scenarios.PartyHealerRaise.Candidates(game.World).First(),Is.SameAs(player));
  Assert.That(Pick(),Is.SameAs(corpse));
  player.SetPosition(Vector3.Zero);
  Assert.That(Pick(),Is.SameAs(player));
 }
 [TestCase(24u,125u)][TestCase(28u,173u)][TestCase(27u,173u)][TestCase(33u,3603u)][TestCase(40u,24287u)][TestCase(35u,7523u)]
 public void SixOriginalSpellPathsRestoreExactNpcAndSynchronizeConfirmedManaOnce(uint job,uint action)
 {var m=Raise(job);Assert.That(corpse.Dead,Is.False);Assert.That(raises,Has.Count.EqualTo(1));var r=raises.Single();Assert.That(r.Target,Is.EqualTo(target));Assert.That(r.Source,Is.EqualTo(source));Assert.That(r.Health,Is.EqualTo(20000));Assert.That(r.Mana,Is.EqualTo(2000));Assert.That(r.Profile,Is.EqualTo(CombatResurrectionRules.Profile));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==action),Is.EqualTo(1));Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43&&k.Source==source.EntityId),Is.True);Assert.That(targetModel.Snapshot.GetProperty("resources").EnumerateArray().Single(x=>x.GetProperty("key").GetString()=="MANA").GetProperty("value").GetDecimal(),Is.LessThan(3000));m.CompleteInput("raise");if(observeExisting)targetModel.ObserveResurrection(r);Step(.2);Assert.That(raises,Has.Count.EqualTo(1));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==action),Is.EqualTo(1));Assert.That(fake.Timeline.Rows.Any(row=>row["kind"]=="ac"&&row["actor"]==target.EntityId.ToString("X8")&&row["id"]=="0x3C"),Is.False,"Spell resurrection cannot replay wipe reset");}
 [TestCase(6d)][TestCase(96d)]
 public void HolmgangAfterRaiseKeepsIndependentWeaknessAndTankExpiry(double elapsed)
 {
  Raise(); Step(elapsed);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43),Is.True);
  Assert.That(targetModel.Press("HOLMGANG","revived-tank",[target],true,true,[target]),Is.True);
  targetModel.CompleteInput("revived-tank"); Step(.7);
  Assert.That(targetModel.Faulted,Is.False,targetModel.Failure);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==409),Is.True);
  Assert.That(Native.EffectOwners.Owners.Count(),Is.EqualTo(2));
  Step(elapsed>90 ? 5 : 11);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43),Is.EqualTo(elapsed<90));
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==409),Is.EqualTo(elapsed>90));
  Assert.That(Native.EffectOwners.Owners.Count(),Is.EqualTo(1));
  Step(elapsed>90 ? 7 : 85);
  Assert.That(Native.EffectOwners.Active,Is.False);
 }
 [Test]public void ApplicationWaitsForNativeCompletionAndReadsCurrentMaximum()
 {
  var m=Model(24,caster);
  Assert.That(m.Press("RAISE","held",[target],true,true,[target]),Is.True);
  Step(10);
  Assert.That(corpse.Dead,Is.True);
  Assert.That(raises,Is.Empty);
  Native.MaxHealth=150003;
  Assert.That(m.CompleteInput("held"),Is.True);
  Assert.That(corpse.ResurrectionPending,Is.True);
  Assert.That(corpse.DecideResurrection(false),Is.False);
  Step(2.5-.005);
  Assert.That(corpse.Dead,Is.True);
  Assert.That(Native.Health,Is.Zero);
  Assert.That(raises,Is.Empty);
  Assert.That(corpse.ResurrectionPending,Is.True);
  m.CompleteInput("held");
  Step(.01);
  Assert.That(corpse.ResurrectionPending,Is.False);
  Assert.That(corpse.Dead,Is.False);
  Assert.That(Native.Health,Is.EqualTo(30000));
  Assert.That(raises.Single().MaxHealth,Is.EqualTo(150003));
  Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==125),Is.EqualTo(1));
 }

 [TestCase(24u)]
 [TestCase(28u)]
 public void SwiftcastHealerMovesAndOffersPlayerOneRaiseBeforeTheNormalCastWouldFinish(uint job)
 {
  var player=game.Player!;
  var native=fake.BattleCharas.Player;
  native.ClassJob=27;
  native.MaxHealth=native.Health=100003;
  native.MaxMana=native.Mana=10000;
  Assert.That(owned.TryBind(player,out var local),Is.True);
  caster=(SimPartyNpc)game.World.Party.Get(job==24?PartyRole.RegenHealer:PartyRole.ShieldHealer)!;
  var healer=Model(job,caster);
  source=healer.SourceActor;
  healer.SetFriendlyParty([source,local!]);
  player.OnKilled(false);
  var raiseId=AnoMech.Scenarios.PartyHealerRaise.RaiseId(caster);
  CombatJobModelAction? Decide(bool held) => AnoMech.Scenarios.PartyHealerRaise.Next(
   caster,player,healer,healer.Actions(raiseId).Single(),30,game.Events.Elapsed,held,false);
  Assert.That(Decide(false)?.ActionId,Is.EqualTo(7561u));
  Assert.That(healer.Press("SWIFTCAST","swift",[source],true,true,[source]),Is.True);
  Assert.That(healer.CompleteInput("swift"),Is.True);
  Step(.8);
  caster.SetPosition(new Vector3(1,0,0));
  Assert.That(Decide(true)?.ActionId,Is.EqualTo(raiseId));
  Assert.That(healer.Press(Key(job),"raise",[local!],true,true,[local!]),Is.True);
  Assert.That(healer.CompleteInput("raise"),Is.True);
  caster.SetPosition(new Vector3(4,0,0));
  Step(1.5);
  Assert.That(player.ResurrectionPending,Is.True,healer.ResurrectionReason);
  Assert.That(AnoMech.Scenarios.PartyHealerRaise.Candidates(game.World), Is.EqualTo(new[] { corpse }),
   "A pending human invitation must not prevent the party from rescuing a different NPC.");
  Assert.That(player.Dead,Is.True);
  Assert.That(raises,Is.Empty);
  caster.SetPosition(new Vector3(8,0,0));
  Assert.That(player.DecideResurrection(true),Is.True);
  Step(2.7);
  Assert.That(raises,Has.Count.EqualTo(1));
  Assert.That(player.Position.X,Is.EqualTo(1).Within(.01));
  Assert.That(player.ResurrectionActionLocked,Is.True);
  Assert.That(player.MovementLocked,Is.False);
 }

 [Test]
 public void RaisedMemberIgnoresOrdinaryVulnerabilityButNotAnExecution()
 {
  Raise();
  var spec=VulnSpec.None.VulnerableTo(43) with {MatchAnySource=true};
  string? Cause(Severity severity)=>DamageCheck.LethalCause(corpse,spec,severity,DamageKind.Magic,game.World.Party);
  Assert.That(Cause(Severity.Normal),Is.Null);
  Assert.That(Cause(Severity.Lethal),Is.Not.Null);
  Step(5.1);
  Assert.That(Cause(Severity.Normal),Is.Not.Null);
 }

 private int LocalRises()=>fake.Timeline.Rows.Count(row=>row["kind"]=="ac_self"&&row["id"]=="0x197"&&row["p"]=="0x4D");
 private (SimPlayer Player, CombatActorToken Token, CombatJobModelBridge Model) InviteLocalPlayer()
 {
  var player=game.Player!;
  var native=fake.BattleCharas.Player;
  native.ClassJob=21;
  native.MaxHealth=native.Health=100003;
  native.MaxMana=native.Mana=10000;
  Assert.That(owned.TryBind(player,out var token),Is.True);
  var model=Model(24,caster);
  model.SetFriendlyParty([source,token!]);
  player.OnKilled(false);
  Assert.That(player.DecideResurrection(true),Is.False);
  Assert.That(model.Press("RAISE","offer",[token!],true,true,[token!]),Is.True);
  // Hold the native completion so the invitation clock starts at a known instant.
  Step(10);
  Assert.That(player.ResurrectionPending,Is.False);
  Assert.That(model.CompleteInput("offer"),Is.True);
  Assert.That(player.ResurrectionPending,Is.True);
  Assert.That(player.Dead,Is.True);
  Assert.That(native.Health,Is.Zero);
  Assert.That(native.Mana,Is.Zero);
  Assert.That(raises,Is.Empty);
  Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==125),Is.EqualTo(1));
  var impact=fake.BattleCharas.ActionEffects.Single(e=>e.Effect.ActionId==125).Effect;
  Assert.That(impact.AnimationTarget?.Id,Is.EqualTo(token!.GameObjectId));
  Assert.That(impact.Targets!.Single().Id.Id,Is.EqualTo(token.GameObjectId));
  Assert.That(impact.Targets!.Single().Effects,Does.Contain(ActionEffectEntry.StatusGain(148)));
  Assert.That(LocalRises(),Is.Zero);
  return (player,token!,model);
 }

 [TestCase(false)]
 [TestCase(true)]
 public void DeclinedOrExpiredLocalInvitationCannotBeAcceptedOrReplayed(bool expire)
 {
  var (player,token,model)=InviteLocalPlayer();
  var revision=player.LifeRevision;
  Assert.That(owned.ReadResurrectionDeathRevision(token),Is.Null);
  if(expire)
  {
   Step(59.9);
   Assert.That(player.ResurrectionPending,Is.True);
   Step(.2);
  }
  else
  {
   Assert.That(player.DecideResurrection(false),Is.True);
   Assert.That(player.ResurrectionPending,Is.True);
   Step(.01);
  }
  Assert.That(player.ResurrectionPending,Is.False);
  Assert.That(player.DecideResurrection(true),Is.False);
  Assert.That(owned.ReadResurrectionDeathRevision(token),Is.EqualTo(revision));
  Assert.That(LocalRises(),Is.Zero);
  Assert.That(player.DeclinedAutoRaiseLife,Is.EqualTo(revision));
  model.CompleteInput("offer");
  Step(3);
  Assert.That(player.ResurrectionPending,Is.False);
  Assert.That(player.Dead,Is.True);
  Assert.That(model.AppliedResurrections,Is.Zero);
  Assert.That(player.LifeRevision,Is.EqualTo(revision));
  Assert.That(fake.BattleCharas.Player.Health,Is.Zero);
  Assert.That(fake.BattleCharas.Player.Mana,Is.Zero);
  Assert.That(fake.BattleCharas.Player.Statuses,Is.Empty);
  Assert.That(fake.BattleCharas.Player.EffectLease.Active,Is.False);
  Assert.That(raises,Is.Empty);
  Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==125),Is.EqualTo(1));
  Assert.That(model.Faulted,Is.False,model.Failure);
 }

 [Test]public void LocalAcceptanceStartsItsOwnDelayAndAllowsOnlyMovementForFiveSeconds()
 {
  var (player,token,model)=InviteLocalPlayer();
  var native=fake.BattleCharas.Player;
  var death=player.LifeRevision;
  Step(3);
  Assert.That(player.Dead,Is.True);
  Assert.That(player.ResurrectionPending,Is.True);
  Assert.That(player.DecideResurrection(true),Is.True);
  Assert.That(player.ResurrectionPending,Is.True);
  Step(.01);
  Assert.That(player.ResurrectionPending,Is.True);
  Assert.That(player.Dead,Is.True);
  Assert.That(owned.ReadResurrectionDeathRevision(token),Is.Null);
  Assert.That(player.DecideResurrection(true),Is.False);
  Assert.That(player.DecideResurrection(false),Is.False);
  Step(2.5-.005);
  Assert.That(player.ResurrectionPending,Is.True);
  Assert.That(owned.ReadResurrectionDeathRevision(token),Is.Null);
  Assert.That(player.Dead,Is.True);
  Assert.That(model.AppliedResurrections,Is.Zero);
  Assert.That(native.Health,Is.Zero);
  Assert.That(native.Mana,Is.Zero);
  Assert.That(raises,Is.Empty);
  Step(.01);
  Assert.That(player.ResurrectionPending,Is.False);
  Assert.That(player.Dead,Is.False);
  Assert.That(LocalRises(),Is.EqualTo(1));
  Assert.That(player.LifeRevision,Is.EqualTo(death+1));
  Assert.That(native.Health,Is.EqualTo(20000));
  Assert.That(native.Mana,Is.EqualTo(2000));
  var receipt=raises.Single();
  Assert.That(receipt.Target,Is.EqualTo(token));
  Assert.That(receipt.Source,Is.EqualTo(source));
  Assert.That(receipt.DeathRevision,Is.EqualTo(death));
  Assert.That(receipt.LifeRevision,Is.EqualTo(player.LifeRevision));
  Assert.That(corpse.Dead,Is.True);
  Assert.That(player.MovementLocked,Is.False);
  Assert.That(player.ResurrectionActionLocked,Is.True);
  Assert.That(native.EffectLease.Identity!.LeaseId,Is.EqualTo(receipt.ExecutionId));
  Assert.That(native.EffectLease.NativeSequence,Is.EqualTo(receipt.GlobalSequence));
  Assert.That(native.EffectLease.Failure,Is.Null);
  var sprint=new SprintHandler();
  void Sprint()
  {
   sprint.OnAction(FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,3);
   player.FlushPendingStatuses();
  }
  Sprint();
  Assert.That(native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);
  Step(4.9);
  Assert.That(player.ResurrectionActionLocked,Is.True);
  Sprint();
  Assert.That(native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);
  Assert.That(native.Statuses.ContainsKey((418,source.EntityId)),Is.True);
  Step(.2);
  Assert.That(player.ResurrectionActionLocked,Is.False);
  Assert.That(native.Statuses.Keys.Any(k=>k.StatusId==418),Is.False);
  Assert.That(native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);
  Sprint();
  Assert.That(native.Statuses.Keys.Any(k=>k.StatusId==50),Is.True);
  Assert.That(native.Statuses.ContainsKey((43,source.EntityId)),Is.True);
  model.CompleteInput("offer");
  Step(3);
  Assert.That(model.AppliedResurrections,Is.EqualTo(1));
  Assert.That(raises,Has.Count.EqualTo(1));
  Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==125),Is.EqualTo(1));
  Assert.That(model.Faulted,Is.False,model.Failure);
 }
 [Test]public void CancelledCastNeverRevivesAndNeverReplaysOnDuplicateCompletion()
 {var m=Model(24,caster);Assert.That(m.Press("RAISE","cancel",[target],true,true,[target]),Is.True);Step(2);m.CancelInput("cancel");m.CompleteInput("cancel");Step(14);Assert.That(corpse.Dead,Is.True);Assert.That(raises,Is.Empty);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==125),Is.False);}
 [Test]public void AnotherRaiseWinningCannotApplyToASecondDeathRevisionOrReplayTheFirst()
 {var a=Model(24,caster);Assert.That(a.Press("RAISE","slow",[target],true,true,[target]),Is.True);a.CompleteInput("slow");var other=(SimPartyNpc)game.World.Party.Get(2)!;var b=Model(40,other);Assert.That(b.Press("SWIFTCAST","swift",[b.SourceActor],true,true,[b.SourceActor]),Is.True);b.CompleteInput("swift");Step(.8);Assert.That(b.Press("EGEIRO","quick",[target],true,true,[target]),Is.True);b.CompleteInput("quick");Step(4);Assert.That(raises,Has.Count.EqualTo(1));corpse.OnKilled(false);Step(10);Assert.That(corpse.Dead,Is.True);Assert.That(raises,Has.Count.EqualTo(1));Assert.That(a.AppliedResurrections,Is.Zero);Assert.That(a.CancelledTargets,Is.EqualTo(1));Assert.That(results.Count(r=>r.ActionId==125&&r.State=="cancelled"),Is.EqualTo(1));}
 [Test]public void LivingHostileAndUnownedTargetsNeverBecomeRaiseFallbacks()
 {var m=Model(24,caster);Assert.Throws<InvalidOperationException>(()=>m.Press("RAISE","alive",[source],true,true,[source]));Assert.Throws<InvalidOperationException>(()=>m.Press("RAISE","enemy",[enemy],true,true,[enemy]));owned.TryBind(game.Player!,out var player);Assert.Throws<InvalidOperationException>(()=>m.Press("RAISE","local",[player!],true,true,[player!]));Assert.Throws<InvalidOperationException>(()=>m.Press("RAISE","unknown",[target with{InstanceId=Guid.NewGuid()}],true,true,[target]));Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==125),Is.False);}
 [Test]public void ReferencePenaltyChangesPrimaryStatInsideExistingFormulaAndExpiresWithoutHpOrVitalityChange()
 {Raise();NpcCombatPresets.TryGet(21,out var p);var projected=owned.ProjectResurrectionAttributes(target,p!.Profile,out var percent);Assert.That(percent,Is.EqualTo(75));Assert.That(projected.MainStat,Is.EqualTo(p.Profile.MainStat*75/100));var normal=DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage,200,p.Profile));var weak=DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage,200,projected));Assert.That(weak.Amount,Is.Not.EqualTo((uint)(normal.Amount*.75m)),"Main attribute penalty is not a flat damage multiplier");Assert.That(Native.MaxHealth,Is.EqualTo(100003));Step(101);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId is 43 or 44 or 418),Is.False);Assert.That(Native.EffectLease.Active,Is.False);Assert.That(owned.ProjectResurrectionAttributes(target,p.Profile,out percent),Is.EqualTo(p.Profile));}
 [Test]public void RepeatedDeathUsesExplicitBrinkReferenceAndLeaveStillRestoresFullBaseline()
 {Raise();corpse.OnKilled(false);var m=Model(40,caster);Assert.That(m.Press("EGEIRO","again",[target],true,true,[target]),Is.True);m.CompleteInput("again");Step(12);Assert.That(raises.Last().WeaknessStatusId,Is.EqualTo(44));NpcCombatPresets.TryGet(21,out var p);owned.ProjectResurrectionAttributes(target,p!.Profile,out var percent);Assert.That(percent,Is.EqualTo(50));var n=Native;game.Leave();fake.Frame(.1f,game.Tick);Assert.That(game.Zone,Is.Null);Assert.That(n.Health,Is.EqualTo(n.MaxHealth));Assert.That(n.Mana,Is.EqualTo(n.MaxMana));Assert.That(n.Statuses,Is.Empty);Assert.That(n.EffectLease.Active,Is.False);}
 [Test]public void PostConfirmationObserverFailureRetainsMutationOwnershipAndCannotFakeLeave()
 {
  owned.ResurrectionConfirmed+=_=>throw new InvalidOperationException("Explicit source-resource consumer failure after actual native confirmation");
  AssertDelayedNpcFailure("consumer failure");
  // The first observer saw the native confirmation before the failing subscriber ran.
  Assert.That(raises.Single().ExecutionId,Is.EqualTo(Native.EffectLease.Identity!.LeaseId));
  Assert.That(raises.Single().GlobalSequence,Is.EqualTo(Native.EffectLease.NativeSequence));
  Assert.That(owned.ResurrectionCurrent(raises.Single()),Is.False);
  game.Leave();
  Assert.Throws<InvalidOperationException>(()=>fake.Frame(.1f,game.Tick));
  Assert.That(game.Zone,Is.Not.Null);
 }

 private void AssertDelayedNpcFailure(string failure)
 {
  var model=Model(24,caster);
  Assert.That(model.Press("RAISE","fail",[target],true,true,[target]),Is.True);
  Assert.That(model.CompleteInput("fail"),Is.True);
  Step(10);
  Assert.That(corpse.ResurrectionPending,Is.True);
  Assert.That(Native.EffectLease.Active,Is.False);
  Assert.That(raises,Is.Empty);
  Assert.That(model.TryGetConfirmedStatusSequence("fail",out var global),Is.True);
  // The spell has already been acknowledged. The world tick owns the delayed failure.
  try{Step(4);}
  finally{uncertain=true;}
  Assert.That(corpse.ResurrectionPending,Is.False);
  Assert.That(Native.EffectLease.Active,Is.True);
  Assert.That(Native.EffectLease.MutationStarted,Is.True);
  Assert.That(Native.EffectLease.Failure,Does.Contain(failure));
  Assert.That(Native.EffectLease.NativeSequence,Is.EqualTo(global));
  Assert.That(owned.ResurrectionOwnershipPending(target),Is.True);
  var identity=Native.EffectLease.Identity;
  model.CompleteInput("fail");
  Step(.1);
  Assert.That(Native.EffectLease.Identity,Is.EqualTo(identity));
  Assert.That(model.AppliedResurrections,Is.Zero);
  Assert.That(results.Any(r=>r.ActionId==125&&r.State=="applied"),Is.False);
  Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==125),Is.EqualTo(1));
  AssertSingleRevivalWarning(failure);
 }

 private void AssertSingleRevivalWarning(string failure)
 {
  var warnings=log.Warnings.Where(w=>w.Contains("[Resurrection]")).ToArray();
  Assert.That(warnings,Has.Length.EqualTo(1));
  Assert.That(warnings.Single(),Does.Contain(failure));
 }

 [Test]public void FirstModelCreatedAfterConfirmedRaiseReadsActualManaAndUsesNewWorldAnchor()
 {targetModel.Dispose();models.Remove(targetModel);observeExisting=false;Raise();Assert.That(Native.Mana,Is.EqualTo(2000));Step(6);targetModel=Model(21,corpse);Assert.That(targetModel.Snapshot.GetProperty("time").GetDouble(),Is.Zero);Assert.That(targetModel.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="MANA").GetProperty("value").GetDecimal(),Is.EqualTo(2000));Assert.That(targetModel.Press("HEAVY_SWING","first",[enemy],false,true,[target]),Is.True);targetModel.CompleteInput("first");Step(2);Assert.That(targetModel.Faulted,Is.False,targetModel.Failure);Assert.That(Native.Mana,Is.EqualTo(2000),"Source progression cannot overwrite actual confirmed native MP");}
 [Test]public void DeathAndAcceptanceBeforeNextModelAdvanceCannotReviveAnOldUnfinishedCast()
 {targetModel.Dispose();models.Remove(targetModel);targetModel=Model(24,corpse);Raise(40);Step(6);var third=(SimPartyNpc)game.World.Party.Get(2)!;third.OnKilled(false);owned.TryBind(third,out var thirdToken);Assert.That(targetModel.Press("RAISE","old-cast",[thirdToken!],true,true,[thirdToken!]),Is.True);targetModel.CompleteInput("old-cast");corpse.OnKilled(false);var rule=CombatResurrectionRules.Embedded.Find("SGE",24287,90)!;var plan=owned.PrepareResurrection(source,target,rule,out var reason);Assert.That(plan,Is.Not.Null,reason);var global=owned.Emit(source,new(24287,FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action,0,24287,0,0,caster.Rotation,caster.Proxy!.Position,Targets:[new(corpse.GameObjectId,[ActionEffectEntry.ActionMarker(24287)])]));owned.CommitResurrection(plan!,global);Step(12);Assert.That(third.Dead,Is.True);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Source==target.EntityId&&e.Effect.ActionId==125),Is.False);Assert.That(targetModel.Faulted,Is.False,targetModel.Failure);}
 private CombatResolutionRequest Hit(CombatLethalProtectionApplicability policy,uint shield=0)=>new(Guid.NewGuid(),enemy,target,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,new(100,0,0,0,1,"Explicit synthetic ordinary applicability, no retail encounter claim"),new(false,100,"Synthetic fixed geometry"),ExclusiveResponseOwnership:true,IncomingDamage:IncomingDamageCalculatorTests.Fixture(target.EntityId,target.GameObjectId) with{ShieldAmount=shield,ShieldSource="Explicit synthetic exact shield fixture"},LethalProtection:policy);
 [Test]public void ConfirmedTranscendentPrecedesShieldsAndReactionFeedbackButNeverAuthorizesUnknownAttacks()
 {Raise();Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.True);Assert.That(owned.RegisterExactShield(target,target,1457,2000,30,"Explicit synthetic shield fixture",out var reason),Is.True,reason);var incoming=new List<CombatConfirmedIncomingDamage>();var breaks=0;owned.IncomingDamageConfirmed+=incoming.Add;owned.ShieldBroken+=_=>breaks++;var service=new CombatResolutionService(new CombatActionCatalog([]),owned);var before=Native.Health;var unknown=service.Resolve(Hit(CombatLethalProtectionApplicability.Unknown,2000));Assert.That(unknown.State,Is.EqualTo("unsupported"),unknown.Reason);var request=Hit(CombatLethalProtectionApplicability.Eligible,2000);var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);Assert.That(result.AppliedDelta,Is.Zero);Assert.That(result.ShieldAbsorbed,Is.Zero);Assert.That(result.ShieldRemaining,Is.EqualTo(2000));Assert.That(Native.Health,Is.EqualTo(before));Assert.That(incoming,Is.Empty);Assert.That(breaks,Is.Zero);Assert.That(service.Resolve(request),Is.EqualTo(result));var bypass=service.Resolve(Hit(CombatLethalProtectionApplicability.Bypass,2000));Assert.That(bypass.ShieldAbsorbed,Is.EqualTo(1377));Assert.That(incoming,Has.Count.EqualTo(1));Assert.That(breaks,Is.Zero);}
 [Test]public void ExplicitResurrectionBypassDamagesWithoutEndingTheActionLock()
 {
  Raise();
  var before=Native.Health;
  var service=new CombatResolutionService(new CombatActionCatalog([]),owned);
  var result=service.Resolve(Hit(CombatLethalProtectionApplicability.Bypass));
  Assert.That(result.State,Is.EqualTo("applied"),result.Reason);
  Assert.That(result.AppliedDelta,Is.EqualTo(1377));
  Assert.That(Native.Health,Is.EqualTo(before-1377u));
  Assert.That(corpse.ResurrectionActionLocked,Is.True);
  Assert.That(corpse.ApplyDamage(123,100),Is.Zero);
 }
 [Test]public void PracticeProtectionSurvivesBypassAndExpiryInvalidatesPreparedHit()
 {
  Raise();
  var before=Native.Health;
  var service=new CombatResolutionService(new CombatActionCatalog([]),owned);
  game.GodMode=true;
  Assert.That(service.Resolve(Hit(CombatLethalProtectionApplicability.Unknown)).State,Is.EqualTo("unsupported"));
  var protectedHit=service.Resolve(Hit(CombatLethalProtectionApplicability.Bypass));
  Assert.That(protectedHit.State,Is.EqualTo("applied"),protectedHit.Reason);
  Assert.That(protectedHit.AppliedDelta,Is.Zero);
  Assert.That(Native.Health,Is.EqualTo(before));
  game.GodMode=false;
  var pending=service.Prepare(Hit(CombatLethalProtectionApplicability.Bypass),out var preview);
  Assert.That(pending,Is.Not.Null,preview.Reason);
  Step(5.1);
  Assert.That(service.Apply(pending!).State,Is.EqualTo("stale"));
  var ordinary=service.Resolve(Hit(CombatLethalProtectionApplicability.Eligible));
  Assert.That(ordinary.State,Is.EqualTo("applied"),ordinary.Reason);
  Assert.That(ordinary.AppliedDelta,Is.EqualTo(1377));
 }
 [Test]public void ResurrectionAcrossBindingsIsIndependentOfTankProtection()
 {
  var other=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false});
  Assert.That(other.TryBind(corpse,out var member),Is.True);
  Raise();
  Assert.That(other.TryReadResurrectionMana(member!,out var mp,out var life),Is.True);
  Assert.That(mp,Is.EqualTo(Native.Mana));
  Assert.That(life,Is.EqualTo(corpse.LifeRevision));
  NpcCombatPresets.TryGet(21,out var job);
  var expected=owned.ProjectResurrectionAttributes(target,job!.Profile,out _);
  Assert.That(other.ProjectResurrectionAttributes(member!,job.Profile,out var penalty),Is.EqualTo(expected));
  Assert.That(penalty,Is.EqualTo(75));
  var boss=game.World.Children.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);
  var hit=new ConfirmedEnemyDamage(game.World,boss,corpse,3500,DamageKind.Magic);
  Assert.That(hit.Prepare(),Is.True);
  Assert.That(hit.Immune,Is.True);
  var before=Native.Health;
  hit.ApplyHealth(before,100,Guid.NewGuid(),boss,out var effective);
  Assert.That(effective,Is.Zero);
  Assert.That(Native.Health,Is.EqualTo(before));
  Assert.That(other.TryRead(member!,out var active,out var reason),Is.True,reason);
  Assert.That(active!.ResurrectionLocked,Is.True);
  Assert.That(new ConfirmedEnemyDamage(game.World,boss,corpse,3500,DamageKind.Magic,admitTankProtection:false).Immune,Is.True);
  Step(5.1);
  Assert.That(other.TryRead(member!,out var expired,out reason),Is.True,reason);
  Assert.That(expired!.ResurrectionLocked,Is.False);
  Assert.That(new ConfirmedEnemyDamage(game.World,boss,corpse,3500,DamageKind.Magic,admitTankProtection:false).Immune,Is.False);
  Assert.That(new ConfirmedEnemyDamage(game.World,boss,corpse,3500,DamageKind.Magic).Immune,Is.False);
 }
 [Test]public void MovementAndReceivedHealingPreserveProtectionUntilOrdinaryActionsResume()
 {
  Raise();
  Assert.That(corpse.MovementLocked,Is.False);
  corpse.SetPosition(new Vector3(1,0,0));
  Native.Health=10000;
  owned.ApplyHealing(target,100);
  Assert.That(targetModel.Actions().Any(a=>a.Ready),Is.False);
  Assert.That(targetModel.Press("HEAVY_SWING","blocked",[enemy],false,true,[target]),Is.False);
  Assert.That(Native.Statuses.ContainsKey((418,source.EntityId)),Is.True);
  Step(6);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.False);
  Assert.That(targetModel.Press("HEAVY_SWING","action",[enemy],false,true,[target]),Is.True);
  targetModel.CompleteInput("action");
  Step(1);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.False);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43),Is.True);
  Assert.That(targetModel.Faulted,Is.False,targetModel.Failure);
 }
 [Test]public void HotSnapshotsKeepTheirPrimaryAttributeAfterWeaknessExpiresAndNewHotUsesRestoredStat()
 {targetModel.Dispose();models.Remove(targetModel);targetModel=Model(24,corpse);Raise(40);var remaining=corpse.ActiveStatuses.Single(s=>s.StatusId==43).RemainingTime;Step(remaining-9);Native.Health=1;Assert.That(targetModel.Press("REGEN","weak-hot",[target],true,true,[target]),Is.True);targetModel.CompleteInput("weak-hot");var at=results.Count;Step(19);var old=results.Skip(at).Where(r=>r.ActionId==137&&r.State=="applied").ToArray();Assert.That(old.Length,Is.GreaterThan(1));Assert.That(old.Select(r=>r.NominalAmount).Distinct().Count(),Is.EqualTo(1));Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43),Is.False);Native.Health=1;at=results.Count;Assert.That(targetModel.Press("REGEN","normal-hot",[target],true,true,[target]),Is.True);targetModel.CompleteInput("normal-hot");Step(5);var fresh=results.Skip(at).First(r=>r.ActionId==137&&r.State=="applied");Assert.That(fresh.NominalAmount,Is.GreaterThan(old[0].NominalAmount));Assert.That(targetModel.Faulted,Is.False,targetModel.Failure);}

 [Test]public void AReadablyIgnoredNativeModeTransitionRetainsPartialMutationWithoutPublishingSuccess()
 {
  Native.IgnoreModeWrites=true;
  AssertDelayedNpcFailure("normal mode");
  Assert.That(raises,Is.Empty);
  Assert.That(owned.TryReadResurrectionMana(target,out _,out _),Is.False);
  Assert.That(Native.CharacterMode,Is.EqualTo(FFXIVClientStructs.FFXIV.Client.Game.Character.CharacterModes.Dead));
  Assert.That(Native.Health,Is.EqualTo(20000));
 }
 [Test]public void AnUnknownCorpseShieldHudIsNeverClearedToMakeResurrectionPass()
 {Native.ShieldPercent=21;var m=Model(24,caster);Assert.That(m.Press("RAISE","unknown-shield",[target],true,true,[target]),Is.True);m.CompleteInput("unknown-shield");Step(10);Assert.That(m.Faulted,Is.False,m.Failure);Assert.That(corpse.Dead,Is.True);Assert.That(Native.Health,Is.Zero);Assert.That(Native.ShieldPercent,Is.EqualTo(21));Assert.That(raises,Is.Empty);Assert.That(m.ResurrectionReason,Does.Contain("shield"));Native.ShieldPercent=0;}
 [Test]public void TargetAlreadyRaisedKeepsItsExactHealthAndTheLateSpellOnlyAcknowledgesCancellation()
 {var m=Model(24,caster);Assert.That(m.Press("RAISE","late",[target],true,true,[target]),Is.True);m.CompleteInput("late");var other=(SimPartyNpc)game.World.Party.Get(2)!;var quick=Model(40,other);quick.Press("SWIFTCAST","instant",[quick.SourceActor],true,true,[quick.SourceActor]);quick.CompleteInput("instant");Step(.8);quick.Press("EGEIRO","winner",[target],true,true,[target]);quick.CompleteInput("winner");Step(4);Assert.That(corpse.Dead,Is.False);var hp=Native.Health;Step(10);Assert.That(Native.Health,Is.EqualTo(hp));Assert.That(raises,Has.Count.EqualTo(1));Assert.That(m.AppliedResurrections,Is.Zero);Assert.That(results.Single(r=>r.ActionId==125).State,Is.EqualTo("cancelled"));}

 [Test]public void LongCastBecomesAvailableAfterProtectionAndStillWaitsForCompletion()
 {
  targetModel.Dispose();models.Remove(targetModel);
  targetModel=Model(24,corpse);
  Raise(40);
  var blocked=targetModel.Actions().Single(a=>a.ActionId==120);
  Assert.That(blocked.Ready,Is.False);
  Assert.That(targetModel.Press(blocked.Key,"protected-cast",[target],true,true,[target]),Is.False);
  Assert.That(Native.Statuses.ContainsKey((418,source.EntityId)),Is.True);
  Step(6);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.False);
  var spell=targetModel.Actions().Single(a=>a.ActionId==120);
  Assert.That(spell.Ready,Is.True);
  Assert.That(spell.CastSeconds,Is.GreaterThan(1));
  Assert.That(targetModel.Press(spell.Key,"begin-cast",[target],true,true,[target]),Is.True);
  Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Source==target.EntityId&&e.Effect.ActionId==120),Is.False);
  targetModel.CancelInput("begin-cast");
 }
 [TestCase(90,true)][TestCase(100,true)][TestCase(90,false)][TestCase(100,false)]
 public void ManagedLifeResumesOnlyAfterRevivalWithoutRestoringBuffOrResettingCooldown(int level,bool spell)
 {
  targetModel.Dispose();models.Remove(targetModel);Native.ClassJob=19;
  var request=CombatAttributeProfileTests.Request(19);
  var attributes=CombatAttributeProfile.Compose(level==90?request:request with{Profile=CombatAttributeProfile.Unsynced100});
  var stats=attributes.HitAttributes;
  var operations = new List<string>();
  JsonElement ObserveRequest(object request)
  {
   operations.Add(JsonSerializer.SerializeToElement(request).GetProperty("op").GetString()!);
   return engine.Dispatch(request);
  }
  targetModel=new CombatJobModelBridge(ObserveRequest,owned,Metadata,results.Add,"managed-raise","PLD",target,
   attributes.Numeric,DirectFormula.PhysicalDamage,new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,
    determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed},nativeData:data,
   hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,stats,()=>new(.999m,.999m,1)),
   sourceRevision:()=>engine.SessionRevision("managed-raise"));
  targetModel.SetFriendlyParty([target]);models.Add(targetModel);
  Assert.That(targetModel.SourceDeathStateReason,Is.Not.Null);
  operations.Clear();
  corpse.ReviveFromLimitBreak();
  // The first button lookup must see the restored life and MP without a separate status read.
  if (level == 90)
   targetModel.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, ["FIGHT_OR_FLIGHT"]);
  else
   targetModel.ActionByKey("FIGHT_OR_FLIGHT");
  Assert.That(operations.Where(op => op is "sourceRevived" or "actions"),
   Is.EqualTo(new[] { "sourceRevived", "actions" }));
  Assert.That(targetModel.SourceDeathStateReason,Is.Null);
  Assert.That(targetModel.Press("FIGHT_OR_FLIGHT","buff",[target],true,true,[target]),Is.True);
  targetModel.CompleteInput("buff");Step(1);
  double Remaining()=>targetModel.Snapshot.GetProperty("cooldowns").EnumerateArray()
   .Single(r=>r.GetProperty("key").ValueEquals("cd_FIGHT_OR_FLIGHT")).GetProperty("nextStack").GetDouble();
  var before=Remaining();
  Assert.That(before,Is.GreaterThan(50));Assert.That(targetModel.Resource("FIGHT_OR_FLIGHT"),Is.Positive);
  corpse.OnKilled(false);
  Assert.That(targetModel.Actions().Any(a=>a.Ready),Is.False);
  Assert.Throws<InvalidOperationException>(()=>targetModel.Press("FAST_BLADE","dead",[enemy],false,true,[target]));
  Assert.That(owned.ReadSourceLifeBlock(target),Is.Null);
  Assert.That(Remaining(),Is.EqualTo(before).Within(.001));
  if(spell)Raise(40);else corpse.ReviveFromLimitBreak();
  Assert.That(targetModel.SourceDeathStateReason,Is.Null);
  if(spell)
  {
   Assert.That(raises.Single().Mana,Is.EqualTo(2000u));
   Assert.That(targetModel.Resource("MANA"),Is.InRange(2000m,2999m)); // Natural ticks after application.
  }
  else Assert.That(targetModel.Resource("MANA"),Is.EqualTo(10000m));
  Assert.That(targetModel.Resource("FIGHT_OR_FLIGHT"),Is.Zero);
  Assert.That(targetModel.Resource("GORING_BLADE_READY"),Is.Zero);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==76),Is.False);
  Assert.That(Remaining(),Is.EqualTo(before-(spell?12:0)).Within(.01));
  if(spell)Step(6);
  Assert.That(targetModel.Actions().Single(a=>a.Key=="FAST_BLADE").Ready,Is.True);
  Assert.That(targetModel.Press("FAST_BLADE","after",[enemy],false,true,[target]),Is.True);
  targetModel.CompleteInput("after");
 }

 [Test]public void UnreviewedPersonalBuffAndGaugeDeathStateCannotReappearAfterRaiseOrModelRecreation()
 {
  targetModel.Dispose();models.Remove(targetModel);
  targetModel=Model(19,corpse);
  observeExisting=false;
  Raise(40);Step(6);
  var buff=targetModel.Actions().Single(a=>a.ActionId==20);
  Assert.That(targetModel.Press(buff.Key,"buff",[target],true,true,[target]),Is.True);
  targetModel.CompleteInput("buff");Step(1);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==76),Is.True);
  corpse.OnKilled(false);
  Assert.That(targetModel.SourceDeathStateReason,Does.Contain("FIGHT_OR_FLIGHT"));
  Raise(40);
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==76),Is.False);
  Assert.That(targetModel.Press("FAST_BLADE","protected",[enemy],false,true,[target]),Is.False);
  Step(6);
  Assert.That(corpse.ResurrectionActionLocked,Is.False);
  Assert.That(targetModel.SourceDeathStateReason,Does.Contain("FIGHT_OR_FLIGHT"));
  Assert.That(targetModel.Actions().Any(a=>a.Ready),Is.False);
  Assert.Throws<InvalidOperationException>(()=>targetModel.Press("FAST_BLADE","after",[enemy],false,true,[target]));
  targetModel.Dispose();models.Remove(targetModel);
  targetModel=Model(19,corpse);Step(1);
  Assert.That(targetModel.SourceDeathStateReason,Does.Contain("FIGHT_OR_FLIGHT"));
  Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==76),Is.False);
  Assert.That(Native.Mana,Is.EqualTo(2000));
 }

 [TestCase("stale-local")][TestCase("hostile")][TestCase("other-world")][TestCase("status")][TestCase("hud")]
 public void CorpsePreflightRetainsWrongOwnershipOrUnknownNativeContextWithoutAnyMutation(string invalid)
 {fake.BattleCharas.Find(source.EntityId)!.ClassJob=24;var rule=CombatResurrectionRules.Embedded.Find("WHM",125,90)!;var chosen=target;var n=Native;if(invalid=="stale-local"){fake.BattleCharas.Player.MaxMana=10000;game.Player!.OnKilled(false);owned.TryBind(game.Player,out var local);chosen=local! with{InstanceId=Guid.NewGuid()};n=fake.BattleCharas.Find(chosen.EntityId)!;}if(invalid=="hostile"){var actor=game.World.Children.OfType<SimEnemy>().Single(a=>a.EntityId==enemy.EntityId);actor.ApplyDamage(actor.Health,100);chosen=enemy;n=fake.BattleCharas.Find(chosen.EntityId)!;}if(invalid=="other-world")chosen=target with{WorldId=Guid.NewGuid()};if(invalid=="status")n.Statuses.Add((76,source.EntityId),new StatusSlot(76,1,20,source.EntityId));if(invalid=="hud")n.ShieldPercent=21;var effects=fake.BattleCharas.ActionEffects.Count;var hp=n.Health;Assert.That(owned.PrepareResurrection(source,chosen,rule,out _),Is.Null);Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(effects));Assert.That(n.Health,Is.EqualTo(hp));Assert.That(n.EffectLease.Active,Is.False);if(invalid=="status"){Assert.That(n.Statuses.Keys.Any(k=>k.StatusId==76),Is.True);n.Statuses.Clear();}if(invalid=="hud"){Assert.That(n.ShieldPercent,Is.EqualTo(21));n.ShieldPercent=0;}}

 private CombatJobModelBridge LocalRaise()
 {var actor=game.World.Party.Player!;fake.BattleCharas.Find(actor.EntityId)!.ClassJob=24;owned.TryBind(actor,out var token);NpcCombatPresets.TryGet(24,out var p);var model=new CombatJobModelBridge(engine.Dispatch,owned,Metadata,results.Add,"local-raise","WHM",token!,p!.Profile,p.Action.Formula,nativeData:data,localPlayer:true);model.SetFriendlyParty([token!,target]);models.Add(model);Assert.That(model.Press("RAISE","accepted-local",[target],true,true,[target],nativeSequence:17),Is.True);model.CompleteInput("accepted-local");return model;}
 [TestCase("zero")][TestCase("throw")][TestCase("max-change")][TestCase("cancel-ack-zero")]
 public void LocalResponseUncertaintyBeforeMutationStillRetainsItsOriginalAcceptedInput(string fault)
 {if(fault=="cancel-ack-zero")Native.ShieldPercent=21;var m=LocalRaise();var player=fake.BattleCharas.Find(m.SourceActor.EntityId)!;player.ActionEffectReceipt=(effect,global)=>{if(effect.ActionId!=125)return global;if(fault is "zero" or "cancel-ack-zero")return 0;if(fault=="throw")throw new InvalidOperationException("Explicit native response uncertainty");if(fault=="max-change")Native.MaxHealth++;return global;};try{Assert.Throws<InvalidOperationException>(()=>Step(14));}finally{uncertain=true;player.ActionEffectReceipt=null;}Assert.That(m.Faulted,Is.True);Assert.That(player.EffectLease.Active,Is.True);Assert.That(player.EffectLease.AcceptedInputSequence,Is.EqualTo(17));Assert.That(player.EffectLease.MutationStarted,Is.False);Assert.That(corpse.Dead,Is.True);Assert.That(raises,Is.Empty);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Source==m.SourceActor.EntityId&&e.Effect.ActionId==125),Is.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>m.CompleteInput("accepted-local"));}
 [Test]public void DelayedNpcRevivalCannotTakeAnotherOwnersLeaseOrReplayAnAcknowledgedSpell()
 {
  var model=LocalRaise();
  var player=fake.BattleCharas.Find(model.SourceActor.EntityId)!;
  var owner=(ICombatEffectOwnership)corpse.Proxy!;
  var lease=new CombatEffectLeaseIdentity(target.WorldId,target.Generation,target.InstanceId,Guid.NewGuid(),
   target.EntityId,target.GameObjectId,"Independent fixture ownership");
  Step(10);
  Assert.That(corpse.ResurrectionPending,Is.True);
  Assert.That(model.TryGetConfirmedStatusSequence("accepted-local",out var global),Is.True);
  Assert.That(owner.AcquireEffectOwnership(lease,global,out var reason),Is.True,reason);
  try
  {
   Step(4);
   Assert.That(corpse.ResurrectionPending,Is.False);
   Assert.That(Native.EffectLease.Identity,Is.EqualTo(lease));
   Assert.That(Native.EffectLease.NativeSequence,Is.EqualTo(global));
   Assert.That(owned.ResurrectionOwnershipPending(target),Is.False);
   Assert.That(Native.Statuses,Is.Empty);
   Assert.That(Native.Mana,Is.Zero);
   Assert.That(Native.EffectLease.MutationStarted,Is.False);
   Assert.That(Native.EffectLease.Failure,Is.Null);
   Assert.That(player.EffectLease.Active,Is.False);
   Assert.That(model.Faulted,Is.False,model.Failure);
  }
  finally{Assert.That(owner.ReleaseEffectOwnership(lease,out _),Is.True);}
  model.CompleteInput("accepted-local");
  Assert.That(model.TryGetConfirmedStatusSequence("accepted-local",out var replay),Is.True);
  Assert.That(replay,Is.EqualTo(global));
  Step(3);
  Assert.That(corpse.Dead,Is.True);
  Assert.That(Native.Health,Is.Zero);
  Assert.That(raises,Is.Empty);
  Assert.That(model.AppliedResurrections,Is.Zero);
  Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Source==model.SourceActor.EntityId&&e.Effect.ActionId==125),Is.EqualTo(1));
  Assert.That(results.Any(r=>r.ActionId==125&&r.State=="applied"),Is.False);
  AssertSingleRevivalWarning("effect identity");
 }
 [Test]public void CasterDeathAfterAcceptedNativeCompletionKeepsUnacknowledgedLocalOwnershipWithoutRevival()
 {var m=LocalRaise();game.Player!.OnKilled(false);uncertain=true;Step(10);Assert.That(corpse.Dead,Is.True);Assert.That(raises,Is.Empty);Assert.That(fake.BattleCharas.Find(m.SourceActor.EntityId)!.EffectLease.AcceptedInputSequence,Is.EqualTo(17));Assert.That(m.ResurrectionReason,Does.Contain("before application"));Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Source==m.SourceActor.EntityId&&e.Effect.ActionId==125),Is.False);}

 [Test]public void OwnedNpcSprintWaitsForProtectionToExpireAndRetainsWeakness()
 {Raise();var count=fake.BattleCharas.ActionEffects.Count;Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.True);corpse.UseSprint(10);corpse.FlushPendingStatuses();Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);Assert.That(Native.Statuses.ContainsKey((418,source.EntityId)),Is.True);Step(6);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);corpse.UseSprint(10);corpse.FlushPendingStatuses();Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.False);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43),Is.True);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.True);Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(count));NpcCombatPresets.TryGet(21,out var p);owned.ProjectResurrectionAttributes(target,p!.Profile,out var penalty);Assert.That(penalty,Is.EqualTo(75));}
 [Test]public void ActionLockedNpcSprintCannotEndItsConfirmedTranscendent()
 {Raise();corpse.AddStatus(2,3);Assert.That(corpse.ActionsLocked,Is.True);corpse.UseSprint(10);corpse.FlushPendingStatuses();Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.True);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);}
 [Test]public void SprintWaitsForUnownedTranscendentToExpireWithoutRemovingIt()
 {
  caster.AddStatus(418,5,1,sourceObject:caster.GameObjectId);
  caster.UseSprint(10);
  caster.FlushPendingStatuses();
  var n=fake.BattleCharas.Find(caster.EntityId)!;
  Assert.That(n.Statuses.Keys.Any(k=>k.StatusId==418),Is.True);
  Assert.That(n.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);
  Step(5.1);
  caster.FlushPendingStatuses();
  Assert.That(n.Statuses.Keys.Any(k=>k.StatusId==418||k.StatusId==50),Is.False);
  caster.UseSprint(10);
  caster.FlushPendingStatuses();
  Assert.That(n.Statuses.Keys.Any(k=>k.StatusId==50),Is.True);
 }
 [Test]public void SprintOnDeadNpcHasNoStatusOrResurrectionMutation()
 {Assert.That(corpse.Dead,Is.True);corpse.UseSprint(10);corpse.FlushPendingStatuses();Assert.That(Native.Statuses,Is.Empty);Assert.That(corpse.Dead,Is.True);Assert.That(Native.Health,Is.Zero);Assert.That(raises,Is.Empty);}
 [Test]public void ProtectedSprintDoesNotTouchForeignImmunityAndOwnershipValidationRetainsUncertainty()
 {Raise();Native.Statuses.Remove((418,source.EntityId));Native.Statuses.Add((418,enemy.EntityId),new StatusSlot(418,1,3,enemy.EntityId));corpse.UseSprint(10);corpse.FlushPendingStatuses();Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);try{Assert.Throws<InvalidOperationException>(()=>corpse.ObserveActionBegin(3));}finally{uncertain=true;}Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418&&k.Source==enemy.EntityId),Is.True);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);Assert.That(Native.EffectLease.Active,Is.True);Assert.That(Native.EffectLease.Failure,Is.Not.Null);}

 [Test]public void SprintAfterImmunityExpiryStillPreservesUnknownOwnedWeaknessInsteadOfMutating()
 {Raise();Step(6);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==418),Is.False);Native.Statuses.Remove((43,source.EntityId));Native.Statuses.Add((43,enemy.EntityId),new StatusSlot(43,1,80,enemy.EntityId));try{Assert.Throws<InvalidOperationException>(()=>corpse.UseSprint(10));}finally{uncertain=true;}Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==43&&k.Source==enemy.EntityId),Is.True);Assert.That(Native.Statuses.Keys.Any(k=>k.StatusId==50),Is.False);Assert.That(Native.EffectLease.Failure,Is.Not.Null);}

}
