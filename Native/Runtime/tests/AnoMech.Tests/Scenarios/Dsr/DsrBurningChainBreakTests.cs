using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrBurningChainBreakTests
{
    [TestCase(DsrStart.P1Knights, 31.99f, false)] [TestCase(DsrStart.P1Knights, 32, true)] [TestCase(DsrStart.P1Knights, 32.01f, true)]
    [TestCase(DsrStart.P5Thordan, 31.99f, false)] [TestCase(DsrStart.P5Thordan, 32, true)] [TestCase(DsrStart.P5Thordan, 32.01f, true)]
    public void BreakUsesTheExistingPlanarBoundaryWithoutChangingThePairRoll(DsrStart start, float distance, bool broken)
    {
        var e = AtChains(start);
        var holder = e.Party.First(p => p.Pair > p.Slot);
        var partner = e.Party[holder.Pair];
        holder.Position = new(-distance / 2, 0); partner.Position = new(distance / 2, 0);
        e.Advance(.025f);
        Assert.That(holder.Pair, Is.EqualTo(broken ? -1 : partner.Slot));
        Assert.That(partner.Pair, Is.EqualTo(broken ? -1 : holder.Slot));
    }

    [TestCase(DsrStart.P1Knights)] [TestCase(DsrStart.P5Thordan)]
    public void AStretchedChainIsTerminalEvenIfBothPlayersReturnBeforeTheOriginalExplosion(DsrStart start)
    {
        var e = AtChains(start);
        var holder = e.Party.First(p => p.Pair > p.Slot); var partner = e.Party[holder.Pair];
        holder.Position = new(-16, 0); partner.Position = new(16, 0); e.Advance(.025f);
        Assert.That(holder.Pair, Is.EqualTo(-1));
        holder.Position = partner.Position = new(0, 0);
        while (e.Time < Deadline(start) + .2f) e.Advance(.025f);
        Assert.That(holder.Pair, Is.EqualTo(-1));
        Assert.That(partner.Pair, Is.EqualTo(-1));
        Assert.That(e.Failures.Where(f => f.Slot == holder.Slot && f.Reason.Contains("天火连线未拉断")), Is.Empty);
        Assert.That(e.Cues.Count(c => c.Kind == "Resolve" && c.ActionId == 25311), Is.EqualTo(8), "The original spreads still resolve even after terminal chain success.");
    }

    [TestCase(DsrStart.P1Knights, false)] [TestCase(DsrStart.P1Knights, true)]
    [TestCase(DsrStart.P5Thordan, false)] [TestCase(DsrStart.P5Thordan, true)]
    public void UnbrokenChainsStillFailAtTheOriginalDeadlineInNormalAndProtectedModes(DsrStart start, bool protectedPractice)
    {
        var e = AtChains(start);
        while (e.Time < Deadline(start) - .1f) e.Advance(.025f);
        foreach (var p in e.Party) p.Position = new(0, 0);
        e.ProtectedPractice = protectedPractice;
        var before = e.Failures.Count;
        while (e.Time < Deadline(start) + .1f && !e.Paused) e.Advance(.025f);
        Assert.That(e.Failures.Skip(before).Any(f => f.Reason.Contains("天火连线未拉断")), Is.True);
        Assert.That(e.Failed, Is.EqualTo(!protectedPractice));
        Assert.That(e.Paused, Is.EqualTo(!protectedPractice));
    }

    [TestCase(DsrStart.P1Knights)] [TestCase(DsrStart.P5Thordan)]
    public void BreakingOnePairDoesNotReindexTheOtherPairsExistingRoleBearings(DsrStart start)
    {
        var e = AtChains(start);
        var before = DsrRoleGoals.Plan(e).Goals;
        var holder = e.Party.First(p => p.Pair > p.Slot); var other = e.Party[holder.Pair];
        holder.Position = new(-16, 0); other.Position = new(16, 0); e.Advance(.025f);
        var after = DsrRoleGoals.Plan(e).Goals;
        foreach (var p in e.Party.Where(p => p.Pair >= 0))
            Assert.That(after[p.Slot].Position, Is.EqualTo(before[p.Slot].Position));
    }

    [TestCase(DsrStart.P1Knights)] [TestCase(DsrStart.P5Thordan)]
    public void ExistingRoleDestinationsBreakAllPairsUsingNormalSixMetreMovementBeforeTheDeadline(DsrStart start)
    {
        var e = AtChains(start);
        var end = e.Time + 6;
        while (e.Time < end && e.Party.Any(p => p.Pair >= 0))
        {
            var roles = DsrRoleGoals.Plan(e);
            foreach (var p in e.Party.Where(p => p.Pair >= 0))
            {
                var offset = roles.Goals[p.Slot].Position - p.Position;
                var previous = p.Position;
                e.MovePlayer(p.Slot, offset.Normalized * MathF.Min(offset.Length, .3f));
                Assert.That(Rules.Vec2.Distance(p.Position, previous), Is.LessThanOrEqualTo(.3001f));
            }
            e.Advance(.05f);
        }
        Assert.That(e.Party.All(p => p.Pair < 0), Is.True);
        Assert.That(e.Time, Is.LessThan(Deadline(start) - .1f), "No deadline cleanup can masquerade as successful early contact.");
        Assert.That(e.Cues.Any(cue => cue.Kind == "Resolve" && cue.ActionId == 25311), Is.False);
    }

    [TestCase(DsrStart.P1Knights)] [TestCase(DsrStart.P5Thordan)]
    public void NativeOwnedBeamAndBoth769StatusesClearWithoutReplayWhenPlayersReturn(DsrStart start)
    {
        using var f = new Fixture(start);
        var chains = f.Active(); Assert.That(chains, Has.Length.EqualTo(4));
        var chain = chains[0]; var first = chain.A!; var second = chain.B!;
        Assert.That(first.Proxy!.GetTetherId(0), Is.EqualTo(9));
        Assert.That(Status(first), Is.True); Assert.That(Status(second), Is.True);
        first.SetPosition(new Vector3(-16, 5, 0)); second.SetPosition(new Vector3(16, 0, 0));
        f.Frame(); f.Frame();
        Assert.That(chain.IsActive, Is.False);
        Assert.That(first.Proxy.GetTetherId(0), Is.Zero);
        Assert.That(Status(first) || Status(second), Is.False);
        first.SetPosition(Vector3.Zero); second.SetPosition(Vector3.Zero);
        for (var i = 0; i < 8; i++) f.Frame();
        Assert.That(f.Active(), Has.Length.EqualTo(3));
        Assert.That(first.Proxy.GetTetherId(0), Is.Zero);
        Assert.That(Status(first) || Status(second), Is.False);
        Assert.That(chains.Skip(1).All(other => other.IsActive), Is.True);

        static bool Status(SimCharacter member) => ((ICombatStatusReadback)member.Proxy!).ReadCombatStatuses()!.Any(status => status.StatusId == 769);
    }

    [TestCase(DsrStart.P1Knights, "jump")] [TestCase(DsrStart.P1Knights, "restart")] [TestCase(DsrStart.P1Knights, "leave")]
    [TestCase(DsrStart.P5Thordan, "jump")] [TestCase(DsrStart.P5Thordan, "restart")] [TestCase(DsrStart.P5Thordan, "leave")]
    public void BrokenAndUnbrokenNativeOwnersAreRemovedOnRunBoundaries(DsrStart start, string operation)
    {
        using var f = new Fixture(start);
        var chains = f.Active();
        chains[0].A!.SetPosition(new Vector3(-16, 0, 0)); chains[0].B!.SetPosition(new Vector3(16, 0, 0)); f.Frame(); f.Frame();
        if (operation == "leave") f.Game.Leave();
        else f.Game.StartScenario(new(new DsrScenario(operation == "restart" ? start : DsrStart.P3Nidhogg, () => true), new LocalPartyProvider(), null, 0, 19));
        f.Frame(); f.Frame();
        Assert.That(chains.All(chain => !chain.IsActive), Is.True);
        Assert.That(f.Active(), Is.Empty);
        Assert.That(f.Game.World.Party.AllMembers().All(member => !member.HasStatus(769)), Is.True);
    }

    private static float Deadline(DsrStart start) => start == DsrStart.P1Knights ? 87.8f : 137.7f;
    private static float Assignment(DsrStart start) => start == DsrStart.P1Knights ? 80.2f : 111.7f;
    private static Rules.DsrEncounter AtChains(DsrStart start)
    {
        var e = new Rules.DsrEncounter(19) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        e.SelectPhase((Rules.Phase)start); e.SetPaused(false);
        while (e.Time < Assignment(start) + .1f) e.Advance(.025f);
        return e;
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game = new() { GodMode = true };
        internal readonly DsrScenario Scenario;
        internal Fixture(DsrStart start)
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Fake.BattleCharas.Player.ClassJob = 24;
            Game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
            Scenario = new(start, () => true);
            Game.StartScenario(new(Scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
            while (Scenario.Encounter.Time < Assignment(start) + .1f) Frame();
        }
        internal SimTether[] Active() => Game.World.Children.OfType<SimTether>().Where(chain => chain.IsActive && chain.TetherId == 9).ToArray();
        internal void Frame() => Fake.Frame(.025f, Game.Tick);
        public void Dispose() => Game.Dispose();
    }
}
