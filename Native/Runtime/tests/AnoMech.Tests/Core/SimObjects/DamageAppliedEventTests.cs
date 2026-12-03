using AnoMech.Core.Game;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;
public sealed class DamageAppliedEventTests
{
    private sealed class Listener : IWorldEventListener
    {
        public readonly List<DamageApplied> Damage = new();
        public void OnDamageApplied(DamageApplied damage) => Damage.Add(damage);
    }
    [Test]
    public void SameFrameHealingAndStatusChangesDoNotRewriteConfirmedDamage()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(1f/60f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});Frame();
        game.StartScenario(new(new DsrScenario(DsrStart.P4Eyes),new LocalPartyProvider(),null,0,7),_=>{});Frame();
        var listener=new Listener();game.World.SimEvents.Listener=listener;
        game.World.SetDamageContext("P4Eyes");var context=game.World.DamageContext;
        var target=game.World.Party.Get(0)!;var source=game.World.Children.OfType<SimEnemy>().First();
        target.AddStatus(2775,30);var before=target.Health;var execution=Guid.NewGuid();
        Assert.That(target.ApplyDamage(1000,26820,source:source,executionId:execution),Is.EqualTo(1000));
        target.ApplyHealing(1000);target.RemoveStatus(2775);target.AddStatus(2776,30);
        game.World.SetDamageContext("P4Rescue");game.World.SimEvents.Dispatch();
        var damage=listener.Damage.Single();
        Assert.That(target.Health,Is.EqualTo(before));Assert.That(damage.ActualDelta,Is.EqualTo(1000));
        Assert.That(damage.HealthBefore-damage.HealthAfter,Is.EqualTo(1000));
        Assert.That(damage.Context,Is.EqualTo(context));Assert.That(damage.Context,Is.Not.EqualTo(game.World.DamageContext));
        Assert.That(damage.TargetStatuses,Does.Contain((ushort)2775));Assert.That(damage.TargetStatuses,Does.Not.Contain((ushort)2776));
        Assert.That(damage.Source?.Actor,Is.SameAs(source));Assert.That(damage.Target.Actor,Is.SameAs(target));
        Assert.That(damage.Source?.EntityId,Is.EqualTo(source.Proxy!.EntityId));Assert.That(damage.ExecutionId,Is.EqualTo(execution));
        Assert.That(damage.ActionId,Is.EqualTo(26820));
        Assert.Throws<NotSupportedException>(()=>((IList<ushort>)damage.TargetStatuses)[0]=0);
        target.ApplyDamage(1,31);game.World.SimEvents.Dispatch();Assert.That(listener.Damage.Last().Source,Is.Null);
        long generation=1;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>generation,()=>true,()=>true);
        Assert.That(transport.TryBind(source,out var sourceToken),Is.True);
        Assert.That(transport.TryBind(target,out var targetToken),Is.True);
        var transportedExecution=Guid.NewGuid();
        transport.ApplyDamage(sourceToken!,targetToken!,25,26820,transportedExecution);
        game.World.SimEvents.Dispatch();
        Assert.That(listener.Damage.Last().ExecutionId,Is.EqualTo(transportedExecution));
        Assert.That(listener.Damage.Last().Source?.EntityId,Is.EqualTo(sourceToken!.EntityId));
        generation++;
        Assert.Throws<InvalidOperationException>(()=>transport.ApplyDamage(sourceToken!,targetToken!,25,26820,Guid.NewGuid()));
        var count=listener.Damage.Count;game.GodMode=true;Assert.That(target.ApplyDamage(500,31),Is.Zero);
        game.World.SimEvents.Dispatch();Assert.That(listener.Damage.Count,Is.EqualTo(count));
        game.GodMode=false;target.ApplyDamage(10,31);game.World.SimEvents.Clear();
        game.World.SimEvents.Listener=listener;game.World.SimEvents.Dispatch();Assert.That(listener.Damage.Count,Is.EqualTo(count));
        Assert.That(game.World.DamageContext.RunEpoch,Is.Not.EqualTo(context.RunEpoch));
        game.Leave();Frame();Assert.That(target.ApplyDamage(10,31),Is.Zero);
    }
}
