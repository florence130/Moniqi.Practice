using System.Numerics;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.ActionLab;
using Arena = AnoMech.Tests.ActionLabTests.Arena;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ActionLabAdventureTests
{
    private static LabAdventure Open(Arena a, LabBlessing blessing)
    {
        var enter = a.Execute("enter", ActionLabDuty.Rogue);
        Assert.That(enter.Succeeded, Is.True, enter.Message);
        var start = a.Execute("start", ActionLabDuty.Rogue);
        Assert.That(start.Succeeded, Is.True, start.Message);
        var run = a.Run;
        Assert.That(run.State, Is.EqualTo(LabState.Choosing));
        Assert.That(run.Adventure!.Openings.Select(o => o.Blessing), Is.EquivalentTo(Enum.GetValues<LabBlessing>()));
        Assert.That(run.Adventure.Openings, Has.Length.EqualTo(7));
        Assert.That(run.Slot(0).Enabled, Is.False);
        Assert.That(run.OfferAction(run.Slot(0).Action), Is.False);
        float before = run.Now;
        a.Frames(16);
        Assert.That(run.Now, Is.EqualTo(before));
        Assert.That(run.ChooseOpening(blessing), Is.True);
        Assert.That(run.ChooseOpening(LabBlessing.Fate), Is.False);
        Assert.That(run.Ready, Is.True);
        Assert.That(run.Upgrade(ActionBoon.Haste), Is.False);
        return run.Adventure;
    }

    private static void Win(Arena a)
    {
        foreach (var enemy in a.Run.DamageTargets)
            if (!enemy.Dead) enemy.ApplyDamage(enemy.Health, 29486, source: a.Player);
        a.Until(() => a.Run.State is LabState.Reward or LabState.Won);
    }

    private static void Advance(Arena a)
    {
        Assert.That(a.Run.ChooseReward(LabChoice.Continue), Is.True, a.Run.Note);
        Assert.That(a.Run.ChooseReward(LabChoice.Continue), Is.False);
        a.Until(() => a.Run.Ready);
    }

    private static void UseSlot(Arena a, int slot, uint id)
    {
        var run = a.Run;
        a.WaitFor(run.Book.Cell(slot));
        Assert.That(run.Slot(slot).Action, Is.EqualTo(id));
        Assert.That(run.Slot(slot).Icon, Is.EqualTo(Natives.Data.Action(id)!.Icon));
        var packets = a.Fake.BattleCharas.ActionEffects;
        int before = packets.Count;
        Assert.That(run.OfferAction(id), Is.True);
        a.Until(() => packets.Skip(before).Any(p => p.Effect.ActionId == id));
        Assert.That(packets.Skip(before).Count(p => p.Effect.ActionId == id), Is.EqualTo(1));
    }

    [TestCase(22, 6, 29499u)]
    [TestCase(22, 4, 29495u)]
    [TestCase(22, 1, 29491u)]
    [TestCase(32, 6, 29097u)]
    [TestCase(23, 2, 41464u)]
    public void OpeningBurstLeavesTimeToReact(byte job, int cell, uint action)
    {
        long normal = 0;
        foreach (bool counter in new[] { false, true })
        {
            using var a = new Arena(job);
            Open(a, LabBlessing.Veteran);
            var run = a.Run;
            var targets = run.DamageTargets.ToArray();
            uint initial = targets[0].MaxHealth;
            if (action == 29499)
            {
                a.Player.SetPosition(new Placement(new(0, 0, -3), 0));
                UseSlot(a, cell, 29497);
            }
            if (action == 29495) a.Player.SetPosition(new Placement(new(0, 0, 15), MathF.PI));
            if (counter) run.Kit.RewardDefense(run.Now);
            UseSlot(a, cell, action);
            Assert.That(run.State, Is.EqualTo(LabState.Fighting), $"Burst ended the encounter after {run.ActionDamage} damage.");
            var removed = targets.Select(e => initial - e.Health).ToArray();
            TestContext.Out.WriteLine($"{action} counter={counter} damage={string.Join('/', removed)} HP={initial}");
            Assert.That(removed.Max(), Is.Positive);
            Assert.That(removed.Max(), Is.LessThan(initial * .6f));
            if (action != 41464) Assert.That(removed.Min(), Is.Positive);
            Assert.That(run.ActionDamage, Is.EqualTo(removed.Sum(x => (long)x)));
            if (counter)
                Assert.That((double)run.ActionDamage / normal, Is.InRange(1.33, 1.36), "The counter applies once per release.");
            else normal = run.ActionDamage;
            Assert.That(run.Counters, Is.EqualTo(counter ? 1 : 0));
            Assert.That(a.Fake.BattleCharas.DirectDamageText, Is.Empty);
        }
    }

    [Test]
    public void FullyStackedEdgeAndCounterStillLeaveBothKnightsAlive()
    {
        using var a = new Arena();
        Open(a, LabBlessing.Edge);
        UseSlot(a, 9, ActionLoadout.DoubleEdge);
        a.Frames(902);
        Assert.That(a.Player.FindStatus(1653, a.Player.GameObjectId)!.Stacks, Is.EqualTo(16));
        a.Player.SetPosition(new Placement(new(0, 0, -3), 0));
        var run = a.Run;
        run.SelectedTarget = run.DamageTargets[1].GameObjectId.Id;
        UseSlot(a, 6, 29497);
        run.Kit.RewardDefense(run.Now);
        UseSlot(a, 6, 29499);
        Assert.That(run.State, Is.EqualTo(LabState.Fighting));
        Assert.That(run.DamageTargets.All(t => t.Health > 0 && t.Health < t.MaxHealth), Is.True);
        Assert.That(run.DamageTargets[1].Health, Is.LessThan(run.DamageTargets[0].Health));
        TestContext.Out.WriteLine($"Full Edge counter, HP left {string.Join('/', run.DamageTargets.Select(t => t.Health))}.");
    }

    [TestCase(22, 4, 29495u, (ushort)3178)]
    [TestCase(32, 2, 29091u, (ushort)3034)]
    [TestCase(23, 0, 29392u, (ushort)3137)]
    public void VeteranUsesTheJobButtonAndRearmsAfterVictory(byte job, int cell, uint action, ushort status)
    {
        using var a = new Arena(job);
        var run = Open(a, LabBlessing.Veteran);
        Assert.That(a.Run.Slot(9).Action, Is.Zero);
        Assert.That(a.Player.FindStatus(status, a.Player.GameObjectId), Is.Not.Null);
        var hp = a.Player.Health;
        UseSlot(a, cell, action);
        Assert.That(a.Player.FindStatus(status, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Player.Health, Is.EqualTo(hp));
        Assert.That(a.Run.ActionDamage, Is.Positive);
        Win(a);
        Assert.That(a.Run.ChooseReward(LabChoice.Pick, run.Offers[0]), Is.True);
        Advance(a);
        Assert.That(a.Player.FindStatus(status, a.Player.GameObjectId), Is.Not.Null);
        Assert.That(a.Run.Slot(cell).Action, Is.EqualTo(action));
        Assert.That(a.Player.FindStatus(run.Owned[0].Status, a.Player.GameObjectId), Is.Not.Null);
        Assert.That(a.Execute("reset").Succeeded, Is.True);
        Assert.That(a.Player.FindStatus(status, a.Player.GameObjectId), Is.Null);
    }

    [Test]
    public void BloodbathUsesConfirmedDamageAndKeepsItsClockAcrossTheMenu()
    {
        using var a = new Arena();
        var run = Open(a, LabBlessing.Blood);
        var old = a.Run;
        a.Fake.BattleCharas.Player.Health -= 50000;
        UseSlot(a, 9, ActionLoadout.Bloodbath);
        Assert.That(a.Run.Slot(9).Total, Is.EqualTo(60));
        Assert.That(a.Run.Slot(0).Enabled, Is.True);
        UseSlot(a, 0, 29486);
        Assert.That(a.Run.Drained, Is.EqualTo(a.Run.ActionDamage / 4));
        Assert.That(a.Run.Drained, Is.Positive);
        Win(a);
        var hp = a.Player.Health;
        var left = old.Slot(9).Remaining;
        var status = a.Player.FindStatus(1677, a.Player.GameObjectId)!;
        float time = status.RemainingTime;
        a.Frames(1200);
        Assert.That(old.Slot(9).Remaining, Is.EqualTo(left));
        Assert.That(status.RemainingTime, Is.EqualTo(time));
        Assert.That(old.Kit.Queued, Is.Null);
        Assert.That(old.ChooseReward(LabChoice.Pick, run.Offers[0]), Is.True);
        a.Fake.BattleCharas.PacketSpawnFrames = (5, 5);
        Advance(a);
        Assert.That(a.Player.Health, Is.EqualTo(hp));
        Assert.That(old.Slot(9).Remaining, Is.InRange(left - 1, left));
        Assert.That(a.Player.FindStatus(1677, a.Player.GameObjectId), Is.SameAs(status));
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(old.Adventure, Is.Null);
        Assert.That(status.IsActive, Is.False);
        Assert.That(a.Run.State, Is.EqualTo(LabState.Choosing));
        Assert.That(a.Run.Adventure!.Owned, Is.Empty);
        Assert.That(a.Run.Slot(9).Action, Is.Zero);
        Assert.That(a.Execute("leave").Succeeded, Is.True);
        Assert.That(a.Game.Zone, Is.Null);
    }

    [TestCase(0, 1)]
    [TestCase(1, 2)]
    public void KickStopsAtTheChosenTargetAndHitsAlongThePath(int selected, int count)
    {
        using var a = new Arena();
        Open(a, LabBlessing.Gale);
        var run = a.Run;
        var target = run.DamageTargets[selected];
        run.SelectedTarget = target.GameObjectId.Id;
        UseSlot(a, 9, ActionLoadout.Kick);
        Assert.That(run.Slot(9).Total, Is.EqualTo(30));
        Assert.That(run.Slot(0).Enabled, Is.True);
        Assert.That(a.Player.FindStatus(4237, a.Player.GameObjectId)!.Stacks, Is.EqualTo(1));
        Assert.That(a.Fake.BattleCharas.ActionEffects.Last(p => p.Effect.ActionId == ActionLoadout.Kick).Effect.AnimationTarget,
            Is.EqualTo(target.GameObjectId));
        Assert.That(run.DamageTargets.Count(e => e.Health < e.MaxHealth), Is.EqualTo(count));
        Assert.That(a.Player.IsForcedMoving, Is.True);
        a.Until(() => !a.Player.IsForcedMoving);
        Assert.That(Vector3.Distance(target.Position, a.Player.Position), Is.LessThanOrEqualTo(target.HitboxRadius + a.Player.HitboxRadius + .1f));
        Assert.That(a.Fake.BattleCharas.DirectDamageText, Is.Empty);
    }

    [Test]
    public void DoubleEdgeTicksSixteenTimesAndCannotDamageTheNextRun()
    {
        using var a = new Arena(32);
        Open(a, LabBlessing.Edge);
        var hp = a.Player.Health;
        UseSlot(a, 9, ActionLoadout.DoubleEdge);
        Assert.That(a.Run.Slot(9).Total, Is.EqualTo(90));
        Assert.That(a.Player.FindStatus(1653, a.Player.GameObjectId)!.Stacks, Is.EqualTo(1));
        a.Frames(61);
        Assert.That(a.Player.Health, Is.EqualTo(hp - 360));
        Assert.That(a.Player.FindStatus(1653, a.Player.GameObjectId)!.Stacks, Is.EqualTo(2));
        a.Frames(900);
        Assert.That(a.Player.Health, Is.EqualTo(hp - 360 * 136));
        Assert.That(a.Player.FindStatus(1653, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(a.Run.ChooseOpening(LabBlessing.Edge), Is.True);
        UseSlot(a, 9, ActionLoadout.DoubleEdge);
        a.Fake.BattleCharas.Player.Health = 300;
        a.Until(() => a.Run.State == LabState.Lost);
        Assert.That(a.Player.FindStatus(1653, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(a.Run.ChooseOpening(LabBlessing.Fate), Is.True);
        a.Frames(100);
        Assert.That(a.Player.Health, Is.EqualTo(a.Player.MaxHealth));
    }

    [Test]
    public void FourFightsCanBeWonUsingOnlyAimedAttacksAndDodges()
    {
        using var a = new Arena();
        var adventure = Open(a, LabBlessing.Fishing);
        long total = 0;
        for (int room = 1; room <= LabAdventure.Rounds; room++)
        {
            float start = a.Run.Now;
            var announced = adventure.Upcoming;
            Assert.That(a.Run.DamageTargets.Select(e => e.MaxHealth), Is.EqualTo(announced.Enemies.Select(e => e.Health)));
            total += a.Run.DamageTargets.Sum(e => (long)e.MaxHealth);
            ActionLabTests.FightWithAimedAttacks(a);
            TestContext.Out.WriteLine($"Battle {room} ended at {a.Run.Now:F1}s, {a.Player.Health} HP, {a.Run.ActionDamage} damage.");
            Assert.That(a.Run.Now - start, Is.GreaterThan(8f));
            Assert.That(a.Run.ActionDamage, Is.EqualTo(total), $"Battle {room} ended in {a.Run.State}");
            if (room == LabAdventure.Rounds) break;
            Assert.That(a.Run.ChooseReward(LabChoice.Pick, adventure.Offers[0]), Is.True);
            if (room == 1) Assert.That(a.Run.ChooseReward(LabChoice.Defer), Is.True);
            Advance(a);
        }
        Assert.That(a.Run.State, Is.EqualTo(LabState.Won));
        Assert.That(a.Run.UsedInvincibility, Is.False);
        Assert.That(adventure.Owned, Has.Count.EqualTo(4));
        Assert.That(a.Meter.Finished, Is.True);
        Assert.That(a.Game.CaptureLastRun()!.rows.Single(row => row.player).damage, Is.EqualTo(total));
    }

    [Test]
    public void RabbitRunsFourRoomsWithoutDuplicateGrantsOrLeakedButtons()
    {
        using var a = new Arena();
        var run = Open(a, LabBlessing.Rabbit);
        for (int room = 1; room <= 3; ++room)
        {
            Win(a);
            Assert.That(run.Round, Is.EqualTo(room));
            Assert.That(a.Run.HoldCombatClock, Is.True);
            Assert.That(a.Run.ProjectHotbar, Is.True);
            Assert.That(a.Run.Slot(0).Enabled, Is.False);
            Assert.That(a.Run.ChooseReward(LabChoice.Continue), Is.False);
            Assert.That(run.Victory(), Is.False);
            Assert.That(run.Tokens, Is.EqualTo(room * 11 - (room == 3 ? 20 : 0)));
            var original = run.Offers[0];
            Assert.That(a.Run.ChooseReward(LabChoice.Pick, original), Is.True);
            if (room <= 2)
            {
                Assert.That(a.Run.ChooseReward(LabChoice.Reveal), Is.True);
                var other = run.Alternative;
                Assert.That(other, Is.Not.EqualTo(original));
                Assert.That(a.Run.ChooseReward(LabChoice.Reveal), Is.False);
                Assert.That(run.Reveals, Is.EqualTo(2 - room));
                Assert.That(a.Run.ChooseReward(room == 1 ? LabChoice.Keep : LabChoice.Replace), Is.True);
                Assert.That(run.Owned.Last(), Is.EqualTo(room == 1 ? original : other));
            }
            if (room == 2)
            {
                Assert.That(run.CanBuy, Is.True);
                Assert.That(a.Run.ChooseReward(LabChoice.Pick, run.Offers[0]), Is.True);
                Assert.That(run.Tokens, Is.EqualTo(2));
            }
            Assert.That(a.Run.ChooseReward(LabChoice.Pick, original), Is.False);
            Advance(a);
            Assert.That(run.Owned, Is.Unique);
            foreach (var relic in run.Owned) Assert.That(a.Player.FindStatus(relic.Status, a.Player.GameObjectId), Is.Not.Null, relic.Name);
        }
        Win(a);
        Assert.That(a.Run.State, Is.EqualTo(LabState.Won));
        Assert.That(a.Run.ProjectHotbar, Is.False);
        Assert.That(run.Owned.Count, Is.EqualTo(4));
        Assert.That(run.Round, Is.EqualTo(4));
        foreach (var relic in run.Owned) Assert.That(a.Player.FindStatus(relic.Status, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Meter.Finished, Is.True);
    }

    [Test]
    public void FateAndFishingAllowNormalRewardsAndResolveOnlyOnce()
    {
        foreach (var blessing in new[] { LabBlessing.Fate, LabBlessing.Fishing })
        foreach (bool special in new[] { true, false })
        {
            var run = new LabAdventure(new Rng(331), 23);
            Assert.That(run.Choose(blessing), Is.True);
            Assert.That(run.Victory(), Is.True);
            var shown = run.Offers.ToArray();
            Assert.That(run.Decide(LabChoice.Refresh), Is.True);
            Assert.That(run.Offers.Intersect(shown), Is.Empty);
            Assert.That(run.Tokens, Is.EqualTo(7));
            var chosen = run.Offers[0];
            if (special && blessing == LabBlessing.Fate)
            {
                var preview = run.Preview;
                Assert.That(run.Owned, Is.Empty);
                Assert.That(run.Decide(LabChoice.Fate), Is.True);
                Assert.That(run.Owned, Has.Count.EqualTo(2));
                Assert.That(run.Owned[0], Is.EqualTo(preview));
            }
            else
            {
                Assert.That(run.Decide(LabChoice.Pick, chosen), Is.True);
                if (blessing == LabBlessing.Fishing)
                    Assert.That(run.Decide(special ? LabChoice.Defer : LabChoice.Keep), Is.True);
                Assert.That(run.Owned.Count, Is.EqualTo(special ? 0 : 1));
            }
            Assert.That(run.Decide(LabChoice.Fate), Is.False);
            Assert.That(run.Decide(LabChoice.Defer), Is.False);
            Assert.That(run.Decide(LabChoice.Continue), Is.True);
            Assert.That(run.Victory(), Is.True);
            if (special && blessing == LabBlessing.Fishing)
            {
                Assert.That(run.Gained, Contains.Item(chosen));
                Assert.That(run.Gained, Has.Count.EqualTo(2));
                Assert.That(run.Gained.All(r => r.Family == chosen.Family), Is.True);
            }
            Assert.That(run.Offers.Intersect(run.Owned), Is.Empty);
            Assert.That(run.Decide(LabChoice.Pick, run.Offers[0]), Is.True);
            Assert.That(run.Owned, Is.Unique);
            Assert.That(run.Owned.Count, Is.EqualTo(special ? 3 : 2));
        }
    }
}
