using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge BardWithPitchStacks(int stacks,double remaining)
    {
        var model=PlayerPolicyModel("BRD",new ObserveTransport(transport));
        ushort sequence=3000;
        void Press(string key,double wait)
        {
            var action=model.Actions().Single(a=>a.Key==key);
            Assert.That(action.Ready,Is.True,key);
            AcceptPlayerPolicyAction(model,action,++sequence);
            model.Advance(wait,false);
        }
        Press("BURST_SHOT",3);
        Press("WANDERERS_MINUET",.7);
        for(var i=0;i<stacks;i++)
        {
            if(i>0)model.Advance(15,false);
            Press("EMYPREAL_ARROW",.7);
        }
        var song=model.Snapshot.GetProperty("resources").EnumerateArray().Single(x=>x.GetProperty("key").GetString()=="WANDERERS_MINUET");
        var left=song.GetProperty("remaining").GetDouble();
        Assert.That(left,Is.GreaterThan(remaining));
        var wait=left-remaining;
        while(wait>0)
        {
            var step=Math.Min(30,wait);
            model.Advance(step,false);
            wait-=step;
        }
        Assert.That(model.Resource("PITCH_PERFECT"),Is.EqualTo(stacks));
        return model;
    }

    [TestCase("P7", "EMYPREAL_ARROW")]
    [TestCase("P1", "EMYPREAL_ARROW")]
[TestCase("P1.5", "EMYPREAL_ARROW")]
[TestCase("P2", "EMYPREAL_ARROW")]
[TestCase("P3", "EMYPREAL_ARROW")]
[TestCase("P4", "EMYPREAL_ARROW")]
[TestCase("P4.5", "EMYPREAL_ARROW")]
[TestCase("P5", "EMYPREAL_ARROW")]
[TestCase("P6", "EMYPREAL_ARROW")]
    [TestCase("", "RAGING_STRIKES")]
    public void SelectedDsrBardStartsShortRecoveryBeforeOptionalOpenerBuffs(string phase, string expected)
    {
        var model = BardWithPitchStacks(0, 40);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        AcceptPlayerPolicyAction(model, model.Actions().Single(a => a.Key == "BURST_SHOT"), 3200);
        model.Advance(.8, false);
        var before = model.Snapshot.GetRawText();
        var selected = CombatBard90SongPolicy.Select(CombatBard90SongPolicy.Profile90, model, target,
            model.NativeMetadata, a => a.Key is "BATTLE_VOICE" or "RADIANT_FINALE");
        Assert.That(selected?.Key, Is.EqualTo(expected));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [TestCase(1,40d,false)][TestCase(2,20d,false)][TestCase(3,10d,true)]
    [TestCase(1,1.5d,true)][TestCase(2,1.5d,true)]
    public void SelectedBardPitchUsesFullStacksOrSpendsThemBeforeTheObservedSongExpires(int stacks,double remaining,bool spend)
    {
        var model=BardWithPitchStacks(stacks,remaining);
        var before=model.Snapshot.GetRawText();
        Assert.That(PlayerPolicyAction(model,_=>true),Is.Null);
        var selected=PlayerPolicyAction(model,a=>a.Key is not("PITCH_PERFECT" or "BURST_SHOT"));
        Assert.That(selected?.Key,Is.EqualTo(spend?"PITCH_PERFECT":"BURST_SHOT"));
        Assert.That(model.Snapshot.GetRawText(),Is.EqualTo(before));
        if(spend)
        {
            var health=enemy.Health;
            AcceptPlayerPolicyAction(model,selected!,3100);
            model.Advance(2,false);
            Assert.That(model.Resource("PITCH_PERFECT"),Is.Zero);
            Assert.That(enemy.Health,Is.LessThan(health));
        }
    }
}
