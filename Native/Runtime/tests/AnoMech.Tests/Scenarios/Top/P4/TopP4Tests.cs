using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P3;
using AnoMech.Scenarios.Top.P4;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopP4Tests
{
    [Test]
    public void ThreeVolleysUseTheBaitedHeadingsTwoExpandingRingsAndSixStacks()
    {
        var repeated = false;
        for (var seed = 0; seed < 24; ++seed)
        {
            var queries = new List<AoeQuery>();
            var run = new TopP4Opening();
            ScenarioRun result;
            AoeQuery.Evaluated += queries.Add;
            try
            {
                result = ScenarioRun.Execute(typeof(TopP4Opening), 0, seed, new()
                {
                    CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                    StopAt = TopP4.BlueScreen + 10.5f, WriteArtifactsOnFailure = false,
                    Probe = probe =>
                    {
                        if (!probe.Crossed(1)) return;
                        Assert.That(run.Phase, Is.SameAs(TopZone.P4));
                        var marks = Enumerable.Range(0, 3).Select(run.P4!.State.Marked).ToArray();
                        Assert.That(marks.All(p => p.First != p.Second), Is.True);
                        repeated |= marks.SelectMany(p => new[] { p.First, p.Second }).Distinct().Count() < 6;
                    }
                });
            }
            finally { AoeQuery.Evaluated -= queries.Add; }
            Assert.That(result.Passed, Is.True, () => $"seed {seed}\n{result}\n{string.Join("\n", result.Warnings.TakeLast(4))}");
            Assert.That(result.Warnings.Where(w => w.Contains("threw")), Is.Empty);
            Placement[] Origins(uint id) => queries.Where(q => q.ActionId == id).Select(q => q.Source).ToArray();
            var first = Origins(ActionId.WaveCannonP4Protean);
            Assert.That(first, Has.Length.EqualTo(24));
            Assert.That(Origins(ActionId.WaveCannonP4Repeat), Is.EqualTo(first));
            Assert.That(Origins(ActionId.WaveCannonP4Stack), Has.Length.EqualTo(6));
            foreach (var wave in TopActions.WaveRepeater) Assert.That(Origins(wave.ActionId), Has.Length.EqualTo(2));
            Assert.That(Origins(ActionId.BlueScreenEffect), Has.Length.EqualTo(1));
            Assert.That(Origins(ActionId.BlueScreenFail), Is.Empty);
        }
        Assert.That(repeated, Is.True);
    }

    [Test]
    public void SameSideMarkersSwapTheLowerSeatWithTheOtherMeleeInEitherOrder()
    {
        PartyRole[] left = [MainTank, PhysRangedDps, RegenHealer, MeleeDpsA];
        PartyRole[] right = [OffTank, CasterDps, ShieldHealer, MeleeDpsB];
        foreach (var a in Enum.GetValues<PartyRole>())
        foreach (var b in Enum.GetValues<PartyRole>().Where(r => r != a))
        {
            var stack = TopP4Ai.Stack((a, b), 9.5f);
            var west = Enum.GetValues<PartyRole>().Where(r => stack[(int)r]!.Value.X < 0).ToArray();
            Assert.That(west, Has.Length.EqualTo(4));
            Assert.That(west.Contains(a), Is.Not.EqualTo(west.Contains(b)));
            var expected = left.ToHashSet();
            if (left.Contains(a) && left.Contains(b))
            {
                expected.Remove(left.Last(r => r == a || r == b));
                expected.Add(MeleeDpsB);
            }
            if (right.Contains(a) && right.Contains(b))
            {
                expected.Remove(MeleeDpsA);
                expected.Add(right.Last(r => r == a || r == b));
            }
            Assert.That(west, Is.EquivalentTo(expected));
        }
    }

    [Test]
    public void LeavingTheAssignedStackCausesADeath()
    {
        var pair = new TopP4State(new Rng(635)).Marked(0);
        var leaving = Enum.GetValues<PartyRole>().First(r => r != pair.First && r != pair.Second);
        var result = ScenarioRun.Execute(typeof(TopP4Opening), 0, 635, new()
        {
            StopAt = TopP4.StackAt(0) + 1.5f, PlayerRole = leaving,
            Takeovers = [new(TopP4.StackAt(0) - 1.5f, new(0, 13))],
            WriteArtifactsOnFailure = false
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.WaveCannonP4Stack), Is.True, result.ToString());
    }

    [Test]
    public void RemainingOnTheOriginalLineDiesToTheRepeatEvenAfterTheOtherSevenLeave()
    {
        var result = ScenarioRun.Execute(typeof(TopP4Opening), 0, 635, new()
        {
            StopAt = TopP4.StackAt(0) + 1.5f, PlayerRole = MeleeDpsA,
            Takeovers = [new(TopP4.FirstProtean + .05f, null)], WriteArtifactsOnFailure = false
        });
        Assert.That(result.Deaths.Any(d => d.Role == MeleeDpsA && d.ActionId == ActionId.WaveCannonP4Repeat),
            Is.True, result.ToString());
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BlueScreenChecksTheShortHealthBarAndClosesAdmission(bool pass)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P4);
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = TopP4.BlueScreen + 10.5f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(1))
                {
                    Assert.That(run.Boss!.MaxHealth, Is.EqualTo(TopRun.P4Health));
                    Assert.That(run.Boss.Health, Is.EqualTo(TopRun.P4Health));
                    Assert.That(run.Boss.HasStatus(StatusId.BeyondLimits), Is.True);
                    probe.Member(MainTank)!.AddStatus(StatusId.DebugUnderflow, 9999);
                    ++checks;
                }
                if (probe.Crossed(TopP4.BlueScreen + 7.6f))
                {
                    var left = TopRun.P4Health / 5 + (pass ? 0u : 1u);
                    run.Boss!.ApplyDamage(run.Boss.Health - left, 75, source: probe.Game.Player);
                    ++checks;
                }
                if (probe.Crossed(TopP4.BlueScreen + 7.8f))
                {
                    Assert.That(((ICombatEncounter90)run).HoldsOffense(probe.Member(MeleeDpsB)!), Is.EqualTo(pass));
                }
                if (probe.Crossed(TopP4.BlueScreen + 8.25f))
                {
                    Assert.That(run.P4!.Passed, Is.EqualTo(pass));
                    Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Game.Player!), Is.Empty);
                    Assert.That(probe.Member(MainTank)!.HasStatus(StatusId.DebugUnderflow), Is.False);
                    ++checks;
                }
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString());
        Assert.That(checks, Is.EqualTo(3), result.ToString());
        Assert.That(result.Deaths.Count(d => d.ActionId == ActionId.BlueScreenFail), Is.EqualTo(pass ? 0 : 8), result.ToString());
        Assert.That(result.Passed, Is.EqualTo(pass), result.ToString());
    }

    [Test]
    public void KillingBlowDuringIonEffluxKeepsTheActorAndRetiresTheOldWindow()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.Monitors);
        SimEnemy? actor = null;
        long revision = 0;
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = 44, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(22))
                {
                    actor = run.Boss!;
                    Assert.That(actor.Casting.IsCasting, Is.True);
                    Assert.That(actor.MaxHealth, Is.EqualTo(TopRun.FinalHealth));
                    revision = actor.TargetabilityRevision;
                    actor.ApplyDamage(uint.MaxValue, 75, source: probe.Game.Player);
                    ++checks;
                }
                if (probe.Crossed(23))
                {
                    Assert.That(run.Phase, Is.SameAs(TopZone.P4));
                    Assert.That(run.Monitors, Is.Null);
                    Assert.That(run.Boss!.Health, Is.EqualTo(1));
                    Assert.That(run.Boss.Proxy!.ModelState, Is.EqualTo(4));
                    Assert.That(run.Boss.Targetable, Is.False);
                    Assert.That(((ICombatEncounter90)run).TargetReturnsIn, Is.EqualTo(TopP4.RebootAt - 1).Within(.1));
                    Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Game.Player!), Is.Empty);
                    run.OnActionResolved(new(TopActions.IonEfflux, actor!, default, [], [], [], 0));
                    Assert.That(((ICombatEncounter90)run).TargetReturnsIn, Is.EqualTo(TopP4.RebootAt - 1).Within(.1));
                    ++checks;
                }
                if (probe.Crossed(30))
                {
                    Assert.That(run.P4, Is.Not.Null);
                    Assert.That(run.Boss, Is.SameAs(actor));
                    Assert.That(run.Boss!.MaxHealth, Is.EqualTo(TopRun.P4Health));
                    Assert.That(run.Boss.Health, Is.EqualTo(TopRun.P4Health));
                    Assert.That(run.Boss.TargetabilityRevision, Is.GreaterThan(revision));
                    Assert.That(((ICombatEncounter90)run).TargetReturnsIn, Is.Null);
                    Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { actor }));
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.OmegaFinal), Is.EqualTo(1));
                    ++checks;
                }
                if (probe.Crossed(38))
                {
                    var fake = (FakeBattleCharas)Natives.BattleCharas;
                    Assert.That(actor!.Proxy!.ModelState, Is.EqualTo(0x0B));
                    foreach (var action in new[] { ActionId.FinalCollapse, ActionId.FinalReboot, ActionId.RebootVisual })
                    {
                        var release = fake.ActionEffects.Single(e => e.Effect.ActionId == action);
                        Assert.That(release.Source, Is.EqualTo(actor.EntityId));
                        Assert.That(release.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(actor.EntityId));
                    }
                    Assert.That(fake.Timeline.Rows.Count(r => r["kind"] == "map_effect" && r["id"] == "20" &&
                        r["detail"].EndsWith("flags=0x20001")), Is.EqualTo(1));
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(4), result.ToString());
    }
}
