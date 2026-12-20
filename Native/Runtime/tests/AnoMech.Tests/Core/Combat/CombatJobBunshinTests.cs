using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge BunshinBridge(ObserveTransport observed,Func<CombatHitRolls> roll,int level=90,bool selected=true,CombatAttributeTimeline? timeline=null,CombatSyncedJob? preset=null)
    {
        fake.BattleCharas.Player.ClassJob=30;transport.TryBind(game.Player!,out var player);
        var a=timeline?.At(0).Attributes??CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        var context=preset?.Settlement(new AnoMech.Scenarios.Rng(1079).Fork)??new CombatHitSettlementContext(
            level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,a.HitAttributes,()=>new(.999m,.999m,1),Timeline:timeline??new(a));
        var s=context.Attributes;
        var model=new CombatJobModelBridge(engine.Dispatch,new BarrageTransport(observed,transport),id=>id is 17413 or 17419 or 17420 ? null : id is 2254 or 16488
            ? new(id,0,1,CanTargetSelf:true,CanTargetHostile:false,CastType:2,EffectRange:5) : new(id,100,1),results.Add,"bunshin-numbers","NIN",player!,preset?.Numeric??a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},nativeData:CombatJobNativeData.LoadEmbedded(),localPlayer:true,
            autoAttack:preset?.Weapon,autoApplicationProfile:preset==null?null:CombatJobModelBridge.AutoApplication90,
            hitSettlement:context with {BunshinProfileId=selected?level==90?CombatBunshinSettlement.Level90:CombatBunshinSettlement.Level100:null,
                BunshinRoll=selected?roll:null});
        bridges.Add(model);model.SetFriendlyParty([player!]);
        for(var i=0;i<10;i++){Assert.That(model.Press("SPINNING_EDGE","setup"+i,[target],nativeSequence:(ushort)(100+i)),Is.True);model.Advance(3);}
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("NINKI"),Is.EqualTo(50));
        Assert.That(model.Press("BUNSHIN","buff",[player!],healing:true,nativeSequence:180),Is.True);model.Advance(1);
        results.Clear();observed.Emitted.Clear();observed.Indices.Clear();return model;
    }
    private void FireBunshin(CombatJobModelBridge model,bool deferred=false)=>
        Assert.That(model.Press("SPINNING_EDGE","echo",[target],deferNative:deferred,nativeSequence:181),Is.True);
    private CombatResolutionResult[] BunshinHits()=>results.Where(r=>r.FormulaRevision==CombatBunshinSettlement.Revision&&r.State=="applied").ToArray();

    [Test] public void BunshinConfiguredPresetUsesCalibratedStatsWithoutTimeline()
    {
        Assert.That(NpcCombatPresets.TryGet(30,out var original),Is.True);
        uint[] roster=[30,19,32,24,28,22,38,35];
        var preset=CombatConfiguredPartyAttributes.ComposeNpc(original!,roster);
        var job=CombatSyncedJob.Preset90(preset,roster,true);
        Assert.That(job.Settlement(new AnoMech.Scenarios.Rng(1079).Fork).Timeline,Is.Null);
        var model=BunshinBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1),preset:job);
        FireBunshin(model);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var steps=BunshinHits().Single().CalculationSteps!;
        Assert.That(steps["criticalHit"],Is.EqualTo(preset.CriticalHit));
        Assert.That(steps["directHit"],Is.EqualTo(preset.DirectHit));
        Assert.That(steps["partyMainStatExcluded"],Is.EqualTo(130));
        Assert.That(steps["baseAmount"],Is.EqualTo(3257));
        Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
    }

    private CombatActorToken BunshinSecondTarget()
    {
        var other=game.World.Children.OfType<AnoMech.Core.SimObjects.SimEnemy>().First(e=>e!=enemy&&e.Targetable&&!e.Dead&&e.SpawnConfig.IsHostile);
        Assert.That(transport.TryBind(other,out var second),Is.True);
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Position=fake.BattleCharas.Player.Position;
        var actor=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;
        actor.Position=fake.BattleCharas.Player.Position;
        actor.MaxHealth=10000000;
        actor.Health=10000000;
        return second!;
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinAreaComboKeepsBothWeaponsAvailableAndGrantsOncePerInput(int level)
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=BunshinBridge(observed,()=>++rolls%2==1?new(.999m,.999m,1):new(0,0,1),level,true);
        var second=BunshinSecondTarget();
        foreach(var (key,action,pet,count) in new[]{("DEATH_BLOSSOM",2254u,17419u,1),("HAKKE_MUJINSATSU",16488u,17420u,2)})
        {
            Assert.That(model.Press(key,key,[target,second],nativeSequence:(ushort)(180+count)),Is.True);
            Assert.That(model.Resource("NINKI"),Is.EqualTo(count*10-5));
            model.Advance(3);
            Assert.That(model.Faulted,Is.False,model.Failure);
            Assert.That(model.Resource("BUNSHIN"),Is.EqualTo(5-count));
            Assert.That(model.Resource("NINKI"),Is.EqualTo(count*10));
            Assert.That(observed.Emitted.Single(e=>e.ActionId==action).Targets,Has.Count.EqualTo(2));
            Assert.That(rolls,Is.EqualTo(count*2));
            var packet=observed.Emitted.Single(e=>e.ActionId==pet);
            Assert.That(packet.SourceSequence,Is.Zero);
            Assert.That(packet.Targets!.SelectMany(t=>t.Effects!).Any(e=>e.Type==0x1B),Is.False);
            Assert.That(packet.Targets!.SelectMany(t=>t.Effects!).Where(e=>e.Type==3).Select(e=>e.Param0),Is.EqualTo(new byte[]{0,0x60}));
            var hits=BunshinHits().Where(r=>r.ActionId==pet).ToArray();
            Assert.That(hits.Select(r=>r.TargetEntityId),Is.EqualTo(new[]{target.EntityId,second.EntityId}));
            Assert.That(hits.Select(r=>r.ExecutionId).Distinct().Count(),Is.EqualTo(2));
            Assert.That(hits.Select(r=>r.GlobalSequence).Distinct().Count(),Is.EqualTo(1));
            Assert.That(hits.All(r=>r.AppliedDelta>0&&r.CalculationSteps is { } steps&&steps["effectivePotency"]==80&&steps["falloff"]==1),Is.True);
            Assert.That(model.SettledPetHits,Is.EqualTo(count*2));
        }
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinDeferredAreaRetiresOnlyTheOriginalFirstLife(int level)
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=BunshinBridge(observed,()=>{rolls++;return new(.999m,.999m,1);},level,true);
        var second=BunshinSecondTarget();
        Assert.That(model.Press("DEATH_BLOSSOM","area",[target,second],deferNative:true,nativeSequence:181),Is.True);
        model.Advance(2);
        Assert.That(rolls,Is.Zero);
        Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        enemy.ApplyDamage(enemy.Health,1);enemy.ClearRunState();enemy.SetTargetable(true);
        Assert.That(model.CompleteInput("area"),Is.True,model.Failure);
        Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
        Assert.That(rolls,Is.EqualTo(1));
        Assert.That(BunshinHits(),Has.Length.EqualTo(rolls));
        Assert.That(BunshinHits().Single().TargetEntityId,Is.EqualTo(second.EntityId));
    }

    [TestCase(90,false)] [TestCase(90,true)] [TestCase(100,false)] [TestCase(100,true)]
    public void BunshinAreaOnlyRollsForAdmittedTargetsAndRequiresOneConfirmedHit(int level,bool denyAll)
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=BunshinBridge(observed,()=>{rolls++;return new(.999m,.999m,1);},level,true);
        var second=BunshinSecondTarget();
        transport.DamageAdmissionPolicy=(_,to,_,category)=>category==CombatDamageCategory.Pet&&(denyAll||ReferenceEquals(to,enemy))
            ?new(CombatDamageAdmissionState.Denied,"denied shadow"):CombatDamageAdmissionDecision.Allowed;
        Assert.That(model.Press("DEATH_BLOSSOM","area",[target,second],nativeSequence:181),Is.True);
        model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(model.Resource("BUNSHIN"),Is.EqualTo(4));
        Assert.That(model.Resource("NINKI"),Is.EqualTo(denyAll?5:10));
        Assert.That(rolls,Is.EqualTo(!denyAll?1:0));
        Assert.That(BunshinHits(),Has.Length.EqualTo(rolls));
        Assert.That(model.DeniedDamageTargets,Is.EqualTo(denyAll?2:1));
        Assert.That(observed.Emitted.Single(e=>e.ActionId==17419).Targets!.SelectMany(t=>t.Effects!).Any(e=>e.Type==0x1B),Is.False);
        if(!denyAll)Assert.That(BunshinHits().Single().TargetEntityId,Is.EqualTo(second.EntityId));
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinShadowCannotReplaceThePlayersLastComboAction(int level)
    {
        var observed = new ObserveTransport(transport);
        var model = BunshinBridge(observed, () => new(0,0,1), level);
        ushort sequence = 180;
        foreach (var (key, action) in new[] { ("SPINNING_EDGE", 2240u), ("GUST_SLASH", 2242u), ("AEOLIAN_EDGE", 2255u) })
        {
            observed.Emitted.Clear();
            Assert.That(model.Press(key, key, [target], nativeSequence: ++sequence), Is.True);
            model.Advance(3);
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(observed.Emitted.Select(e => e.SourceSequence), Is.EqualTo(new ushort[] { sequence, 0 }));
            var markers = observed.Emitted.SelectMany(e => e.Targets!).SelectMany(t => t.Effects!).Where(e => e.Type == 0x1B);
            Assert.That(markers, Is.EqualTo(new[] { ActionEffectEntry.ActionMarker(action, action != 2240) }), key);
        }
        Assert.That(BunshinHits(), Has.Length.EqualTo(3));
        Assert.That(model.Resource("BUNSHIN"), Is.EqualTo(2));
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinNativeHpAndNinkiFollowIndependentShadowConfirmation(int level)
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);},level);
        var before=enemy.Health;FireBunshin(model);Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        model.Advance(.4);Assert.That(BunshinHits(),Is.Empty);Assert.That(rolls,Is.Zero);Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        var owner=results.Single(r=>r.State=="applied");Assert.That(owner.CalculationSteps!["critical"],Is.Zero);
        model.Advance(.091);Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=BunshinHits().Single();Assert.That(rolls,Is.EqualTo(1));Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
        Assert.That(model.Resource("BUNSHIN"),Is.EqualTo(4));Assert.That(hit.CalculationSteps!["critical"],Is.EqualTo(1));
        Assert.That(hit.CalculationSteps["direct"],Is.EqualTo(1));Assert.That(hit.ActionId,Is.EqualTo(17413));
        Assert.That(hit.GlobalSequence,Is.Not.EqualTo(owner.GlobalSequence));Assert.That(hit.NativeEmitterEntityId,Is.EqualTo(hit.SourceEntityId));
        Assert.That(hit.CalculationSteps["snapshotTime"],Is.EqualTo(31.089m).Within(.00000001m));
        Assert.That(hit.CalculationSteps["applicationTime"],Is.EqualTo(31.49m).Within(.00000001m));
        Assert.That(before-enemy.Health,Is.EqualTo(owner.AppliedDelta+hit.AppliedDelta));Assert.That(model.SettledPetHits,Is.EqualTo(1));
        Assert.That(observed.Emitted.Select(e=>e.SourceSequence),Is.EqualTo(new ushort[]{181,0}));
        model.CompleteInput("echo");FireBunshin(model);model.Advance(1);
        Assert.That(BunshinHits(),Has.Length.EqualTo(1));Assert.That(rolls,Is.EqualTo(1));Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
    }

    [TestCase(false)] [TestCase(true)]
    public void BunshinNativeDeferredReleaseOrCancellationCannotGrantEarly(bool cancel)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBunshin(model,true);var before=enemy.Health;model.Advance(2);
        Assert.That(rolls,Is.Zero);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        if(cancel)model.CancelInput("echo");else model.CompleteInput("echo");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits().Length,Is.EqualTo(cancel?0:1));
        Assert.That(model.Resource("NINKI"),Is.EqualTo(cancel?5:10));
    }

    [TestCase("dead")] [TestCase("restored")] [TestCase("untargetable")] [TestCase("range")] [TestCase("denied")]
    public void BunshinNativeInvalidOrDeniedTargetDoesNotRollOrGrant(string reason)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBunshin(model);model.Advance(.4);
        if(reason is "dead" or "restored")enemy.ApplyDamage(enemy.Health,1);
        if(reason=="restored"){enemy.ClearRunState();enemy.SetTargetable(true);}
        if(reason=="untargetable")enemy.SetTargetable(false);
        if(reason=="range")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Position+=new System.Numerics.Vector3(500,0,0);
        if(reason=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","denied");
        var before=enemy.Health;model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(BunshinHits(),Is.Empty);
        Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
    }

    [TestCase(false)] [TestCase(true)]
    public void BunshinNativeUncertainEmissionOrConfirmationNeverGrantsOrReplays(bool emit)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBunshin(model);model.Advance(.4);
        if(emit)observed.AfterEmit=()=>throw new InvalidOperationException("Injected Bunshin emission uncertainty");else observed.FailConfirm=true;
        model.Advance(.1);
        Assert.That(model.Faulted,Is.True);Assert.That(BunshinHits(),Is.Empty);Assert.That(rolls,Is.EqualTo(1));
        Assert.That(model.Resource("NINKI"),Is.EqualTo(5));Assert.That(results.Single(r=>r.State=="partial").ResponseEmissionStarted,Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("echo"));Assert.That(observed.Emitted,Has.Count.EqualTo(2));
    }

    [Test] public void BunshinNativeLethalHitStillConfirmsItsSingleNinkiGrant()
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1));FireBunshin(model);model.Advance(.4);
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=17;model.Advance(.1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits().Single().AppliedDelta,Is.EqualTo(17));
        Assert.That(enemy.Health,Is.Zero);Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
    }

    [TestCase("admission")] [TestCase("target")] [TestCase("source")]
    public void BunshinNativeChangedStateDuringEmissionCannotApplyHpOrGrant(string change)
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1));
        FireBunshin(model);model.Advance(.4);var before=enemy.Health;
        observed.AfterEmit=()=>{
            if(change=="admission")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","changed after emit");
            if(change=="target")enemy.SetTargetable(false);
            if(change=="source")fake.BattleCharas.Player.Health=0;
        };
        model.Advance(.1);Assert.That(model.Faulted,Is.True);Assert.That(BunshinHits(),Is.Empty);
        Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        Assert.That(results.Single(r=>r.State=="partial").ResponseEmissionStarted,Is.True);
    }

    [Test] public void BunshinNativeUsesLaterAttributeFrameAndRetainsItAcrossFoodExpiry()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==44&&p.MaxHQ>=60));
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(30),[new(31.05,new(food.ItemId,true)),new(31.1,null)]);
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1),timeline:frames);
        FireBunshin(model);model.Advance(1);Assert.That(model.Faulted,Is.False,model.Failure);
        var pet=BunshinHits().Single();var owner=results.Single(r=>r.State=="applied"&&r.ActionId==2240);
        Assert.That(pet.CalculationSteps!["determinationStat"],Is.EqualTo(frames.At(31.089).Attributes.Numeric.Determination));
        Assert.That(pet.CalculationSteps["determinationStat"],Is.GreaterThan(owner.CalculationSteps!["determinationStat"]));
        Assert.That(frames.At(31.49).Attributes.Numeric.Determination,Is.EqualTo(owner.CalculationSteps["determinationStat"]));
    }

    [Test] public void BunshinNativeOwnerDeathAndRevivalRetiresPendingShadow()
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>throw new InvalidOperationException("Retired shadow roll"));
        FireBunshin(model);model.Advance(.4);var before=enemy.Health;
        var hp=fake.BattleCharas.Player.Health;fake.BattleCharas.Player.Health=0;model.Advance(.01);fake.BattleCharas.Player.Health=hp;model.Advance(1,false);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits(),Is.Empty);Assert.That(enemy.Health,Is.EqualTo(before));
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinUnselectedNativePathKeepsCombinedDeferredReference(int level)
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>throw new InvalidOperationException("Unselected RNG"),level,false);
        FireBunshin(model);Assert.That(model.Resource("NINKI"),Is.EqualTo(10));model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits(),Is.Empty);
        Assert.That(observed.Emitted,Has.Count.EqualTo(1));Assert.That(model.DeferredNumericComponents["pet"],Is.EqualTo(1));
    }

    [Test] public void BunshinNativeSnapshotsPartyEffectsAfterOwnerCastAndBeforeApplication()
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1));
        model.SetPartyEffects([new(1878,1,31.05,31.1,null)]);FireBunshin(model);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);var pet=BunshinHits().Single();
        Assert.That(pet.NominalAmount,Is.EqualTo(decimal.Floor(pet.CalculationSteps!["baseAmount"]*1.06m)));
        var owner=results.Single(r=>r.State=="applied"&&r.ActionId==2240);
        Assert.That(owner.NominalAmount,Is.EqualTo(owner.CalculationSteps!["baseAmount"]));
    }
}
