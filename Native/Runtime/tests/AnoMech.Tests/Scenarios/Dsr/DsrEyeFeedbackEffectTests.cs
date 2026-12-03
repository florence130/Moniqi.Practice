using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrEyeFeedbackEffectTests
{
    [Test]
    public void DelayedNativeSourceWaitsBeforeWritingAndKeepsHitTimeTethers()
    {
        var fake=FakeGame.Install();using var game=new Game { GodMode=true };
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(1f/60f,game.Tick);
        var duty=new DsrControlDuty(game,()=>true,()=>true);
        duty.Enter(_=>{});Frame();duty.Start("P4Eyes",7,_=>{});Frame();
        var eye=game.World.Children.OfType<SimEnemy>().Single(e=>e.BNpcBaseId==0x3141);
        var target=game.World.Party.Get(0)!;target.AddStatus(2775,30);
        fake.BattleCharas.PacketSpawnFrames=(4,4);
        var helper=game.World.SpawnEnemy(new(0x233C))!;
        Assert.That(helper.PacketSpawnPending,Is.True);
        var ctx=new EnemyActionContext(new EnemyAction(26817),helper,target,default,game.World.Party,0) {Hits=[target]};
        var receipts=new List<DsrEyeFeedbackResult>();
        var effect=new DsrEyeFeedbackEffect(game.World,game.World.DamageContext,()=>eye,receipts.Add);
        var before=eye.Health;effect.Apply(ctx,[target]);
        Assert.That(eye.Health,Is.EqualTo(before));Assert.That(receipts,Is.Empty);
        target.RemoveStatus(2775);target.AddStatus(2776,30);
        for(var i=0;i<12;i++)Frame();
        Assert.That(helper.PacketSpawnPending,Is.False);
        Assert.That(before-eye.Health,Is.EqualTo(159160));Assert.That(receipts.Single().State,Is.EqualTo("applied"));
        effect.Apply(ctx,[target]);Assert.That(receipts.Count,Is.EqualTo(1));
        var pending=game.World.SpawnEnemy(new(0x233C))!;
        target.RemoveStatus(2776);target.AddStatus(2775,30);
        var stale=new DsrEyeFeedbackEffect(game.World,game.World.DamageContext,()=>eye,receipts.Add);
        stale.Apply(new(new EnemyAction(26820),pending,target,default,game.World.Party,0) {Hits=[target]},[target]);
        game.World.SetDamageContext("P4Eyes");before=eye.Health;
        for(var i=0;i<12;i++)Frame();
        Assert.That(eye.Health,Is.EqualTo(before));Assert.That(receipts.Last().State,Is.EqualTo("rejected"));
        game.Leave();Frame();
    }

    [TestCase(26815u, 159160u)]
    [TestCase(26817u, 159160u)]
    [TestCase(26820u, 198950u)]
    [TestCase(26813u, 0u)]
    [TestCase(7u, 0u)]
    public void OnlyActualRedHitsCountOnceRegardlessOfProtection(uint action, uint expected)
    {
        var fake=FakeGame.Install();using var game=new Game { GodMode=true };
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(1f/60f,game.Tick);
        var duty=new DsrControlDuty(game,()=>true,()=>true);
        duty.Enter(_=>{});Frame();duty.Start("P4Eyes",7,_=>{});Frame();
        var eye=game.World.Children.OfType<SimEnemy>().Single(e=>e.BNpcBaseId==0x3141);
        var red=game.World.Party.Get(0)!;var blue=game.World.Party.Get(1)!;
        red.AddStatus(2775,30);blue.AddStatus(2776,30);
        var context=new EnemyActionContext(new EnemyAction(action),eye,red,default,game.World.Party,0) {Hits=[red,blue]};
        var receipts=new List<DsrEyeFeedbackResult>();
        var effect=new DsrEyeFeedbackEffect(game.World,game.World.DamageContext,()=>eye,receipts.Add);
        uint before=eye.Health;
        effect.Apply(context,[red,red,blue]);effect.Apply(context,[red]);
        Assert.That(before-eye.Health,Is.EqualTo(expected));
        Assert.That(receipts.Count,Is.EqualTo(1));
        Assert.That(receipts[0].Applied,Is.EqualTo(expected));
        Assert.That(receipts[0].NativeValidated,Is.False);
        if(expected>0)Assert.That(receipts[0].State,Is.EqualTo("applied"));
        var stale=new DsrEyeFeedbackEffect(game.World,game.World.DamageContext,()=>eye);
        game.World.SetDamageContext("P4Eyes");before=eye.Health;stale.Apply(context,[red]);
        Assert.That(eye.Health,Is.EqualTo(before));
        red.AddStatus(2776,30);
        new DsrEyeFeedbackEffect(game.World,game.World.DamageContext,()=>eye).Apply(context,[red]);
        Assert.That(eye.Health,Is.EqualTo(before));
        game.Leave();Frame();
    }
}
