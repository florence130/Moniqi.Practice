using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P1;
using AnoMech.Scenarios.Top.P3;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Tests;

public sealed class TopOffenseTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SurplusDamagePausesOnlyDelegatedAttacksAndResumesBeforeTheDeadline(bool monitors)
    {
        var run = monitors ? new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.Monitors)
            : new TopRun(TopRun.BeetleHealth, TopRoute.StackChasesFire, startAtPantokrator: true);
        var encounter = (ICombatEncounter90)run;
        var start = monitors ? 6f : 42f;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = start + 21, WriteArtifactsOnFailure = false,
            Configure = config => config.AiAutoStop = true,
            PlayerRole = MeleeDpsA, Takeovers = [new(start + 13, null)],
            Probe = probe =>
            {
                var bot = probe.Member(MeleeDpsB)!;
                var player = probe.Game.Player!;
                if (run.Boss is not { } boss) return;
                if (probe.Crossed(start)) boss.ApplyDamage(boss.Health - 1_200_000, 75, source: bot);
                for (var i = 1; i <= 10; i++)
                    if (probe.Crossed(start + i)) boss.ApplyDamage(100_000, 75, source: bot);
                if (probe.Crossed(start + 10.2f))
                {
                    Assert.That(encounter.HoldsOffense(bot), Is.True);
                    Assert.That(encounter.PreferredTarget(bot), Is.Null);
                    Assert.That(ClientCombatRuntime.EncounterAutoTarget(encounter, player, boss.GameObjectId.Id), Is.Null);
                    Assert.That(encounter.QuoteDamage(bot, boss).State, Is.EqualTo(CombatDamageAdmissionState.Allowed));
                    ++checks;
                }
                if (probe.Crossed(start + 14.2f))
                {
                    Assert.That(encounter.HoldsOffense(bot), Is.True);
                    Assert.That(encounter.HoldsOffense(player), Is.False);
                    Assert.That(encounter.PreferredTarget(player), Is.SameAs(boss));
                    Assert.That(boss.ApplyDamage(45_000, 75, source: player), Is.EqualTo(45_000));
                    ++checks;
                }
                if (probe.Crossed(start + 18))
                {
                    Assert.That(encounter.PreferredTarget(bot), Is.SameAs(boss));
                    Assert.That(encounter.TargetWindowRemaining(boss), Is.InRange(1f, 4f));
                    boss.ApplyDamage(uint.MaxValue, 75, source: bot);
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed && checks == 3, Is.True, result.ToString());
    }

    [Test]
    public void AStrongPartyCanWaitThroughTheMonitorFormationWithoutLosingItsDeadline()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.HelloWorld);
        var encounter = (ICombatEncounter90)run;
        const float end = TopMonitors.CastAt + TopMonitors.EnrageAt;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = end - 1, WriteArtifactsOnFailure = false,
            Configure = config => config.AiAutoStop = true,
            Probe = probe =>
            {
                var bot = probe.Member(MeleeDpsB)!;
                var boss = run.Boss!;
                if (probe.Crossed(110)) boss.ApplyDamage(boss.Health - 1_200_000, 75, source: bot);
                for (var at = 111; at <= 120; ++at)
                    if (probe.Crossed(at)) boss.ApplyDamage(100_000, 75, source: bot);
                if (probe.Crossed(121) || probe.Crossed(TopMonitors.CastAt + 11))
                {
                    Assert.That(encounter.HoldsOffense(bot), Is.True);
                    ++checks;
                }
                if (probe.Crossed(end - 2))
                {
                    Assert.That(encounter.PreferredTarget(bot), Is.SameAs(boss));
                    boss.ApplyDamage(uint.MaxValue, 75, source: bot);
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed && checks == 3, Is.True, result.ToString());
    }

    [Test]
    public void MonitorBurstAloneCannotJustifyAPauseNearIonEfflux()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.HelloWorld);
        var encounter = (ICombatEncounter90)run;
        const float end = TopMonitors.CastAt + TopMonitors.EnrageAt;
        var checkedPace = false;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = end - 6, WriteArtifactsOnFailure = false,
            Configure = config => config.AiAutoStop = true,
            Probe = probe =>
            {
                var bot = probe.Member(MeleeDpsB)!;
                var boss = run.Boss!;
                if (probe.Crossed(end - 20)) boss.ApplyDamage(boss.Health - 1_600_000, 75, source: bot);
                for (var second = 14; second >= 9; --second)
                    if (probe.Crossed(end - second)) boss.ApplyDamage(200_000, 75, source: bot);
                if (!probe.Crossed(end - 8.8f)) return;
                Assert.That(boss.Health, Is.EqualTo(400_000));
                Assert.That(boss.EstimatedTargetableSeconds(probe.World.DamageContext, probe.World.Events.Elapsed),
                    Is.InRange(1d, 3d));
                Assert.That(encounter.HoldsOffense(bot), Is.False);
                Assert.That(encounter.PreferredTarget(bot), Is.SameAs(boss));
                checkedPace = true;
            }
        });
        Assert.That(result.Passed && checkedPace, Is.True, result.ToString());
    }

    [Test]
    public void WaitingOnTheExposedFemaleDoesNotTurnThePauseIntoALimitBreakRequest()
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var encounter = (ICombatEncounter90)run;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = 147.5f, WriteArtifactsOnFailure = false,
            Configure = config => config.AiAutoStop = true,
            Probe = probe =>
            {
                var user = probe.World.Party.GetByJobSeat(MeleeDpsA)!;
                if (probe.Crossed(117)) run.Twins!.FirstF!.ApplyDamage(uint.MaxValue, 75, source: user);
                if (probe.Crossed(119))
                {
                    var female = run.Twins!.FirstM!;
                    female.ApplyDamage(female.Health - 610_000, 75, source: user);
                }
                for (var at = 120; at <= 131; ++at)
                    if (probe.Crossed(at)) run.Twins!.FirstM!.ApplyDamage(40_000, 75, source: user);
                if (probe.Crossed(141))
                {
                    Assert.That(encounter.HoldsOffense(user), Is.True);
                    Assert.That(probe.World.Party.LimitBreak.FilledBars, Is.GreaterThanOrEqualTo(2));
                    Assert.That(probe.World.Party.LimitBreakEncounter!.AssignedLimitBreak(user), Is.Null);
                    ++checks;
                }
                if (probe.Crossed(146))
                {
                    Assert.That(encounter.PreferredTarget(user), Is.SameAs(run.Twins!.FirstM));
                    run.Twins.FirstM!.ApplyDamage(uint.MaxValue, 75, source: user);
                    ++checks;
                }
                if (probe.Crossed(147))
                {
                    Assert.That(run.Intermission, Is.Not.Null);
                    Assert.That(encounter.HoldsOffense(user), Is.False);
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed && checks == 3, Is.True, result.ToString());
    }

    [TestCase("enough")]
    [TestCase("late-burst")]
    [TestCase("deadline")]
    [TestCase("rescue")]
    [TestCase("one-bar")]
    [TestCase("three-bars")]
    [TestCase("interrupted")]
    [TestCase("manual-seat")]
    [TestCase("manual-release")]
    [TestCase("locked")]
    public void OnlyAReleasedRescueOnTheExposedFemaleSpendsTheLaterAssignment(string mode)
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var manual = new LimitBreakHandler();
        PlayerAction? input = null;
        var requested = mode is not ("enough" or "late-burst");
        var spent = requested && mode != "interrupted";
        var bars = mode switch { "one-bar" => 1, "three-bars" => 3, _ => 2 };
        var healthAtDecision = mode switch { "enough" => 330_000u, "deadline" => 470_000u, _ => 580_000u };
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = mode == "manual-seat" ? 145 : 234, WriteArtifactsOnFailure = false,
            PlayerRole = MeleeDpsA, Takeovers = mode == "manual-seat" ? [new(132, null)] : [],
            UserActionsEnabled = mode == "manual-release",
            Probe = probe =>
            {
                var party = probe.World.Party;
                var lb = party.LimitBreakEncounter!;
                var primary = party.GetByJobSeat(MeleeDpsA)!;
                var secondary = party.GetByJobSeat(MeleeDpsB)!;
                var user = mode == "manual-seat" ? secondary : primary;
                if (probe.Crossed(117))
                {
                    Assert.That(lb.AssignedLimitBreak(primary), Is.Null);
                    run.Twins!.FirstF!.ApplyDamage(uint.MaxValue, 75, source: primary);
                    ++checks;
                }
                if (probe.Crossed(119))
                {
                    var female = run.Twins!.FirstM!;
                    female.ApplyDamage(female.Health - healthAtDecision - 18 * 40_000u, 75, source: primary);
                }
                for (var i = 120; i <= 137; ++i)
                    if (probe.Crossed(i)) run.Twins!.FirstM!.ApplyDamage(40_000, 75, source: primary);
                if (probe.Crossed(138))
                {
                    party.LimitBreak.Set(bars);
                    if (mode == "locked") party.LimitBreak.SetLocked(true);
                    if (mode == "late-burst")
                    {
                        Assert.That(lb.AssignedLimitBreak(user)?.Enemy, Is.SameAs(run.Twins!.FirstM));
                        healthAtDecision -= 140_000;
                        run.Twins.FirstM!.ApplyDamage(140_000, 75, source: secondary);
                    }
                    party.LimitBreak.SetBotUsageDisabled(true);
                    Assert.That(lb.AssignedLimitBreak(user), Is.Null);
                    party.LimitBreak.SetBotUsageDisabled(false);
                    var aim = lb.AssignedLimitBreak(user);
                    if (!requested) Assert.That(aim, Is.Null);
                    else
                    {
                        Assert.That(aim?.Enemy, Is.SameAs(run.Twins!.FirstM));
                        Assert.That(aim?.Level, Is.EqualTo(bars));
                        Assert.That(lb.AssignedLimitBreak(user == primary ? secondary : primary), Is.Null);
                        if (mode == "manual-release")
                        {
                            input = new(PlayerActionStep.CastStarted, ActionType.Action, 201, aim!.Value.Enemy!.GameObjectId.Id, 3, 33);
                            manual.OnEncounterCastStart(input);
                        }
                        else Assert.That(party.TryAssignedLimitBreak(user, aim!.Value), Is.True);
                    }
                    ++checks;
                }
                if (probe.Crossed(139) && mode == "interrupted")
                    party.CancelAction(user, CastCancelReason.Interrupted);
                if (probe.Crossed(141) && input != null)
                    manual.OnAction(input with { Step = PlayerActionStep.Resolved });
                if (probe.Crossed(142) && mode == "locked")
                {
                    Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(2));
                    Assert.That(lb.AssignedLimitBreak(user), Is.Null);
                }
                if (probe.Crossed(144.9f))
                {
                    Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(spent && mode != "locked" ? 0 : bars));
                    party.LimitBreak.SetLocked(false);
                    var action = LimitBreakHandler.ActionId(user.Proxy!.ClassJob, bars);
                    Assert.That(run.Twins!.FirstM!.Health, Is.EqualTo(healthAtDecision -
                        (spent ? lb.LimitBreakDamage(action, run.Twins.FirstM) : 0)));
                    Assert.That(lb.AssignedLimitBreak(user), Is.Null);
                    ++checks;
                }
                if (probe.Crossed(145)) run.Twins!.FirstM!.ApplyDamage(uint.MaxValue, 75, source: primary);
                if (probe.Crossed(181))
                {
                    party.LimitBreak.Set(3);
                    Assert.That(lb.AssignedLimitBreak(primary), Is.Null);
                    run.Boss!.ApplyDamage(uint.MaxValue, 75, source: primary);
                    ++checks;
                }
                if (probe.Crossed(233))
                {
                    Assert.That(run.P4, Is.Not.Null);
                    Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
                    Assert.That(lb.AssignedLimitBreak(primary)?.Enemy, Is.SameAs(spent ? null : run.Boss));
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(mode == "manual-seat" ? 3 : 5), result.ToString());
    }
}

