using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private void PrepareBlackMage(CombatJobModelBridge model, params string[] keys)
    {
        ushort request=1000;
        foreach(var key in keys)
        {
            var action=model.Actions().Single(a=>a.Key==key);
            Assert.That(action.Ready,Is.True,key);
            AcceptPlayerPolicyAction(model,action,++request);
            model.Advance(4,false);
        }
    }

    [Test]
    public void SelectedBlackMageUsesManafontAfterDespairInsteadOfDiscardingItsReadyFireExtension()
    {
        var model=PlayerPolicyModel("BLM",new ObserveTransport(transport));
        PrepareBlackMage(model,"FIRE_III","DESPAIR");
        Assert.That(model.Resource("MANA"),Is.Zero);
        var action=PlayerPolicyAction(model,a=>a.Kind=="ability"&&a.Key!="MANAFONT");
        Assert.That(action?.Key,Is.EqualTo("THUNDER_III"),"Use the ready instant GCD to open a complete Manafont weave.");
        AcceptPlayerPolicyAction(model,action!,1199);
        model.Advance(.7,false);
        action=PlayerPolicyAction(model,a=>a.Kind=="ability"&&a.Key!="MANAFONT");
        Assert.That(action?.Key,Is.EqualTo("MANAFONT"));
        AcceptPlayerPolicyAction(model,action!,1200);
        model.Advance(.7,false);
        Assert.That(model.Resource("MANA"),Is.EqualTo(10000));
        Assert.That(model.Resource("UMBRAL_HEART"),Is.EqualTo(3));
        Assert.That(model.Resource("ASTRAL_FIRE"),Is.EqualTo(3));
    }

    [Test]
    public void SelectedBlackMageKeepsItsRemainingTriplecastStacksInsteadOfOverwritingThem()
    {
        var model=PlayerPolicyModel("BLM",new ObserveTransport(transport));
        PrepareBlackMage(model,"FIRE_III","TRIPLECAST");
        Assert.That(model.Resource("TRIPLECAST"),Is.EqualTo(3));
        var before=model.Snapshot.GetRawText();
        var action=PlayerPolicyAction(model,a=>a.Kind=="ability"&&a.Key!="TRIPLECAST");
        Assert.That(action,Is.Not.Null);
        Assert.That(action!.Key,Is.Not.EqualTo("TRIPLECAST"));
        Assert.That(model.Snapshot.GetRawText(),Is.EqualTo(before));
    }

    [Test]
    public void SelectedBlackMageSustainsItsFireAndIceCyclesWithNativeOwnedInputs()
    {
        var observed=new ObserveTransport(transport);
        var model=PlayerPolicyModel("BLM",observed);
        var inputs=new List<(double Time,string Key)>();
        var hp=enemy.Health;
        ushort request=2000;
        for(var step=0;step<1200;step++)
        {
            if(PlayerPolicyAction(model) is{} action)
            {
                if(action.Key=="TRIPLECAST")Assert.That(model.Resource("TRIPLECAST"),Is.Zero);
                if(action.Key=="LEY_LINES")Assert.That(model.Resource("LEY_LINES"),Is.Zero);
                if(action.Key=="MANAFONT")Assert.That(model.Resource("MANA"),Is.LessThan(800));
                inputs.Add((step/10d,action.Key));
                AcceptPlayerPolicyAction(model,action,++request);
            }
            model.Advance(.1,false);
            Assert.That(model.Faulted,Is.False,model.Failure);
        }
        model.Advance(3,false);
        foreach(var key in new[]{"BLIZZARD_III","BLIZZARD_IV","PARADOX","FIRE_III","FIRE_IV","DESPAIR","MANAFONT","XENOGLOSSY","THUNDER_III"})
            Assert.That(inputs.Count(i=>i.Key==key),Is.GreaterThanOrEqualTo(key=="MANAFONT"?1:2),key);
        Assert.That(enemy.Health,Is.LessThan(hp));
        var damage=hp-enemy.Health;
        TestContext.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{damage,dps=damage/120d,inputs=inputs.Select(i=>new{i.Time,i.Key})}));
    }

    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void SelectedBlackMageRejectsOtherLevelContractsAndRetainsTheirLegacyPolicy(int level)
    {
        var model=PlayerPolicyModel("BLM",new ObserveTransport(transport),level);
        Assert.Throws<InvalidOperationException>(()=>CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,model,target,model.NativeMetadata));
        Assert.That(CombatJobActionPolicy.Select("BLM",model,target,model.NativeMetadata),Is.Not.Null);
    }

    [Test]
    public void SelectedBlackMageDoesNotMutateStateOrSpendResourcesWhenItsCallerDeniesEveryAction()
    {
        var model=PlayerPolicyModel("BLM",new ObserveTransport(transport));
        PrepareBlackMage(model,"FIRE_III","DESPAIR");
        var before=model.Snapshot.GetRawText();
        Assert.That(PlayerPolicyAction(model,_=>true),Is.Null);
        Assert.That(model.Snapshot.GetRawText(),Is.EqualTo(before));
    }
}
