using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatNpcRecoveryPolicyTests
{
    [TestCase(21u, "WAR", 3552u)]
    [TestCase(37u, "GNB", 16151u)]
    [TestCase(35u, "RDM", 7514u)]
    [TestCase(20u, "MNK", 7542u)] [TestCase(22u, "DRG", 7542u)] [TestCase(30u, "NIN", 7542u)]
    [TestCase(34u, "SAM", 7542u)] [TestCase(39u, "RPR", 7542u)] [TestCase(41u, "VPR", 7542u)]
    public void InjuredNonHealerUsesSourceReadyAbilityAndPreservesItsCooldownOrActiveEffect(uint job, string key, uint actionId)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        var actor = (SimPartyNpc)game.World.Party.Get(0)!; var native = fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!; native.ClassJob = (byte)job;
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        using var engine = new EmbeddedJobEngine(); var data = CombatJobNativeData.LoadEmbedded();
        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
        using var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, "npc-recovery", key,
            source!, preset!.Profile, preset.Action.Formula, nativeData: data);
        var actions = model.Actions().Where(action => action.ActionId == actionId).ToArray();
        CombatJobModelAction? Select(Func<uint, CombatJobActionMetadata?>? metadata = null) =>
            ClientCombatRuntime.SelectSelfRecoverySupportAction(actor, actions, metadata ?? data.Action, action => model.EffectActive(action, source!));
        Assert.That(Select(), Is.Null, "Healthy actors keep their offensive rotation.");
        native.Health = actor.MaxHealth * 6 / 10;
        if (job == 35)
        {
            Assert.That(ClientCombatRuntime.HasRecoveryPayload(actions.Single()), Is.True);
            Assert.That(Select(), Is.Null, "A hardcast recovery spell is not an automatic nonhealer ability.");
            return;
        }
        Assert.That(Select(_ => data.Action(actionId)! with { CanTargetSelf = false }), Is.Null);
        var selected = Select(); Assert.That(selected, Is.Not.Null);
        Assert.That(model.Press(selected!.Key, "recovery", [source!], true, true, [source!]), Is.True);
        Assert.That(model.CompleteInput("recovery"), Is.True); model.Advance(1);
        actions = model.Actions().Where(action => action.ActionId == actionId).ToArray();
        Assert.That(Select(), Is.Null, "The original cooldown or recipient HoT prevents an immediate repeat.");
        Assert.That(model.Faulted, Is.False, model.Failure);
    }
    [Test] public void NewMultiCenterEffectStaysExplicitUntilAReviewedNpcRotationExists()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var actor=(SimPartyNpc)game.World.Party.Get(0)!;var native=fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;native.ClassJob=38;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(actor,out var source);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(38,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"dnc-explicit-healing","DNC",source!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var actions=model.Actions();var waltz=actions.Single(a=>a.ActionId==16015);
        Assert.That(waltz.MultiCenterHealing,Is.True);Assert.That(waltz.HealingPotency,Is.EqualTo(300));
        Assert.That(ClientCombatRuntime.HasRecoveryPayload(waltz),Is.True);
        native.Health=actor.MaxHealth*6/10;
        Assert.That(ClientCombatRuntime.SelectSelfRecoverySupportAction(actor,[waltz],data.Action,_=>false),Is.Null);
        var fallback=ClientCombatRuntime.SelectSelfRecoverySupportAction(actor,actions,data.Action,_=>false);
        Assert.That(fallback?.ActionId,Is.EqualTo(7541),"The already supported Second Wind remains eligible.");
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions,data.Action,"DNC",16015,90),Is.SameAs(waltz),"Explicit player/probe support keeps the actual source effect available.");
    }

}
