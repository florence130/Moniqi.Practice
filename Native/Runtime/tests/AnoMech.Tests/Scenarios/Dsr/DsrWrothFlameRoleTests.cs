using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrWrothFlameRoleTests
{
    [TestCase(false)] [TestCase(true)]
    public void MandatoryPartnerAssignmentKeepsTheControlledOrPyreticPosition(bool controlled)
    {
        var e = new Rules.DsrEncounter(19) { ProtectedPractice = true };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false);
        while (e.Time < 105) e.Advance(.05f);
        var stack = e.Hazards.First(h => h.ActionId == 29740);
        var slot = e.Party.First(p => p.Slot != stack.TargetSlot && (stack.AllowedMask & (1 << p.Slot)) != 0).Slot;
        var position = e.Party[slot].Position = new(-17, -17);
        if (!controlled) e.Party[slot].PyreticUntil = e.Time + 5;
        var goals = DsrMechanicAi.Plan(e, controlled ? slot : -1);
        Assert.That(goals[slot], Is.EqualTo(position));
    }

    [TestCase(false)] [TestCase(true)]
    public void WrothDebuffsAppearAfterTheOriginalCastWithCountdownAndLeaveOnResolveOrJump(bool jump)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 37)); Frame();
        while (scenario.Encounter.Time < 83.7f) Frame();
        Assert.That(game.World.Party.AllMembers().SelectMany(m => m.ActiveStatuses).Any(s => s.StatusId is 2758 or 2759), Is.False);
        while (scenario.Encounter.Time < 84) Frame();
        var spreads = game.World.Party.AllMembers().SelectMany(m => m.ActiveStatuses).Where(s => s.StatusId == 2758).ToArray();
        var stacks = game.World.Party.AllMembers().SelectMany(m => m.ActiveStatuses).Where(s => s.StatusId == 2759).ToArray();
        Assert.That(spreads.Length, Is.EqualTo(4)); Assert.That(stacks.Length, Is.EqualTo(2));
        Assert.That(spreads.Concat(stacks).All(s => s.RemainingTime > 22 && s.RemainingTime < 23.2f), Is.True);
        if (jump)
        {
            game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 1)); Frame();
        }
        else while (scenario.Encounter.Time < 107.2f) Frame();
        Assert.That(game.World.Party.AllMembers().SelectMany(m => m.ActiveStatuses).Any(s => s.StatusId is 2758 or 2759), Is.False);
        Assert.That(spreads.Concat(stacks).All(s => !s.IsActive), Is.True);
    }
}
