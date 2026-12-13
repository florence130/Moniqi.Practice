using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge AutoApplicationBridge(ObserveTransport observed,bool enabled=true, int level=90)
    {
        fake.BattleCharas.Player.ClassJob=19;fake.BattleCharas.Player.Position=enemy.Proxy!.Position;
        transport.TryBind(game.Player!,out var token);NpcCombatPresets.TryGet(19,out var preset);
        var numeric = level == 90 ? preset!.Profile : CombatAttributeProfile.Compose(
            CombatAttributeProfileTests.Request(19) with { Profile = CombatAttributeProfile.Unsynced100 }).Numeric;
        var application = level == 90 ? CombatJobModelBridge.AutoApplication90 : CombatJobModelBridge.AutoApplication100;
        var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"confirmed-auto","PLD",token!,
            numeric,preset!.Action.Formula,localPlayer:true,autoAttack:CombatAutoAttackProfiles.Find(19),
            autoApplicationProfile:enabled?application:null);
        bridges.Add(model);Assert.That(model.Press("HOLY_SHELTRON","spend",[token!],true,true,nativeSequence:140),Is.True);model.CompleteInput("spend");
        Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(50));model.SetAutoTarget(target);return model;
    }

    [Test] public void AutoOathWaitsForNativeHpConfirmationAndOriginalTarget()
    {
        var observed=new ObserveTransport(transport);var model=AutoApplicationBridge(observed);
        var other=game.World.Children.OfType<SimEnemy>().First(e=>e!=enemy&&e.Targetable&&!e.Dead&&e.SpawnConfig.IsHostile);
        transport.TryBind(other,out var otherToken);var before=other.Health;
        model.Advance(.25);Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(50));
        model.SetAutoTarget(otherToken);model.Advance(.3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(55));
        Assert.That(model.ConfirmedAutoApplications,Is.EqualTo(1));Assert.That(other.Health,Is.EqualTo(before));
        Assert.That(results.Single(r=>r.ActionId==7&&r.State=="applied").TargetEntityId,Is.EqualTo(target.EntityId));
        model.Advance(0);Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(55));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ContinuousAutoReclaimsOnlyAnInactiveSlotAndKeepsTheOriginalPendingSwing(int level)
    {
        fake.BattleCharas.Player.Level = (byte)level;
        var model = AutoApplicationBridge(new ObserveTransport(transport), level: level);
        var others = Enumerable.Range(0, 16).Select(_ => game.World.SpawnEnemy(enemy.SpawnConfig)!).ToArray();
        fake.Frame(.05f, game.Tick);
        var tokens = others.Select(actor =>
        {
            actor.SetTargetable(true);
            actor.SetPosition(enemy.Position);
            Assert.That(transport.TryBind(actor, out var token), Is.True);
            return token!;
        }).ToArray();
        model.Advance(.25); // The swing on the first enemy has not landed yet.
        foreach (var token in tokens)
        {
            model.SetAutoTarget(token);
            model.Advance(0);
        }
        var last = others[^1];
        var hp = last.Health;
        Assert.That(model.Faulted, Is.False, model.Failure);
        enemy.SetTargetable(false);
        model.Advance(.3); // Slot 1 is reclaimed. The old swing must still resolve on its original token.
        Assert.That(last.Health, Is.EqualTo(hp));
        Assert.That(model.ConfirmedAutoApplications, Is.Zero);
        for (var i = 0; i < 40 && model.ConfirmedAutoApplications == 0; i++) model.Advance(.1);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.ConfirmedAutoApplications, Is.EqualTo(1));
        Assert.That(results.Single(r => r.ActionId == 7 && r.State == "applied").TargetEntityId, Is.EqualTo(tokens[^1].EntityId));
        Assert.That(last.Health, Is.LessThan(hp));
    }

    [TestCase("dead")] [TestCase("untargetable")] [TestCase("range")] [TestCase("denied")] [TestCase("confirmation")]
    public void UnconfirmedAutoDoesNotGrantOath(string failure)
    {
        var observed=new ObserveTransport(transport);var model=AutoApplicationBridge(observed);model.Advance(.25);
        var actor=fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;
        if(failure=="dead")actor.Health=0;
        if(failure=="untargetable")enemy.SetTargetable(false);
        if(failure=="range")actor.Position+=new System.Numerics.Vector3(100,0,0);
        if(failure=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","test");
        if(failure=="confirmation")observed.FailConfirm=true;
        model.Advance(.3);
        Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(50));Assert.That(model.ConfirmedAutoApplications,Is.Zero);
        Assert.That(model.Faulted,Is.EqualTo(failure=="confirmation"),model.Failure);
    }

    [Test] public void LegacyAutoOathSchedulingRemainsUnselected()
    {
        var model=AutoApplicationBridge(new ObserveTransport(transport),false);model.Advance(.25);
        Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(55));Assert.That(model.ConfirmedAutoApplications,Is.Zero);
    }

    [Test] public void ClearingSelectionDoesNotRetargetOrDropAlreadyScheduledAuto()
    {
        var model=AutoApplicationBridge(new ObserveTransport(transport));model.Advance(.25);model.SetAutoTarget(null);model.Advance(.3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(55));
        Assert.That(model.ConfirmedAutoApplications,Is.EqualTo(1));
    }

    [Test] public void SourceDeathRetiresAutoEvenIfSourceIsAliveAgainBeforeDelivery()
    {
        var model=AutoApplicationBridge(new ObserveTransport(transport));model.Advance(.25);
        var health=fake.BattleCharas.Player.Health;fake.BattleCharas.Player.Health=0;model.Advance(.1);
        fake.BattleCharas.Player.Health=health;model.Advance(.25,false);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("OATH_GAUGE"),Is.EqualTo(50));
        Assert.That(model.ConfirmedAutoApplications,Is.Zero);Assert.That(results.Any(r=>r.ActionId==7),Is.False);
    }
}
