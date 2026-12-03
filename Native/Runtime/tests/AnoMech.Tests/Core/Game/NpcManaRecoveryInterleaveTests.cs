using System.Reflection;
using System.Runtime.ExceptionServices;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class NpcManaRecoveryInterleaveTests
{
    public class ForwardingProxy : DispatchProxy
    {
        public object Target = null!;
        public Func<MethodInfo,object?[]?,Func<object?>,object?> Intercept = null!;
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            object? Forward()
            {
                try { return method!.Invoke(Target,args); }
                catch(TargetInvocationException error) when(error.InnerException != null)
                { ExceptionDispatchInfo.Capture(error.InnerException).Throw(); throw; }
            }
            return Intercept(method!,args,Forward);
        }
        public static T Wrap<T>(T target,Func<MethodInfo,object?[]?,Func<object?>,object?> intercept) where T:class
        {
            var result=Create<T,ForwardingProxy>(); var proxy=(ForwardingProxy)(object)result;
            proxy.Target=target;proxy.Intercept=intercept;return result;
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly FakeGame Fake=FakeGame.Install();
        public readonly Game Game=new();
        public readonly SimPartyNpc Bot;
        public readonly Dictionary<SimPartyNpc,NpcOrdinaryPlan> ActivePlans=new();
        public readonly NpcManaRecoveryController Controller;
        public int EmitAttempts;
        public Fixture(bool? throwAfterEmit=null, bool zeroSequence=false)
        {
            if(throwAfterEmit.HasValue || zeroSequence)
                Natives.BattleCharas=ForwardingProxy.Wrap<IBattleCharas>(Fake.BattleCharas,(method,args,forward)=>
                {
                    var value=forward();
                    if(method.Name!=nameof(IBattleCharas.SpawnDoppel) || value is not IBattleCharaProxy actor) return value;
                    return ForwardingProxy.Wrap(actor,(call,callArgs,send)=>
                    {
                        if(call.Name!=nameof(IBattleCharaProxy.ReceiveActionEffect) || callArgs![0] is not ActionEffectData { ActionId:7562 }) return send();
                        EmitAttempts++;
                        if(zeroSequence)return 0u;
                        if(throwAfterEmit==true)send();
                        throw new InvalidOperationException("Explicit uncertain native emission fixture.");
                    });
                });
            DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config),new Configuration());
            DalamudServices.Install(nameof(Plugin.Game),Game);
            Fake.BattleCharas.Player.ClassJob=24;
            Game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});Fake.Frame(.02f,Game.Tick);
            Game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});Fake.Frame(.02f,Game.Tick);
            foreach(var member in Game.World.Party.AllMembers().OfType<SimPartyNpc>())member.AiEnabled=false;
            Bot=Game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(actor=>actor.ClassJob==28);
            Bot.AiEnabled=true;
            var native=Fake.BattleCharas.ActorAt(Bot.Proxy!.Slot)!;native.MaxMana=10000;native.Mana=3000;
            Controller=new(Game.World,bot=>!ActivePlans.ContainsKey(bot));
        }
        public void Frames(int count)
        {
            for(var i=0;i<count;i++){Fake.Frame(.02f,Game.Tick);Controller.Tick();}
        }
        public void Dispose(){Controller.Dispose();Game.Dispose();}
    }

    [TestCase(false)] [TestCase(true)]
    public void ThrowBeforeOrAfterNativeEmissionDisablesOnlyFurtherRecoveryAndNeverInventsMana(bool afterSend)
    {
        using var f=new Fixture(afterSend);
        f.Controller.Tick();f.Frames(20);
        Assert.That(f.EmitAttempts,Is.EqualTo(1));
        Assert.That(f.Controller.Results.Single().State,Is.EqualTo("release-uncertain"));
        Assert.That(f.Controller.IsBusy(f.Bot),Is.False);
        Assert.That(f.Bot.Proxy!.Mana,Is.EqualTo(3000));
        Assert.That(f.Bot.ActiveStatuses.Any(status=>status.StatusId==1204),Is.False);
        f.Frames(100);
        var ordinary=f.Fake.BattleCharas.Timeline.Rows.Count(row=>row["kind"]=="ability" && row["id"]=="16540");
        f.Game.World.Party.Act(f.Bot,new EnemyAction(16540){Cast=new(){CastSecondsOverride=0}},f.Bot);
        f.Frames(20);
        Assert.That(f.Fake.BattleCharas.Timeline.Rows.Count(row=>row["kind"]=="ability" && row["id"]=="16540"),Is.EqualTo(ordinary+1));
        f.Game.GodMode=true;f.Frames(3100);
        Assert.That(f.EmitAttempts,Is.EqualTo(1));
        Assert.That(f.Bot.Proxy.Mana,Is.EqualTo(3000));
        Assert.That(f.Controller.Results.Count,Is.EqualTo(1));
    }

    [Test]
    public void ZeroGlobalSequenceRetainsUnconfirmedFailureWithoutRetryOrFakeRecoverySchedule()
    {
        using var f=new Fixture(zeroSequence:true);
        f.Game.GodMode=true;f.Controller.Tick();f.Frames(3200);
        Assert.That(f.EmitAttempts,Is.EqualTo(1));
        Assert.That(f.Controller.Results.Single().State,Is.EqualTo("release-unconfirmed"));
        Assert.That(f.Bot.Proxy!.Mana,Is.EqualTo(3000));
        Assert.That(f.Controller.IsBusy(f.Bot),Is.False);
    }

    [Test]
    public void PurePeriodicProbesNeitherReserveOrdinaryActionNorSpendManaBeforeRecoveryBegins()
    {
        using var f=new Fixture();
        Assert.That(NpcCombatPresets.TryGet(28,out var preset),Is.True);
        Assert.That(CombatPeriodicDefinitions.TryGet(16540,28,90,out var dot,out _),Is.True);
        var state=new NpcOrdinaryState();
        for(var i=0;i<20;i++)
        {
            var probe=state.Prepare(preset!,10000,f.Game.World.Events.Elapsed,periodicAction:dot);
            Assert.That(probe.Supported,Is.True);
            Assert.That(probe.ActionId,Is.EqualTo(16540));
            Assert.That(probe.ManaCost,Is.EqualTo(400));
        }
        Assert.That(state.Revision,Is.Zero);Assert.That(f.ActivePlans,Is.Empty);
        Assert.That(f.Bot.Proxy!.Mana,Is.EqualTo(3000));
        f.Controller.Tick();
        Assert.That(f.Controller.IsBusy(f.Bot),Is.True);
        Assert.That(f.Controller.Results,Is.Empty);
        Assert.That(f.Bot.Proxy.Mana,Is.EqualTo(3000));
        f.Frames(20);
        Assert.That(f.Controller.Results.Single().State,Is.EqualTo("released"));
    }

    [Test]
    public void ActiveOrdinaryReservationExcludesRecoveryUntilExactCurrentPlanIsReleased()
    {
        using var f=new Fixture();
        Assert.That(NpcCombatPresets.TryGet(28,out var preset),Is.True);
        var state=new NpcOrdinaryState();var plan=state.Prepare(preset!);
        Assert.That(state.MarkStarted(plan),Is.True);
        f.ActivePlans[f.Bot]=plan;
        f.Controller.Tick();f.Frames(20);
        Assert.That(f.Controller.IsBusy(f.Bot),Is.False);Assert.That(f.Controller.Results,Is.Empty);
        Assert.That(f.Bot.Proxy!.Mana,Is.EqualTo(3000));
        state.CancelStarted(plan);f.ActivePlans.Remove(f.Bot);
        f.Controller.Tick();Assert.That(f.Controller.IsBusy(f.Bot),Is.True);
        f.Frames(20);Assert.That(f.Controller.Results.Single().State,Is.EqualTo("released"));
    }

    [Test]
    public void DisposeBeforeReleaseLeavesNoDelayedEmissionOrManaMutation()
    {
        using var f=new Fixture();f.Controller.Tick();
        Assert.That(f.Controller.IsBusy(f.Bot),Is.True);
        f.Controller.Dispose();f.Frames(200);
        Assert.That(f.Controller.Results,Is.Empty);
        Assert.That(f.Bot.Proxy!.Mana,Is.EqualTo(3000));
        Assert.That(f.Bot.ActiveStatuses.Any(status=>status.StatusId==1204),Is.False);
        Assert.That(f.Fake.BattleCharas.Timeline.Rows.Count(row=>row["kind"]=="ability" && row["id"]=="7562"),Is.Zero);
    }

    [Test]
    public void PausedWorldDoesNotAdvancePendingReleaseAndOwnerDisposalSuppressesItAfterResume()
    {
        using var f=new Fixture();
        f.Game.World.Fail("Explicit pause lifecycle fixture",freeze:true);
        for(var i=0;i<242;i++)f.Fake.Frame(.02f,f.Game.Tick);
        Assert.That(f.Game.Paused,Is.False);
        f.Controller.Tick();Assert.That(f.Controller.IsBusy(f.Bot),Is.True);
        for(var i=0;i<20;i++)f.Fake.Frame(.02f,f.Game.Tick);
        Assert.That(f.Game.Paused,Is.True);
        var frozen=f.Game.World.Events.Elapsed;
        for(var i=0;i<120;i++)f.Fake.Frame(.02f,f.Game.Tick);
        Assert.That(f.Game.World.Events.Elapsed,Is.EqualTo(frozen));
        Assert.That(f.Controller.Results,Is.Empty);
        Assert.That(f.Bot.Proxy!.Mana,Is.EqualTo(3000));
        f.Controller.Dispose();f.Game.GodMode=true;f.Frames(80);
        Assert.That(f.Game.Paused,Is.False);
        Assert.That(f.Controller.Results,Is.Empty);
        Assert.That(f.Bot.Proxy.Mana,Is.EqualTo(3000));
        Assert.That(f.Fake.BattleCharas.Timeline.Rows.Count(row=>row["kind"]=="ability" && row["id"]=="7562"),Is.Zero);
    }
}
