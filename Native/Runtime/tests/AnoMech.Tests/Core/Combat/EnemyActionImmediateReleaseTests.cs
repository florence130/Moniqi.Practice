using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class EnemyActionImmediateReleaseTests
{
    [Test]
    public void InlineDamagePresentationKeepsOriginalTargetOrderingAndEffectResultConfirmationPath()
    {
        using var f=new Fixture();f.Game.GodMode=false;var hits=f.Game.World.Party.AllMembers().Take(2).Reverse().ToArray();
        Assert.That(f.Source.TryResolveAndReleaseNow(new EnemyAction(26378){Area=new(){AdjustTargets=(_,_)=>hits},
            Effects=[new ShowDamage()],Timing=new(){DamageDelay=0}},f.Source),Is.True);
        var packet=f.Packets.Single();Assert.That(packet.Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EqualTo(hits.Select(t=>t.EntityId)));
        Assert.That(packet.Effect.Targets!.All(t=>t.Effects!.Any(e=>e.Type==3&&e.Value==123)),Is.True);
        Assert.That(f.Fake.Timeline.Rows.Count(r=>r["kind"]=="impact"&&r["id"]=="26378"),Is.EqualTo(1));
    }
    [Test]
    public void NonzeroSheetCastResolvesPreparesAndReleasesInlineWithoutASecondBarOrLaterReplay()
    {
        using var f=new Fixture();Assert.That(Natives.Data.Action(26378)!.CastSeconds,Is.EqualTo(4.5f));
        var preparations=0;var releases=0;var hits=f.Game.World.Party.AllMembers().Take(2).ToArray();
        f.Source.Casting.NativeCast(26378,ActionType.Action,3.6f,4.2f,false,targetId:f.Source.GameObjectId);
        var action=new EnemyAction(26378){Area=new(){AdjustTargets=(_,_)=>hits},Effects=[new Mark()],PrepareExternalResponse=c=>
        {
            preparations++;Assert.That(c.Hits,Is.EqualTo(hits));c.RegisterExternalResponse(()=>{releases++;return EnemyActionResponseDisposition.Fallback;});
        }};
        Assert.That(f.Source.TryResolveAndReleaseNow(action,f.Source),Is.True);Assert.That(preparations,Is.EqualTo(1));Assert.That(releases,Is.EqualTo(1));
        Assert.That(f.Packets,Has.Length.EqualTo(1));Assert.That(f.Packets[0].Effect.AnimationTarget!.Value.ObjectId,Is.EqualTo(f.Source.EntityId));
        Assert.That(f.Packets[0].Effect.Targets!.Select(t=>t.Id.ObjectId),Is.EquivalentTo(hits.Select(t=>t.EntityId)));
        Assert.That(f.Fake.Timeline.Rows.Count(r=>r["kind"]=="cast"&&r["id"]=="26378"),Is.EqualTo(1));
        f.Frames(120);Assert.That(f.Packets,Has.Length.EqualTo(1));Assert.That(preparations,Is.EqualTo(1));
    }

    [TestCase(false)] [TestCase(true)]
    public void HandlerPendingCastOrPendingReleaseRejectsWithoutCancelOrConsume(bool afterBar)
    {
        using var f=new Fixture();var preparations=0;f.Source.Cast(new EnemyAction(26378),f.Source);
        if(afterBar)f.Frames(85);
        var before=f.Packets.Length;var accepted=f.Source.TryResolveAndReleaseNow(new EnemyAction(26378){PrepareExternalResponse=_=>preparations++},f.Source);
        Assert.That(accepted,Is.False);Assert.That(preparations,Is.Zero);Assert.That(f.Packets,Has.Length.EqualTo(before));
        f.Frames(120);Assert.That(f.Packets,Has.Length.EqualTo(1),"The original pending cast remains untouched.");
    }

    [TestCase("dead")] [TestCase("unbound")]
    public void DeadOrUnboundCasterCannotResolveOrInvokePreparation(string condition)
    {
        using var f=new Fixture();if(condition=="dead")f.Source.ApplyDamage(f.Source.Health,7);else f.Source.Despawn();
        var preparations=0;Assert.That(f.Source.TryResolveAndReleaseNow(new EnemyAction(26378){PrepareExternalResponse=_=>preparations++},f.Source),Is.False);
        Assert.That(preparations,Is.Zero);Assert.That(f.Packets,Is.Empty);
    }

    [TestCase(false)] [TestCase(true)]
    public void UncertainOrThrowingExternalOwnerCannotFallBackToASecondRelease(bool throws)
    {
        using var f=new Fixture();var releases=0;var action=new EnemyAction(26378){PrepareExternalResponse=c=>c.RegisterExternalResponse(()=>
        {releases++;if(throws)throw new InvalidOperationException("unknown native outcome");return EnemyActionResponseDisposition.Uncertain;})};
        Assert.That(f.Source.TryResolveAndReleaseNow(action,f.Source),Is.True);Assert.That(releases,Is.EqualTo(1));Assert.That(f.Packets,Is.Empty);
        f.Frames(120);Assert.That(releases,Is.EqualTo(1));Assert.That(f.Packets,Is.Empty);
    }

    [Test]
    public void ReentrantPreparationIsRejectedWhileTheOriginalInlineResolveStillReleasesOnce()
    {
        using var f=new Fixture();var nested=false;var calls=0;var action=new EnemyAction(26378){PrepareExternalResponse=_=>
        {calls++;nested=f.Source.TryResolveAndReleaseNow(new EnemyAction(26378),f.Source);}};
        Assert.That(f.Source.TryResolveAndReleaseNow(action,f.Source),Is.True);Assert.That(nested,Is.False);Assert.That(calls,Is.EqualTo(1));Assert.That(f.Packets,Has.Length.EqualTo(1));
    }

    private sealed class Mark:IEnemyActionEffect
    {public void Apply(EnemyActionContext c,IReadOnlyList<SimCharacter> hits){foreach(var hit in hits)c.MarkHit(hit);}}
    private sealed class ShowDamage:IEnemyActionEffect
    {public void Apply(EnemyActionContext c,IReadOnlyList<SimCharacter> hits){foreach(var hit in hits)c.ShowDamage(hit,123,DamageKind.Magic);}}
    private sealed class Fixture:IDisposable
    {
        internal readonly FakeGame Fake=FakeGame.Install();internal readonly Game Game=new(){GodMode=true};internal readonly SimEnemy Source;
        internal (uint Source,ActionEffectData Effect)[] Packets=>Fake.BattleCharas.ActionEffects.Where(p=>p.Source==Source.EntityId&&p.Effect.ActionId==26378).ToArray();
        internal Fixture()
        {
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),Game);Fake.BattleCharas.Player.ClassJob=28;
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frames(1);Game.StartScenario(new(new DsrScenario(DsrStart.P7DragonKing,()=>true),new LocalPartyProvider(),null,0,19));Frames(2);
            Source=Game.World.SpawnEnemy(new EnemySpawnConfig(0x313E,Targetable:false))!;Frames(3);
        }
        internal void Frames(int n){for(var i=0;i<n;i++)Fake.Frame(.05f,Game.Tick);}
        public void Dispose()=>Game.Dispose();
    }
}
