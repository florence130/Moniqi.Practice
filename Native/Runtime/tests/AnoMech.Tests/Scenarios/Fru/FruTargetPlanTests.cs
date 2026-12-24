using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using AnoMech.Scenarios.Fru.P2LightRampant;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class FruTargetPlanTests
{
    private static DragonsongTarget Pin(string id, int seat, string choice = "yes") =>
        new() { mechanic = "fru." + id, seat = seat, choice = choice };

    private static DragonsongTargetPlan Roll(int seed, params DragonsongTarget[] pins)
    {
        var rng = new Rng(seed);
        Assert.That(FruTargeting.TryCreate(pins, out var plan, out var error, id => rng.Fork("fru-targets-" + id).Next), Is.True, error);
        return plan;
    }

    [Test]
    public void EveryVisibleChoiceHasALegalCompletion()
    {
        Assert.That(FruTargeting.Rows.Select(row => row.Phase).Distinct(), Is.EqualTo(new[] { "P1", "P2", "P3", "P4", "P5" }));
        foreach (var row in FruTargeting.Rows)
        foreach (var seat in Enumerable.Range(0, 8).Where(row.Allows))
        foreach (var choice in row.Choices.Keys.Where(key => row.Allows(seat, key)))
        {
            var pin = new DragonsongTarget { mechanic = row.Id, seat = seat, choice = choice };
            var plan = Roll(1079, pin);
            Assert.That(plan.Choice(row.Id, seat), Is.EqualTo(choice), $"{row.Id} {seat}");
        }
        Assert.That(FruTargeting.TryCreate([], out var empty, out _), Is.True);
        Assert.That(empty, Is.Null);
    }

    [Test]
    public void RejectsCrossDutyWrongRoleDuplicatesAndCoupledConflicts()
    {
        DragonsongTarget[][] invalid =
        [
            [new() { mechanic = "p1.shield", seat = 4, choice = "yes" }],
            [Pin("sky", 5)], [Pin("ray", 1), Pin("ray", 1, "no")], [Pin("ray", 2), Pin("ray", 4)],
            [Pin("stone", 0), Pin("stone", 7)], [Pin("cyclone1", 3, "spread"), Pin("cyclone1", 7)],
            [Pin("fall", 0, "3"), Pin("fall", 1, "3")], [Pin("hammer", 4), Pin("weight", 4)],
            [Pin("hammer", 0), Pin("hammer", 4), Pin("weight", 1), Pin("weight", 3)],
            [Pin("fire", 3, "ice"), Pin("fire", 6, "ice")], [Pin("fire", 7, "ice"), Pin("darkness", 7, "3")],
            [Pin("links", 0), Pin("links", 1)], [Pin("links", 0), Pin("links", 2), Pin("linkwater", 0), Pin("linkwater", 2)],
            [Pin("crystal", 5, "BlueIce"), Pin("crystal", 7, "BlueIce")], [Pin("akh1", 0), Pin("akh1", 2)]
        ];
        foreach (var pins in invalid)
        {
            Assert.That(FruTargeting.TryCreate(pins, out _, out var message), Is.False, pins[0].mechanic);
            Assert.That(message, Is.Not.Empty);
        }
    }

    [TestCase(1079)]
    [TestCase(2027)]
    public void StatesUseAssignmentsAndConsumeTheOriginalRandomDraws(int seed)
    {
        var plan = Roll(seed, Pin("stone", 3), Pin("hammer", 1), Pin("weight", 2), Pin("steeped", 6), Pin("banish", 3, "spread"),
            Pin("fire", 5, "ice"), Pin("darkness", 6, "1"), Pin("shell", 4), Pin("water", 0, "3"), Pin("spirit3", 3),
            Pin("links", 0), Pin("linkwater", 0), Pin("spirit4", 7), Pin("crystal", 4, "BlueWater"), Pin("quietus", 1), Pin("spiritCT", 2));
        var rng = new Rng(seed);
        var baseline = new Rng(seed);
        var dust = new FruP2DiamondDustState(rng, new(), plan);
        var loop = new FruP2LightRampantState(rng, PartyRole.MainTank, new(), plan);
        var fire = new FruP3UltimateRelativityState(rng, new(), plan);
        var water = new FruP3ApocalypseState(rng, new(), plan);
        var links = new FruP4DarklitDragonsongState(rng, new(), plan);
        var crystal = new FruP4CrystallizeTimeState(rng, PartyRole.MainTank, new(), plan);
        _ = new FruP2DiamondDustState(baseline, new());
        _ = new FruP2LightRampantState(baseline, PartyRole.MainTank, new());
        _ = new FruP3UltimateRelativityState(baseline, new());
        _ = new FruP3ApocalypseState(baseline, new());
        _ = new FruP4DarklitDragonsongState(baseline, new());
        _ = new FruP4CrystallizeTimeState(baseline, PartyRole.MainTank, new());
        Assert.That(rng.Next(100000), Is.EqualTo(baseline.Next(100000)));
        Assert.That(dust.SupportsMarked, Is.True);
        Assert.That(loop.HammerBaiters, Does.Contain(PartyRole.OffTank));
        Assert.That(loop.Weights, Does.Contain(PartyRole.RegenHealer));
        Assert.That(loop.InitiallySteeped, Does.Contain(PartyRole.PhysRangedDps));
        Assert.That(loop.Pairs, Is.False);
        Assert.That(fire.IceHolder, Is.EqualTo(PartyRole.MeleeDpsB));
        Assert.That(fire.Darkness(0), Is.EqualTo(PartyRole.PhysRangedDps));
        Assert.That(fire.ShellCrusherTarget, Is.EqualTo(PartyRole.MeleeDpsA));
        Assert.That(water.WaterDuration(PartyRole.MainTank), Is.EqualTo(3));
        Assert.That(water.SpiritTakerTarget, Is.EqualTo(PartyRole.ShieldHealer));
        Assert.That(links.TetherWater, Is.EqualTo(PartyRole.MainTank));
        Assert.That(links.SpiritTakerTarget, Is.EqualTo(PartyRole.CasterDps));
        Assert.That(crystal.Debuff(PartyRole.MeleeDpsA), Is.EqualTo(CrystallizeDebuff.BlueWater));
        Assert.That(crystal.Quietus, Does.Contain(PartyRole.OffTank));
        Assert.That(crystal.SpiritTakerTarget, Is.EqualTo(PartyRole.RegenHealer));
    }

    [Test]
    public void RoomHostOwnsPinsAcrossRetryAndClearsThemOnNextRandomStart()
    {
        using var scope = new TestClient.RoomScope();
        var host = new PlayerSeat(PartyRole.MeleeDpsA, false);
        var peer = new PlayerSeat(PartyRole.CasterDps, false);
        var room = new MultiplayerRun(633, host, [peer], TestRelay.Perfect, TestRelay.Perfect, manualPulls: true);
        var h = room.Host;
        var p = room.Peers.Single();
        var entry = ProjectRoomDuty.All.Single(e => e.Id == "fru.p2");
        h.Fake.BattleCharas.Player.Level = p.Fake.BattleCharas.Player.Level = 100;
        room.Lobby(host, [peer]);
        h.Do(() => h.Multiplayer.SelectRoomScenario(entry.Id));
        room.RunUntil(() => p.Multiplayer.Session.ScenarioIndex == entry.WireId && p.Multiplayer.OwnAiConfirmed, 5, "duty");
        void Select(DragonsongTarget[]? pins) => h.Do(() => h.Multiplayer.StartScenario(
            new ScenarioSelection(h.Multiplayer.RoomChoice(entry), 0, 0, 633, null), pins));
        FruEncounterScenario Pull()
        {
            room.RunUntil(() => h.Multiplayer.StartCheckFailureReason != null ||
                h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "party seated");
            Assert.That(h.Multiplayer.StartCheckFailureReason, Is.Null);
            h.Do(() => Assert.That(h.Multiplayer.BeginCountdown(5), Is.True));
            room.RunUntil(() => h.Game.ActiveScenario != null && p.Game.ActiveScenario != null, 10, "pull");
            Assert.That(((FruEncounterScenario)p.Game.ActiveScenario!).Targets, Is.Null);
            return (FruEncounterScenario)h.Game.ActiveScenario!;
        }
        var pin = Pin("ray", (int)peer.Role);
        Select([pin]);
        pin.seat = (int)host.Role;
        var first = Pull();
        Assert.That(first.Targets!.Roles("fru.ray"), Is.EqualTo(new[] { peer.Role }));
        var pullId = h.Multiplayer.Session.PullId;
        h.Do(() => Assert.That(h.Multiplayer.ReturnToRoomOpening(), Is.True));
        room.RunUntil(() => p.Multiplayer.Session.PullId != pullId, 12, "new pull");
        var retry = Pull();
        Assert.That(retry, Is.Not.SameAs(first));
        Assert.That(retry.Targets!.Roles("fru.ray"), Is.EqualTo(new[] { peer.Role }));
        h.Do(() => h.Game.Reset());
        room.RunUntil(() => !h.Multiplayer.IsRunning && !p.Multiplayer.IsRunning, 10, "stop");
        Select(null);
        Assert.That(Pull().Targets, Is.Null);
        Assert.That(room.Failure, Is.Null);
    }

    [Test]
    public void LocalOpeningCopiesPinsAndRetryUsesNewSeedWithoutLosingThePinnedSeat()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new FruControlDuty(game);
        Assert.That(PracticeEntry.Available(duty.Describe()), Has.Length.EqualTo(6));
        duty.Enter(_ => { });
        fake.Frame(.04f, game.Tick);
        var pins = new[] { Pin("fall", 7, "1"), Pin("ray", 3), Pin("akh1", 6) };
        foreach (var seed in new[] { 1079, 2027 })
        {
            duty.Start(seed == 1079 ? "FruEncounterScenario" : null, seed, pins, outcome => Assert.That(outcome.Succeeded, Is.True), true);
            pins[0].seat = 0;
            fake.Frame(.04f, game.Tick);
            var plan = FruTargets.For(game.World)!;
            Assert.That(plan, Is.SameAs(((FruEncounterScenario)game.ActiveScenario!).Targets));
            Assert.That(plan.Choice("fru.fall", 7), Is.EqualTo("1"));
            var living = game.World.Party.ActiveMembers().ToArray();
            Assert.That(FruTargets.Ordered(game.World, "fru.fall", living, 4)[0], Is.SameAs(game.World.Party.Get(PartyRole.CasterDps)));
            Assert.That(FruTargets.Eligible(plan, "fru.ray", living, living[0]), Is.SameAs(game.World.Party.Get(PartyRole.ShieldHealer)));
            var left = living.Where(p => p != game.World.Party.Get(PartyRole.PhysRangedDps)).ToArray();
            Assert.That(FruTargets.Eligible(plan, "fru.akh1", left, left[0]), Is.AnyOf(left));
            pins[0].seat = 7;
        }
    }
}
