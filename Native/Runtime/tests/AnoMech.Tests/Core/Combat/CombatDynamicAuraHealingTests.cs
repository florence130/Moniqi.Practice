using System.Numerics;using System.Text.Json;using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests.Core.Combat;
public sealed class CombatDynamicAuraHealingTests
{
 private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge model=null!;private SimCharacter caster=null!,near=null!,outside=null!;private CombatActorToken source=null!;private CombatActorToken[] roster=[];private readonly List<CombatResolutionResult> results=[];
 [SetUp]public void Start(){fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Game),game);DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);var actors=game.World.Party.AllMembers().ToArray();foreach(var a in actors){if(a is SimPartyNpc npc)npc.AiEnabled=false;a.SetPosition(new Vector3(100+20*Array.IndexOf(actors,a),0,0));var n=fake.BattleCharas.Find(a.EntityId)!;n.MaxHealth=100000;n.Health=1;}caster=actors[5];near=actors[0];outside=actors[1];caster.SetPosition(Vector3.Zero);near.SetPosition(new Vector3(7,0,0));outside.SetPosition(new Vector3(20,0,0));Native(caster).ClassJob=38;transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false});roster=actors.Select(a=>{transport.TryBind(a,out var t);return t!;}).ToArray();source=roster[5];engine=new();model=Create(source,false);}
 private CombatJobModelBridge Create(CombatActorToken token,bool local){NpcCombatPresets.TryGet(38,out var preset);var data=CombatJobNativeData.LoadEmbedded();var m=new CombatJobModelBridge(Dispatch,transport,data.Action,results.Add,local?"aura-player":"aura","DNC",token,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:local);m.SetFriendlyParty(roster);return m;}
    private int geometryUpdates;

    private JsonElement Dispatch(object request)
    {
        if (request.GetType().GetProperty("op")?.GetValue(request) is "auraGeometry") geometryUpdates++;
        return engine.Dispatch(request);
    }

    [Test]
    public void StableRecipientsSkipRedispatchButMotionStillEndsTheChannel()
    {
        Aura();
        Step(1);
        var first = geometryUpdates;
        Step(2);
        Assert.That(geometryUpdates, Is.EqualTo(first));
        outside.SetPosition(new Vector3(5, 0, 0));
        Step(.2);
        Assert.That(geometryUpdates, Is.EqualTo(first + 1));
        Native(caster).Rotation += .5f;
        Step(.2);
        Assert.That(model.Resource("IMPROVISATION"), Is.Zero);
        Assert.That(geometryUpdates, Is.EqualTo(first + 2));
        Assert.That(Status(near, 2695), Is.True);
    }

 [TearDown]public void End(){model?.Dispose();engine?.Dispose();game?.Dispose();results.Clear();}
 private FakeCharacter Native(SimCharacter actor)=>fake.BattleCharas.Find(actor.EntityId)!;
 private void Step(double seconds){for(var t=0d;t<seconds-1e-6;t+=.1){var dt=Math.Min(.1,seconds-t);fake.Frame((float)dt,d=>{game.Events.Advance(d);game.World.Tick(d);});model.Advance(dt,false);}}
 private void Aura(string seq="one",ushort native=0){Assert.That(model.Press("IMPROVISATION",seq,roster,true,true,roster,native),Is.True);Assert.That(model.CompleteInput(seq),Is.True);}
 private bool Status(SimCharacter actor,ushort sid)=>Native(actor).Statuses.Values.Any(s=>s.StatusId==sid&&s.SourceEntityId==source.EntityId);
 private CombatResolutionResult[] Heals(SimCharacter actor)=>results.Where(r=>r.ActionId==16014&&r.State=="applied"&&r.TargetEntityId==actor.EntityId).ToArray();
 [Test]public void OriginalApplicationGateAndRealSourceHotMetadataPreventEarlyStateAndHp()
 {var action=model.Actions().Single(a=>a.ActionId==16014);Assert.That(action.DynamicAuraHealing&&action.AoeHeal,Is.True);Assert.That(action.OverTime.EnumerateArray().Any(t=>t.GetProperty("healing").GetBoolean()&&t.GetProperty("effect").GetString()=="IMPROVISATION_REGEN"),Is.True);var native=CombatJobNativeData.LoadEmbedded().Action(16014)!;Assert.That(native.CastType,Is.EqualTo(7));Assert.That(native.EffectRange,Is.EqualTo(8));Aura();Step(.8);Assert.That(Status(caster,1827)||Status(caster,2695)||Status(near,2695),Is.False);Assert.That(results,Is.Empty);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==16014),Is.False);Step(.2);Assert.That(Status(caster,1827)&&Status(caster,2695)&&Status(near,2695),Is.True);Assert.That(Status(outside,2695),Is.False);Step(2);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Heals(caster).All(r=>r.GlobalSequence==0&&r.NominalAmount>0),Is.True);Assert.That(Heals(near),Is.Not.Empty);Assert.That(Heals(outside),Is.Empty);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16014),Is.EqualTo(1));}
 [Test]public void ActualEntryUsesOriginalRefreshAndExitKeepsOnlyLastFifteenSecondRecipientTimer()
 {Aura();Step(2);outside.SetPosition(new Vector3(7,0,0));Step(.5);Assert.That(Status(outside,2695),Is.False);Step(.7);Assert.That(Status(outside,2695),Is.True);outside.SetPosition(new Vector3(30,0,0));Step(8);Assert.That(Heals(outside),Is.Not.Empty);Assert.That(Status(outside,2695),Is.True);Step(7);Assert.That(Status(outside,2695),Is.False);var count=Heals(outside).Length;Step(4);Assert.That(Heals(outside).Length,Is.EqualTo(count));Assert.That(model.Faulted,Is.False,model.Failure);}
 [TestCase(false)] [TestCase(true)]public void MovementOrTurningCancelsOriginalChannelButPreservesAlreadyGrantedRegen(bool turn)
 {Aura();Step(3.2);if(turn)Native(caster).Rotation+=.5f;else caster.SetPosition(new Vector3(1,0,0));Step(.2);Assert.That(model.Resource("IMPROVISATION"),Is.Zero);Assert.That(model.Resource("RISING_RHYTHM"),Is.Zero);Assert.That(Status(caster,1827),Is.False);Assert.That(Status(near,2695),Is.True);var before=Heals(near).Length;Step(5);Assert.That(Heals(near).Length,Is.GreaterThan(before));Step(11);Assert.That(Status(near,2695),Is.False);}
 [Test]public void SourceNaturalExpiryAndRecipientResidualNeverCreateAnotherAbilityResponse()
 {Aura();Step(15.2);Assert.That(model.Resource("IMPROVISATION"),Is.Zero);Assert.That(Status(caster,1827),Is.False);Assert.That(Status(near,2695),Is.True);model.CompleteInput("one");var remaining=model.ActiveAuras[0].GetProperty("recipients").EnumerateArray().Single(r=>r.GetProperty("token").GetString()==roster[0].InstanceId.ToString("N")).GetProperty("remaining").GetDouble();Assert.That(remaining,Is.InRange(0,15));Step(remaining+.2);Assert.That(Status(near,2695),Is.False);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16014),Is.EqualTo(1));Assert.That(model.Faulted,Is.False,model.Failure);}
 [Test]public void PreparedCancellationRetiresAllOriginalEffectsWithoutRefundOrLateProjection()
 {Assert.That(model.Press("IMPROVISATION","cancel",roster,true,true,roster),Is.True);Assert.That(model.CancelInput("cancel"),Is.True);Step(5);model.CompleteInput("cancel");Assert.That(results,Is.Empty);Assert.That(Status(caster,1827)||Status(near,2695),Is.False);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==16014),Is.False);Assert.That(model.Actions().Single(a=>a.ActionId==16014).Ready,Is.False);}
 [Test]public void OwnerDeathAndWorldDisposalRetireExactAuraWithoutRevivalRestart()
 {Aura();Step(3.2);Native(caster).Health=0;Step(.2);Assert.That(Status(near,2695),Is.False);Native(caster).Health=100000;var count=results.Count;Step(4);Assert.That(results.Count,Is.EqualTo(count));Assert.That(model.ActiveAuras[0].GetProperty("retired").GetBoolean(),Is.True);model.Dispose();Assert.That(Status(caster,1827)||Status(near,2695),Is.False);}
 [Test]public void RecipientDeathAndPartyRemovalCannotPromoteAReplacementOrKeepOldTicks()
 {Aura();Step(3.2);Native(near).Health=0;Step(.2);var deadCount=Heals(near).Length;Native(near).Health=100000;Step(4);Assert.That(Heals(near).Length,Is.EqualTo(deadCount));Assert.That(Status(near,2695),Is.False);var retained=roster.Where(t=>t.EntityId!=near.EntityId).ToArray();model.SetFriendlyParty(retained);Step(.2);Assert.That(model.Faulted,Is.False,model.Failure);}
 [Test]public void ForeignSameStatusIsPreservedAndDoesNotAuthorizeHealingThatRecipient()
 {near.AddStatus(2695,30,sourceObject:outside.GameObjectId);fake.Frame(0f,game.World.Tick);Aura();Step(5);Assert.That(Heals(near),Is.Empty);Assert.That(Native(near).Statuses.Values.Any(s=>s.StatusId==2695&&s.SourceEntityId==outside.EntityId),Is.True);Assert.That(Heals(caster),Is.Not.Empty);Assert.That(model.AuraHealingReason,Does.Contain("foreign"));}
 [Test]public void ExactLocalInputIsAcknowledgedOnceAndPeriodicHpNeverReplaysTheInput()
 {model.Dispose();caster=game.World.Party.Player!;Native(caster).ClassJob=38;caster.SetPosition(Vector3.Zero);transport.TryBind(caster,out var t);source=t!;model=Create(source,true);Aura(native:17);Step(8);var response=fake.BattleCharas.ActionEffects.Single(e=>e.Effect.ActionId==16014);Assert.That(response.Effect.SourceSequence,Is.EqualTo(17));Assert.That(response.Effect.AnimationTarget?.Id,Is.EqualTo(source.GameObjectId));Assert.That(Heals(caster),Is.Not.Empty);Assert.That(Heals(caster).All(h=>h.GlobalSequence==0),Is.True);Assert.That(model.Faulted,Is.False,model.Failure);}
 [Test]public void UncompletedInputCannotApplyStatusesOrHealEvenWhenSourceClockCrossesApplicationAndTicks()
 {Assert.That(model.Press("IMPROVISATION","waiting",roster,true,true,roster),Is.True);Step(4);Assert.That(results,Is.Empty);Assert.That(Status(near,2695),Is.False);Assert.That(fake.BattleCharas.ActionEffects,Is.Empty);model.CancelInput("waiting");Step(2);Assert.That(results,Is.Empty);}
 [Test]public void PeriodicFeedbackFailureStopsRemainingWorkWithoutAbilityReplay()
 {transport.HealingConfirmed+=r=>{if(r.ActionId==16014)throw new InvalidOperationException("Explicit aura HP confirmation failure");};Aura();Assert.Throws<InvalidOperationException>(()=>Step(3));Assert.That(model.Faulted,Is.True);Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("one"));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16014),Is.EqualTo(1));}
 [Test]public void NativeMarkerFailureCannotAuthorizePredictedAuraStatusesOrHp()
 {Native(caster).ActionEffectReceipt=(_,_)=>0;Aura();Assert.Throws<InvalidOperationException>(()=>Step(3));Assert.That(model.Faulted,Is.True);Assert.That(Status(caster,1827)||Status(near,2695),Is.False);Assert.That(results,Is.Empty);Assert.That(Native(near).Health,Is.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("one"));}
 [Test]public void FullOverhealStillUsesPositiveOriginalPeriodicPotencyAndOneAcknowledgement()
 {Native(caster).Health=100000;Native(near).Health=100000;Aura();Step(5);Assert.That(Heals(near),Is.Not.Empty);Assert.That(Heals(near).All(r=>r.NominalAmount>0&&r.AppliedDelta==0&&r.GlobalSequence==0),Is.True);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16014),Is.EqualTo(1));}
 [Test]public void ActualWorldLeaveRemovesOwnedAuraAndCannotDeliverOldDelayedHp()
 {Aura();Step(2);Assert.That(Status(near,2695),Is.True);var before=results.Count;game.Leave();fake.Frame(.1f,game.Tick);Assert.That(game.Zone,Is.Null);Assert.DoesNotThrow(()=>model.Dispose());Assert.That(results.Count,Is.EqualTo(before));Assert.That(transport.Ready,Is.False);Assert.That(transport.TryRead(source,out _,out _),Is.False);}

}
