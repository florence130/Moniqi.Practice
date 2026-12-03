using System.IO;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;

public sealed class NpcHealingClosedLoopTests
{
    [TestCase(24u,2,135u)]
    [TestCase(28u,3,190u)]
    public void SyntheticIncomingPulseThenCatalogHealingAndIndependentRegenUseOwnedNativeFakeHp(uint job,int healerSlot,uint healAction)
    {
        var fake=FakeGame.Install(); using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration()); DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=25;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{}); fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{}); fake.Frame(1f/60,game.Tick);
        var tank=(SimPartyNpc)game.World.Party.Get(0)!; var healer=(SimPartyNpc)game.World.Party.Get(healerSlot)!;
        Assert.That(tank.ClassJob,Is.EqualTo(21)); Assert.That(healer.ClassJob,Is.EqualTo(job));
        var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(transport.TryBind(enemy,out var enemyToken),Is.True); Assert.That(transport.TryBind(tank,out var tankToken),Is.True);
        Assert.That(transport.TryBind(healer,out var healerToken),Is.True); Assert.That(transport.TryRead(tankToken!,out var tankState,out _),Is.True);
        using var embedded=typeof(CombatResolutionService).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json");
        Assert.That(embedded,Is.Not.Null); using var reader=new StreamReader(embedded!);
        var catalog=CombatActionCatalog.FromJson(reader.ReadToEnd()); var service=new CombatResolutionService(catalog,transport);
        Assert.That(NpcDefensiveProfiles.TryGet(21,90,out var defensive,out _),Is.True);
        Assert.That(CombatHealingProbeDefinition.TryBuild(25300,tankToken!,tankState!,21,defensive!,IncomingDamageType.Magical,true,
            out var incoming,out var prediction,out var why),Is.True,why);
        Assert.That(prediction!.HealthDamage,Is.EqualTo(48204));
        var baseline=tank.Health; var initialAbilityCount=fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ability");
        var incomingId=Guid.NewGuid(); var delivery=new CombatDeliverySpec(25300,0,0,0,5,CombatHealingProbeDefinition.Source);
        var hit=new CombatResolutionRequest(incomingId,enemyToken!,tankToken!,25300,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,
            null,delivery,new(false,100,CombatHealingProbeDefinition.Source),ExclusiveResponseOwnership:true,IncomingDamage:incoming);
        var batch=service.PrepareIncomingBatch(new(incomingId,enemyToken!,25300,delivery,new[]{hit}),out var batchResult);
        Assert.That(batch,Is.Not.Null,batchResult.Reason); var hurt=service.ApplyIncomingBatch(batch!);
        Assert.That(hurt.State,Is.EqualTo("applied")); Assert.That(tank.Health,Is.EqualTo(baseline-48204));
        Assert.That(service.ApplyIncomingBatch(batch!),Is.EqualTo(hurt));
        Assert.That(NpcCombatPresets.TryGet(job,out var preset),Is.True);
        var direct=new CombatResolutionRequest(Guid.NewGuid(),healerToken!,tankToken!,healAction,preset!.Profile,
            new Dictionary<uint,int>{{68,(int)job},{72,90}},CombatResolutionFormula.Level90DirectHealing,
            new(true,"Controlled neutral fake fixture"),new((ushort)healAction,0,0,0,0,"CN catalog direct heal fixture"),
            new(true,30,"CN Action range and ally permissions"),ExclusiveResponseOwnership:true);
        var beforeHeal=tank.Health; var healed=service.Resolve(direct);
        Assert.That(healed.State,Is.EqualTo("applied"),healed.Reason); Assert.That(healed.AppliedDelta,Is.GreaterThan(0));
        Assert.That(tank.Health,Is.EqualTo(beforeHeal+healed.AppliedDelta)); Assert.That(healed.NativeValidated,Is.False);
        Assert.That(service.Resolve(direct),Is.EqualTo(healed));
        Assert.That(fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ability"),Is.EqualTo(initialAbilityCount+2));
        if(job==24)
        {
            CombatPeriodicDefinitions.TryGet(137,24,90,out var regen,out _); var results=new List<CombatResolutionResult>();
            using var periodic=new CombatPeriodicResolutionService(transport,results.Add);
            var request=new CombatPeriodicRequest(Guid.NewGuid(),healerToken!,tankToken!,regen!,preset.Profile,preset.SpellSpeed,24,
                new(true,"Controlled neutral fake fixture"),new(137,0,0,0,0,"CN Regen fixture"),1);
            var plan=periodic.Prepare(request,out var planned); Assert.That(plan,Is.Not.Null,planned.Reason);
            var beforeRegen=tank.Health; Assert.That(periodic.Apply(plan!,0).State,Is.EqualTo("applied")); Assert.That(tank.Health,Is.EqualTo(beforeRegen));
            var status=tank.FindStatus(158,healer.GameObjectId); Assert.That(status,Is.Not.Null); Assert.That(status!.SourceObject,Is.EqualTo(healer.GameObjectId));
            var applications=fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ability"); Assert.That(applications,Is.EqualTo(initialAbilityCount+3));
            periodic.Tick(1); periodic.Tick(1); periodic.Tick(4);
            Assert.That(results.Count(r=>r.State=="tick-applied"),Is.EqualTo(2)); Assert.That(tank.Health,Is.GreaterThan(beforeRegen));
            Assert.That(tank.Health,Is.EqualTo(beforeRegen+results.Where(r=>r.State=="tick-applied").Sum(r=>(long)r.AppliedDelta)));
            Assert.That(fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ability"),Is.EqualTo(applications));
            Assert.That(fake.BattleCharas.Timeline.Rows.Count(r=>r["kind"]=="ac"&&r["id"]=="0x17"),Is.EqualTo(2));
        }
        game.Leave(); fake.Frame(1f/60,game.Tick);
    }
}
