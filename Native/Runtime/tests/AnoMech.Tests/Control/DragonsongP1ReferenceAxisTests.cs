using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void StartP1ReferenceHealer(string job,bool prepare=true)
    {
        Start("WAR");
        Models().Remove(source);bridge.Dispose();source.AiEnabled=false;
        game.World.Numbers=DragonsongNumbers.For("P1");
        P6Fight.SourceOwnsActions=true;P6Fight.SourceOwnsP1Support=true;
        source=(SimPartyNpc)game.World.Party.Get(job=="WHM"?PartyRole.RegenHealer:PartyRole.ShieldHealer)!;
        source.AiEnabled=true;
        var proxy=fake.BattleCharas.Find(source.EntityId)!;proxy.MaxMana=10000;proxy.Mana=10000;
        Assert.That(owned.TryBind(source,out var bound),Is.True);actor=bound!;
        typeof(ClientCombatRuntime).GetField("directHitsEnabled",Private)!.SetValue(runtime,true);
        typeof(ClientCombatRuntime).GetField("owner",Private)!.SetValue(runtime,game.LastRun);
        NpcCombatPresets.TryGet(source.ClassJob,out var preset);
        bridge=(CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model",Private)!.Invoke(runtime,[source,preset])!;
        foreach(var enemy in game.World.Children.OfType<SimEnemy>())enemy.SetTargetable(false);
        if(job=="SCH"&&prepare)
        {
            P6Fight.P1Preparing=true;
            FinishOriginalP1Preparation();
            Assert.That(runtime.P1PreparationInputsConfirmed,Is.True);
            P6Fight.P1Preparing=false;
        }
        boss=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerAdelphel,Level:90,Targetable:true))!;
        var other=game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux,Level:90,Targetable:true))!;
        fake.Frame(.05f,game.Tick);
        boss.SetPosition(new Vector3(-4,0,0));other.SetPosition(new Vector3(4,0,0));
        foreach(var member in game.World.Party.AllMembers()){member.StopMoving();member.SetPosition(Vector3.Zero);}
        SetP6Clock(0);
    }

    [TestCase("WHM")][TestCase("SCH")]
    public void P1ReferenceHealersExecuteOriginalOpeningAndSecondHolyRecoveryWithRealScheduler(string job)
    {
        StartP1ReferenceHealer(job);
        var route=new RealP6CadenceResolver(runtime,true);
        var scheduler=new DragonsongPartyCombat(route);
        var effects=new List<object>();var cursor=fake.BattleCharas.ActionEffects.Count;
        var immunityReceipts=new List<object>();
        Assert.That(bridge.RoleResistanceEnabled,Is.True,"Use the actual selected model's role-resistance contract");
        var tempoCovered=false;var flowingBeforeRefill=-1m;
        var immunityAt58=false;var immunityAt61=false;var asylumBeforeHoly=false;var minimumMana=bridge.Resource("MANA");
        var originalRuinCost=job=="SCH"?bridge.Actions(25865).Single(a=>a.Key=="BROIL_IV").DamagePotency-
            bridge.Actions(17870).Single(a=>a.Key=="RUIN_II").DamagePotency:0;
        while(P6Fight.LogTime(game.World)<66)
        {
            var native=fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
            foreach(var key in native.Statuses.Keys.Where(k=>k.StatusId is 1209 or 160).ToArray())
                native.Statuses[key]=native.Statuses[key] with {RemainingTime=Math.Max(0,native.Statuses[key].RemainingTime-.05f)};
            AdvanceP6Pet(.05);scheduler.Update(game.World);
            var time=P6Fight.LogTime(game.World)!.Value;
            minimumMana=Math.Min(minimumMana,bridge.Resource("MANA"));
            if(time>=58.3f&&time<58.4f)immunityAt58|=source.HasConfirmedKnockbackImmunity&&source.FindStatus(160,source.GameObjectId) is {RemainingTime:>0};
            if(time>=61.1f&&time<61.2f)immunityAt61|=source.HasConfirmedKnockbackImmunity&&source.FindStatus(160,source.GameObjectId) is {RemainingTime:>0};
            if(time>=58.3f&&time<58.4f||time>=61.1f&&time<61.2f)
                immunityReceipts.Add(new{At=time,Confirmed=source.HasConfirmedKnockbackImmunity,
                    Logical=source.FindStatus(160,source.GameObjectId)?.RemainingTime,
                    Native=native.Statuses.Values.Where(s=>s.StatusId==160).ToArray(),
                    Grants=bridge.ConfirmedGrants().Where(g=>g.SourceKey=="SURECAST").ToArray()});
            if(job=="WHM"&&time>=10.4f&&time<10.8f)asylumBeforeHoly|=bridge.Snapshot.GetProperty("groundFields").GetArrayLength()>0&&
                game.World.Party.AllMembers().All(a=>a.FindStatus(1912,source.GameObjectId) is {RemainingTime:>0});
            if(time>=52.4f&&time<52.5f)P6Fight.BindP1HolyTwoGround(game.World,new Vector3(-5,0,0));
            if(time>10.5f&&time<10.6f)flowingBeforeRefill=bridge.Resource("AETHERFLOW");
            if(job=="WHM"&&time>44&&time<45)tempoCovered|=game.World.Party.AllMembers().All(a=>a.FindStatus(1873,source.GameObjectId)!=null);
            foreach(var emitted in fake.BattleCharas.ActionEffects.Skip(cursor).Where(e=>e.Source==source.EntityId||e.Effect.ActionId==16547))
                effects.Add(new{At=time,emitted.Source,emitted.Effect.ActionId,emitted.Effect.Targets});
            cursor=fake.BattleCharas.ActionEffects.Count;
            P6Fight.PlannedP1Support(game.World,source,out _);
        }
        var snapshot=JsonSerializer.SerializeToElement(P6Fight.P1SupportSnapshot);
        var entries=snapshot.GetProperty("Entries").EnumerateArray().ToArray();
        JsonElement Entry(string key)=>entries.Single(e=>e.GetProperty("Key").GetString()==key);
        var required=job=="SCH"?new[]{"p1-ref-dissipation","p1-ref-drain1","p1-ref-drain2","p1-ref-drain3","p1-ref-aetherflow1",
            "p1-ref-soil1","p1-ref-illumination","p1-ref-indom1","p1-ref-seraph","p1-ref-consolation1","p1-ref-soil2","p1-ref-consolation2",
            "p1-faith-immunity-ShieldHealer"}:
            new[]{"p1-reference-pom","p1-ref-assize1","p1-ref-whm-lucid1","p1-ref-asylum","p1-ref-temperance","p1-ref-bell","p1-ref-assize2",
            "p1-faith-immunity-RegenHealer"};
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new{Job=job,Plan=snapshot,GcdAdmissions=route.Gcds,Effects=effects,
            bridge.AppliedBarriers,bridge.Summons,Source=bridge.Snapshot,flowingBeforeRefill,tempoCovered,
            immunityAt58,immunityAt61,immunityReceipts,asylumBeforeHoly,minimumMana,originalRuinCost}));
        Assert.Multiple(()=>
        {
            foreach(var key in required)Assert.That(Entry(key).GetProperty("State").GetString(),Is.EqualTo("CommandConfirmed"),key);
            Assert.That(route.Gcds.First().Action,Is.EqualTo(job=="SCH"?16540u:25859u),"Fixed first offensive input must precede reactive GCD healing");
            Assert.That(route.Gcds.Any(g=>g.Action==190),Is.False,"No Physick opener");
            Assert.That(route.Gcds.Count,Is.GreaterThanOrEqualTo(26));
            Assert.That(route.Gcds.Zip(route.Gcds.Skip(1),(a,b)=>b.At-a.At).Max(),Is.LessThanOrEqualTo(2.56),"Actual original GCD admissions cannot spin waiting for a planned ability");
            Assert.That(route.Cancelled,Is.Zero);
            Assert.That(bridge.Faulted,Is.False,bridge.Failure);
            Assert.That(immunityAt58,Is.True,"Original native status is required before the58.4 movement decision");
            Assert.That(immunityAt61,Is.True,"The same original immunity must still cover actual Faith at61.1");
            Assert.That(minimumMana,Is.GreaterThanOrEqualTo(400),"A reordered original Lucid cannot be financed by fabricated mana");
            if(job=="SCH")
            {
                Assert.That(flowingBeforeRefill,Is.Zero,"Three actual Dissipation stacks spent before the original AF refill");
                Assert.That(bridge.Resource("AETHERFLOW"),Is.Zero,"Three original AF stacks fund Soil, Indom, Soil exactly");
                Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Effect.ActionId==16547),Is.GreaterThanOrEqualTo(2),"Actual pet effects are required beyond command confirmation");
                Assert.That(bridge.AppliedBarriers,Is.GreaterThanOrEqualTo(16));
                Assert.That(originalRuinCost,Is.EqualTo(75),"Use the actual level90 Broil295/Ruin220 rows, not the lower-level Ruin200 value");
                Assert.That(Entry("p1-ref-28-gcd-22").GetProperty("InputAction").GetUInt32(),Is.EqualTo(25865));
                Assert.That(Entry("p1-ref-28-gcd-23").GetProperty("InputAction").GetUInt32(),Is.EqualTo(17870));
                Assert.That(route.Gcds.Single(g=>g.At>56&&g.At<56.7).Action,Is.EqualTo(17870),"The original instant must actually occupy the local pre-immunity GCD, not merely the reference packet's ordinal");
            }
            else
            {
                Assert.That(tempoCovered,Is.True,"Original party aura must really cover all eight");
                Assert.That(asylumBeforeHoly,Is.True,"The original field and eight receiving statuses must actually exist before first Holy");
            }
        });
    }

    [Test]
    public void P1ReferenceHealerGcdReservationRetainsOriginalCastAndRejectsOldLife()
    {
        StartP1ReferenceHealer("WHM");
        var support=PrepareP6Support();
        Assert.That(support?.Cast.ActionId,Is.EqualTo(25859));
        Assert.That(support!.Cast.CastSeconds,Is.Positive);
        Assert.That(BeginP6Support(support),Is.True);
        Assert.That(bridge.Actions(25859).Single(a=>a.Key=="GLARE_III").Ready,Is.False,"Original source cast/GCD starts on admission, not at release");
        source.OnKilled(false);
        Assert.That(ReleaseP6Support(support),Is.False);
        Assert.That(P6Fight.NextP1ReferenceGcd(game.World,source)?.State,Is.Not.EqualTo(DragonsongFight.P1SupportState.CommandConfirmed));
    }

    [TestCase(false)][TestCase(true)]
    public void P1ReferenceGroundUsesPublishedSamePhasePointAndOriginalGlobalRange(bool reset)
    {
        StartP1ReferenceHealer("SCH");SetP6Clock(54.5f);
        var entry=P6Fight.PlannedP1Support(game.World,source,out _).Single(e=>e.Step.Key=="p1-ref-soil2");
        var rule=CombatGroundEffectRules.Embedded.Placement("SCH",188,90)!;
        Assert.That(P6Fight.TryP1GroundPosition(game.World,source,rule,out _,entry),Is.False);
        var local=new Vector3(-5,0,0);P6Fight.BindP1HolyTwoGround(game.World,local);
        Assert.That(P6Fight.TryP1GroundPosition(game.World,source,rule,out var point,entry),Is.True);
        Assert.That(point,Is.EqualTo(game.World.Coordinates.ToGlobal(local)));
        Assert.That(Vector3.Distance(new Vector3(-12.4f,0,8.7f),local)+1,Is.LessThanOrEqualTo(rule.HealingRadius));
        if(reset)
        {
            var retained=P6Fight;
            game.World.Numbers=DragonsongNumbers.For("P2",retained);game.World.Numbers=DragonsongNumbers.For("P1",retained);
            Assert.That(P6Fight.P1HolyTwoGround(game.World),Is.Null);
        }
        else
        {
            source.SetPosition(new Vector3(50,0,0));
            Assert.That(P6Fight.TryP1GroundPosition(game.World,source,rule,out _,entry),Is.False);
        }
    }

    [Test]
    public void P1ReferencePartyResistanceHasExactlyOneOriginalOwnerPerRole()
    {
        StartP1ReferenceHealer("SCH");
        foreach(var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())member.AiEnabled=true;
        P6Fight.SetP1PlayerSupportOwner(game.World,game.World.Party.Player);
        SetP6Clock(56.8f);
        var entries=game.World.Party.AllMembers().SelectMany(a=>P6Fight.PlannedP1Support(game.World,a,out _))
            .Where(e=>e.Step.Key.StartsWith("p1-faith-immunity-")).ToArray();
        Assert.That(entries.Length,Is.EqualTo(8));
        Assert.That(entries.Select(e=>e.Owner!.EntityId).Distinct().Count(),Is.EqualTo(8));
        foreach(var entry in entries)
        {
            Assert.That(((ISimPartyMember)entry.Owner!.Actor).Role,Is.EqualTo(entry.Step.Role));
            var rule=CombatRoleResistance.For(CombatJobCatalog.Find(entry.Owner.Actor.Proxy!.ClassJob)!.Key,90)!;
            Assert.That(entry.Action,Is.EqualTo(rule.ActionId));
            Assert.That(entry.Step.ExpectedStatus,Is.EqualTo(rule.StatusId));
        }
    }

    [Test]
    public void NinjaTimesNewMudrasAroundItsOwnP1Mitigation()
    {
        StartLaterPhaseSource("NIN", "P1", PartyRole.MeleeDpsA);
        P6Fight.SourceOwnsP1Support = true;
        var ten = bridge.Actions(2259).Single(a => a.Key == "TEN");
        var chi = bridge.Actions(2261).Single(a => a.Key == "CHI");
        var melee = bridge.Actions(2240).Single(a => a.Key == "SPINNING_EDGE");
        bool Held(CombatJobModelAction action) => P6Fight.HoldsP1Axis(game.World, source, bridge, action);
        SetP6Clock(50);
        Assert.That(Held(ten), Is.False);
        SetP6Clock(53.4f);
        Assert.That(Held(ten), Is.True);
        Assert.That(Held(melee), Is.False);
        SetP6Clock(55.5f);
        var immunity = P6Fight.PlannedP1Support(game.World, source, out _).Single(e => e.Action == 7548);
        immunity.State = DragonsongFight.P1SupportState.CommandConfirmed;
        Assert.That(Held(ten), Is.False, "Other seats still need their own immunity");
        Assert.That(bridge.Press("TEN", "active-sign", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("active-sign"), Is.True);
        immunity.State = DragonsongFight.P1SupportState.Pending;
        Assert.That(bridge.Resource("MUDRA"), Is.Positive);
        Assert.That(Held(chi), Is.False, "A sequence already in flight may finish");
    }

    [Test]
    public void P1ReferenceFailedOrConfirmedFlowWindowsDoNotFabricateOrDoubleReserveAetherflow()
    {
        StartP1ReferenceHealer("SCH");SetP6Clock(11);
        Assert.That(P6Fight.P1ReservedAetherflow(game.World,source,bridge),Is.EqualTo(3));
        Assert.That(bridge.Resource("AETHERFLOW"),Is.Zero);
        SetP6Clock(23);
        Assert.That(P6Fight.P1ReservedAetherflow(game.World,source,bridge),Is.EqualTo(2),"A missed Soil is an explicit miss, never a phantom spent stack");
        Assert.That(bridge.Resource("AETHERFLOW"),Is.Zero);
        var drain=bridge.Actions(167).First(a=>a.Key=="ENERGY_DRAIN");
        Assert.That(P6Fight.HoldsP1Axis(game.World,source,bridge,drain),Is.True,"Only the three named opening drain slots may spend the first original budget");
        P6Fight.SourceOwnsP1Support=false;
        Assert.That(P6Fight.HoldsP1Axis(game.World,source,bridge,drain),Is.False);
    }
}
