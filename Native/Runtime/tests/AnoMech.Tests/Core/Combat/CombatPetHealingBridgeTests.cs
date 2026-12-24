using System.Numerics;using System.Text.Json;
using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatPetHealingBridgeTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;private CombatJobNativeData data=null!;
    private SimPartyNpc caster=null!;private CombatActorToken source=null!;private readonly List<CombatActorToken> party=[];private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var a in game.World.Party.AllMembers().OfType<SimPartyNpc>())a.AiEnabled=false;
        caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==28);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);data=CombatJobNativeData.LoadEmbedded();engine=new();
        foreach(var a in game.World.Party.AllMembers()){a.SetPosition(Vector3.Zero);Assert.That(owned.TryBind(a,out var token),Is.True);party.Add(token!);if(a==caster)source=token!;}
        NpcCombatPresets.TryGet(28,out var preset);model=new(engine.Dispatch,owned,data.Action,results.Add,"seraph-healing","SCH",source,preset!.Profile,preset.Action.Formula,nativeData:data);model.SetFriendlyParty(party);
    }
    [TearDown]public void Stop(){model?.Dispose();game.Dispose();for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine.Dispose();party.Clear();results.Clear();}
    private void Advance(double seconds){for(var t=0d;t<seconds-1e-6;t+=.1){model.Advance(Math.Min(.1,seconds-t));fake.Frame(.1f,game.World.Tick);Natives.Tick(.1f);}}
    private void Summon(){Assert.That(model.Press("SUMMON_SERAPH","summon",[source],true,true),Is.True,model.Failure);Assert.That(model.CompleteInput("summon"),Is.True);Advance(1);}
    private void Command(string sequence="command"){Assert.That(model.Press("CONSOLATION",sequence,[source],true,true,party),Is.True,model.Failure);Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);}
    private FakeCharacter Native(CombatActorToken token)=>fake.BattleCharas.Find(token.EntityId)!;
    private uint Shield(CombatActorToken token)=>JsonSerializer.SerializeToElement(owned.CaptureExactShields()).EnumerateArray().Where(r=>r.GetProperty("TargetEntityId").GetUInt32()==token.EntityId).Aggregate(0u,(total,r)=>total+r.GetProperty("RemainingHp").GetUInt32());
    [Test]public void ActualQueuedPetHealAndSameCriticalBarrierReachAllFrozenPartyRecipientsOnce()
    {
        Summon();foreach(var t in party)Native(t).Health=Native(t).MaxHealth/2;
        var action=model.Actions().Single(a=>a.Key=="CONSOLATION");Assert.That(action.PetCommandEffectActionId,Is.EqualTo(16547));Assert.That(action.AoeHeal,Is.True);
        var pet=model.Summons.Single().Pawn!;Command();Assert.That(results,Is.Empty);Advance(.8);Assert.That(results,Is.Empty);Advance(.3);
        Assert.That(model.Faulted,Is.False,model.Failure);var heals=results.Where(r=>r.ActionId==16547&&r.State=="applied").ToArray();Assert.That(heals,Has.Length.EqualTo(8));
        foreach(var hit in heals){var recipient=party.Single(t=>t.EntityId==hit.TargetEntityId);Assert.That(hit.NativeEmitterEntityId,Is.EqualTo(pet.EntityId));Assert.That(hit.AppliedDelta,Is.GreaterThan(0));Assert.That(hit.SourceEntityId,Is.EqualTo(source.EntityId));Assert.That(Shield(recipient),Is.EqualTo(hit.NominalAmount));Assert.That(Native(recipient).Statuses.Values.Any(s=>s.StatusId==1917&&s.SourceEntityId==source.EntityId),Is.True);}
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16546),Is.EqualTo(1));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16547),Is.EqualTo(1));
        Assert.That(fake.BattleCharas.ActionEffects.Single(e=>e.Effect.ActionId==16547).Effect.AnimationTarget!.Value.Id,Is.EqualTo(pet.GameObjectId));
        model.CompleteInput("command");Advance(1);Assert.That(results.Count(r=>r.ActionId==16547),Is.EqualTo(8));
    }
    [TestCase(true)]
    [TestCase(false)]
    public void AiBonusForConsolationIsCapturedOnCommandAndItsBarrierUsesTheSameHeal(bool automated)
    {
        model.Dispose();
        NpcCombatPresets.TryGet(28, out var preset);
        var stats = new CombatHitAttributes(2000, 1500, preset!.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
        model = new(engine.Dispatch, owned, data.Action, results.Add, "pet-bonus", "SCH", source,
            preset.Profile, preset.Action.Formula,
            new { criticalHit = stats.CriticalHit, directHit = stats.DirectHit, determination = stats.Determination,
                skillSpeed = stats.SkillSpeed, spellSpeed = stats.SpellSpeed, procMode = "Never" }, data,
            hitSettlement: new(CombatHitSettlement.Level90, stats, () => new(.999m, .999m, 1),
                HealingProfileId: CombatHealingSettlement.Level90, HealingRoll: () => new(.999m, 1)));
        model.SetFriendlyParty(party);
        owned.PlayerDelegated = static () => false;
        Summon();
        foreach (var target in party) Native(target).Health = Native(target).MaxHealth / 2;
        caster.AiEnabled = automated;
        Plugin.Config.SaveAiBonuses(new() { damagePercent = 0, healingPercent = 30 });
        Command();
        caster.AiEnabled = !automated;
        Plugin.Config.SaveAiBonuses(new() { damagePercent = 0, healingPercent = 91 });
        Advance(1.2);
        Assert.That(model.Faulted, Is.False, model.Failure);
        var heals = results.Where(r => r.ActionId == 16547 && r.State == "applied").ToArray();
        Assert.That(heals, Has.Length.EqualTo(8));
        foreach (var hit in heals)
        {
            var steps = hit.CalculationSteps!;
            Assert.That(steps.ContainsKey("aiHealingBonusPercent"), Is.EqualTo(automated));
            if (automated)
            {
                Assert.That(steps["aiHealingBonusPercent"], Is.EqualTo(30));
                Assert.That(hit.NominalAmount, Is.EqualTo(decimal.Floor(steps["beforeAiBonus"] * 1.30m)));
            }
            Assert.That(hit.AppliedDelta, Is.EqualTo(hit.NominalAmount));
            Assert.That(Shield(party.Single(t => t.EntityId == hit.TargetEntityId)), Is.EqualTo(hit.NominalAmount));
        }
    }

    [Test]public void LateNativeCompletionAcknowledgesOwnerBeforePetHelperWithoutAnImmediateHeal()
    {
        Summon();Assert.That(model.Press("CONSOLATION","late",[source],true,true,party),Is.True);Advance(1.2);Assert.That(results,Is.Empty);
        Assert.That(model.CompleteInput("late"),Is.True,model.Failure);var effects=fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId is 16546 or 16547).ToArray();
        Assert.That(effects.Select(e=>e.Effect.ActionId),Is.EqualTo(new uint[]{16546,16547}));Assert.That(effects[0].Source,Is.EqualTo(source.EntityId));Assert.That(effects[1].Source,Is.Not.EqualTo(source.EntityId));Assert.That(effects[1].Effect.SourceSequence,Is.Zero);
    }
    [Test]public void ActualPetAreaSkipsDeadOrOutOfRangeMembersAndKeepsOtherRecipients()
    {
        Summon();Command();var others=party.Where(t=>t!=source).ToArray();Native(others[0]).Health=0;Native(others[1]).Position+=new Vector3(200,0,0);Advance(1.2);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(results.Count(r=>r.State=="applied"&&r.ActionId==16547),Is.EqualTo(6));Assert.That(model.CancelledTargets,Is.GreaterThanOrEqualTo(2));
    }
    [Test]public void CancelledNativeCommandKeepsOriginalChargeSpendingButCannotLaterHealOrComplete()
    {
        Summon();Assert.That(model.Press("CONSOLATION","cancel",[source],true,true,party),Is.True);
        Assert.That(model.CancelInput("cancel"),Is.True);model.CompleteInput("cancel");Advance(1.2);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId is 16546 or 16547),Is.False);Assert.That(results,Is.Empty);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c=>c.GetProperty("key").GetString()=="cd_CONSOLATION_INTERNAL").GetProperty("stacks").GetInt32(),Is.EqualTo(1));
    }
    [Test]public void CommandPastOriginalSeraphExpiryDoesNotGhostOntoAnExpiredPawn()
    {
        Summon();Advance(20.5);Command();Advance(1.3);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(results,Is.Empty);Assert.That(model.PetCommandReason,Does.Contain("retired"));Assert.That(model.Summons,Is.Empty);
    }
    [Test]public void OwnerDeathRetiresThePetAndRevivalCannotReceiveTheOldQueuedHeal()
    {
        Summon();Command();Native(source).Health=0;Advance(.5);Native(source).Health=Native(source).MaxHealth;Advance(1);
        Assert.That(results,Is.Empty);Assert.That(model.Summons,Is.Empty);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [TestCase(true)][TestCase(false)]
    public void SelectedSch90ConsolationCoexistsWithGalvanizeAndConsumesItsOwnShieldFirst(bool selected)
    {
        model.Dispose();NpcCombatPresets.TryGet(28,out var preset);
        model=new(engine.Dispatch,owned,data.Action,results.Add,"selected-pet-stack","SCH",source,preset!.Profile,preset.Action.Formula,
            nativeData:data,dsrPetBarrierProfile:selected?CombatHealerBarrierRules.DsrPetStacking90:null);
        model.SetFriendlyParty(party);
        Assert.That(model.Press("SUCCOR","stack-succor",[source],true,true,party),Is.True);
        Assert.That(model.CompleteInput("stack-succor"),Is.True);Advance(3);
        var before=party.ToDictionary(t=>t,Shield);
        Assert.That(before.Values.All(v=>v>0),Is.True);
        Summon();Command();Advance(1.2);
        Assert.That(model.Faulted,Is.False,model.Failure);
        foreach(var target in party)
        {
            var heal=results.Single(r=>r.ActionId==16547&&r.TargetEntityId==target.EntityId&&r.State=="applied");
            Assert.That(Shield(target),Is.EqualTo(before[target]+(selected?heal.NominalAmount:0)));
            if(!selected)continue;
            Assert.That(Native(target).Statuses.Values.Any(v=>v.StatusId==297),Is.True);
            Assert.That(Native(target).Statuses.Values.Any(v=>v.StatusId==1917),Is.True);
            var partial=heal.NominalAmount/2;
            Assert.That(owned.TryPrepareShield(target,Shield(target),partial,out var plan,out var reason),Is.True,reason);
            Assert.That(plan!.Preview.Entries.Single(e=>e.Key.StatusId==1917).Absorbed,Is.EqualTo(partial));
            Assert.That(plan.Preview.Entries.Single(e=>e.Key.StatusId==297).Absorbed,Is.Zero);
            Assert.That(owned.ConsumeShield(Guid.NewGuid(),plan,out reason),Is.True,reason);
            Assert.That(Shield(target),Is.EqualTo(before[target]+heal.NominalAmount-partial));
        }
        var after=party.ToDictionary(t=>t,Shield);Command("stack-repeat");Advance(1.2);
        foreach(var target in party)Assert.That(Shield(target),Is.EqualTo(after[target]),"An existing Seraphic Veil is preserved; this contract does not invent same-shield refresh semantics.");
    }

    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void DsrPetStackingCannotSelectOtherLevels(int level)
    {
        NpcCombatPresets.TryGet(28,out var preset);
        Assert.Throws<InvalidOperationException>(()=>new CombatJobModelBridge(engine.Dispatch,owned,data.Action,results.Add,
            "wrong-stack-level","SCH",source,preset!.Profile with{Level=level},preset.Action.Formula,nativeData:data,
            dsrPetBarrierProfile:CombatHealerBarrierRules.DsrPetStacking90));
    }

    [Test]public void ExistingExactBarrierIsPreservedWhenASecondConsolationCannotReplaceIt()
    {
        Summon();Command();Advance(1.2);var before=party.ToDictionary(t=>t,Shield);Command("second");Advance(1.2);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.RejectedBarriers,Is.EqualTo(8));Assert.That(results.Count(r=>r.ActionId==16547&&r.State=="applied"),Is.EqualTo(16));foreach(var t in party)Assert.That(Shield(t),Is.EqualTo(before[t]));
    }
    [Test]public void CommandRequiresItsActualSelfInputAndOwnedPartyRecipients()
    {
        Summon();Assert.Throws<InvalidOperationException>(()=>model.Press("CONSOLATION","other-input",[party.First(t=>t!=source)],true,true,party));
        var hostile=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);Assert.That(owned.TryBind(hostile,out var enemy),Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.Press("CONSOLATION","enemy-recipient",[source],true,true,[enemy!]));Assert.That(results,Is.Empty);
    }
    [Test]public void PendingPetHoldsItsOriginalQueuedHealingWithoutReplayingEitherCommand()
    {
        fake.BattleCharas.PacketSpawnFrames=(4,4);Assert.That(model.Press("SUMMON_SERAPH","pending-summon",[source],true,true),Is.True);model.CompleteInput("pending-summon");model.Advance(1);
        Command();model.Advance(1.2);Assert.That(results,Is.Empty);Assert.That(model.PendingSummonEvents,Is.EqualTo(1));
        for(var i=0;i<5;i++)fake.Frame(.016f,game.World.Tick);model.Advance(.01);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.PendingSummonEvents,Is.Zero);Assert.That(results.Count(r=>r.ActionId==16547&&r.State=="applied"),Is.EqualTo(8));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16546),Is.EqualTo(1));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16547),Is.EqualTo(1));
    }
    [Test]public void RealLocalSourceSequenceAppearsOnlyOnTheOwnerCommand()
    {
        model.Dispose();Assert.That(owned.TryBind(game.World.Party.Player!,out var local),Is.True);source=local!;fake.BattleCharas.Player.ClassJob=28;NpcCombatPresets.TryGet(28,out var preset);
        model=new(engine.Dispatch,owned,data.Action,results.Add,"local-pet-healing","SCH",source,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);model.SetFriendlyParty(party);
        Assert.That(model.Press("SUMMON_SERAPH","local-summon",[source],true,true,nativeSequence:51),Is.True);model.CompleteInput("local-summon");Advance(1);
        Assert.That(model.Press("CONSOLATION","local-command",[source],true,true,party,nativeSequence:52),Is.True);model.CompleteInput("local-command");Advance(1.2);
        Assert.That(model.Faulted,Is.False,model.Failure);var effects=fake.BattleCharas.ActionEffects.Where(e=>e.Effect.ActionId is 16546 or 16547).ToArray();Assert.That(effects,Has.Length.EqualTo(2));Assert.That(effects[0].Effect.SourceSequence,Is.EqualTo(52));Assert.That(effects[1].Effect.SourceSequence,Is.Zero);
    }
    [Test]public void StandaloneProfileRetainsBothOriginalHealingReports()
    {
        JsonElement Call(object request)=>engine.Dispatch(request);
        Call(new{op="create",id="original-sch",job="SCH",level=90});Call(new{op="press",id="original-sch",action="SUMMON_SERAPH",sequence="s"});Call(new{op="advance",id="original-sch",seconds=1});
        var first=Call(new{op="press",id="original-sch",action="CONSOLATION",sequence="c"}).GetProperty("state");var later=Call(new{op="advance",id="original-sch",seconds=1.2});
        var healing=first.GetProperty("events").EnumerateArray().Concat(later.GetProperty("events").EnumerateArray()).Where(e=>e.GetProperty("kind").GetString()=="healing").ToArray();
        Assert.That(healing,Has.Length.EqualTo(2));Assert.That(healing.All(e=>e.GetProperty("args")[0].GetProperty("base").GetInt32()==250),Is.True);Assert.That(healing.All(e=>e.GetProperty("args")[0].GetProperty("actionId").GetUInt32()==16546),Is.True);
        Call(new{op="dispose",id="original-sch"});
    }
    [Test]public void PartialNativeConfirmationCannotRegisterUnconfirmedBarriersOrReplayTheHelper()
    {
        model.Dispose();var failed=new ConfirmationFault(owned);NpcCombatPresets.TryGet(28,out var preset);
        model=new(engine.Dispatch,failed,data.Action,results.Add,"fault-pet-healing","SCH",source,preset!.Profile,preset.Action.Formula,nativeData:data);model.SetFriendlyParty(party);Summon();Command();Assert.Throws<InvalidOperationException>(()=>Advance(1.2));
        Assert.That(model.Faulted,Is.True);Assert.That(model.Failure,Does.Contain("confirmation fixture"));Assert.That(results.Count(r=>r.ActionId==16547&&r.State=="applied"),Is.EqualTo(1));Assert.That(owned.CaptureExactShields(),Has.Length.EqualTo(1));Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16547),Is.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.Advance(.1));
    }
    [Test]public void ConfirmedConsolationShieldUsesTheExistingExactAbsorptionLedger()
    {
        Summon();Command();Advance(1.2);var target=party[0];var amount=Shield(target);Assert.That(amount,Is.GreaterThan(0));
        Assert.That(owned.TryPrepareShield(target,amount,amount+1000,out var plan,out var reason),Is.True,reason);Assert.That(plan!.Preview.RemainingDamage,Is.EqualTo(1000));
        Assert.That(owned.ConsumeShield(Guid.NewGuid(),plan,out reason),Is.True,reason);Assert.That(Shield(target),Is.Zero);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==1917),Is.False);
    }
    [Test]public void PetBarrierNeverConvertsOrConsumesEmergencyTactics()
    {
        Assert.That(model.Press("EMERGENCY_TACTICS","et",[source],true,true),Is.True);model.CompleteInput("et");Advance(1);Summon();Command();Advance(1.2);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("EMERGENCY_TACTICS"),Is.EqualTo(1));Assert.That(model.AppliedBarriers,Is.EqualTo(8));Assert.That(results.Where(r=>r.ActionId==16547).All(r=>r.NominalAmount==r.ShieldRemaining),Is.True);
    }
    private sealed class ConfirmationFault(OwnedWorldCombatTransport inner):ICombatResolutionTransport,ICombatSummonTransport,ICombatHealerBarrierTransport
    {
        private uint last;
        public bool IsFrameworkThread=>inner.IsFrameworkThread;public bool Ready=>inner.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>inner.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData effect){last=effect.ActionId;return inner.Emit(source,effect);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>inner.ApplyDamage(target,amount,action);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>inner.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health){if(last==16547&&index==1)throw new InvalidOperationException("post-emission confirmation fixture");inner.Confirm(target,sequence,index,health);}
        public void SynchronizeSummons(CombatActorToken source,Guid lifetime,IReadOnlyList<CombatJobSummonInstance> states)=>inner.SynchronizeSummons(source,lifetime,states);
        public string ResolveSummonEmitter(CombatActorToken source,Guid lifetime,string helper,out CombatActorToken? token,out string reason)=>inner.ResolveSummonEmitter(source,lifetime,helper,out token,out reason);
        public IReadOnlyList<CombatSummonView> CaptureSummons(CombatActorToken source)=>inner.CaptureSummons(source);
        public void ClearSummons(CombatActorToken source,Guid lifetime)=>inner.ClearSummons(source,lifetime);
        public CombatNativeHealerBarrierPlan? PrepareHealerBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,uint nominal,bool critical,bool emergency,out string reason,Guid? execution=null)=>inner.PrepareHealerBarrier(source,target,job,action,level,nominal,critical,emergency,out reason,execution);
        public CombatHealerBarrierCommit CommitHealerBarrier(CombatNativeHealerBarrierPlan plan,CombatResolutionResult healing)=>inner.CommitHealerBarrier(plan,healing);
    }

}
