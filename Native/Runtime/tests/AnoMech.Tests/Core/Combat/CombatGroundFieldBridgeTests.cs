using System.Numerics;using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.Native.Interfaces;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatGroundFieldBridgeTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;private CombatJobNativeData data=null!;private SimPartyNpc caster=null!;private CombatActorToken source=null!;private readonly List<CombatActorToken> party=[];private readonly List<CombatResolutionResult> results=[];
    private void Create(int job=24,int level=90,bool eden=false, Action<object>? observeRequest = null)
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var a in game.World.Party.AllMembers().OfType<SimPartyNpc>()){a.AiEnabled=false;a.SetPosition(Vector3.Zero);}caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a=>a.ClassJob==job);owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true){ JobSync = eden ? CombatJobSync.Level100Item735V1 : CombatJobSync.Standalone };data=CombatJobNativeData.LoadEmbedded();engine=new();foreach(var a in game.World.Party.AllMembers()){owned.TryBind(a,out var t);party.Add(t!);if(a==caster)source=t!;}NpcCombatPresets.TryGet((uint)job,out var preset);
        var numeric = level == 100 ? CombatAttributeProfile.Compose(Core.Combat.CombatAttributeProfileTests.Request((uint)job)
            with { Profile = CombatAttributeProfile.Unsynced100 }).Numeric : preset!.Profile with { Level = level };
        model=new(request => { observeRequest?.Invoke(request); return engine.Dispatch(request); },owned,data.Action,results.Add,"field",job==24?"WHM":"SCH",source,numeric,preset!.Action.Formula,nativeData:data);model.SetFriendlyParty(party);
    }
    [TearDown]public void Stop(){model?.Dispose();game?.Dispose();if(fake!=null)for(var i=0;i<22;i++)fake.Frame(.016f,_=>Natives.Tick(.016f));engine?.Dispose();party.Clear();results.Clear();}
    private FakeCharacter Native(CombatActorToken t)=>fake.BattleCharas.Find(t.EntityId)!;
    private void Step(double seconds){for(var time=0d;time<seconds-1e-6;time+=.1){var dt=Math.Min(.1,seconds-time);fake.Frame((float)dt,game.World.Tick);model.Advance(dt);}fake.Frame(0f,game.World.Tick);}
    private void Press(string key,string seq,CombatActorToken? target=null,Vector3? point=null,bool healing=true){Assert.That(model.Press(key,seq,[target??source],healing,true,model.Actions().Single(a=>a.Key==key).AoeHeal?party:new[]{target??source},groundPosition:point),Is.True);Assert.That(model.CompleteInput(seq),Is.True);}
    [Test]
    public void AFieldUpdatesTheSourceOnceUntilARecipientActuallyMovesAcrossItsBoundary()
    {
        var updates = new List<int[]>();
        Create(24, 100, true, request =>
        {
            var row = System.Text.Json.JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").ValueEquals("fieldGeometry"))
                updates.Add(row.GetProperty("inside").EnumerateArray().Select(i => i.GetInt32()).ToArray());
        });
        var first = party.First(t => t != source);
        var second = party.First(t => t != source && t != first);
        var centre = Native(source).Position;
        var outside = centre + new Vector3(50, 0, 0);
        Native(first).Position = centre;
        Native(second).Position = outside;
        Press("ASYLUM", "field", point: centre);
        Step(1.5);
        var before = updates.Count;
        Assert.That(before, Is.Positive);
        Step(.15);
        Step(.15);
        Assert.That(updates, Has.Count.EqualTo(before));
        Native(first).Position = outside;
        Native(second).Position = centre;
        Step(.15);
        Assert.That(updates, Has.Count.EqualTo(before + 1));
        Assert.That(updates[^1], Does.Not.Contain(party.IndexOf(first) + 1));
        Assert.That(updates[^1], Does.Contain(party.IndexOf(second) + 1));
    }

    [Test]public void AsylumUsesAcceptedWorldPointAndDynamicPartyGeometryWithOneRelease()
    {
        Create();var point=Native(source).Position+new Vector3(10,0,0);var outside=party.First(t=>t!=source);Native(outside).Position=point+new Vector3(20,0,0);foreach(var t in party)Native(t).Health=Native(t).MaxHealth/2;
        Press("ASYLUM","asylum",point:point);Step(5);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(results.Any(r=>r.ActionId==3569&&r.AppliedDelta>0),Is.True);Assert.That(results.Any(r=>r.ActionId==3569&&r.TargetEntityId==outside.EntityId),Is.False);var release=fake.BattleCharas.ActionEffects.Single(e=>e.Effect.ActionId==3569);Assert.That(release.Effect.Position,Is.EqualTo(point));
        Native(outside).Position=point;results.Clear();Step(4);Assert.That(results.Any(r=>r.ActionId==3569&&r.TargetEntityId==outside.EntityId&&r.AppliedDelta>0&&r.GlobalSequence==0),Is.True);Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==3569),Is.EqualTo(1));
    }
    [Test]
    public void AppliedSacredSoilKeepsItsFieldAndHealingAcrossDamageWindows()
    {
        Create(28);
        var world = game.World;
        var enemy = world.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile);
        enemy.SetPosition(Vector3.Zero);
        owned.TryBind(enemy, out var target);
        Press("BROIL_IV", "combat", target, healing: false);
        Step(4);
        Press("AETHERFLOW", "flow");
        Step(1);
        var admitted = world.DamageContext;
        model.InputContextCurrent = key => key != "soil" || world.DamageContext == admitted;
        Press("SACRED_SOIL", "soil", point: Native(source).Position);
        Step(2);
        var field = fake.GroundVfx.Instances.Single(v => v.Row == 1770);
        Assert.That(Native(source).Statuses.Values.Any(s => s.StatusId == 299), Is.True);
        world.SetDamageContext("P3");
        results.Clear();
        Step(5);
        Assert.That(field.Releases, Is.Zero);
        Assert.That(Native(source).Statuses.Values.Any(s => s.StatusId == 299), Is.True);
        Assert.That(results.Any(r => r.ActionId == 188 && r.NominalAmount > 0), Is.True);
        Step(18);
        Assert.That(field.Releases, Is.EqualTo(1));
        Assert.That(fake.GroundVfx.Instances.Count(v => v.Row == 1770), Is.EqualTo(1));
        Assert.That(Native(source).Statuses.Values.Any(s => s.StatusId == 299), Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 188), Is.EqualTo(1));
    }

    [Test]public void SacredSoilOriginalResourceRefreshAndExpiryReachActualRecipients()
    {
        Create(28);var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);enemy.SetPosition(Vector3.Zero);owned.TryBind(enemy,out var target);Press("BROIL_IV","combat",target,healing:false);Step(4);Press("AETHERFLOW","flow");Step(1);Press("SACRED_SOIL","soil",point:Native(source).Position);Step(5);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("AETHERFLOW"),Is.EqualTo(2));Assert.That(results.Any(r=>r.ActionId==188&&r.NominalAmount>0),Is.True);Assert.That(Native(source).Statuses.Values.Any(s=>s.StatusId==299),Is.True);Step(20);Assert.That(Native(source).Statuses.Values.Any(s=>s.StatusId==299),Is.False);
    }
    [TestCase(true)]
    [TestCase(false)]
    public void ReceivedHealingAtNativeExpiry(bool eden)
    {
        Create(level: eden ? 100 : 90, eden: eden);
        Press("ASYLUM", "expiry", point: Native(source).Position);
        Step(1.2);
        var rows = Native(source).Statuses;
        var key = rows.Keys.Single(key => key.StatusId == 1912);
        var active = rows[key];
        Assert.That(owned.ReadReceivedHealingEffects(source).Any(effect => effect.StatusId == 1912), Is.True);
        rows[key] = active with { RemainingTime = 0 };
        if (eden) Assert.That(owned.ReadReceivedHealingEffects(source), Is.Empty);
        else Assert.Throws<InvalidOperationException>(() => owned.ReadReceivedHealingEffects(source));
        rows[key] = active with { RemainingTime = 0, SourceEntityId = 0 };
        Assert.Throws<InvalidOperationException>(() => owned.ReadReceivedHealingEffects(source));
    }
    [Test]public void AsylumReceivedHealingUsesOriginalModifierForOnlyTheActualFieldRecipient()
    {
        Create();var point=Native(source).Position+new Vector3(10,0,0);var outside=party.First(t=>t!=source);Native(outside).Position=point+new Vector3(16,0,0);Press("CURE","base",outside);Step(3);var baseline=results.Last(r=>r.ActionId==120).NominalAmount;
        Press("ASYLUM","asylum",point:point);Step(1.2);Press("CURE","inside",source);Step(3);Assert.That(results.Last(r=>r.ActionId==120).NominalAmount,Is.EqualTo((uint)(baseline*1.1m)).Within(1));Press("CURE","outside",outside);Step(3);Assert.That(results.Last(r=>r.ActionId==120).NominalAmount,Is.EqualTo(baseline));
    }
    [Test]public void ActualPlayerStylePartyTargetsIncludeDistantMembersWithoutInvalidatingGroundCast()
    {
        Create();var far=party.First(t=>t!=source);Native(far).Position=Native(source).Position+new Vector3(100,0,0);var point=Native(source).Position;
        Assert.That(model.Actions().Single(a=>a.Key=="ASYLUM").AoeHeal,Is.True);Assert.That(model.Press("ASYLUM","player-style",party,true,true,party,groundPosition:point),Is.True);model.CompleteInput("player-style");Step(5);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(results.Any(r=>r.ActionId==3569&&r.TargetEntityId==far.EntityId),Is.False);Assert.That(results.Any(r=>r.ActionId==3569&&r.TargetEntityId==source.EntityId),Is.True);
    }
    [Test]public void CancelledFieldConsumesOriginalCooldownButNeverProjectsOrReleases()
    {
        Create();Assert.That(model.Press("ASYLUM","cancel",[source],true,true,party,groundPosition:Native(source).Position),Is.True);Assert.That(model.CancelInput("cancel"),Is.True);Step(6);model.CompleteInput("cancel");
        Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==3569),Is.False);Assert.That(results.Any(r=>r.ActionId==3569),Is.False);Assert.That(Native(source).Statuses.Values.Any(s=>s.StatusId==1912),Is.False);Assert.That(model.Actions().Single(a=>a.Key=="ASYLUM").Ready,Is.False);
    }
    [Test]public void ExpiryAndDuplicateCompletionCannotReplayFieldOrRetainItsRecipientStatus()
    {
        Create();Press("ASYLUM","expiry",point:Native(source).Position);Step(5);model.CompleteInput("expiry");Step(22);results.Clear();Step(5);
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==3569),Is.EqualTo(1));Assert.That(Native(source).Statuses.Values.Any(s=>s.StatusId==1912),Is.False);Assert.That(results.Any(r=>r.ActionId==3569),Is.False);
    }
    [Test]public void LeavingAsylumEndsOnlyThatRecipientsHealingAndReceivingBuff()
    {
        Create();var target=party.First(t=>t!=source);var point=Native(source).Position;Press("ASYLUM","leave",point:point);Step(4);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==1912),Is.True);Native(target).Position=point+new Vector3(30,0,0);results.Clear();Step(4);
        Assert.That(results.Any(r=>r.ActionId==3569&&r.TargetEntityId==target.EntityId),Is.False);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==1912),Is.False);Assert.That(Native(source).Statuses.Values.Any(s=>s.StatusId==1912),Is.True);
    }
    [Test]public void CasterOutsideAsylumCanHealTheInsideReceiverWithoutGrantingGlobalSelfBonus()
    {
        Create();var target=party.First(t=>t!=source);Press("CURE","base-target",target);Step(3);var baseline=results.Last(r=>r.ActionId==120).NominalAmount;var point=Native(source).Position;Press("ASYLUM","field",point:point);Step(1.2);Native(source).Position=point+new Vector3(20,0,0);Step(.1);Press("CURE","inside-target",target);Step(3);Assert.That(results.Last(r=>r.ActionId==120).NominalAmount,Is.EqualTo((uint)(baseline*1.1m)).Within(1));Press("CURE","outside-self",source);Step(3);Assert.That(results.Last(r=>r.ActionId==120).NominalAmount,Is.EqualTo(baseline));
    }
    [Test]public void GroundProbeSelectsBothReviewedFieldsWithoutPretendingTheyCanTargetSelf()
    {
        Create();var row=data.Action(3569)!;Assert.That(row.CanTargetSelf,Is.False);Assert.That(AnoMech.Control.ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),data.Action,"WHM",3569,90),Is.Not.Null);Assert.That(AnoMech.Control.ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,"WHM",3569,90),Is.Null);Assert.That(CombatGroundEffectRules.Embedded.Placement("SCH",188,90)?.Kind,Is.EqualTo("periodic"));
    }

    [Test]public void SoilLeavingAndReentryUseOriginalRecipientResourceTimerInsteadOfNewCSharpLinger()
    {
        Create(28);var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);enemy.SetPosition(Vector3.Zero);owned.TryBind(enemy,out var hostile);Press("BROIL_IV","combat",hostile,healing:false);Step(4);Press("AETHERFLOW","flow");Step(1);var point=Native(source).Position;Press("SACRED_SOIL","soil",point:point);Step(4);
        var target=party.First(t=>t!=source);var row=model.Snapshot.GetProperty("groundFields")[0].GetProperty("recipients").EnumerateArray().Single(t=>t.GetProperty("token").GetString()==target.InstanceId.ToString("N"));var remaining=row.GetProperty("remaining").GetDouble();Assert.That(remaining,Is.GreaterThan(0));Native(target).Position=point+new Vector3(30,0,0);Step(remaining/2);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==299),Is.True);Step(remaining/2+.3);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==299),Is.False);results.Clear();Step(.3);Assert.That(results.Any(r=>r.ActionId==188&&r.TargetEntityId==target.EntityId),Is.False);Native(target).Position=point;Step(3.2);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==299),Is.True);
    }
    [Test]public void OwnerDeathRetiresFieldAndRevivalCannotRestartItsOldTicks()
    {
        Create();Press("ASYLUM","death",point:Native(source).Position);Step(2);Native(source).Health=0;Step(.2);Assert.That(party.All(t=>!Native(t).Statuses.Values.Any(s=>s.StatusId==1912)),Is.True);Native(source).Health=Native(source).MaxHealth;results.Clear();Step(5);Assert.That(results.Any(r=>r.ActionId==3569),Is.False);Assert.That(model.Snapshot.GetProperty("groundFields").GetArrayLength(),Is.Zero);Assert.That(model.Snapshot.GetProperty("retiredGroundFields").GetInt32(),Is.EqualTo(1));
    }
    [Test]public void UntrackedForeignReceivingStatusIsPreservedAndCannotAuthorizeSourceHealing()
    {
        Create();var provider=game.World.Party.AllMembers().First(a=>a.EntityId==party.First(t=>t!=source).EntityId);caster.AddStatus(1912,20,sourceObject:provider.GameObjectId);fake.Frame(0f,game.World.Tick);Assert.Throws<InvalidOperationException>(()=>model.Press("CURE","unknown-field",[source],true,true));Assert.That(model.Faulted,Is.True);Assert.That(model.Failure,Does.Contain("confirmed owned field"));Assert.That(Native(source).Statuses.Values.Any(s=>s.StatusId==1912&&s.SourceEntityId==provider.EntityId),Is.True);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==120),Is.False);
    }
    [TestCase("WHM","ASYLUM",3569u,true,78)] [TestCase("SCH","SACRED_SOIL",188u,false,50)]
    public void SupportedSourceLevel70PreservesPretraitPayloadWithoutNativeLevel70NumericClaim(string job,string action,uint actionId,bool hasHot,int statusLevel)
    {
        Create();var sid="source-only70";engine.Dispatch(new{op="create",id=sid,job,level=70,ownedGround=true});
        if(job=="SCH")
        {
            Assert.That(engine.Dispatch(new{op="press",id=sid,action="RUIN_II",sequence="combat"}).GetProperty("accepted").GetBoolean(),Is.True);engine.Dispatch(new{op="advance",id=sid,seconds=3});Assert.That(engine.Dispatch(new{op="press",id=sid,action="AETHERFLOW",sequence="flow"}).GetProperty("accepted").GetBoolean(),Is.True);engine.Dispatch(new{op="advance",id=sid,seconds=1});
        }
        Assert.That(engine.Dispatch(new{op="press",id=sid,action,sequence="pretrait",groundInstance="level70",healTargetCount=1,fieldTargets=new[]{new{token="source-only-party",inside=true}}}).GetProperty("accepted").GetBoolean(),Is.True);
        var state=engine.Dispatch(new{op="advance",id=sid,seconds=5});Assert.That(state.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="hot"&&e.GetProperty("args")[0].GetProperty("skill").GetString()==action),Is.EqualTo(hasHot));Assert.That(CombatGroundEffectRules.Embedded.Placement(job,actionId,70)!.StatusMinimumLevel,Is.EqualTo(statusLevel));Assert.That(fake.BattleCharas.ActionEffects,Is.Empty,"This trait fixture must not project unsupported level70 numerical HP results");
    }
    [Test]public void InvalidNativePointDoesNotSpendTheOriginalGroundCooldown()
    {
        Create();Assert.Throws<InvalidOperationException>(()=>model.Press("ASYLUM","nan",[source],true,true,party,groundPosition:new Vector3(float.NaN,0,0)));Assert.Throws<InvalidOperationException>(()=>model.Press("ASYLUM","far",[source],true,true,party,groundPosition:Native(source).Position+new Vector3(100,0,0)));Assert.That(model.Actions().Single(a=>a.Key=="ASYLUM").Ready,Is.True);Assert.That(fake.BattleCharas.ActionEffects.Any(e=>e.Effect.ActionId==3569),Is.False);
    }

    [Test]public void SameFrameOwnerDeathFlushesRetiredStatusBeforeAnotherCasterObservesIt()
    {
        Create();var scholar=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==28);owned.TryBind(scholar,out var sch);NpcCombatPresets.TryGet(28,out var preset);var heals=new List<CombatResolutionResult>();using var other=new CombatJobModelBridge(engine.Dispatch,owned,data.Action,heals.Add,"other-sch","SCH",sch!,preset!.Profile,preset.Action.Formula,nativeData:data);other.SetFriendlyParty(party);
        Assert.That(other.Press("PHYSICK","base",[sch!],true,true),Is.True);other.CompleteInput("base");fake.Frame(3,game.World.Tick);other.Advance(3);var baseline=heals.Last(r=>r.ActionId==190).NominalAmount;
        Press("ASYLUM","field",point:Native(source).Position);Step(1.2);Assert.That(Native(sch!).Statuses.Values.Any(s=>s.StatusId==1912),Is.True);Native(source).Health=0;Step(.1);
        Assert.That(Native(sch!).Statuses.Values.Any(s=>s.StatusId==1912),Is.False);Assert.DoesNotThrow(()=>other.Advance(.1));Assert.That(other.Press("PHYSICK","after-death",[sch!],true,true),Is.True);other.CompleteInput("after-death");fake.Frame(3,game.World.Tick);other.Advance(3);Assert.That(heals.Last(r=>r.ActionId==190).NominalAmount,Is.EqualTo(baseline));Assert.That(other.Faulted,Is.False,other.Failure);
    }

    [Test]public void FieldStatusCommitPreservesHpManaAndAnExistingExactShieldLedger()
    {
        Create();var target=party.First(t=>t!=source&&game.World.Party.AllMembers().Any(a=>a.EntityId==t.EntityId&&a is SimPartyNpc));Assert.That(owned.RegisterExactShield(source,target,1457,1234,30,"Explicit synthetic preservation fixture",out var reason),Is.True,reason);var before=System.Text.Json.JsonSerializer.Serialize(owned.CaptureExactShields());var hp=Native(target).Health;var mp=Native(target).Mana;var hud=Native(target).ShieldPercent;
        var point=Native(source).Position;Press("ASYLUM","shield-field",point:point);Step(1.2);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==1912),Is.True);Assert.That(Native(target).Health,Is.EqualTo(hp));Assert.That(Native(target).Mana,Is.EqualTo(mp));Assert.That(Native(target).ShieldPercent,Is.EqualTo(hud));Assert.That(System.Text.Json.JsonSerializer.Serialize(owned.CaptureExactShields()),Is.EqualTo(before));
        Native(target).Position=point+new Vector3(30,0,0);Step(.1);Assert.That(Native(target).Statuses.Values.Any(s=>s.StatusId==1912),Is.False);Assert.That(System.Text.Json.JsonSerializer.Serialize(owned.CaptureExactShields()),Is.EqualTo(before));
    }

}

