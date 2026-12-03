using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHeavensblazeEligibilityTests
{
    [TestCase(false, false)] [TestCase(false, true)] [TestCase(true, false)] [TestCase(true, true)]
    public void SevenPlayersCannotSubstituteTheActualBashHolderForAnEligibleStackMember(bool protectedPractice, bool includeBashHolder)
    {
        var encounter = new Rules.DsrEncounter(19) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P1Knights); encounter.SetPaused(false);
        while (encounter.Time < 27.3f) encounter.Advance(.025f);
        var stack = encounter.Hazards.Single(h => h.ActionId == 25309);
        var bash = encounter.Cues.Single(cue => cue.ActionId == 25297 && cue.Kind == "Resolve");
        Assert.That(bash.TargetSlot, Is.Zero);
        var expected = Group(includeBashHolder);
        foreach (var p in encounter.Party) p.Position = expected.Contains(p.Slot) ? new(0, 10) : new(15, 0);
        encounter.ProtectedPractice = protectedPractice;
        var failureCount = encounter.Failures.Count;
        while (encounter.Time < 27.6f && !encounter.Paused) encounter.Advance(.025f);
        var failures = encounter.Failures.Skip(failureCount).Where(f => f.Reason.Contains("天火分摊")).ToArray();
        Assert.That(failures.Length, Is.EqualTo(includeBashHolder ? 1 : 0));
        if (includeBashHolder)
        {
            Assert.That(failures[0].Slot, Is.EqualTo(bash.TargetSlot));
            Assert.That(failures[0].Reason, Does.Contain("角色/状态不允许承接"));
        }
        Assert.That(encounter.Failed, Is.EqualTo(includeBashHolder && !protectedPractice));
        Assert.That(encounter.Party[bash.TargetSlot].Alive, Is.EqualTo(!includeBashHolder || protectedPractice));
        Assert.That(stack.ResolvedHitSlots, Is.EquivalentTo(expected), "Forbidden recipients still get hit; permission is a failure rule, not target deletion.");
        Assert.That(stack.RequiredCount, Is.EqualTo(7));
        Assert.That(stack.MaxCount, Is.EqualTo(8));
        Assert.That(stack.Radius, Is.EqualTo(4));
        Assert.That(stack.TargetSlot, Is.EqualTo(2));
        Assert.That(stack.Resolve, Is.EqualTo(27.5f));
        Assert.That(stack.AllowedMask, Is.EqualTo(255 & ~(1 << bash.TargetSlot)));
    }

    [TestCase(false)] [TestCase(true)]
    public void OriginalCharibertReleasesOnceWithAllActualRecipientsIncludingTheForbiddenTank(bool includeBashHolder)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P1Knights, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        while (scenario.Encounter.Time < 27.3f) Frame();
        var expected = Group(includeBashHolder);
        foreach (var slot in Enumerable.Range(0, 8)) game.World.Party.Get(slot)!.SetPosition(expected.Contains(slot) ? new Vector3(0, 0, 10) : new Vector3(15, 0, 0));
        var failuresBefore = scenario.Encounter.Failures.Count;
        while (scenario.Encounter.Time < 28.3f) Frame();
        var source = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x313B);
        var native = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25309");
        Assert.That(native["actor"], Is.EqualTo(source.EntityId.ToString("X8")));
        Assert.That(native["target"], Is.EqualTo(game.World.Party.Get(2)!.EntityId.ToString("X8")));
        Assert.That(native["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries), Is.EquivalentTo(expected.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        Assert.That(native["damage_type"], Is.Empty);
        Assert.That(scenario.Encounter.Failures.Skip(failuresBefore).Count(f => f.Reason.Contains("天火分摊")), Is.EqualTo(includeBashHolder ? 1 : 0));
        Assert.That(game.World.Party.AllMembers().All(member => member.Health > 0), Is.True);
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void ContinuousSixMetreRoleMovementKeepsTheBashHolderOutsideTheSevenPersonStack(int seed)
    {
        var encounter = new Rules.DsrEncounter(seed) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P1Knights); encounter.SetPaused(false);
        while (encounter.Time < 28)
        {
            var goals = DsrMechanicAi.Plan(encounter);
            foreach (var p in encounter.Party)
            {
                var offset = goals[p.Slot] - p.Position;
                encounter.MovePlayer(p.Slot, offset.Normalized * MathF.Min(offset.Length, .3f));
            }
            encounter.Advance(.05f);
        }
        var hit = encounter.Cues.Single(cue => cue.Kind == "Resolve" && cue.ActionId == 25309);
        Assert.That(hit.ResolvedHitSlots, Is.EquivalentTo(Enumerable.Range(1, 7)));
        Assert.That(encounter.Failures.Where(f => f.Reason.Contains("天火分摊")), Is.Empty);
    }

    [TestCase(0)] [TestCase(4)]
    public void TheRequiredStackRoleNeverMovesTheControlledParticipant(int playerSlot)
    {
        var encounter = new Rules.DsrEncounter(19) { ProtectedPractice = true, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P1Knights); encounter.SetPaused(false);
        while (encounter.Time < 24.6f) encounter.Advance(.025f);
        encounter.Party[playerSlot].Position = new(18, -9);
        var plan = DsrMechanicAi.Plan(encounter, playerSlot);
        Assert.That(plan[playerSlot], Is.EqualTo(encounter.Party[playerSlot].Position));
        Assert.That(DsrRoleGoals.Plan(encounter, playerSlot).Goals.ContainsKey(playerSlot), Is.False);
    }

    private static int[] Group(bool includeBashHolder) => Enumerable.Range(includeBashHolder ? 0 : 1, 7).ToArray();
}
