using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class ProvokePresentationTests
{
    [TestCase(90)]
    [TestCase(100)]
    public void AnNpcPresentsEachAcceptedProvokeOnceIncludingAfterRecast(int level)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        var tank = game.World.Party.AllMembers().OfType<SimPartyNpc>().First();
        var enemy = game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile && e.Targetable);
        tank.AiEnabled = false;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.ClassJob = 21;
        tank.SetPosition(Vector3.Zero);
        enemy.SetPosition(new Vector3(8, 0, 0));
        var contract = CombatJobContracts.ForLevel(level);
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true) { JobSync = contract };
        Assert.That(transport.TryBind(tank, out var source), Is.True);
        Assert.That(transport.TryBind(enemy, out var target), Is.True);
        var data = contract.Rules(CombatJobNativeData.LoadEmbedded());
        NpcCombatPresets.TryGet(21, out var preset);
        using var engine = new EmbeddedJobEngine();
        using var bridge = new CombatJobModelBridge(engine.Dispatch, transport, data.Action,
            _ => Assert.Fail("Provoke must not deal damage."), "npc-provoke", "WAR", source!,
            preset!.Profile with { Level = level }, preset.Action.Formula, nativeData: data, selectedDsrCaster: level == 90);
        int Count() => fake.BattleCharas.ActionEffects.Count(e => e.Source == tank.EntityId && e.Effect.ActionId == 7533);
        int initial = Count();
        void Provoke(string sequence, int count)
        {
            Assert.That(bridge.Press("PROVOKE", sequence, [target!], deferNative: true), Is.True);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            Assert.That(Count() - initial, Is.EqualTo(count));
            bridge.Advance(1, autoEnabled: false);
            Assert.That(Count() - initial, Is.EqualTo(count), "The delayed zero must not replay the native marker.");
        }
        Provoke("opening", 1);
        bridge.Advance(28.9, autoEnabled: false);
        Assert.That(bridge.Press("PROVOKE", "too-early", [target!], deferNative: true), Is.False);
        bridge.Advance(.2, autoEnabled: false);
        Provoke("next", 2);
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }
}
