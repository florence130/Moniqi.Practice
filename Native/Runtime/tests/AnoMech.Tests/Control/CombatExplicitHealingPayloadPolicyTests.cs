using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests.Control;

public sealed class CombatExplicitHealingPayloadPolicyTests
{
    [Test] public void Source100LuxIsExplicitEvenWhenOriginalResourceMakesItReady()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration()); DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        var actor = (SimPartyNpc)game.World.Party.Get(0)!;
        var native = fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!; native.ClassJob = 27;
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        transport.TryBind(actor, out var source);
        using var engine = new EmbeddedJobEngine(); var data = CombatJobNativeData.LoadEmbedded();
        using var model = new CombatJobModelBridge(engine.Dispatch, transport, data.Action, _ => { }, "lux-explicit-policy", "SMN",
            source!, Level100HealingReferenceTests.PublishedScholar with { GameVersion = "2026.10.06.0000.0000", Source = "Explicit fake source100 policy fixture; no native100 admission" }, DirectFormula.CasterDamage, nativeData: data);
        model.SetFriendlyParty([source!]);
        Assert.That(model.Press("SUMMON_SOLAR_BAHAMUT", "solar", [source!], true, true, [source!]), Is.True, model.Failure);
        Assert.That(model.CompleteInput("solar"), Is.True); model.Advance(1);
        var actions = model.Actions();
        var lux = actions.Single(a => a.ActionId == 36997);
        Assert.That(lux.Ready, Is.True, lux.Availability.GetRawText());
        Assert.That(lux.ExplicitHealingPayload, Is.True);
        Assert.That(lux.HealingPotency, Is.EqualTo(500));
        native.Health = actor.MaxHealth * 6 / 10;
        Assert.That(ClientCombatRuntime.SelectSelfRecoverySupportAction(actor, [lux], data.Action, _ => false), Is.Null);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions, data.Action, "SMN", 36997, 100), Is.SameAs(lux));
        Assert.That(model.Press(lux.Key, "lux", [source!], true, true, [source!]), Is.True, model.Failure);
        Assert.That(model.CompleteInput("lux"), Is.True); model.Advance(.7);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(actor.Health, Is.GreaterThan(actor.MaxHealth * 6 / 10));
    }
}
