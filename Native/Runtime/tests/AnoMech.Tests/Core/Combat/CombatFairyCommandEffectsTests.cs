using System.Numerics;using System.Text.Json;
using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatFairyCommandEffectsTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;private CombatJobModelBridge? otherModel;private CombatJobNativeData data=null!;
    private SimPartyNpc caster=null!;private CombatActorToken source=null!;private readonly List<CombatActorToken> party=[];private readonly List<CombatResolutionResult> results=[];
    private int channelRetireCalls;
    private JsonElement Dispatch(object request)
    {
        var payload = JsonSerializer.SerializeToElement(request);
        if (payload.GetProperty("op").GetString() == "retirePetChannel") channelRetireCalls++;
        return engine.Dispatch(request);
    }

    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var a in game.World.Party.AllMembers().OfType<SimPartyNpc>())a.AiEnabled=false;
        caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==28);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);data=CombatJobNativeData.LoadEmbedded();engine=new();
        foreach(var a in game.World.Party.AllMembers()){a.SetPosition(Vector3.Zero);owned.TryBind(a,out var token);party.Add(token!);if(a==caster)source=token!;}
        channelRetireCalls = 0;
        NpcCombatPresets.TryGet(28,out var preset);model=new(Dispatch,owned,data.Action,results.Add,"fairy","SCH",source,preset!.Profile,preset.Action.Formula,nativeData:data);model.SetFriendlyParty(party);
    }
    [TearDown]public void Stop(){otherModel?.Dispose();otherModel=null;model?.Dispose();game.Dispose();for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine.Dispose();party.Clear();results.Clear();}
    private void Advance(double seconds){for(var t=0d;t<seconds-1e-6;t+=.1){var dt=Math.Min(.1,seconds-t);model.Advance(dt);fake.Frame((float)dt,game.World.Tick);Natives.Tick((float)dt);}}
    private void Input(string key,string seq,CombatActorToken? target=null,bool healing=true){Assert.That(model.Press(key,seq,[target??source],healing,true,party),Is.True,model.Failure);Assert.That(model.CompleteInput(seq),Is.True,model.Failure);}
    private void Eos(){Input("SUMMON_EOS","eos");Advance(3);Assert.That(model.Summons.Single().State,Is.EqualTo("ready"));}
    private FakeCharacter Native(CombatActorToken t)=>fake.BattleCharas.Find(t.EntityId)!;
    private bool HasNativeStatus(CombatActorToken t,uint status)=>Native(t).Statuses.Values.Any(s=>s.StatusId==status&&s.SourceEntityId==source.EntityId);
    private void Gauge()
    {
        var actor=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);actor.SetPosition(Vector3.Zero);owned.TryBind(actor,out var enemy);Input("BROIL_IV","combat",enemy,false);Advance(4);Input("AETHERFLOW","flow");Advance(1);
        for(var i=0;i<3;i++){Input("ENERGY_DRAIN","drain"+i,enemy,false);Advance(1);}Assert.That(model.Resource("FAERIE_GAUGE"),Is.EqualTo(30));results.Clear();
    }
    [Test]public void WhisperAppliesOnceFromActualEosAndOriginalTicksHealFrozenPartyWithoutReplayingAbility()
    {
        Eos();foreach(var t in party)Native(t).Health=Native(t).MaxHealth/2;Input("WHISPERING_DAWN","dawn");Advance(1.5);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(party.All(t=>HasNativeStatus(t,315)),Is.True,model.PetCommandReason);var pet=model.Summons.Single().Pawn!;
        Assert.That(fake.BattleCharas.ActionEffects.Single(e=>e.Effect.ActionId==803).Source,Is.EqualTo(pet.EntityId));Advance(8);
        var heals=results.Where(r=>r.ActionId==803&&r.NominalAmount>0).ToArray();Assert.That(heals.Length,Is.GreaterThanOrEqualTo(16));Assert.That(heals.All(r=>r.AppliedDelta>0&&r.GlobalSequence==0),Is.True);Assert.That(heals.Select(r=>r.TargetEntityId).Distinct().Count(),Is.EqualTo(8));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16537),Is.EqualTo(1));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==803),Is.EqualTo(1));
    }
    [Test]public void AttachedWhisperContinuesAfterEosWasReplacedBySeraph()
    {
        Eos();Input("WHISPERING_DAWN","dawn");Advance(1.5);Input("SUMMON_SERAPH","seraph");Advance(7);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Summons.Single().PetRow,Is.EqualTo(15));Assert.That(results.Count(r=>r.ActionId==803&&r.NominalAmount>0),Is.GreaterThan(0));Assert.That(party.All(t=>HasNativeStatus(t,315)),Is.True);
    }
    [Test]public void SeraphWhisperUsesActualAngelHelperAndStatus()
    {
        Input("SUMMON_SERAPH","seraph");Advance(1);Input("WHISPERING_DAWN","angel");Advance(5);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(party.All(t=>HasNativeStatus(t,1874)),Is.True);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16550),Is.EqualTo(1));Assert.That(results.Any(r=>r.ActionId==16550&&r.NominalAmount>0&&r.GlobalSequence==0),Is.True);
    }
    [Test]public void BlessingSuppressesOriginalPlaceholderAndEmitsOneQueued320PetHeal()
    {
        Eos();foreach(var t in party)Native(t).Health=Native(t).MaxHealth/2;Input("FEY_BLESSING","bless");Assert.That(results,Is.Empty);Advance(.5);Assert.That(results,Is.Empty);Advance(.4);var heals=results.Where(r=>r.ActionId==16544&&r.NominalAmount>0).ToArray();Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(heals,Has.Length.EqualTo(8));Assert.That(heals.All(r=>r.NativeEmitterEntityId==model.Summons.Single().Pawn!.EntityId&&r.AppliedDelta>0),Is.True);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16544),Is.EqualTo(1));
    }
    [Test]public void OriginalPetAreaFreezesRecipientsAndPreservesUnknownConflictingIllumination()
    {
        Eos();var distant=party.First(t=>t!=source);Native(distant).Position=new(50,0,0);Input("WHISPERING_DAWN","dawn");Advance(1.5);Assert.That(HasNativeStatus(distant,315),Is.False);Native(distant).Position=Native(source).Position;Advance(5);Assert.That(results.Any(r=>r.ActionId==803&&r.NominalAmount>0&&r.TargetEntityId==distant.EntityId),Is.False);
        var foreign=game.World.Party.AllMembers().First(a=>a.EntityId==distant.EntityId);foreign.AddStatus(1875,20,sourceObject:caster.GameObjectId);fake.Frame(.1f,game.World.Tick);Input("FEY_ILLUMINATION","illum");Advance(1.5);Assert.That(HasNativeStatus(distant,1875),Is.True);Assert.That(HasNativeStatus(distant,317),Is.False);Assert.That(HasNativeStatus(source,317),Is.True);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void IlluminationUsesOriginalFeyMultiplierForAnotherHealersActualHealingSpell()
    {
        Eos();var actor=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==24);owned.TryBind(actor,out var whm);NpcCombatPresets.TryGet(24,out var preset);var heals=new List<CombatResolutionResult>();otherModel=new(engine.Dispatch,owned,data.Action,heals.Add,"whm","WHM",whm!,preset!.Profile,preset.Action.Formula,nativeData:data);
        void Cure(string seq){Assert.That(otherModel.Press("CURE","cure-"+seq,[whm!],true,true),Is.True);otherModel.CompleteInput("cure-"+seq);otherModel.Advance(3);fake.Frame(.1f,game.World.Tick);}
        Cure("base");var baseline=heals.Last(r=>r.ActionId==120).NominalAmount;Input("FEY_ILLUMINATION","illum");Advance(1.5);Assert.That(HasNativeStatus(whm!,317),Is.True);Cure("buff");var buff=heals.Last(r=>r.ActionId==120).NominalAmount;Assert.That(buff,Is.EqualTo((uint)(baseline*1.1m)).Within(1));
    }
    [Test]public void UnionConsumesOnlyOriginalGaugeAndHealsItsExactSelectedPartyMember()
    {
        Eos();Gauge();var target=party.First(t=>t!=source);Native(target).Health=Native(target).MaxHealth/2;Input("AETHERPACT","pact",target);Advance(12);Assert.That(model.Faulted,Is.False,model.Failure);var heals=results.Where(r=>r.ActionId==7438&&r.NominalAmount>0).ToArray();Assert.That(heals,Has.Length.EqualTo(3));Assert.That(heals.All(r=>r.TargetEntityId==target.EntityId&&r.GlobalSequence==0),Is.True);Assert.That(model.Resource("FAERIE_GAUGE"),Is.Zero);Assert.That(model.Resource("FEY_UNION"),Is.Zero);Assert.That(HasNativeStatus(target,1223),Is.False);
    }
    [Test]public void UnionOutOfRangeSkipsHealingWhileOriginalGaugeContinuesAndCanResumeInRange()
    {
        Eos();Gauge();var target=party.First(t=>t!=source);Input("AETHERPACT","pact",target);Advance(1);Assert.That(HasNativeStatus(target,1223),Is.True);var before=model.Resource("FAERIE_GAUGE");Native(target).Position=Native(source).Position+new Vector3(35,0,0);Advance(3.1);Assert.That(model.Resource("FAERIE_GAUGE"),Is.LessThan(before));Assert.That(results.Any(r=>r.ActionId==7438&&r.NominalAmount>0),Is.False);Native(target).Position=Native(source).Position+new Vector3(29,0,0);Advance(3.1);Assert.That(results.Any(r=>r.ActionId==7438&&r.NominalAmount>0&&r.TargetEntityId==target.EntityId),Is.True);
    }
    [Test]public void CancelledWhisperSpendsOriginalCooldownButCannotLaterReleaseOrHeal()
    {
        Eos();Assert.That(model.Press("WHISPERING_DAWN","cancel",[source],true,true,party),Is.True);Assert.That(model.CancelInput("cancel"),Is.True);Advance(6);model.CompleteInput("cancel");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId is 803 or 16537),Is.False);Assert.That(results.Any(r=>r.ActionId==803),Is.False);Assert.That(model.Actions().Single(a=>a.Key=="WHISPERING_DAWN").Ready,Is.False);
    }
    [Test]public void DispelledWhisperRecipientStaysRetiredWhileOtherPartyMembersContinue()
    {
        Eos();Input("WHISPERING_DAWN","dawn");Advance(1.5);var target=party.First(t=>t!=source);game.World.Party.AllMembers().Single(a=>a.EntityId==target.EntityId).RemoveStatus(315,caster.GameObjectId);fake.Frame(.1f,game.World.Tick);results.Clear();Advance(6);
        Assert.That(results.Any(r=>r.ActionId==803&&r.NominalAmount>0&&r.TargetEntityId==target.EntityId),Is.False);Assert.That(results.Any(r=>r.ActionId==803&&r.NominalAmount>0&&r.TargetEntityId!=target.EntityId),Is.True);Advance(16);Assert.That(party.All(t=>!HasNativeStatus(t,315)),Is.True);
    }
    [Test]public void ExplicitDissolveRemovesActualChannelStatusesWithoutGhostsOrFurtherGaugeSpending()
    {
        Eos();Gauge();var target=party.First(t=>t!=source);Input("AETHERPACT","pact",target);Advance(1);Assert.That(HasNativeStatus(target,1223),Is.True);Input("DISSOLVE_UNION","stop");var left=model.Resource("FAERIE_GAUGE");results.Clear();Advance(6);
        Assert.That(model.Resource("FAERIE_GAUGE"),Is.EqualTo(left));Assert.That(model.Resource("FEY_UNION"),Is.Zero);Assert.That(HasNativeStatus(target,1223),Is.False);Assert.That(results.Any(r=>r.ActionId==7438&&r.NominalAmount>0),Is.False);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]
    public void RetiredFairyChannelNeedsOnlyOneEngineCallAcrossDisplayFrames()
    {
        Eos();
        Gauge();
        var target = party.First(t => t != source);
        Input("AETHERPACT", "observed-channel", target);
        Advance(1);
        Assert.That(HasNativeStatus(target, 1223), Is.True);
        Native(target).Health = 0;
        var remainingGauge = model.Resource("FAERIE_GAUGE");
        for (var frame = 0; frame < 60; frame++) Advance(.1);
        Assert.That(channelRetireCalls, Is.EqualTo(1));
        Assert.That(model.Resource("FEY_UNION"), Is.Zero);
        Assert.That(model.Resource("FAERIE_GAUGE"), Is.EqualTo(remainingGauge));
        Native(target).Health = Native(target).MaxHealth;
        Advance(3);
        Assert.That(channelRetireCalls, Is.EqualTo(1));
    }

    [Test]
    public void ReplacingEosRetiresOnlyHerOriginalChannel()
    {
        Eos();
        Gauge();
        var target = party.First(t => t != source);
        Input("AETHERPACT", "before-seraph", target);
        Advance(1);
        Assert.That(HasNativeStatus(target, 1223), Is.True);
        Input("SUMMON_SERAPH", "seraph");
        Advance(24);
        Assert.That(channelRetireCalls, Is.EqualTo(1));
        Assert.That(HasNativeStatus(target, 1223), Is.False);
        Input("AETHERPACT", "after-seraph", target);
        Advance(1);
        Assert.That(HasNativeStatus(target, 1223), Is.True);
        Native(target).Health = 0;
        Advance(3);
        Assert.That(channelRetireCalls, Is.EqualTo(2));
        Assert.That(model.Resource("FEY_UNION"), Is.Zero);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]public void RecipientDeathStopsOriginalChannelBeforeMoreGaugeOrHealingCanBeConsumed()
    {
        Eos();Gauge();var target=party.First(t=>t!=source);Input("AETHERPACT","pact",target);Advance(1);Native(target).Health=0;var left=model.Resource("FAERIE_GAUGE");results.Clear();Advance(6);Native(target).Health=Native(target).MaxHealth;Advance(3);
        Assert.That(model.Resource("FAERIE_GAUGE"),Is.EqualTo(left));Assert.That(model.Resource("FEY_UNION"),Is.Zero);Assert.That(results.Any(r=>r.ActionId==7438&&r.NominalAmount>0),Is.False);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void OwnDispelledIlluminationCannotRemainAsAStaleBuiltinHealingModifier()
    {
        Eos();Input("PHYSICK","before");Advance(3);var baseline=results.Last(r=>r.ActionId==190).NominalAmount;Input("FEY_ILLUMINATION","illum");Advance(1.5);caster.RemoveStatus(317,caster.GameObjectId);fake.Frame(.1f,game.World.Tick);Input("PHYSICK","after");Advance(3);
        Assert.That(model.Resource("FEY_ILLUMINATION"),Is.GreaterThan(0),"The original resource timer remains intact");Assert.That(results.Last(r=>r.ActionId==190).NominalAmount,Is.EqualTo(baseline));
    }
    [Test]public void NativePartialConfirmationPreservesOnlyConfirmedRecipientAndNeverReplaysHelper()
    {
        model.Dispose();var fault=new FailingPetStatusConfirmation(owned);NpcCombatPresets.TryGet(28,out var preset);model=new(engine.Dispatch,fault,data.Action,results.Add,"partial-fairy","SCH",source,preset!.Profile,preset.Action.Formula,nativeData:data);model.SetFriendlyParty(party);Eos();Input("WHISPERING_DAWN","partial");model.Advance(1.5);fake.Frame(.1f,game.World.Tick);
        Assert.That(model.Faulted,Is.True);Assert.That(party.Count(t=>HasNativeStatus(t,315)),Is.EqualTo(1));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==803),Is.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.Advance(3));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==803),Is.EqualTo(1));
    }
    private sealed class FailingPetStatusConfirmation(OwnedWorldCombatTransport inner):ICombatHealingPayloadTransport,ICombatSummonTransport
    {
        private uint action;
        public bool IsFrameworkThread=>inner.IsFrameworkThread;public bool Ready=>inner.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>inner.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData effect){action=effect.ActionId;return inner.Emit(source,effect);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint id)=>inner.ApplyDamage(target,amount,id);public uint ApplyHealing(CombatActorToken target,uint amount)=>inner.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint global,byte index,uint hp){if(action==803&&index==1)throw new InvalidOperationException("Pet status post-emission confirmation failure");inner.Confirm(target,global,index,hp);}
        public bool AddPeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status,float duration)=>inner.AddPeriodicStatus(source,target,status,duration);
        public CombatPeriodicStatusState PeriodicStatusState(CombatActorToken source,CombatActorToken target,ushort status)=>inner.PeriodicStatusState(source,target,status);
        public void RemovePeriodicStatus(CombatActorToken source,CombatActorToken target,ushort status)=>inner.RemovePeriodicStatus(source,target,status);public void PresentPeriodicTick(CombatActorToken target,uint amount,bool heal)=>inner.PresentPeriodicTick(target,amount,heal);
        public CombatLayeredRecipientModifiers ReadHealingPayloadModifiers(CombatActorToken target)=>inner.ReadHealingPayloadModifiers(target);
        public bool CanAttachPayloadStatus(CombatActorToken source,CombatActorToken target,ushort status,IReadOnlyList<ushort> conflicts,out string reason)=>inner.CanAttachPayloadStatus(source,target,status,conflicts,out reason);
        public void SynchronizeSummons(CombatActorToken source,Guid lifetime,IReadOnlyList<CombatJobSummonInstance> states)=>inner.SynchronizeSummons(source,lifetime,states);
        public string ResolveSummonEmitter(CombatActorToken source,Guid lifetime,string helper,out CombatActorToken? token,out string reason)=>inner.ResolveSummonEmitter(source,lifetime,helper,out token,out reason);
        public IReadOnlyList<CombatSummonView> CaptureSummons(CombatActorToken source)=>inner.CaptureSummons(source);public void ClearSummons(CombatActorToken source,Guid lifetime)=>inner.ClearSummons(source,lifetime);
    }

}

