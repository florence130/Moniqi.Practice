using System.Globalization;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class FruPandoraAutoTests
{
    private sealed class Pull : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new();
        internal readonly SimEnemy Boss;
        private readonly float combatStart;
        internal SimCharacter Tank(PartyRole seat) => Game.World.Party.Get(seat)!;

        internal Pull(bool protect = false, byte playerJob = 35)
        {
            Fake.BattleCharas.Player.ClassJob = playerJob;
            Fake.Timeline.Clock = () => Game.Events.Elapsed - combatStart;
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Game.GodMode = protect;
            Game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
            Game.StartScenario(scenario.CreateRun(1079));
            Fake.Frame(.04f, Game.Tick);
            foreach (var bot in Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
            combatStart = FruTestPull.FinishCountdown(Fake, Game, scenario);
            Until(.08f);
            Boss = scenario.DamageTargets.Single();
        }

        internal void Until(float time)
        {
            for (int i = 0; Game.Events.Elapsed - combatStart < time && i < Math.Ceiling(time / .04) + 2; i++)
                Fake.Frame(.04f, Game.Tick);
            Assert.That(Game.Events.Elapsed - combatStart, Is.GreaterThanOrEqualTo(time));
        }

        public void Dispose() => Game.Dispose();
    }

    [TestCase(false, (byte)30, 4243u)]
    [TestCase(true, (byte)30, 4243u)]
    [TestCase(false, (byte)34, 7861u)]
    [TestCase(true, (byte)34, 7861u)]
    [TestCase(false, (byte)22, 4242u)]
    [TestCase(false, (byte)41, 34866u)]
    public void PlayerMeleeLimitBreakRequiresACompletedCastOnTheOriginalPandora(bool interrupted, byte job, uint action)
    {
        using var pull = new Pull(playerJob: job);
        var party = pull.Game.World.Party;
        var player = party.Player!;
        pull.Boss.SetPosition(player.Placement());
        party.LimitBreak.Set(3);
        var handler = new AnoMech.Core.UserActions.LimitBreakHandler();
        const FFXIVClientStructs.FFXIV.Client.Game.ActionType type = FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action;
        handler.OnCastStart(type, action);
        if (interrupted) handler.OnCastInterrupted(type, action);
        var release = new AnoMech.Core.Native.Interfaces.PlayerAction(AnoMech.Core.Native.Interfaces.PlayerActionStep.Resolved,
            type, action, pull.Boss.GameObjectId.Id, SourceSequence: 37);
        var hp = pull.Boss.Health;
        handler.OnAction(release);
        handler.OnAction(release);
        Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(interrupted ? 3 : 0));
        Assert.That(pull.Boss.Health, Is.EqualTo(hp));
        pull.Until(2.8f);
        Assert.That(pull.Boss.Health, Is.EqualTo(interrupted ? hp : hp - 1_090_421u));
    }

    private static uint[] FirstPair(ushort status, bool onBoss, float gain, float loss)
    {
        using var pull = new Pull();
        var decoy = pull.Game.World.SpawnEnemy(pull.Boss.SpawnConfig)!;
        var holder = onBoss ? pull.Boss : decoy;
        var tanks = new[] { pull.Tank(PartyRole.MainTank), pull.Tank(PartyRole.OffTank) };
        pull.Until(gain);
        holder.AddStatus(status, 15f);
        pull.Until(loss);
        holder.RemoveStatus(status);
        var hp = tanks.Select(t => t.Health).ToArray();
        pull.Until(4.8f);
        return tanks.Select((tank, i) => hp[i] - tank.Health).ToArray();
    }

    [Test]
    public void LosingATankBetweenSwingAndHelperStillProducesTwoDistinctHits()
    {
        using var pull = new Pull();
        var deadTank = pull.Tank(PartyRole.OffTank);
        var replacement = pull.Tank(PartyRole.MeleeDpsA);
        pull.Boss.ApplyDamage(5000, 2240, source: replacement);
        pull.Until(3.5f);
        deadTank.ApplyDamage(deadTank.Health, 40115);
        pull.Until(4.8f);
        var hits = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "40115").ToArray();
        Assert.That(hits.Select(r => r["target"]), Is.EquivalentTo(new[] {
            pull.Tank(PartyRole.MainTank).EntityId.ToString("X8"), replacement.EntityId.ToString("X8") }));
    }

    [TestCase((byte)32)]
    [TestCase((byte)19)]
    public void PandorasFirstSwingDamagesThePlayerInEitherTankSeat(byte job)
    {
        using var pull = new Pull(playerJob: job);
        var player = pull.Game.World.Party.Player!;
        pull.Until(3.5f);
        var hp = player.Health;
        pull.Until(4.8f);
        var hits = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "impact" && r["id"] == "40115" &&
            r["target"] == player.EntityId.ToString("X8")).ToArray();
        Assert.That(hits, Has.Length.EqualTo(1));
        Assert.That(player.Health, Is.LessThan(hp));
    }

    [TestCase(false, 300)]
    [TestCase(true, 0)]
    public void SurvivingALethalSwingCreditsOnlyTheRecipientSideMitigation(bool weakenBoss, int units)
    {
        using var pull = new Pull();
        pull.Until(3.50f);
        var tank = pull.Tank(PartyRole.MainTank);
        tank.ApplyDamage(tank.Health - 57_500, 40115);
        tank.AddStatus(1191, 15);
        if (weakenBoss)
        {
            pull.Boss.AddStatus(1193, 15);
            pull.Boss.AddStatus(1195, 15);
        }
        var gauge = pull.Game.World.Party.LimitBreak;
        var before = gauge.CurrentUnits;
        pull.Until(4.8f);
        Assert.That(tank.Health, Is.InRange(1u, 57_499u));
        Assert.That(gauge.CurrentUnits - before, Is.EqualTo(units));
    }

    [TestCase((ushort)860, .90)]
    [TestCase((ushort)1193, .90)]
    [TestCase((ushort)1195, .90)]
    [TestCase((ushort)1203, .95)]
    public void EachHelperSnapshotsPhysicalMitigationFromTheOriginalPandora(ushort status, double through)
    {
        // Both the gain and the loss fall between the visual swing and the HP write.
        var bare = FirstPair(status, false, 3.50f, 4.10f);
        var reduced = FirstPair(status, true, 3.50f, 4.10f);
        for (var tank = 0; tank < 2; tank++)
        {
            Assert.That(bare[tank], Is.InRange(57_955u, 64_057u));
            Assert.That(reduced[tank], Is.EqualTo(bare[tank] * through).Within(1));
        }
    }

    [Test]
    public void MitigationLostBetweenVisualSwingAndHelperReleaseDoesNotReduceEitherHit()
    {
        var bare = FirstPair(1195, false, 2.80f, 3.50f);
        Assert.That(FirstPair(1195, true, 2.80f, 3.50f), Is.EqualTo(bare));
        Assert.That(bare, Is.All.Positive);
    }

    [Test]
    public void OpeningSixSwingsReleaseTwoSeparateTankPacketsAtTheRecordedTimes()
    {
        using var pull = new Pull(protect: true);
        pull.Until(28.8f);
        var rows = pull.Fake.Timeline.Rows.Where(r => r["kind"] == "ability").ToArray();
        var swings = rows.Where(r => r["id"] == "40114").ToArray();
        var strikes = rows.Where(r => r["id"] == "40115").ToArray();
        var tanks = new[] { pull.Tank(PartyRole.MainTank).EntityId, pull.Tank(PartyRole.OffTank).EntityId };
        var expected = new[] { 3.122, 14.397, 17.561, 20.727, 23.891, 27.050 };
        Assert.That(swings, Has.Length.EqualTo(expected.Length));
        Assert.That(strikes, Has.Length.EqualTo(2 * expected.Length));
        for (var i = 0; i < expected.Length; i++)
        {
            var swing = double.Parse(swings[i]["t"], CultureInfo.InvariantCulture);
            Assert.That(swings[i]["actor"], Is.EqualTo(pull.Boss.EntityId.ToString("X8")));
            Assert.That(swing, Is.EqualTo(expected[i]).Within(.10));
            var pair = strikes.Skip(2 * i).Take(2).ToArray();
            Assert.That(pair.Select(r => r["actor"]).Distinct().Count(), Is.EqualTo(2));
            Assert.That(pair.Select(r => r["actor"]), Does.Not.Contain(swings[i]["actor"]));
            Assert.That(pair.Select(r => r["target"]), Is.EquivalentTo(tanks.Select(id => id.ToString("X8"))));
            Assert.That(pair[0]["t"], Is.EqualTo(pair[1]["t"]));
            Assert.That(double.Parse(pair[0]["t"], CultureInfo.InvariantCulture) - swing, Is.EqualTo(.713).Within(.05));
        }
    }
}
