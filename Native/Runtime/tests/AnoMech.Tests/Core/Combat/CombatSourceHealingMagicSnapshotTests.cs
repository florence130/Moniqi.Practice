using System.Numerics;
using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatSourceHealingMagicSnapshotTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport transport=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;private CombatJobNativeData data=null!;
    private SimPartyNpc caster=null!;private SimPartyNpc provider=null!;private CombatActorToken source=null!;private readonly List<CombatResolutionResult> results=[];
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var a in game.World.Party.AllMembers().OfType<SimPartyNpc>()){a.AiEnabled=false;a.SetPosition(Vector3.Zero);}
        caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==24);provider=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==28);
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(caster,out var token);source=token!;data=CombatJobNativeData.LoadEmbedded();engine=new();CreateModel("snapshot");
    }
    private void CreateModel(string id){NpcCombatPresets.TryGet(24,out var preset);model=new(engine.Dispatch,transport,data.Action,results.Add,id,"WHM",source,preset!.Profile,preset.Action.Formula,nativeData:data);}
    [TearDown]public void Stop(){model.Dispose();game.Dispose();for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine.Dispose();results.Clear();}
    private void Step(double seconds){fake.Frame((float)seconds,game.World.Tick);model.Advance(seconds);}
    private void Begin(string key,string sequence){Assert.That(model.Press(key,sequence,[source],true,true),Is.True);Assert.That(model.CompleteInput(sequence),Is.True);}
    private uint Last(string key,bool periodic=false){var id=model.Actions().Single(a=>a.Key==key).ActionId;return results.Last(r=>r.ActionId==id&&r.NominalAmount>0&&(!periodic||r.GlobalSequence==0)).NominalAmount;}
    private uint Baseline(){Begin("CURE","base");Step(3);return Last("CURE");}
    private void Gain(float duration=20,ushort status=317){caster.AddStatus(status,duration,sourceObject:provider.GameObjectId);fake.Frame(0f,game.World.Tick);model.Advance(0);}
    private void Lose(ushort status=317){caster.RemoveStatus(status,provider.GameObjectId);fake.Frame(0f,game.World.Tick);model.Advance(0);}
    private float Cast=>model.Actions().Single(a=>a.Key=="CURE").CastSeconds;
    [Test]public void GainDuringCastAppliesAtOriginalConfirmation()
    {var baseline=Baseline();Begin("CURE","gain");Step(.5);Gain();Step(3);Assert.That(Last("CURE"),Is.EqualTo((uint)(baseline*1.1m)).Within(1));}
    [Test]public void LossDuringCastRemovesOnlyItsUnconfirmedModifier()
    {var baseline=Baseline();Gain();Begin("CURE","loss");Step(.5);Lose();Step(3);Assert.That(Last("CURE"),Is.EqualTo(baseline));}
    [Test]public void OneAdvanceCrossingNaturalEndThenConfirmationDoesNotBackfillBuff()
    {var baseline=Baseline();Gain(.25f);Begin("CURE","early-end");Step(3);Assert.That(Last("CURE"),Is.EqualTo(baseline));}
    [Test]public void OneAdvanceCrossingConfirmationThenNaturalEndKeepsFrozenModifier()
    {var baseline=Baseline();Gain(Cast+.15f);Begin("CURE","late-end");Step(3);Assert.That(Last("CURE"),Is.EqualTo((uint)(baseline*1.1m)).Within(1));}
    [Test]public void ExplicitLossAfterConfirmationBeforeApplicationKeepsFrozenModifier()
    {var baseline=Baseline();Gain();var cast=Cast;Begin("CURE","confirmed");Step(cast+.02);Assert.That(results.Count(r=>r.ActionId==120),Is.EqualTo(1));Lose();Step(2);Assert.That(Last("CURE"),Is.EqualTo((uint)(baseline*1.1m)).Within(1));}
    [Test]public void GainAfterConfirmationCannotRewriteThePendingApplicationSnapshot()
    {var baseline=Baseline();var cast=Cast;Begin("CURE","already-confirmed");Step(cast+.02);Gain();Step(2);Assert.That(Last("CURE"),Is.EqualTo(baseline));}
    [TestCase((ushort)317)]
    [TestCase((ushort)1875)]
    public void SameFrameGainIsFlushedBeforeHealingInput(ushort status)
    {
        var baseline=Baseline();caster.AddStatus(status,20,sourceObject:provider.GameObjectId);
        Assert.That(fake.BattleCharas.Find(source.EntityId)!.Statuses.Keys.Any(k=>k.StatusId==status),Is.False);
        Begin("CURE","same-frame-gain");Step(3);
        Assert.That(model.Faulted,Is.False);Assert.That(Last("CURE"),Is.EqualTo((uint)(baseline*1.1m)).Within(1));
    }
    [TestCase((ushort)317)]
    [TestCase((ushort)1875)]
    public void SameFrameLossIsFlushedBeforeHealingInput(ushort status)
    {
        var baseline=Baseline();Gain(20,status);caster.RemoveStatus(status,provider.GameObjectId);
        Assert.That(fake.BattleCharas.Find(source.EntityId)!.Statuses.Keys.Any(k=>k.StatusId==status),Is.True);
        Begin("CURE","same-frame-loss");Step(3);
        Assert.That(model.Faulted,Is.False);Assert.That(Last("CURE"),Is.EqualTo(baseline));
    }
    [TestCase((ushort)317)]
    [TestCase((ushort)1875)]
    public void SelectedFairyMagicExpiresOnTheNativeFrameWithoutStoppingTheNextHeal(ushort status)
    {
        game.World.Numbers = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P1", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true };
        var baseline = Baseline();
        Gain(.2f, status);
        var native = fake.BattleCharas.Find(source.EntityId)!;
        var key = native.Statuses.Keys.Single(k => k.StatusId == status);
        native.Statuses[key] = native.Statuses[key] with { RemainingTime = 0 };
        Assert.That(caster.FindStatus(status, provider.GameObjectId)?.RemainingTime, Is.Positive);
        Assert.That(transport.ReadSourceHealingMagicEffects(source), Is.Empty);
        Begin("CURE", "native-expiry");
        Step(3);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(Last("CURE"), Is.EqualTo(baseline));
        Gain(20, status);
        Begin("CURE", "fresh-application");
        Step(3);
        Assert.That(Last("CURE"), Is.EqualTo((uint)(baseline * 1.1m)).Within(1));
    }

    [TestCase((ushort)317, false)]
    [TestCase((ushort)1875, false)]
    [TestCase((ushort)317, true)]
    public void OwnedLevel100FairyBonusEndsAtZeroWithTheSameProviderCheck(ushort status, bool wrongSource)
    {
        var owned = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true) { JobSync = CombatJobSync.Level100Item735V1 };
        Assert.That(owned.TryBind(caster, out var recipient), Is.True);
        Gain(.007217407f, status);
        var native = fake.BattleCharas.Find(source.EntityId)!;
        var key = native.Statuses.Keys.Single(k => k.StatusId == status);
        native.Statuses[key] = native.Statuses[key] with { RemainingTime = 0, SourceEntityId = wrongSource ? source.EntityId : provider.EntityId };
        if (wrongSource) Assert.Throws<InvalidOperationException>(() => owned.ReadSourceHealingMagicEffects(recipient!));
        else Assert.That(owned.ReadSourceHealingMagicEffects(recipient!), Is.Empty);
    }

    [TestCase(false, false)]
    [TestCase(true, true)]
    public void ExpiredFairyMagicStillRequiresTheSelectedEncounterAndMatchingProvider(bool selected, bool incorrectProvider)
    {
        game.World.Numbers = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P1", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = selected };
        Gain(.2f);
        var native = fake.BattleCharas.Find(source.EntityId)!;
        var key = native.Statuses.Keys.Single(k => k.StatusId == 317);
        native.Statuses[key] = native.Statuses[key] with { RemainingTime = 0, SourceEntityId = incorrectProvider ? source.EntityId : provider.EntityId };
        Assert.Throws<InvalidOperationException>(() => transport.ReadSourceHealingMagicEffects(source));
    }

    [Test]public void NativeAndLogicalProviderIdentityMismatchFaultsWithoutNewResponse()
    {
        Gain();var native=fake.BattleCharas.Find(source.EntityId)!;var key=native.Statuses.Keys.Single(k=>k.StatusId==317);native.Statuses[key]=native.Statuses[key] with{SourceEntityId=source.EntityId};var before=fake.BattleCharas.ActionEffects.Count;
        Assert.Throws<InvalidOperationException>(()=>model.Press("CURE","wrong-provider",[source],true,true));Assert.That(model.Faulted,Is.True);Assert.That(model.Failure,Does.Contain("identity differs: 317"));Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(before));
    }
    [Test]public void ExistingHotRetainsConfirmSnapshotAfterNativeBuffLoss()
    {
        Begin("REGEN","base-hot");Step(5);var baseline=Last("REGEN",true);Gain();Begin("REGEN","buffed-hot");Lose();results.Clear();Step(5);
        var id=model.Actions().Single(a=>a.Key=="REGEN").ActionId;var ticks=results.Where(r=>r.ActionId==id&&r.NominalAmount>0&&r.GlobalSequence==0).ToArray();Assert.That(ticks,Is.Not.Empty);Assert.That(ticks.All(r=>Math.Abs(r.NominalAmount-baseline*1.1m)<=1),Is.True);
    }
    [Test]public void HealingAbilityDoesNotAcquireHealingMagicMultiplier()
    {
        Begin("TETRAGRAMMATON","base-ability");Step(2);var baseline=Last("TETRAGRAMMATON");model.Dispose();CreateModel("ability");Gain();Begin("TETRAGRAMMATON","buffed-ability");Step(2);Assert.That(Last("TETRAGRAMMATON"),Is.EqualTo(baseline));
    }
    [Test]public void OtherReceivedHealingSameNameStatusIsNotFeyMagicAuthorization()
    {var baseline=Baseline();Gain(20,4402);Begin("CURE","received-healing");Step(3);Assert.That(Last("CURE"),Is.EqualTo(baseline));}
    [Test]public void SeraphicVariantUsesSameOriginalModifierWithoutStackingTwoFamilyWindows()
    {var baseline=Baseline();Gain();Gain(20,1875);Begin("CURE","both");Step(3);Assert.That(Last("CURE"),Is.EqualTo((uint)(baseline*1.1m)).Within(1));}
}
