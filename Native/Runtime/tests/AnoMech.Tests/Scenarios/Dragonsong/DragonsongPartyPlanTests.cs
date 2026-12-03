using System;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Tests;

// The party's fixed P2-P7 cooldown plan (DragonsongFight.PartyPlan, Sources/DSR/DSR-PARTY-PLAN.md): an owned action
// is used only inside a planned slot and held at every other time.
public class DragonsongPartyPlanTests
{
    private const uint BattleLitany = 3557, LanceCharge = 85, ChainStratagem = 7436, BattleVoice = 118, TrueThrust = 75;

    [Test]
    public void LiveFinalDeadlineSurvivesAnImportedKillTailWithoutInventingEarlierPhaseDowntime()
    {
        Assert.That(DragonsongFight.OutputWindowRemaining(0, true, 4.5f), Is.EqualTo(4.5f));
        Assert.That(DragonsongFight.OutputWindowRemaining(0, true, null), Is.EqualTo(float.MaxValue));
        Assert.That(DragonsongFight.OutputWindowRemaining(0, false, 4.5f), Is.Zero);
        Assert.That(DragonsongFight.OutputWindowRemaining(2, true, 4.5f), Is.EqualTo(2));
        Assert.That(DragonsongFight.OutputWindowRemaining(float.MaxValue, true, 4.5f), Is.EqualTo(4.5f));
    }