public sealed partial class TopPlayerCombatTests
{
    [Test, Explicit("Keep the earned gauge and recasts from the opening through Blue Screen.")]
    public void DefaultPartyCanCarryTheTwinDecisionThroughBlueScreen() =>
        Playback(TopControlDuty.StackChasesFire, 635, 540, run => run.Phase == TopZone.P5, checkP2Effects: true);

    [Test, Explicit("Observe a real pause and restart on the delegated party's original job clocks.")]
    public void PantokratorPartyWaitsForRecastsBeforeTheLastAttacks()
    {
        using var session = new Session(health: TopRun.BeetleHealth, opening: TopControlDuty.PantokratorStack, countdown: true);
        Plugin.Config.AiAutoStop = true;
        var encounter = (ICombatEncounter90)session.Run;
        var tank = session.Game.World.Party.Get(MainTank)!;
        var player = session.Game.Player!;
        float? heldAt = null, resumedAt = null;
        var model = session.Runtime.RoomPlayerModel;
        while (session.CombatTime < 65 && !session.Run.InTwins && !session.Game.Paused)
        {
            session.Frames(1);
            if (session.Run.InTwins) break;
            var waiting = encounter.HoldsOffense(tank);
            Assert.That(encounter.HoldsOffense(player), Is.EqualTo(waiting));
            if (waiting) heldAt ??= session.Game.Events.Elapsed;
            else if (heldAt != null) resumedAt ??= session.Game.Events.Elapsed;
        }
        TestContext.Progress.WriteLine($"Hold {heldAt:F2}–{resumedAt:F2}, P2 at {session.CombatTime:F2}");
        Assert.That(session.Run.InTwins, Is.True);
        Assert.That(resumedAt - heldAt, Is.GreaterThan(2));
        Assert.That(session.Runtime.RotationTrace.Where(a => a.Gcd && !a.Healing &&
            a.At > heldAt + 2.5f && a.At < resumedAt), Is.Empty);
        Assert.That(session.Runtime.RoomPlayerModel, Is.SameAs(model));
        Assert.That(session.CombatTime, Is.InRange(TopPantokrator.Enrage - 1, TopPantokrator.Enrage + 5));
    }
}
