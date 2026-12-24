using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P3;
using static AnoMech.Scenarios.Top.P3.TopHelloWorldState;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopHelloWorldTests
{
    [TestCase(7)]
    [TestCase(635)]
    public void EarlyContactIsContagiousEvenForTheWrongLineAndAfterAReportedFailure(int seed)
    {
        var run = new TopRun(checkpoint: TopCheckpoint.HelloWorld);
        var state = new TopHelloWorldState(new Rng(seed));
        var checks = 0;
        const float contactAt = Application + 6;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
        {
            CreateScenario = () => run, StopAt = contactAt + 1, WriteArtifactsOnFailure = false,
            Takeovers = [new(contactAt, null)],
            Probe = probe =>
            {
                var hello = run.HelloWorld!;
                var player = probe.Game.Player!;
                var party = probe.World.Party.FilledSlots();
                SimCharacter Carrier(BugAssignment duty) =>
                    party.First(p => hello.State.Opening(p.role) == duty).member;
                var first = Carrier(BugAssignment.Synchronization);
                var second = Carrier(BugAssignment.Overflow);
                var color = hello.State.OverflowUnderflow ? StatusId.CriticalPerformance : StatusId.CriticalUnderflow;
                var other = hello.State.OverflowUnderflow ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance;
                if (probe.Crossed(contactAt + .05f))
                {
                    Assert.That(player.HasStatus(color), Is.False);
                    player.SetPosition(first.Position);
                    ++checks;
                }
                if (probe.Crossed(contactAt + .2f))
                {
                    Assert.That(player.FindStatus(color)?.RemainingTime, Is.InRange(26.7f, 27f));
                    Assert.That(player.HasStatus(other), Is.False);
                    player.SetPosition(second.Position);
                    ++checks;
                }
                if (probe.Crossed(contactAt + .4f))
                {
                    Assert.That(player.HasStatus(color) && player.HasStatus(other), Is.True);
                    var next = Carrier(BugAssignment.Remote);
                    player.SetPosition(next.Position);
                    ++checks;
                }
                if (probe.Crossed(contactAt + .7f))
                {
                    var next = Carrier(BugAssignment.Remote);
                    Assert.That(next.HasStatus(color) && next.HasStatus(other), Is.True);
                    Assert.That(player.FindStatus(color)?.RemainingTime, Is.LessThan(26.5f));
                    ++checks;
                }
            },
            PlayerRole = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == BugAssignment.Local)
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.MechanicFailures.Count(f => f.Reason.Contains("同时传给")), Is.EqualTo(1));
        Assert.That(checks, Is.EqualTo(4));
    }

    [Test]
    public void RepairedCarrierCanTouchTheSameColorButStillPicksUpTheOtherColor()
    {
        const int seed = 635;
        var state = new TopHelloWorldState(new Rng(seed));
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == BugAssignment.Overflow);
        var color = state.OverflowUnderflow ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance;
        var other = state.OverflowUnderflow ? StatusId.CriticalPerformance : StatusId.CriticalUnderflow;
        var immune = state.OverflowUnderflow ? StatusId.DebugUnderflow : StatusId.DebugPerformance;
        const float after = Application + FirstBlast + 6.45f;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, seed, new()
        {
            PlayerRole = seat, StopAt = after + 1, WriteArtifactsOnFailure = false,
            Takeovers = [new(after, null)],
            Probe = probe =>
            {
                var player = probe.Game.Player!;
                Vector3 Position(BugAssignment kind) => probe.World.Party.FilledSlots()
                    .First(s => state.Opening(s.role) == kind).member.Position;
                if (probe.Crossed(after + .1f))
                {
                    Assert.That(player.HasStatus(immune), Is.True);
                    player.SetPosition(Position(BugAssignment.Local));
                    ++checks;
                }
                if (probe.Crossed(after + .4f))
                {
                    Assert.That(player.HasStatus(color) || player.HasStatus(other), Is.False);
                    player.SetPosition(Position(BugAssignment.Remote));
                    ++checks;
                }
                if (probe.Crossed(after + .7f))
                {
                    Assert.That(player.HasStatus(other), Is.True);
                    Assert.That(player.HasStatus(color), Is.False);
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(3));
    }

    [Test]
    public void EarlyRotExplodesWhereTheReceiverActuallyStands()
    {
        const int seed = 635;
        var state = new TopHelloWorldState(new Rng(seed));
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == BugAssignment.Local);
        const float contactAt = Application + 4;
        var tookRot = false;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, seed, new()
        {
            PlayerRole = seat, StopAt = contactAt + 30, WriteArtifactsOnFailure = false,
            Takeovers = [new(contactAt, null)],
            Probe = probe =>
            {
                var player = probe.Game.Player!;
                if (probe.Crossed(contactAt + .05f))
                    player.SetPosition(probe.World.Party.FilledSlots()
                        .First(s => state.Opening(s.role) == BugAssignment.Overflow).member.Position);
                if (probe.Crossed(contactAt + .2f))
                {
                    tookRot = player.HasStatus(state.OverflowUnderflow ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance);
                    var spot = TopHelloWorldAi.TowerSpots(state, 0)[(int)seat]!.Value;
                    player.SetPosition(new Vector3(spot.X, 0, spot.Y));
                }
                if (probe.Crossed(contactAt + 26.8f))
                    player.SetPosition(probe.World.Party.FilledSlots()
                        .First(s => s.role != seat && state.Opening(s.role) == BugAssignment.Local).member.Position);
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(tookRot, Is.True);
        var explosion = state.OverflowUnderflow ? ActionId.CriticalUnderflowBug : ActionId.CriticalPerformanceBug;
        Assert.That(result.Deaths.Any(d => d.ActionId == explosion && d.Role != seat &&
            d.Time >= contactAt + 27 && d.Time < contactAt + 30), Is.True, result.ToString());
    }

    [Test]
    public void OneEarlyContactCanLeaveTheNextTowerUncleansable()
    {
        const int seed = 635;
        var state = new TopHelloWorldState(new Rng(seed));
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == BugAssignment.Local);
        var color = state.OverflowUnderflow ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance;
        var repair = state.OverflowUnderflow ? StatusId.DebugUnderflow : StatusId.DebugPerformance;
        var latent = state.OverflowUnderflow ? StatusId.LatentUnderflow : StatusId.LatentPerformance;
        var wipe = state.OverflowUnderflow ? ActionId.LatentUnderflowExpired : ActionId.LatentPerformanceExpired;
        const float first = Application + FirstBlast;
        const float contact = first - 9;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, seed, new()
        {
            PlayerRole = seat, StopAt = first + Interval + 13, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var player = probe.Game.Player!;
                // Touch the correct color before the handoff. From the first
                // tower onward the entire party follows its normal orders.
                if (probe.Crossed(contact))
                    player.SetPosition(probe.World.Party.FilledSlots()
                        .First(s => state.Opening(s.role) == BugAssignment.Overflow).member.Position);
                if (probe.Crossed(contact + .1f))
                {
                    Assert.That(player.HasStatus(color), Is.True);
                    var spot = TopHelloWorldAi.TowerSpots(state, 0)[(int)seat]!.Value;
                    player.SetPosition(new Vector3(spot.X, 0, spot.Y));
                    ++checks;
                }
                if (probe.Crossed(first + 3))
                {
                    Assert.That(player.FindStatus(color)?.RemainingTime, Is.EqualTo(15).Within(.15));
                    ++checks;
                }
                if (probe.Crossed(first + Interval + 2))
                {
                    Assert.That(player.HasStatus(repair) && player.HasStatus(latent), Is.True);
                    Assert.That(player.HasStatus(color), Is.False);
                    ++checks;
                }
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(checks, Is.EqualTo(3), result.ToString());
        Assert.That(result.Deaths.Count(d => d.ActionId == wipe), Is.EqualTo(8), result.ToString());
    }

    [Test]
    public void AManualCarrierIsNotPulledToCenterWhenRotExplodes()
    {
        const int seed = 71;
        var state = new TopHelloWorldState(new Rng(seed));
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == BugAssignment.Overflow);
        const float hit = Application + FirstBlast;
        var atTower = Vector3.Zero;
        var checkedManual = false;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, seed, new()
        {
            PlayerRole = seat, StopAt = hit + 9.5f, WriteArtifactsOnFailure = false,
            Takeovers = [new(hit + 4, null)],
            Probe = probe =>
            {
                var player = probe.Game.Player!;
                if (probe.Crossed(hit + 4.1f)) atTower = player.Position;
                if (!probe.Crossed(hit + 9)) return;
                Assert.That(player.HasStatus(state.OverflowUnderflow ? StatusId.DebugUnderflow : StatusId.DebugPerformance), Is.True);
                Assert.That(atTower.Length(), Is.GreaterThan(13));
                Assert.That(player.Position, Is.EqualTo(atTower));
                checkedManual = true;
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checkedManual, Is.True);
    }

    [Test]
    public void CarriersHoldTheirMarksWhileTheLinesTakeRotAndBreakInOrder()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.HelloWorld);
        var carriers = new Dictionary<PartyRole, Vector3>();
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = 119.6f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                for (var round = 0; round < 4; round++)
                {
                    var hit = Application + FirstBlast + Interval * round;
                    if (probe.Crossed(hit))
                    {
                        carriers.Clear();
                        foreach (var (role, actor) in probe.World.Party.FilledSlots())
                            if (TopHelloWorldAi.Duty(run.HelloWorld!.State, role, round) is BugAssignment.Overflow or BugAssignment.Synchronization)
                                carriers.Add(role, actor.Position);
                        Assert.That(carriers, Has.Count.EqualTo(4));
                        ++checks;
                    }
                    if (probe.Crossed(hit + 2.04f) && round < 3)
                    {
                        var state = run.HelloWorld!.State;
                        foreach (var (role, actor) in probe.World.Party.FilledSlots())
                        {
                            var duty = TopHelloWorldAi.Duty(state, role, round);
                            if (duty is not (BugAssignment.Remote or BugAssignment.Local)) continue;
                            Assert.That(actor.HasStatus(duty == BugAssignment.Local ? StatusId.HWLocalTether : StatusId.HWRemoteTether), Is.True);
                            var underflow = (duty == BugAssignment.Local) == state.OverflowUnderflow;
                            Assert.That(actor.HasStatus(underflow ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance), Is.True);
                        }
                        ++checks;
                    }
                    if (probe.Crossed(hit + 2.75f))
                    {
                        var remaining = probe.World.Children.OfType<SimTether>().Where(t => t.IsActive &&
                            t.TetherId is TetherId.HWLocal or TetherId.HWRemote).Select(t => t.TetherId);
                        Assert.That(remaining, Is.EqualTo(new[] { round == 3 ? TetherId.HWRemote : TetherId.HWLocal }));
                        ++checks;
                    }
                    if (probe.Crossed(hit + 5.8f))
                    {
                        foreach (var (role, position) in carriers)
                            Assert.That(Vector3.Distance(probe.Member(role)!.Position, position), Is.LessThan(.1f), role.ToString());
                        Assert.That(probe.World.Children.OfType<SimTether>().Any(t => t.IsActive &&
                            t.TetherId is TetherId.HWLocal or TetherId.HWRemote), Is.False);
                        ++checks;
                    }
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(15));
        Assert.That(run.HelloWorld, Is.Null);
    }

    [Test]
    public void RotContactDoesNotJumpAcrossTwoRecipientsInOneSample()
    {
        const int seed = 635;
        var state = new TopHelloWorldState(new Rng(seed));
        var local = Enum.GetValues<PartyRole>().Where(r => state.Opening(r) == BugAssignment.Local).ToArray();
        const float contactAt = Application + 6;
        var checkedSamples = 0;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, seed, new()
        {
            PlayerRole = local[0], StopAt = contactAt + .3f, WriteArtifactsOnFailure = false,
            Takeovers = [new(contactAt, null)],
            Probe = probe =>
            {
                var color = state.OverflowUnderflow ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance;
                var actor = probe.Game.Player!;
                var next = probe.World.Party.Get(local[1])!;
                if (probe.Crossed(contactAt + .05f))
                {
                    var source = probe.World.Party.FilledSlots().First(p => state.Opening(p.role) == BugAssignment.Overflow).member;
                    var offset = Vector3.Normalize(source.Position) * (TopHelloWorld.ContactDistance * .8f);
                    actor.SetPosition(source.Position + offset);
                    next.SetPosition(source.Position + 2 * offset);
                    ++checkedSamples;
                }
                else if (checkedSamples is 1 or 2)
                {
                    Assert.That(actor.HasStatus(color), Is.True);
                    Assert.That(next.HasStatus(color), Is.EqualTo(checkedSamples == 2));
                    ++checkedSamples;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checkedSamples, Is.EqualTo(3));
    }

    [TestCase(20)]
    [TestCase(30)]
    [TestCase(45)]
    [TestCase(60)]
    [TestCase(90)]
    [TestCase(120)]
    [TestCase(144)]
    public void FourthClosePatchExpiresBeforeTheActualStackAtDifferentFrameRates(int fps)
    {
        var patch = 0f;
        var cleared = 0f;
        var stack = 0f;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, 7, new()
        {
            FrameSeconds = 1f / fps, StopAt = 109, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Time < Application + LinesAt(3) - .2f || stack != 0) return;
                var party = probe.World.Party.ActiveMembers();
                if (party.Any(m => m.HasStatus(StatusId.MagicVulnerabilityUpMini)))
                {
                    if (patch == 0) patch = probe.Time;
                }
                else if (patch != 0 && cleared == 0) cleared = probe.Time;
                if (party.Any(m => m.HasStatus(StatusId.MagicVulnerabilityUp))) stack = probe.Time;
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(patch, Is.Positive);
        Assert.That(cleared - patch, Is.InRange(.96f - 1f / fps, .96f + 2f / fps));
        Assert.That(stack, Is.GreaterThanOrEqualTo(cleared));
        Assert.That(stack, Is.EqualTo(Application + FirstBlast + 3 * Interval).Within(.3f));
    }

    [Test]
    public void EveryRoundUsesTheActualRecipientsAndTheLastPairConsumesItsRepair()
    {
        var colors = new HashSet<bool>();
        var axes = new HashSet<int>();
        for (var seed = 0; seed < 24; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.HelloWorld);
            var checks = 0;
            var leftTower = new Dictionary<(int, PartyRole), float>();
            var closest = float.MaxValue;
            var casts = new List<uint>();
            void Query(AoeQuery query) => casts.Add(query.ActionId);
            AoeQuery.Evaluated += Query;
            ScenarioRun result;
            try
            {
                result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
                {
                    CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                    StopAt = 120, WriteArtifactsOnFailure = false,
                    Probe = probe =>
                    {
                        if (probe.Crossed(Application + 1))
                        {
                            var state = run.HelloWorld!.State;
                            colors.Add(state.OverflowUnderflow);
                            axes.UnionWith(state.Axes);
                            foreach (var (seat, member) in probe.World.Party.FilledSlots())
                            {
                                Assert.That(member.HasStatus(StatusId.LatentSynchronization), Is.True);
                                Assert.That(member.HasStatus(StatusId.LatentBug), Is.EqualTo(state.Opening(seat) == BugAssignment.Local));
                                foreach (var local in new[] { false, true })
                                    Assert.That(member.FindStatus(local ? StatusId.HWPrepLocalTether : StatusId.HWPrepRemoteTether)!.RemainingTime,
                                        Is.EqualTo(22 + state.LineRound(seat, local) * 21).Within(.15));
                            }
                            ++checks;
                        }
                        for (var i = 0; i < 4; ++i)
                        {
                            var hit = Application + FirstBlast + i * Interval;
                            if (i < 3 && probe.Time - hit is >= 5.8f and <= 12)
                            {
                                var state = run.HelloWorld!.State;
                                foreach (var (seat, member) in probe.World.Party.FilledSlots())
                                {
                                    if (TopHelloWorldAi.Duty(state, seat, i) is not (BugAssignment.Overflow or BugAssignment.Synchronization) ||
                                        member.HasStatus(StatusId.CriticalUnderflow) || member.HasStatus(StatusId.CriticalPerformance)) continue;
                                    leftTower.TryAdd((i, seat), probe.Time);
                                    if (probe.Crossed(leftTower[(i, seat)] + .1f))
                                        Assert.That(member.MoveDestination, Is.EqualTo(Vector3.Zero), $"{seat} round {i + 1}");
                                    if (probe.Crossed(hit + 10.5f))
                                        Assert.That(member.Position.Length(), Is.LessThan(.15f), $"{seat} round {i + 1}");
                                    foreach (var holder in probe.World.Party.ActiveMembers())
                                        if (holder.HasStatus(StatusId.CriticalUnderflow) || holder.HasStatus(StatusId.CriticalPerformance))
                                            closest = Math.Min(closest, Vector3.Distance(holder.Position, member.Position));
                                }
                            }
                            if (probe.Crossed(hit - .6f))
                            {
                                Assert.That(probe.World.Children.OfType<SimTether>().Where(t => t.IsActive)
                                    .Select(t => t.TetherId), Is.EquivalentTo(i < 3
                                        ? new[] { TetherId.HWLocal, TetherId.HWRemote } : new[] { TetherId.HWRemote }));
                                ++checks;
                            }
                            if (probe.Crossed(hit + 2.8f))
                            {
                                var state = run.HelloWorld!.State;
                                foreach (var (seat, member) in probe.World.Party.FilledSlots())
                                {
                                    var kind = TopHelloWorldAi.Duty(state, seat, i);
                                    Assert.That(member.HasStatus(StatusId.CriticalSynchronization), Is.EqualTo(i < 3 && kind == BugAssignment.Remote));
                                    Assert.That(member.HasStatus(StatusId.CriticalOverflow), Is.EqualTo(i < 3 && kind == BugAssignment.Local));
                                    if (i < 3)
                                    {
                                        var overflow = kind is BugAssignment.Overflow or BugAssignment.Local;
                                        Assert.That(member.HasStatus(StatusId.CriticalUnderflow), Is.EqualTo(overflow == state.OverflowUnderflow));
                                        Assert.That(member.HasStatus(StatusId.CriticalPerformance), Is.EqualTo(overflow != state.OverflowUnderflow));
                                    }
                                    else if (kind is BugAssignment.Local or BugAssignment.Remote)
                                    {
                                        if (kind == BugAssignment.Remote)
                                            Assert.That(member.HasStatus(StatusId.HWRemoteTether), Is.True);
                                        else
                                            Assert.That(Vector3.Distance(member.Position, run.Boss!.Position), Is.LessThanOrEqualTo(15.5f));
                                        foreach (var (otherSeat, carrier) in probe.World.Party.FilledSlots())
                                            if (TopHelloWorldAi.Duty(state, otherSeat, i) == BugAssignment.Synchronization)
                                                Assert.That(Vector3.Distance(member.Position, carrier.Position), Is.GreaterThan(5f));
                                    }
                                }
                                ++checks;
                            }
                        }
                        if (probe.Crossed(107))
                        {
                            Assert.That(probe.World.Party.ActiveMembers().Count(m => m.HasStatus(StatusId.DebugOverflow)), Is.EqualTo(8));
                            Assert.That(probe.World.Party.ActiveMembers().Count(m => m.HasStatus(StatusId.DebugSynchronization)), Is.EqualTo(6));
                            ++checks;
                        }
                        if (probe.Crossed(118))
                        {
                            Assert.That(probe.World.Party.ActiveMembers().Any(m => m.HasStatus(StatusId.DebugOverflow)), Is.False);
                            ++checks;
                        }
                        if (probe.Crossed(119.5f))
                        {
                            Assert.That(run.HelloWorld, Is.Null);
                            Assert.That(probe.World.Party.ActiveMembers().All(m =>
                                m.HasStatus(StatusId.DebugUnderflow) && m.HasStatus(StatusId.DebugPerformance)), Is.True);
                            Assert.That(probe.World.Party.ActiveMembers().Any(m => Statuses.Any(id =>
                                id is not (StatusId.DebugSynchronization or StatusId.DebugUnderflow or StatusId.DebugPerformance) &&
                                m.HasStatus(id))), Is.False);
                            Assert.That(probe.World.Children.OfType<SimTether>().Any(t => t.IsActive), Is.False);
                            ++checks;
                        }
                    }
                });
            }
            finally { AoeQuery.Evaluated -= Query; }
            Assert.That(result.Passed, Is.True, () => $"{result}\n{string.Join("\n", result.Warnings.TakeLast(4))}");
            Assert.That(result.Warnings.Where(w => w.Contains("threw")), Is.Empty);
            Assert.That(checks, Is.EqualTo(12));
            Assert.That(leftTower.Count, Is.EqualTo(12));
            Assert.That(closest, Is.InRange(TopHelloWorld.ContactDistance + 1, 5f), $"seed {seed}");
            foreach (var action in new[] { ActionId.UnderflowTower, ActionId.PerformanceTower, ActionId.CriticalOverflowBug,
                         ActionId.CriticalSynchronizationBug, ActionId.CriticalUnderflowBug, ActionId.CriticalPerformanceBug })
                Assert.That(casts.Count(a => a == action), Is.EqualTo(8), $"seed {seed}, action {action}");
            Assert.That(casts.Count(a => a == ActionId.HwTetherBreak), Is.EqualTo(16));
            Assert.That(casts, Does.Not.Contain(ActionId.HwTetherFail));
        }
        Assert.That(colors.Count, Is.EqualTo(2));
        Assert.That(axes.Count, Is.EqualTo(8));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MissingCarrierLeavesATowerEmpty(bool red)
    {
        var state = new TopHelloWorldState(new Rng(635));
        var opening = red == state.OverflowUnderflow ? BugAssignment.Overflow : BugAssignment.Synchronization;
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == opening);
        var wipe = red ? ActionId.UnderflowTowerEmpty : ActionId.PerformanceTowerEmpty;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, 635, new()
        {
            PlayerRole = seat, StopAt = 35, Takeovers = [new(Application + FirstBlast - .9f, Vector2.Zero)],
            WriteArtifactsOnFailure = false
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.MechanicFailures.Any(f => f.Reason.Contains("塔")), Is.True, result.ToString());
        Assert.That(result.Deaths.Any(d => d.ActionId == wipe), Is.True, result.ToString());
    }

    [TestCase(true)]
    [TestCase(false)]
    public void UnrepairedTowerExpiresEvenIfTheNextCarrierTookRot(bool red)
    {
        var state = new TopHelloWorldState(new Rng(635));
        var opening = red == state.OverflowUnderflow ? BugAssignment.Overflow : BugAssignment.Synchronization;
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == opening);
        var rot = red ? StatusId.CriticalUnderflow : StatusId.CriticalPerformance;
        var latent = red ? StatusId.LatentUnderflow : StatusId.LatentPerformance;
        var wipe = red ? ActionId.LatentUnderflowExpired : ActionId.LatentPerformanceExpired;
        const float hit = Application + FirstBlast;
        var interrupted = false;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, 635, new()
        {
            PlayerRole = seat, StopAt = hit + 13, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(hit + 5)) return;
                var player = probe.Game.Player!;
                Assert.That(player.HasStatus(latent) && player.HasStatus(rot), Is.True);
                Assert.That(probe.World.Party.ActiveMembers().Count(m => m.HasStatus(rot)), Is.EqualTo(4));
                // Isolate the missing cleanse from the successful transfer.
                player.RemoveStatus(rot);
                interrupted = true;
            }
        });
        Assert.That(interrupted, Is.True);
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.Deaths.Count(d => d.ActionId == wipe), Is.EqualTo(8), result.ToString());
    }

    [Test]
    public void StandingStillAfterTheLargeCircleDoesNotGiveTheNextCarrierItsRot()
    {
        var state = new TopHelloWorldState(new Rng(71));
        var seat = Enum.GetValues<PartyRole>().First(r => state.Opening(r) == BugAssignment.Local);
        var checkedHandoff = false;
        var result = ScenarioRun.Execute(typeof(TopHelloWorldOpening), 0, 71, new()
        {
            PlayerRole = seat, StopAt = 46, Takeovers = [new(Application + FirstBlast + .18f, null)],
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(Application + FirstBlast + 2)) return;
                var player = probe.Game.Player!;
                Assert.That(player.HasStatus(StatusId.CriticalOverflow), Is.True);
                Assert.That(player.HasStatus(StatusId.CriticalPerformance) || player.HasStatus(StatusId.CriticalUnderflow), Is.False);
                checkedHandoff = true;
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(checkedHandoff, Is.True);
        Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.HwTetherFail), Is.True, result.ToString());
    }
}
