using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Dalamud.Plugin.Services;
using Lumina;
using Lumina.Data;
using Lumina.Excel;
using Dalamud.Game;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatAbsoluteHealingTests
{
    private sealed class InstalledActionSheet(GameData data):IDataManager
    {
        public ClientLanguage Language=>throw new NotSupportedException();
        public GameData GameData=>data;
        public ExcelModule Excel=>data.Excel;
        public bool HasModifiedGameDataFiles=>false;
        public ExcelSheet<T> GetExcelSheet<T>(ClientLanguage? language=null,string? name=null) where T:struct,IExcelRow<T> =>data.GetExcelSheet<T>()??throw new InvalidOperationException("Installed CN sheet is unavailable.");
        public SubrowExcelSheet<T> GetSubrowExcelSheet<T>(ClientLanguage? language=null,string? name=null) where T:struct,IExcelSubrow<T> =>throw new NotSupportedException();
        public FileResource? GetFile(string path)=>throw new NotSupportedException();
        public T? GetFile<T>(string path) where T:FileResource=>throw new NotSupportedException();
        public Task<T> GetFileAsync<T>(string path,CancellationToken token) where T:FileResource=>throw new NotSupportedException();
        public bool FileExists(string path)=>throw new NotSupportedException();
    }
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatResolutionTransport
    {
        public readonly List<ActionEffectData> Effects=[];
        public int Confirms;public bool FailEmit,FailApply,FailConfirm,DriftAfterConfirm,HideRecipient,NonPartyRecipient;
        public CombatActorToken? Hidden;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)
        {
            if(HideRecipient&&token==Hidden){actor=null;reason="Injected retired target";return false;}
            var read=owned.TryRead(token,out actor,out reason);
            if(read&&actor!=null&&NonPartyRecipient&&token==Hidden)actor=actor with{PartyMember=false};
            return read;
        }
        public uint Emit(CombatActorToken token,ActionEffectData data){Effects.Add(data);return FailEmit?0:owned.Emit(token,data);}
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>owned.ApplyDamage(target,amount,action);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>FailApply?0:owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)
        {Confirms++;if(FailConfirm)throw new InvalidOperationException("Injected confirmation failure");owned.Confirm(target,sequence,index,health);if(DriftAfterConfirm)owned.ApplyDamage(target,1,100);}
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc caster=null!,other=null!;private CombatActorToken source=null!,target=null!,enemy=null!;
    private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Begin()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        caster=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=24;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);
        owned.TryBind(caster,out var a);source=a!;owned.TryBind(other,out var b);target=b!;
        owned.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable),out var c);enemy=c!;
        other.Proxy!.SetPos(caster.Proxy.Position+new Vector3(2,0,0),0);
        foreach(var actor in new[]{caster,other}){var n=fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;n.MaxHealth=120000;n.Health=10000;}
        engine=new();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(24,out var preset);
        model=new(engine.Dispatch,transport,data.Action,results.Add,"absolute","WHM",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data);
        model.SetFriendlyParty([source,target]);
    }
    [TearDown]public void End(){model.Dispose();engine.Dispose();game.Dispose();results.Clear();}
    private void Press(bool complete=true,CombatActorToken? recipient=null)
    {Assert.That(model.Press("BENEDICTION","bene",[recipient??target],true,true),Is.True);if(complete)Assert.That(model.CompleteInput("bene"),Is.True,model.Failure);}
    [Test]public void OriginalApplicationClockUsesCurrentMaximumAndOneSelectedNativeRelease()
    {
        var action=model.Actions().Single(a=>a.ActionId==140);Assert.That(action.AbsoluteHealing,Is.True);Assert.That(action.HealingPotency,Is.Zero);
        Press();Assert.That(transport.Effects,Is.Empty);model.Advance(.619);Assert.That(transport.Effects,Is.Empty);
        var n=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;n.MaxHealth=200000;n.Health=30000;
        model.Advance(.002);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(other.Health,Is.EqualTo(200000));Assert.That(caster.Health,Is.EqualTo(10000));
        var receipt=results.Single(r=>r.State=="applied");Assert.That(receipt.NominalAmount,Is.EqualTo(170000));Assert.That(receipt.AppliedDelta,Is.EqualTo(170000));
        Assert.That(receipt.GlobalSequence,Is.GreaterThan(0));Assert.That(receipt.TargetEntityId,Is.EqualTo(target.EntityId));
        var release=transport.Effects.Single();Assert.That(release.ActionId,Is.EqualTo(140));Assert.That(release.Targets!.Single().Id.Id,Is.EqualTo(target.GameObjectId));
        var effect=release.Targets![0].Effects![0];Assert.That(effect.Type,Is.EqualTo(4));Assert.That(effect.Value+((effect.Param4&0x40)!=0?effect.Param3*65536:0),Is.EqualTo(170000));
        Assert.That(transport.Confirms,Is.EqualTo(1));model.CompleteInput("bene");model.Advance(2);Assert.That(transport.Effects.Count,Is.EqualTo(1));
    }
    [Test]public void ApplicationBeforeNativeCompletionRetainsEventWithoutEarlyMarkerOrReplay()
    {
        Press(false);model.Advance(.7);Assert.That(transport.Effects,Is.Empty);Assert.That(other.Health,Is.EqualTo(10000));
        Assert.That(model.CompleteInput("bene"),Is.True,model.Failure);Assert.That(other.Health,Is.EqualTo(120000));
        model.CompleteInput("bene");model.Advance(1);Assert.That(transport.Effects.Count,Is.EqualTo(1));
    }
    [Test]public void FullHealthStillAcknowledgesInputOnceWithZeroHealing()
    {
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=120000;Press();model.Advance(.7);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(results.Single().NominalAmount,Is.Zero);Assert.That(transport.Effects.Count,Is.EqualTo(1));
    }
    [TestCase(true)] [TestCase(false)]public void DeadOrRetiredRecipientIsCancelledBeforeApplication(bool death)
    {
        Press();if(death)fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;else{transport.Hidden=target;transport.HideRecipient=true;}
        model.Advance(.2);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=10000;transport.HideRecipient=false;
        model.Advance(1);Assert.That(transport.Effects,Is.Empty);Assert.That(other.Health,Is.EqualTo(10000));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void OwnerDeathRetiresAcceptedInputWithoutHealingAfterRevival()
    {
        Press();fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health=0;model.Advance(.2);
        fake.BattleCharas.ActorAt(caster.Proxy.Slot)!.Health=10000;model.Advance(1);Assert.That(transport.Effects,Is.Empty);Assert.That(other.Health,Is.EqualTo(10000));
    }
    [Test]public void ChangedFriendlyRosterDoesNotRedirectTheFrozenSelectedTarget()
    {Press();model.SetFriendlyParty([source]);model.Advance(.7);Assert.That(other.Health,Is.EqualTo(120000));Assert.That(caster.Health,Is.EqualTo(10000));}
    [Test]public void NativeAllyPermissionAllowsOwnedNonPartyFriendlyWithoutExpandingRoster()
    {transport.Hidden=target;transport.NonPartyRecipient=true;model.SetFriendlyParty([source]);Press();model.Advance(.7);Assert.That(other.Health,Is.EqualTo(120000));Assert.That(model.Faulted,Is.False,model.Failure);}
    [Test]public void LocalNativeSequenceIsPreservedOnTheOnlyDelayedHealingRelease()
    {
        model.Dispose();var player=game.World.Party.Player!;fake.BattleCharas.Player.ClassJob=24;owned.TryBind(player,out var local);source=local!;
        var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(24,out var preset);
        model=new(engine.Dispatch,transport,data.Action,results.Add,"absolute-player","WHM",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data,true);
        model.SetFriendlyParty([source,target]);other.Proxy!.SetPos(player.Proxy!.Position+new Vector3(2,0,0),0);
        Assert.That(model.Press("BENEDICTION","native",[target],true,true,nativeSequence:43),Is.True);Assert.That(model.CompleteInput("native"),Is.True);
        Assert.That(transport.Effects,Is.Empty);model.Advance(.7);Assert.That(transport.Effects.Single().SourceSequence,Is.EqualTo(43));
        model.CompleteInput("native");model.Advance(2);Assert.That(transport.Effects.Count,Is.EqualTo(1));
    }
    [Test]public void TargetDeathWhileNativeCompletionIsPendingDiscardsAlreadyProducedApplication()
    {
        Press(false);model.Advance(.7);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;
        model.CompleteInput("bene");fake.BattleCharas.ActorAt(other.Proxy.Slot)!.Health=10000;model.Advance(1);
        Assert.That(other.Health,Is.EqualTo(10000));Assert.That(transport.Effects,Is.Empty);
    }
    [TestCase(0d)] [TestCase(.7d)]public void CancelBeforeNativeCompletionRetiresAbsoluteOutputWithoutRollingBackOriginalCooldown(double elapsed)
    {
        Press(false);if(elapsed>0)model.Advance(elapsed);
        var cooldown=model.Snapshot.GetProperty("cooldowns").GetRawText();Assert.That(model.CancelInput("bene"),Is.True);
        Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(cooldown));
        model.Advance(1);model.CompleteInput("bene");Assert.That(other.Health,Is.EqualTo(10000));Assert.That(transport.Effects,Is.Empty);
        Assert.That(model.Actions().Single(a=>a.ActionId==140).Ready,Is.False);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void SelectedSelfIsAllowedAndHostileTargetIsRejected()
    {
        Assert.Throws<InvalidOperationException>(()=>model.Press("BENEDICTION","bad",[enemy],true,true));
        Press(recipient:source);model.Advance(.7);Assert.That(caster.Health,Is.EqualTo(120000));Assert.That(other.Health,Is.EqualTo(10000));
    }
    [Test]public void MultiTargetAndDifferentFriendlyRecipientsAreRejectedBeforeSourceMutation()
    {
        Assert.Throws<InvalidOperationException>(()=>model.Press("BENEDICTION","multi",[source,target],true,true));
        Assert.Throws<InvalidOperationException>(()=>model.Press("BENEDICTION","swap",[target],true,true,[source]));
        Assert.That(model.Actions().Single(a=>a.ActionId==140).Ready,Is.True);Assert.That(transport.Effects,Is.Empty);
    }
    [Test]public void SameSequenceCannotChangeTargetAndDuplicateCannotConsumeCooldownAgain()
    {
        Press();var cd=model.Snapshot.GetProperty("cooldowns").GetRawText();
        Assert.That(model.Press("BENEDICTION","bene",[target],true,true),Is.True);Assert.That(model.Snapshot.GetProperty("cooldowns").GetRawText(),Is.EqualTo(cd));
        Assert.Throws<InvalidOperationException>(()=>model.Press("BENEDICTION","bene",[source],true,true));model.Advance(.7);Assert.That(transport.Effects.Count,Is.EqualTo(1));
    }
    [TestCase("emit")] [TestCase("apply")] [TestCase("confirm")] [TestCase("readback")]
    public void PartialNativeFailureFaultsAndCannotReplay(string stage)
    {
        transport.FailEmit=stage=="emit";transport.FailApply=stage=="apply";transport.FailConfirm=stage=="confirm";transport.DriftAfterConfirm=stage=="readback";
        Press();model.Advance(.7);Assert.That(model.Faulted,Is.True);Assert.That(results.Last().State,Is.EqualTo("partial"));
        Assert.Throws<InvalidOperationException>(()=>model.Advance(1));Assert.That(transport.Effects.Count,Is.EqualTo(1));
    }
    [Test]public void UnsupportedNativeHealingAmountFaultsBeforeAnyRelease()
    {
        var n=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;n.MaxHealth=0x1000002;n.Health=1;Press();model.Advance(.7);
        Assert.That(model.Faulted,Is.True);Assert.That(transport.Effects,Is.Empty);
    }
    [Test,Category("InstalledClientIntegration")]public void NpcEmergencySelectionUsesTheSameSourceReservationAndDelayedNativeRelease()
    {
        var sqpack=Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if(string.IsNullOrWhiteSpace(sqpack)||!Directory.Exists(sqpack))Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to the reviewed installed CN sqpack directory for the real Action-sheet integration fixture.");
        model.Dispose();fake.BattleCharas.Player.ClassJob=28;game.World.SeatParty(new LocalPartyProvider().Roster(28));
        caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(n=>n.ClassJob==24);
        other=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(n=>n!=caster);
        owned.TryBind(caster,out var actor);source=actor!;owned.TryBind(other,out var recipient);target=recipient!;
        var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(24,out var preset);
        model=new(engine.Dispatch,transport,data.Action,results.Add,"emergency","WHM",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data);
        model.SetFriendlyParty([source,target]);other.Proxy!.SetPos(caster.Proxy!.Position+new Vector3(2,0,0),0);
        foreach(var member in new[]{caster,other}){var native=fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;native.MaxHealth=120000;native.Health=10000;native.MaxMana=native.Mana=10000;}
        Assert.That(model.Press("PRESENCE_OF_MIND","self-buff",[source],true,true),Is.True);model.CompleteInput("self-buff");model.Advance(1);
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health=120000;transport.Effects.Clear();results.Clear();
        var runtime=new ClientCombatRuntime(game);const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        typeof(ClientCombatRuntime).GetField("transport",flags)!.SetValue(runtime,owned);
        var models=(Dictionary<SimPartyNpc,CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels",flags)!.GetValue(runtime)!;
        models.Add(caster,model);
        using var installed=new GameData(sqpack!,new LuminaOptions{DefaultExcelLanguage=Language.ChineseSimplified});
        var manager=new InstalledActionSheet(installed);
        var service=typeof(Plugin).GetProperty(nameof(Plugin.DataManager),BindingFlags.Static|BindingFlags.NonPublic)!;var original=service.GetValue(null);service.SetValue(null,manager);
        try
        {
            object?[] arguments=[caster,preset,null];
            Assert.That(typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport",flags)!.Invoke(runtime,arguments),Is.True);
            var support=(DsrNpcSupportPlan)arguments[2]!;Assert.That(support.Target,Is.SameAs(other));Assert.That(support.Cast.ActionId,Is.EqualTo(140));
            Assert.That(typeof(ClientCombatRuntime).GetMethod("BeginModel",flags)!.Invoke(runtime,[caster,support.Cast]),Is.True);
            Assert.That(typeof(ClientCombatRuntime).GetMethod("ResolveModel",flags)!.Invoke(runtime,[caster,other,support.Cast]),Is.True);
            Assert.That(transport.Effects,Is.Empty);model.Advance(.621);Assert.That(other.Health,Is.EqualTo(120000));Assert.That(transport.Effects.Single().ActionId,Is.EqualTo(140));
        }
        finally{models.Remove(caster);runtime.Dispose();service.SetValue(null,original);}
    }
    [Test]public void StandaloneSourcePreservesOriginalMarkerOnlyBehaviorWhileOwnedModeAddsApplicationEvent()
    {
        foreach(var enabled in new[]{false,true})
        {
            var id="raw"+enabled;engine.Dispatch(new{op="create",id,job="WHM",ownedAbsolute=enabled});
            engine.Dispatch(new{op="press",id,action="BENEDICTION",sequence="source"});
            var early=engine.Dispatch(new{op="advance",id,seconds=.619});Assert.That(early.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="absoluteHealing"),Is.False);
            var due=engine.Dispatch(new{op="advance",id,seconds=.002});var effects=due.GetProperty("events").EnumerateArray().Where(e=>e.GetProperty("kind").GetString()=="absoluteHealing").ToArray();
            Assert.That(effects.Length,Is.EqualTo(enabled?1:0));if(enabled){Assert.That(effects[0].GetProperty("args")[0].GetProperty("applicationTime").GetDouble(),Is.EqualTo(.62).Within(.00001));}
            engine.Dispatch(new{op="dispose",id});
        }
    }
    [TestCase(0u)] [TestCase(65535u)] [TestCase(65536u)] [TestCase(0xFFFFFFu)]
    public void HealingEncodingMatchesPrimaryHealHighByteContract(uint amount)
    {
        var effect=ActionEffectEntry.Healing(amount);Assert.That(effect.Type,Is.EqualTo(4));Assert.That(effect.Param0,Is.Zero);Assert.That(effect.Param1,Is.Zero);Assert.That(effect.Param2,Is.Zero);
        Assert.That(effect.Value+((effect.Param4&0x40)!=0?effect.Param3*65536:0),Is.EqualTo(amount));Assert.That(effect.Param4,Is.EqualTo(amount>65535?0x40:0));
    }
    [Test]public void HealingEncodingNeverSilentlyTruncatesUnsupportedHighBits()=>Assert.Throws<ArgumentOutOfRangeException>(()=>ActionEffectEntry.Healing(0x1000000));
}
