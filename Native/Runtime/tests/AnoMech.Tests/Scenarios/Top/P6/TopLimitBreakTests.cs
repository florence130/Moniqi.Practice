using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P4;
using AnoMech.Scenarios.Top.P6;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopLimitBreakTests
{
    [Test]
    public void OnlyTheLastP4StackOpensThePreP6MeleeLimitBreakWindow()
    {
        foreach (var checkpoint in new[] { TopCheckpoint.Monitors, TopCheckpoint.P4, TopCheckpoint.P5 })
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: checkpoint);
            var at = checkpoint switch
            {
                TopCheckpoint.Monitors => 16,
                TopCheckpoint.P4 => TopP4.CheckAt - 10,
                _ => 3
            };
            var checkedGauge = false;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
            {
                CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = at + .2f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (!probe.Crossed(at)) return;
                    var party = probe.World.Party;
                    if (checkpoint == TopCheckpoint.P5) party.LimitBreak.Set(3);
                    Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(3));
                    Assert.That(run.Boss!.Targetable, Is.True);
                    var encounter = party.LimitBreakEncounter!;
                    foreach (var member in party.AllMembers())
                    {
                        var assigned = checkpoint == TopCheckpoint.P4 && member == party.GetByJobSeat(MeleeDpsA);
                        Assert.That(encounter.AssignedLimitBreak(member)?.Enemy, Is.SameAs(assigned ? run.Boss : null));
                    }
                    checkedGauge = true;
                }
            });
            Assert.That(checkedGauge && result.Passed, Is.True, result.ToString());
        }
    }

    [TestCase(190.1f)]
    [TestCase(192.5f)]
    public void RangedFlareMovesOnlyAfterTheLateMeteorLimitBreakReleases(float readyAt)
    {
        var run = new TopP6Opening();
        var started = false;
        var placed = false;
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 0, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = 202,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var phase = run.P6!;
                var party = probe.World.Party;
                var ranged = party.GetByJobSeat(PhysRangedDps)!;
                if (probe.Crossed(186))
                {
                    Assert.That(phase.Flares, Does.Contain(((ISimPartyMember)ranged).Role));
                    Assert.That(phase.Breaks, Has.Count.EqualTo(4));
                    party.LimitBreak.SetBotUsageDisabled(true);
                }
                if (probe.Crossed(readyAt)) party.LimitBreak.SetBotUsageDisabled(false);
                if (probe.Crossed(readyAt + .15f))
                {
                    Assert.That(party.IsUsingLimitBreak(ranged), Is.True);
                    started = true;
                }
                if (!probe.Crossed(TopP6.FlareHit - .1f)) return;
                Assert.That(phase.Breaks, Has.Count.EqualTo(5));
                Assert.That(phase.Breaks[4].User, Is.SameAs(ranged));
                Assert.That(phase.Breaks[4].At, Is.InRange(readyAt + 4.45f, readyAt + 4.65f));
                Assert.That(Vector3.Distance(ranged.Position, new(0, 0, -18.5f)), Is.LessThan(.2f));
                placed = true;
            }
        });
        Assert.That(started && placed && result.Passed, Is.True, result.ToString());
        Assert.That(run.P6!.MeteorsCleared, Is.True);
    }

    [Test]
    public void ManualTankReleaseProtectsThePartyOnceAndDoesNotSpendTheLaterBuff()
    {
        var run = new TopP6Opening();
        var handler = new LimitBreakHandler();
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MainTank, StopAt = 15, WriteArtifactsOnFailure = false,
            Takeovers = [new(3, null)], UserActionsEnabled = true,
            Probe = probe =>
            {
                var party = probe.World.Party;
                var player = probe.Game.Player!;
                if (probe.Crossed(8))
                {
                    Assert.That(party.IsBotDriven(player), Is.False);
                    Assert.That(run.P6!.Breaks, Is.Empty);
                    var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 4240,
                        player.GameObjectId.Id, SourceSequence: 37);
                    handler.OnAction(action);
                    handler.OnAction(action);
                    Assert.That(run.P6.Breaks.Single().User, Is.SameAs(player));
                    Assert.That(party.LimitBreak.FilledBars, Is.Zero);
                    Assert.That(party.AllMembers().Any(m => m.FindStatus(863, player.GameObjectId) != null), Is.False);
                    ++checks;
                }
                if (probe.Crossed(11))
                {
                    Assert.That(party.AllMembers().All(m => m.FindStatus(863, player.GameObjectId) != null), Is.True);
                    ++checks;
                }
                if (probe.Crossed(14.75f))
                {
                    Assert.That(party.AllMembers().All(m => m.HasStatus(StatusId.BrilliantDynamis)), Is.True);
                    Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(1));
                    Assert.That(run.P6!.Breaks.Count, Is.EqualTo(1));
                    ++checks;
                }
            }
        });
        Assert.That(checks == 3 && result.Passed, Is.True, result.ToString());
    }

    [Test]
    public void TakingControlOfTheOpeningTankLeavesThePartyButtonToThePlayer()
    {
        var run = new TopP6Opening();
        var checkedBeforeHit = false;
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MainTank, StopAt = 14, WriteArtifactsOnFailure = false,
            Takeovers = [new(3, null)],
            Probe = probe =>
            {
                if (!probe.Crossed(11)) return;
                Assert.That(probe.World.Party.LimitBreak.FilledBars, Is.EqualTo(3));
                Assert.That(run.P6!.Breaks, Is.Empty);
                Assert.That(probe.World.Party.LimitBreakEncounter!.AssignedLimitBreak(probe.Game.Player!), Is.Null);
                checkedBeforeHit = true;
            }
        });
        Assert.That(checkedBeforeHit, Is.True, result.ToString());
        Assert.That(result.Deaths.Count(d => d.ActionId == ActionId.CosmoMemory), Is.EqualTo(8), result.ToString());
    }

    [TestCase("edited")]
    [TestCase("locked")]
    [TestCase("lost-status")]
    public void RefundHonorsTheCurrentGaugeAndOriginalDynamis(string operation)
    {
        var run = new TopP6Opening();
        var checks = 0;
        float? released = null;
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = RegenHealer, StopAt = 169.3f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var party = probe.World.Party;
                var gauge = party.LimitBreak;
                var melee = probe.Member(MeleeDpsB)!;
                if (released == null && run.P6!.Breaks.Count == 2)
                {
                    var second = run.P6.Breaks[1];
                    Assert.That(second.User, Is.SameAs(melee));
                    Assert.That(second.At, Is.InRange(157.8f, 164f));
                    Assert.That(gauge.FilledBars, Is.Zero);
                    Assert.That(melee.HasStatus(StatusId.BrilliantDynamis), Is.True);
                    released = second.At;
                    gauge.SetBotUsageDisabled(true);
                    if (operation == "edited") gauge.SetManualUnits(1_234);
                    if (operation == "locked") gauge.SetLocked(true);
                    if (operation == "lost-status") melee.RemoveStatus(StatusId.BrilliantDynamis);
                    ++checks;
                }
                if (released is not { } at) return;
                if (probe.Crossed(at + 4.98f))
                {
                    Assert.That(melee.HasStatus(StatusId.BrilliantDynamis), Is.EqualTo(operation != "lost-status"));
                    Assert.That(melee.HasStatus(StatusId.SparkOfDynamis), Is.False);
                    ++checks;
                }
                if (probe.Crossed(at + 5.1f))
                {
                    Assert.That(run.P6!.Breaks, Has.Count.EqualTo(2));
                    Assert.That(gauge.FilledBars, Is.Zero);
                    if (operation == "edited") Assert.That(gauge.CurrentUnits, Is.InRange(1_234, 1_674));
                    Assert.That(melee.HasStatus(StatusId.BrilliantDynamis), Is.False);
                    Assert.That(melee.HasStatus(StatusId.SparkOfDynamis), Is.EqualTo(operation != "lost-status"));
                    ++checks;
                }
            }
        });
        Assert.That(checks == 3 && result.Passed, Is.True, result.ToString());
    }

    [Test]
    public void MeleeLimitBreakDoesNotPredictAnotherBurstInTheNextFewSeconds()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P6);
        var handler = new LimitBreakHandler();
        PlayerAction? cast = null;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = 9,
            WriteArtifactsOnFailure = false, UserActionsEnabled = true,
            Probe = probe =>
            {
                var world = probe.World;
                var boss = run.Boss!;
                double? Estimate() => boss.EstimatedTargetableSeconds(world.DamageContext, world.Events.Elapsed);
                if (probe.Crossed(1))
                {
                    world.Party.LimitBreak.SetBotUsageDisabled(true);
                    Assert.That(Estimate(), Is.Null);
                    cast = new(PlayerActionStep.CastStarted, ActionType.Action, 4242, boss.GameObjectId.Id, 4.5f, 51);
                    handler.OnEncounterCastStart(cast);
                }
                if (probe.Crossed(2) || probe.Crossed(4) || probe.Crossed(6))
                    boss.ApplyDamage(10_000, 31, source: world.Party.Get(MainTank));
                if (probe.Crossed(5.5f)) handler.OnAction(cast! with { Step = PlayerActionStep.Resolved });
                if (probe.Crossed(7))
                {
                    Assert.That(Estimate(), Is.Positive);
                    ++checks;
                }
                if (probe.Crossed(8.5f))
                {
                    Assert.That(boss.Health, Is.EqualTo(TopP6.Health - 30_000 - 466_769));
                    Assert.That(Estimate(), Is.Null);
                    Assert.That(world.SimEvents.Meter.Capture(world.Events.Elapsed).rows.Single(r => r.role == 8).damage,
                        Is.EqualTo(466_769));
                    ++checks;
                }
            }
        });
        Assert.That(checks == 2 && result.Passed, Is.True, result.ToString());
    }

    [TestCase("confirmed")]
    [TestCase("wrong-sequence")]
    [TestCase("zero-receipt")]
    [TestCase("interrupted")]
    [TestCase("replaced-window")]
    [TestCase("reopened-after-release")]
    [TestCase("hidden-after-release")]
    [TestCase("wrong-target")]
    [TestCase("changed-gauge")]
    public void ManualMeleeRequiresTheOriginalCastAndOneSuccessfulRelease(string operation)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P6);
        var handler = new LimitBreakHandler();
        PlayerAction? input = null;
        SimEnemy? decoy = null;
        var verified = false;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = 9,
            WriteArtifactsOnFailure = false, UserActionsEnabled = true,
            Probe = probe =>
            {
                var world = probe.World;
                var player = probe.Game.Player!;
                var boss = run.Boss!;
                if (probe.Crossed(1))
                {
                    world.Party.LimitBreak.SetBotUsageDisabled(true);
                    decoy = world.SpawnEnemy(new(BNpcBaseId.AlphaOmega, BNpcNameId.AlphaOmega, Level,
                        Targetable: true, MaxHealth: TopP6.Health));
                    Assert.That(world.Party.LimitBreakEncounter!.LimitBreakTargets(player), Is.EqualTo(new[] { boss }));
                    ((FakeBattleChara)player.Proxy!).ActionEffectReceiptOverride =
                        e => e.ActionId == 4242 && operation == "zero-receipt" ? 0u : null;
                    input = new(PlayerActionStep.CastStarted, ActionType.Action, 4242, boss.GameObjectId.Id, 4.5f, 51);
                    handler.OnEncounterCastStart(input);
                }
                if (probe.Crossed(3))
                {
                    if (operation == "interrupted") handler.OnCastInterrupted(ActionType.Action, 4242);
                    if (operation == "replaced-window") { boss.SetTargetable(false); boss.SetTargetable(true); }
                    if (operation == "changed-gauge") world.Party.LimitBreak.SetManualUnits(30_000);
                }
                if (probe.Crossed(5.5f))
                {
                    var resolved = input! with
                    {
                        Step = PlayerActionStep.Resolved,
                        TargetId = operation == "wrong-target" ? decoy!.GameObjectId.Id : boss.GameObjectId.Id,
                        SourceSequence = operation == "wrong-sequence" ? (ushort)52 : (ushort)51
                    };
                    handler.OnAction(resolved);
                    handler.OnAction(resolved);
                    Assert.That(boss.Health, Is.EqualTo(TopP6.Health));
                }
                if (probe.Crossed(6) && operation is "reopened-after-release" or "hidden-after-release")
                {
                    boss.SetTargetable(false);
                    if (operation == "reopened-after-release") boss.SetTargetable(true);
                }
                if (probe.Crossed(8.5f))
                {
                    var released = operation is "confirmed" or "reopened-after-release" or "hidden-after-release";
                    Assert.That(run.P6!.Breaks.Count, Is.EqualTo(released ? 1 : 0));
                    Assert.That(boss.Health, Is.EqualTo(TopP6.Health - (operation == "confirmed" ? 466_769u : 0u)));
                    Assert.That(decoy!.Health, Is.EqualTo(TopP6.Health));
                    Assert.That(world.Party.LimitBreak.FilledBars, Is.EqualTo(released ? 0 : 3));
                    verified = true;
                }
            }
        });
        Assert.That(verified && result.Passed, Is.True, result.ToString());
    }

    [TestCase("disabled")]
    [TestCase("two-bars")]
    [TestCase("rejected")]
    public void MemoryChecksReceivedProtectionInsteadOfThePlannedButton(string failure)
    {
        var run = new TopP6Opening();
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = 14, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(1)) return;
                var party = probe.World.Party;
                if (failure == "two-bars") party.LimitBreak.SetManualUnits(20_000);
                if (failure == "disabled") party.LimitBreak.SetBotUsageDisabled(true);
                if (failure == "rejected")
                    ((FakeBattleChara)party.Get(MainTank)!.Proxy!).ActionEffectReceiptOverride =
                        e => e.ActionId == 4240 ? 0u : null;
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString());
        Assert.That(result.Deaths.Count(d => d.ActionId == ActionId.CosmoMemory), Is.EqualTo(8), result.ToString());
    }

    [TestCase(true)]
    [TestCase(false)]
    public void ManualGroundLimitBreakKeepsItsPointAndCanMissTheOriginalTargets(bool centered)
    {
        var run = new TopP6Opening();
        var handler = new LimitBreakHandler();
        PlayerAction? input = null;
        var verified = false;
        var result = ScenarioRun.Execute(typeof(TopP6Opening), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = CasterDps, StopAt = 187.4f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(177))
                    probe.World.Party.LimitBreak.SetBotUsageDisabled(true);
                if (probe.Crossed(179))
                {
                    var local = new Vector3(0, 0, centered ? 0 : 11);
                    Assert.That(Vector3.Distance(probe.Game.Player!.Position, local), Is.LessThan(25));
                    var pos = probe.World.Coordinates.ToGlobal(local);
                    input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 205, 0xE0000000,
                        4.5f, 37, pos);
                    handler.OnEncounterCastStart(input);
                }
                if (probe.Crossed(183.5f))
                    handler.OnAction(input! with { Step = PlayerActionStep.Resolved });
                if (probe.Crossed(187))
                {
                    var meteors = run.P6!.Meteors.Where(m => m.BNpcBaseId == BNpcBaseId.CosmoMeteor).ToArray();
                    Assert.That(run.P6.Breaks.Count(b => b.Action == 205), Is.EqualTo(1));
                    Assert.That(meteors.Single(m => m.Position.Z > 0).Health, Is.EqualTo(TopP6.MeteorHealth - 274_253u));
                    Assert.That(meteors.Single(m => m.Position.Z < 0).Health,
                        Is.EqualTo(TopP6.MeteorHealth - (centered ? 274_253u : 0u)));
                    verified = true;
                }
            }
        });
        Assert.That(verified && result.Passed, Is.True, result.ToString());
    }
}
