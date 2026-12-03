using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(true,false)][TestCase(true,true)][TestCase(false,false)][TestCase(false,true)]
    public void SelectedBlackMageManaRecoverySkipsLucidInBothNpcDecisionPaths(bool selected,bool supportPath)
    {
        Start("BLM");
        owned.TryBind(boss,out var enemy);
        ushort sequence=3200;
        foreach(var key in new[]{"FIRE_III","FIRE_IV","FIRE_IV"})
        {
            Assert.That(bridge.Press(key,"mana-"+(++sequence),[enemy!],false,true),Is.True);
            Assert.That(bridge.CompleteInput("mana-"+sequence),Is.True);
            Step(4);
        }
        Assert.That(bridge.Resource("MANA"),Is.LessThan(6000));
        Assert.That(bridge.Resource("ASTRAL_FIRE"),Is.GreaterThan(0));
        Assert.That(bridge.Actions().Single(a=>a.Key=="LUCID_DREAMING").Ready,Is.True);
        if(!selected)game.World.Numbers=null;
        NpcCombatPresets.TryGet(source.ClassJob,out var preset);
        object?[] args=supportPath?[source,preset,null]:[source,boss,preset,null];
        var method=supportPath?"TryPrepareModelSupport":"TryPrepareModel";
        var prepared=(bool)typeof(ClientCombatRuntime).GetMethod(method,Private)!.Invoke(runtime,args)!;
        if(selected&&supportPath)
        {
            Assert.That(prepared,Is.False,"A ready offensive GCD leaves no self-buff preparation slot.");
            Assert.That(bridge.Actions().Single(a=>a.Key=="LUCID_DREAMING").Ready,Is.True);
            return;
        }
        Assert.That(prepared,Is.True);
        var plan=supportPath?((DsrNpcSupportPlan)args[2]!).Cast:(DsrNpcCastPlan)args[3]!;
        Assert.That(plan.ActionId==7562,Is.EqualTo(!selected));
        runtime.CancelPrepared(source,plan);
        Assert.That(bridge.Actions().Single(a=>a.Key=="LUCID_DREAMING").Ready,Is.True);
    }
}