    [Test]
    public void AReadyCooldownCanRecoverAMissedSlotWithoutDisplacingTheNextOne()
    {
        Assert.That(DragonsongFight.PartyPlanHold("P2", 24, "ShieldHealer", 28, ChainStratagem), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 24, "ShieldHealer", 28, ChainStratagem, 120), Is.False);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 33, "ShieldHealer", 28, ChainStratagem, 120), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 170, "ShieldHealer", 28, ChainStratagem, 120), Is.True,
            "Unknown next-phase cooldown demand must not be invented.");
        Assert.That(DragonsongFight.PartyPlanHold("P1", 24, "ShieldHealer", 28, ChainStratagem, 120), Is.Null);
    }

    [Test]
    public void ASlotOpensOneSecondEarlyAndClosesTenSecondsLate()
    {
        // The player's P2 Battle Litany is planned at 13.5: the reference opener's first uptime window compressed into the
        // time we have (engage at log 8.9, Thordan leaves at 32.2 as in the kills).
        Assert.That(DragonsongFight.PartyPlanHold("P2", 12.6f, "Player", 22, BattleLitany), Is.False);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 23.4f, "Player", 22, BattleLitany), Is.False);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 12.4f, "Player", 22, BattleLitany), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 23.6f, "Player", 22, BattleLitany), Is.True);
        // Another phase's slot at the same log time does not count, and no clock yet holds.
        Assert.That(DragonsongFight.PartyPlanHold("P3", 14.8f, "Player", 22, BattleLitany), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P2", null, "Player", 22, BattleLitany), Is.True);
    }

    // Dragonfire Dive and Stardiver may be used anywhere in their raid-buff burst (Lance Charge slot to +19 s), not only around
    // the one reference press: P2's third burst opens at 158.6 and a Stardiver planned at 170.4 is free from 158.6.
    [Test]
    public void ABurstBoundSkillsSlotIsItsWholeBurst()
    {
        var third = DragonsongFight.PartyPlanSeats["Player"].Slots.Single(s => s.Phase == "P2" && s.Action == 16480 && s.At > 150f);
        Assert.That(third.OpensAt, Is.LessThan(third.At - 5f));
        Assert.That(third.ClosesAt, Is.GreaterThan(third.At + 5f));
        Assert.That(DragonsongFight.PartyPlanHold("P2", third.OpensAt + .1f, "Player", 22, 16480), Is.False);
        Assert.That(DragonsongFight.PartyPlanHold("P2", third.OpensAt - .5f, "Player", 22, 16480), Is.True);
        Assert.That(DragonsongFight.PartyPlanHold("P2", third.ClosesAt + .5f, "Player", 22, 16480), Is.True);
        // A slot without an explicit window keeps the default one around its time.
        var litany = DragonsongFight.PartyPlanSeats["Player"].Slots.First(s => s.Phase == "P2" && s.Action == BattleLitany);
        Assert.That(litany.OpensAt, Is.EqualTo(litany.At - DragonsongFight.PartyPlanEarly));
    }

    [Test]
    public void ThePlanOwnsOnlyItsActionsJobsAndPhases()
    {
        Assert.That(DragonsongFight.PartyPlanHold("P2", 50f, "Player", 22, TrueThrust), Is.Null);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 50f, "Player", 30, BattleLitany), Is.Null);
        Assert.That(DragonsongFight.PartyPlanHold("P1", 50f, "Player", 22, BattleLitany), Is.Null);
        Assert.That(DragonsongFight.PartyPlanHold("P1.5", 50f, "Player", 22, BattleLitany), Is.Null);
        Assert.That(DragonsongFight.PartyPlanHold("P2", 50f, "MeleeDpsB", 22, BattleLitany), Is.Null);
    }

    // Two Battle Litanies do not stack: the bot Dragoon's sit on the odd minutes, at least 50 s from the player's.
    [Test]
    public void TheTwoDragoonsLitaniesNeverOverlap()
    {
        var player = DragonsongFight.PartyPlanSeats["Player"].Slots.Where(s => s.Action == BattleLitany).ToArray();
        var bot = DragonsongFight.PartyPlanSeats["MeleeDpsA"].Slots.Where(s => s.Action == BattleLitany).ToArray();
        Assert.That(player, Is.Not.Empty);
        Assert.That(bot, Is.Not.Empty);
        foreach (var b in bot)
            Assert.That(player.Where(p => p.Phase == b.Phase).All(p => Math.Abs(p.At - b.At) >= 50f), $"{b.Phase} {b.At}");
    }

    // Every Chain Stratagem has the Bard's Battle Voice and the player's Battle Litany within 6 s of it.
    [Test]
    public void TheRaidBuffsGoTogether()
    {
        var seats = DragonsongFight.PartyPlanSeats;
        var chains = seats["ShieldHealer"].Slots.Where(s => s.Action == ChainStratagem).ToArray();
        Assert.That(chains, Is.Not.Empty);
        foreach (var c in chains)
        {
            bool Near(string seat, uint action) => seats[seat].Slots.Any(s => s.Action == action && s.Phase == c.Phase && Math.Abs(s.At - c.At) <= 6f);
            Assert.That(Near("PhysRangedDps", BattleVoice), $"Battle Voice near {c.Phase} {c.At}");
            Assert.That(Near("Player", BattleLitany), $"Battle Litany near {c.Phase} {c.At}");
        }
    }

    [Test]
    public void BurstWindowStateUsesTheCurrentPlanRaidBuffAnchors()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP7Scenario());
        using var _ = game;
        DragonsongTankingTests.RunTo(fake, game, combat, .2f);
        var fight = DragonsongFight.Of(game.World)!;
        var state = fight.BurstWindowState(game.World);
        Assert.That(state.UntilNext, Is.EqualTo(2.3f).Within(.15f), "P7's first planned Battle Litany anchor is 2.5s.");
        Assert.That(state.UntilNext, Is.Not.EqualTo(31.0f).Within(.5f), "The retired hand-written P7 window must not drive reservations.");
    }

    // Each planned action's slots in one phase are at least its recast apart: 60 s or more, except the 30 s ones
    // (the Dragoons' High Jump and Stardiver, the Warrior's Upheaval) and the 40 s one (the White Mage's Assize).
    [Test]
    public void AnActionsSlotsInAPhaseAreARecastApart()
    {
        foreach (var (seat, plan) in DragonsongFight.PartyPlanSeats)
        foreach (var group in plan.Slots.GroupBy(s => (s.Phase, s.Action)))
        {
            var at = group.Select(s => s.At).Order().ToArray();
            var recast = group.Key.Action is 16478u or 16480u or 7387u ? 29f : group.Key.Action is 3571u ? 39f : 59f;
            for (var i = 1; i < at.Length; i++) Assert.That(at[i] - at[i - 1], Is.GreaterThanOrEqualTo(recast), $"{seat} {group.Key}");
            Assert.That(plan.Actions, Does.Contain(group.Key.Action));
        }
    }

    // P2's reference downtime (Strength of the Ward 32.1-64.1 s, Sanctity/Meteors 100.3-152.3 s): the forecast counts
    // down to a window, is 0 inside one, and is unbounded without a clock, a known phase or a window left.
    [Test]
    public void TheDowntimeForecastFollowsTheReferenceWindows()
    {
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P2", 20f), Is.EqualTo(12.1f).Within(.01f));
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P2", 40f), Is.Zero);
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P2", 70f), Is.EqualTo(30.3f).Within(.01f));
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P2", 120f), Is.Zero);
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P4", 30f), Is.EqualTo(float.MaxValue));
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P2", null), Is.EqualTo(float.MaxValue));
        Assert.That(DragonsongFight.PartyPlanDowntimeAt("P1", 10f), Is.EqualTo(float.MaxValue));
        foreach (var (phase, windows) in DragonsongFight.PartyPlanDowntime)
        for (var i = 0; i < windows.Length; i++)
        {
            Assert.That(windows[i].To, Is.GreaterThan(windows[i].From), phase);
            if (i > 0) Assert.That(windows[i].From, Is.GreaterThanOrEqualTo(windows[i - 1].To), phase);
        }
    }

    // The player's P2 slots open one second before each planned time: a declined bot is next asked then.
    [Test]
    public void TheNextSlotOpenCountsDownToTheSeatsNextSlot()
    {
        var slots = DragonsongFight.PartyPlanSeats["Player"].Slots.Where(s => s.Phase == "P2").Select(s => s.OpensAt).Order().ToArray();
        // The first opening after a probe time, whatever the plan's spacing (an opening at or before it is already open).
        var first = slots.First(s => s > 0f);
        Assert.That(DragonsongFight.PartyPlanNextOpenAt("P2", 0f, "Player"), Is.EqualTo(first).Within(.01f));
        var after = slots.First(s => s > first + .1f);
        Assert.That(DragonsongFight.PartyPlanNextOpenAt("P2", first + .05f, "Player"), Is.EqualTo(after - first - .05f).Within(.01f));
        Assert.That(DragonsongFight.PartyPlanNextOpenAt("P2", 1000f, "Player"), Is.EqualTo(float.MaxValue));
        Assert.That(DragonsongFight.PartyPlanNextOpenAt("P2", null, "Player"), Is.EqualTo(float.MaxValue));
        Assert.That(DragonsongFight.PartyPlanNextOpenAt("P1", 0f, "Player"), Is.EqualTo(float.MaxValue));
    }

    // In the game: P5's bot Dragoon has Lance Charge and Battle Litany at 5.6 and Lance Charge again at 66.1.
    [Test]
    public void TheBotDragoonFollowsItsPlanOnThePhaseClock()
    {
        var (fake, game, combat) = DragonsongTankingTests.Start(new DragonsongP5WrathOfTheHeavensScenario(), player: PartyRole.RegenHealer);
        using var _ = game;
        void RunToLog(float log)
        {
            while (DragonsongFight.Of(game.World)?.LogTime(game.World) is not { } now || now < log)
                DragonsongTankingTests.RunTo(fake, game, combat, game.Events.Elapsed + 0.1f);
        }
        RunToLog(25f);
        var dragoon = game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(b => b.ClassJob == 22);
        Assert.That(dragoon.Role, Is.EqualTo(PartyRole.MeleeDpsA));
        var fight = DragonsongFight.Of(game.World)!;
        Assert.That(fight.PartyPlanHolds(game.World, dragoon, 22, LanceCharge), Is.True);
        Assert.That(fight.PartyPlanHolds(game.World, dragoon, 22, BattleLitany), Is.True);
        Assert.That(fight.PartyPlanHolds(game.World, dragoon, 22, TrueThrust), Is.Null);
        RunToLog(66.5f);
        Assert.That(fight.PartyPlanHolds(game.World, dragoon, 22, LanceCharge), Is.False);
        Assert.That(fight.PartyPlanHolds(game.World, dragoon, 22, BattleLitany), Is.True);
    }
}
