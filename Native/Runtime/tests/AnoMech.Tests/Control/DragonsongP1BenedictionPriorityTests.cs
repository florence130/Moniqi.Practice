using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private void StartP1BenedictionPair(string main, string off)
    {
        StartP1Source("WHM", PartyRole.RegenHealer);
        var roster = new LocalPartyProvider { RoleOverride = PartyRole.MeleeDpsA }.Roster(22).ToArray();
        static BotSlot Tank(string job) => new(AllJobPartyPresets.All.Single(p =>
            p.Member.ClassJob == CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId).Member);
        roster[(int)PartyRole.MainTank] = Tank(main);
        roster[(int)PartyRole.OffTank] = Tank(off);
        game.World.SeatParty(roster);
        fake.Frame(.05f, game.Tick);
        Assert.That(game.World.Party.Get(PartyRole.RegenHealer), Is.SameAs(source));
        foreach (var member in game.World.Party.AllMembers())
        {
            member.SetPosition(Vector3.Zero);
            if (member is SimPartyNpc bot) bot.AiEnabled = ReferenceEquals(bot, source);
        }
        bridge.SetFriendlyParty(game.World.Party.AllMembers().Select(m => { owned.TryBind(m, out var token); return token!; }).ToArray());
    }

    [TestCase("WAR", "GNB", PartyRole.OffTank, 1u, 69.81f)]
    [TestCase("WAR", "PLD", PartyRole.MainTank, 1u, 69.81f)]
    [TestCase("DRK", "GNB", PartyRole.OffTank, 1u, 73.1f)]
    [TestCase("WAR", "GNB", PartyRole.OffTank, 18000u, 70.1f)]
    public void P1BenedictionPriorityReleasesPlannedHealOnTheActualTank(string main, string off, PartyRole seat, uint hp, float at)
    {
        StartP1BenedictionPair(main, off);
        SetP6Clock(at);
        Assert.That(DragonsongFight.P1ExecutionTank(game.World), Is.EqualTo(seat));
        var tank = game.World.Party.Get(seat)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = hp;
        var entry = P6Fight.PlannedP1Support(game.World, source, out _).Single(e => e.Step.Key == "p1-ref-benediction");
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(140u));
        Assert.That(support!.Target, Is.SameAs(tank));
        Assert.That(entry.State, Is.EqualTo(DragonsongFight.P1SupportState.Pending));
        Assert.That(BeginP6Support(support) && ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(1.5);
        Assert.That(tank.Health, Is.EqualTo(tank.MaxHealth));
        Assert.That(bridge.Actions(140).Any(a => a.Ready), Is.False);
        Assert.That(bridge.Actions(3570).Any(a => a.Ready), Is.True);
    }

    [TestCase("WAR", "GNB", PartyRole.MainTank, 70f)]
    [TestCase("WAR", "PLD", PartyRole.OffTank, 70f)]
    [TestCase("DRK", "GNB", PartyRole.MainTank, 73f)]
    [TestCase("WAR", "PLD", PartyRole.MainTank, 11f)]
    [TestCase("WAR", "PLD", PartyRole.MainTank, 31f)]
    [TestCase("WAR", "GNB", PartyRole.OffTank, 69.7f)]
    [TestCase("WAR", "PLD", PartyRole.MainTank, 75.6f)]
    public void P1BenedictionPriorityNeverDelaysUnprotectedOffPlanEmergencies(string main, string off, PartyRole seat, float at)
    {
        StartP1BenedictionPair(main, off);
        SetP6Clock(at);
        var tank = game.World.Party.Get(seat)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 1;
        Assert.That(bridge.Actions(140).Any(a => a.Ready), Is.True);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(3570u));
        Assert.That(support!.Target, Is.SameAs(tank));
    }

    [TestCase("WAR", "GNB", PartyRole.OffTank)]
    [TestCase("WAR", "PLD", PartyRole.MainTank)]
    public void P1BenedictionPriorityFallsBackOnActualCooldown(string main, string off, PartyRole seat)
    {
        StartP1BenedictionPair(main, off);
        Assert.That(bridge.Press("BENEDICTION", "earlier-heal", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("earlier-heal"), Is.True);
        AdvanceP6Pet(2);
        Assert.That(bridge.Actions(140).Any(a => a.Ready), Is.False);
        SetP6Clock(70f);
        var tank = game.World.Party.Get(seat)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 1;
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(3570u));
        Assert.That(support!.Target, Is.SameAs(tank));
    }

    [Test]
    public void P1BenedictionPriorityDoesNotWaitForAnAlreadySkippedSlot()
    {
        StartP1BenedictionPair("WAR", "PLD");
        SetP6Clock(75.43f);
        var entry = P6Fight.PlannedP1Support(game.World, source, out var now).Single(e => e.Action == 140);
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, entry, now, out var reason),
            Is.EqualTo(DragonsongFight.P1SupportReadiness.Skip));
        P6Fight.SkipP1Support(entry, reason);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 1;
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(3570u));
        Assert.That(support!.Target, Is.SameAs(tank));
    }

    [TestCase(2f, false)]
    [TestCase(.05f, true)]
    public void P1BenedictionPriorityOnlyWaitsIfProtectionLastsUntilOpening(float duration, bool rescueNow)
    {
        StartP1BenedictionPair("WAR", "GNB");
        SetP6Clock(69.7f);
        var tank = game.World.Party.Get(PartyRole.OffTank)!;
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health = 1;
        tank.AddStatus(1836, duration, sourceObject: tank.GameObjectId);
        object?[] args = [source, bridge, null];
        Assert.That(typeof(ClientCombatRuntime).GetMethod("TryRecoverP1KnightTank", Private)!.Invoke(runtime, args), Is.EqualTo(rescueNow));
        if (rescueNow) return;
        SetP6Clock(69.81f);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(140u));
        Assert.That(support!.Target, Is.SameAs(tank));
    }
}
