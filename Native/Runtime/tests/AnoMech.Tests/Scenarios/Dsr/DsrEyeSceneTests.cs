using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrEyeSceneTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(37)] [TestCase(73)]
    public void OriginalEstinienHostsBothEyeChainsAndOwnsResentmentWithoutJoiningBossRules(int seed)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Eyes, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, seed)); Frame();
        AdvanceTo(4.8f);
        Assert.That(game.World.Children.OfType<SimEnemy>().Any(actor => actor.BNpcBaseId == 0x333F), Is.False);
        AdvanceTo(4.95f);
        var estinien = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333F);
        Assert.That(estinien.Position, Is.EqualTo(Vector3.Zero));
        Assert.That(estinien.Targetable || estinien.SpawnConfig.IsHostile, Is.False);
        Assert.That(estinien.SpawnConfig.EnemyList, Is.EqualTo(EnemyListMode.Never));
        Assert.That(scenario.FriendlyCombatActors, Is.Empty);
        Assert.That(scenario.Encounter.Actors.Select(actor => actor.Key), Is.EquivalentTo(new[] { "LeftEyeP4", "RightEyeP4" }));
        Assert.That(game.World.Children.OfType<SimTether>(), Is.Empty);
        AdvanceTo(5.2f);
        var left = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3141);
        var right = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3142);
        var chains = game.World.Children.OfType<SimTether>().Where(chain => chain.TetherId is 0xB2 or 0xB3).ToArray();
        Assert.That(chains, Has.Length.EqualTo(2));
        Assert.That(chains.Single(chain => chain.TetherId == 0xB2).A, Is.SameAs(left));
        Assert.That(chains.Single(chain => chain.TetherId == 0xB3).A, Is.SameAs(right));
        Assert.That(chains.All(chain => ReferenceEquals(chain.B, estinien)), Is.True);
        Assert.That(left.Proxy!.GetTetherId(0), Is.EqualTo(0xB2));
        Assert.That(right.Proxy!.GetTetherId(0), Is.EqualTo(0xB3));
        var beforeSnapshot = fake.Timeline.Rows.Count;
        using (var readback = JsonDocument.Parse(JsonSerializer.Serialize(scenario.EyeSceneSnapshot)))
        {
            Assert.That(readback.RootElement.GetProperty("Estinien").GetProperty("BNpcBaseId").GetUInt32(), Is.EqualTo(0x333F));
            Assert.That(readback.RootElement.GetProperty("Chains").EnumerateArray().Select(item => item.GetProperty("NativeTetherId").GetUInt16()),
                Is.EquivalentTo(new ushort[] { 0xB2, 0xB3 }));
        }
        Assert.That(fake.Timeline.Rows.Count, Is.EqualTo(beforeSnapshot), "Snapshot must not emit or replay any presentation.");
        foreach (var chain in chains)
        {
            var packet = fake.Timeline.Rows.Single(row => row["kind"] == "ac" && row["id"] == "0x23" &&
                row["actor"] == chain.A!.EntityId.ToString("X8"));
            Assert.That(packet["p"], Is.EqualTo(SimTimeline.Params(0, chain.TetherId, estinien.GameObjectId.ObjectId, 15)));
        }
        AdvanceTo(37.5f);
        Assert.That(estinien.IsActive, Is.True);
        Assert.That(game.World.Children.OfType<SimEnemy>().Count(actor => actor.BNpcBaseId == 0x333F), Is.EqualTo(1));
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "26810");
        Assert.That(release["actor"], Is.EqualTo(estinien.EntityId.ToString("X8")));
        Assert.That(release["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
            Is.EquivalentTo(game.World.Party.AllMembers().Select(actor => actor.EntityId.ToString("X8"))));
        game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, seed)); Frame();
        Assert.That(estinien.IsActive || chains.Any(chain => chain.IsActive), Is.False);
        AdvanceFrames(400);
        Assert.That(game.World.Children.OfType<SimEnemy>().Any(actor => actor.BNpcBaseId == 0x333F), Is.False);

        void AdvanceFrames(int count) { for (var frame = 0; frame < count; frame++) Frame(); }
        void AdvanceTo(float at) { for (var frame = 0; frame < 2000 && scenario.Encounter.Time < at; frame++) Frame(); }
    }

    [TestCase("eye-death")] [TestCase("transition")] [TestCase("restart")] [TestCase("leave")]
    public void EyeSceneFollowsNativeEndpointAndOwnedRunLifetimes(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Eyes, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        for (var frame = 0; frame < 720; frame++) Frame();
        var estinien = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333F);
        var left = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3141);
        var right = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3142);
        var chains = game.World.Children.OfType<SimTether>().Where(chain => chain.TetherId is 0xB2 or 0xB3).ToArray();
        if (operation is "eye-death" or "transition")
        {
            left.ApplyDamage(left.Health, 7, "original eye endpoint dies"); Frame(); Frame();
            Assert.That(chains.Single(chain => chain.TetherId == 0xB2).IsActive, Is.False);
            Assert.That(chains.Single(chain => chain.TetherId == 0xB3).IsActive, Is.True);
            Assert.That(estinien.IsActive, Is.True);
            Assert.That(left.Proxy!.GetTetherId(0), Is.Zero);
            if (operation == "eye-death") return;
            right.ApplyDamage(right.Health, 7, "second original eye dies"); Frame(); Frame();
            Assert.That(scenario.CurrentPhaseId, Is.EqualTo(nameof(DsrStart.P4Rescue)), "Presentation allies cannot prevent both-eye completion.");
        }
        else if (operation == "restart")
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P4Eyes, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
        }
        else { game.Leave(); Frame(); }
        Assert.That(estinien.IsActive || chains.Any(chain => chain.IsActive), Is.False);
        Assert.That(game.World.Children.OfType<SimEnemy>().Any(actor => actor.BNpcBaseId == 0x333F), Is.False);
        if (operation == "restart")
        {
            for (var frame = 0; frame < 215; frame++) Frame();
            var replacement = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333F);
            Assert.That(replacement, Is.Not.SameAs(estinien));
            Assert.That(game.World.Children.OfType<SimTether>().Count(chain => chain.TetherId is 0xB2 or 0xB3), Is.EqualTo(2));
        }
    }
}
