using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatDynamicAuraPolicyTests
{
    [Test] public void ActualImprovisationMetadataSupportsExplicitUseWithoutAddingAnAutomaticNpcPolicy()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        var actor = (SimPartyNpc)game.World.Party.Get(0)!;
        var native = fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!; native.ClassJob = 38;
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        using var engine = new EmbeddedJobEngine(); var data = CombatJobNativeData.LoadEmbedded();
        NpcCombatPresets.TryGet(38, out var preset);
        using var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, "dnc-dynamic-aura-policy", "DNC",
            source!, preset!.Profile, preset.Action.Formula, nativeData: data);
        var actions = model.Actions(); var aura = actions.Single(a => a.ActionId == 16014);
        Assert.That(aura.Ready, Is.True, aura.Availability.GetRawText());
        Assert.That(aura.DynamicAuraHealing, Is.True);
        Assert.That(aura.AoeHeal, Is.True);
        Assert.That(aura.HealingPotency, Is.Zero, "Periodic100 is not a direct heal");
        Assert.That(ClientCombatRuntime.HasRecoveryPayload(aura), Is.True);
        native.Health = actor.MaxHealth * 6 / 10;
        Assert.That(ClientCombatRuntime.SelectSelfRecoverySupportAction(actor, [aura], data.Action, _ => false), Is.Null);
        Assert.That(ClientCombatRuntime.SelectSelfRecoverySupportAction(actor, actions, data.Action, _ => false)?.ActionId, Is.EqualTo(7541));
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions, data.Action, "DNC", 16014, 90), Is.SameAs(aura));
    }
}
