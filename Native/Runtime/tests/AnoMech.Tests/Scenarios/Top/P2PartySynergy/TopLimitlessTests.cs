using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P2PartySynergy;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopLimitlessTests
{
    private const float At = TopP2Twins.LimitlessAt;

    [Test]
    public void MaleFollowsHisTankThenLimitlessUsesBothLinesAndTheCenterStack()
    {
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopTwinsOpening), 0, 635, new()
        {
            WriteArtifactsOnFailure = false, StopAt = At + 34,
            Probe = probe =>
            {
                var twins = ((TopRun)probe.Game.ActiveScenario!).Twins!;
                if (probe.Crossed(65))
                {
                    Assert.That(twins.FirstF!.Position.Length(), Is.EqualTo(13).Within(.1f));
                    ++checks;
                }
                if (probe.Crossed(73))
                {
                    var male = twins.FirstF!;
                    Assert.That(twins.FirstM!.Position.Length(), Is.LessThan(.1f));
                    Assert.That(male.Position.Length(), Is.InRange(.35f, 6f));
                    ++checks;
                }
                if (probe.Crossed(At + 11.7f))
                {
                    var male = twins.FirstF!;
                    var passage = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
                        .Single(e => e.Effect.ActionId == ActionId.PassageOfArms);
                    Assert.That(passage.Source, Is.EqualTo(male.EntityId));
                    Assert.That(passage.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(male.EntityId));
                    Assert.That(male.Proxy!.ModelState, Is.EqualTo(0x1F));
                    Assert.That(male.FindStatus(StatusId.PassageOfArms)?.Stacks, Is.EqualTo(554));
                    ++checks;
                }
                if (probe.Crossed(At + 18.05f))
                {
                    var state = twins.Limitless!.State;
                    Assert.That(state.NorthLine!.B, Is.SameAs(probe.Member(MainTank)));
                    Assert.That(state.SouthLine!.B, Is.SameAs(probe.Member(OffTank)));
                    Assert.That(probe.Member(MainTank)!.Position.Z, Is.LessThan(-12));
                    Assert.That(probe.Member(OffTank)!.Position.Z, Is.GreaterThan(12));
                    ++checks;
                }
                if (probe.Crossed(At + 24) || probe.Crossed(At + 25.7f))
                {
                    var swordIds = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
                        .Where(e => e.Effect.ActionId is ActionId.BladedanceSwingF or ActionId.BladedanceSwingM)
                        .Select(e => e.Source).ToArray();
                    Assert.That(swordIds.Distinct().Count(), Is.EqualTo(2));
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && swordIds.Contains(e.EntityId)),
                        Is.EqualTo(probe.Time < At + 25 ? 2 : 0));
                    ++checks;
                }
                if (probe.Crossed(At + 32.35f))
                {
                    var state = twins.Limitless!.State;
                    Assert.That(state.Charged, Is.AnyOf(MainTank, OffTank));
                    foreach (var (role, actor) in probe.World.Party.FilledSlots())
                    {
                        var away = state.Meteors.Contains(role) || state.Charged == role;
                        Assert.That(actor.Position.Length() > 6, Is.EqualTo(away), role.ToString());
                    }
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed && checks == 7, Is.True, result.ToString());
    }

    [Test]
    public void TargetForecastFollowsTheActualPassageAndLaserShowerFrames()
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var encounter = (ICombatEncounter90)run;
        float? passage = null;
        var checkedCast = false;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, WriteArtifactsOnFailure = false, StopAt = At + 11,
            Probe = probe =>
            {
                var twins = run.Twins!;
                if (twins.Limitless is not { } phase || checkedCast) return;
                var now = probe.World.Events.Elapsed;
                var female = twins.FirstM!;
                var male = twins.FirstF!;
                passage ??= now + TopP2Limitless.PassageAt;
                if (!phase.PassageStarted)
                {
                    Assert.That(now + encounter.TargetWindowRemaining(female), Is.EqualTo(passage.Value).Within(.001f));
                    return;
                }
                Assert.That(now, Is.InRange(passage.Value, passage.Value + ScenarioRun.FrameSeconds + .001f));
                Assert.That(female.HasStatus(StatusId.Invincibility), Is.True);
                Assert.That(encounter.TargetWindowRemaining(male), Is.EqualTo(60 - CastSpec.ActionEffectOffset).Within(.001f));
                checkedCast = true;
            }
        });
        Assert.That(checkedCast && result.Passed, Is.True, result.ToString());
    }

    [Test]
    public void TethersArrowChargeAndStackResolveForEverySeat()
    {
        var patterns = new HashSet<(int, int)>();
        var charged = new HashSet<PartyRole>();
        var errors = new List<string>();
        for (var seed = 0; seed < 32; ++seed)
        {
            var checks = 0;
            var queries = new List<AoeQuery>();
            AoeQuery.Evaluated += queries.Add;
            ScenarioRun result;
            try
            {
                result = ScenarioRun.Execute(typeof(TopTwinsOpening), 0, seed, new()
                {
                    PlayerRole = (PartyRole)(seed % 8), WriteArtifactsOnFailure = false,
                    Probe = probe =>
                    {
                        if (probe.Time < At + 1) return;
                        var twins = ((TopRun)probe.Game.ActiveScenario!).Twins!;
                        var state = twins.Limitless!.State;
                        if (probe.Crossed(At + 10.53f))
                        {
                            var bait = new Vector3(2.8701f, 0, -6.9291f);
                            foreach (var member in probe.World.Party.ActiveMembers())
                                Assert.That(Vector3.Distance(member.Position, bait), Is.LessThan(.15f));
                            Assert.That(state.Arrow!.Value.Rotation, Is.EqualTo(state.Sagittarius.Face(bait).Rotation).Within(.01));
                            ++checks;
                        }
                        if (probe.Crossed(At + 18.05f))
                        {
                            Assert.That(state.NorthLine!.B, Is.SameAs(probe.Member(MainTank)));
                            Assert.That(state.SouthLine!.B, Is.SameAs(probe.Member(OffTank)));
                            patterns.Add((Math.Sign(state.North.Position.X), (int)MathF.Round(state.Sagittarius.Rotation * 100)));
                            ++checks;
                        }
                        if (probe.Crossed(At + 29.8f))
                        {
                            Assert.That(state.Charged, Is.AnyOf(MainTank, OffTank));
                            charged.Add(state.Charged!.Value);
                            Assert.That(state.Meteors.Distinct().Count(), Is.EqualTo(3));
                            Assert.That(state.Meteors.Any(r => r.IsTank()), Is.False);
                            ++checks;
                        }
                        if (probe.Crossed(At + 33f))
                        {
                            var marked = probe.World.Party.FilledSlots()
                                .Where(s => s.member.HasStatus(StatusId.TwiceComeRuin)).Select(s => s.role);
                            Assert.That(marked, Is.EquivalentTo(Enum.GetValues<PartyRole>().Except(state.Meteors)));
                            ++checks;
                        }
                        if (probe.Crossed(At + 44.7f))
                        {
                            Assert.That(probe.World.Children.OfType<SimTether>().Any(t => t.IsActive), Is.False);
                            Assert.That(probe.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
                                e.BNpcBaseId is BNpcBaseId.OmegaHelper or BNpcBaseId.OpticalUnit or
                                    BNpcBaseId.OmegaFClone or BNpcBaseId.OmegaMClone), Is.Empty);
                            ++checks;
                        }
                    }
                });
            }
            finally { AoeQuery.Evaluated -= queries.Add; }
            if (!result.Passed || checks != 5 || result.Warnings.Any(w => w.Contains("threw")))
                errors.Add(result.ToString());
            else
            {
                Assert.That(queries.Count(q => q.ActionId == ActionId.SagittariusArrow), Is.EqualTo(1));
                Assert.That(queries.Count(q => q.ActionId == ActionId.BladedanceHit), Is.EqualTo(2));
                Assert.That(queries.Count(q => q.ActionId == ActionId.OptimizedMeteorHit), Is.EqualTo(3));
                Assert.That(queries.Count(q => q.ActionId == ActionId.BeyondDefenseAOE), Is.EqualTo(1));
                Assert.That(queries.Count(q => q.ActionId == ActionId.PilePitch), Is.EqualTo(1));
                Assert.That(queries.Count(q => q.ActionId == ActionId.CosmoMemoryP2), Is.EqualTo(1));
            }
        }
        Assert.That(errors, Is.Empty, () => string.Join("\n", errors.Take(4)));
        Assert.That(patterns, Has.Count.EqualTo(8));
        Assert.That(charged, Is.EquivalentTo(new[] { MainTank, OffTank }));
    }

    [Test]
    public void ProtectionEndsOnlyWithTheActualMaleAndTheFemaleMustFallBeforeEnrage()
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var encounter = (ICombatEncounter90)run;
        var steps = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, WriteArtifactsOnFailure = false, StopAt = At + 70,
            Probe = probe =>
            {
                var actor = probe.Member(MeleeDpsA)!;
                if (probe.Crossed(At + 4))
                {
                    Assert.That(encounter.TargetsFor(actor), Has.Count.EqualTo(1));
                    ++steps;
                }
                if (probe.Crossed(At + 6))
                {
                    Assert.That(encounter.TargetsFor(actor), Has.Count.EqualTo(2));
                    Assert.That(probe.World.Party.AllMembers().Any(p =>
                        p.HasStatus(StatusId.PacketFilterM) || p.HasStatus(StatusId.PacketFilterF)), Is.False);
                    ++steps;
                }
                if (probe.Crossed(At + 37))
                {
                    var male = run.Twins!.FirstF!;
                    var female = run.Twins.FirstM!;
                    Assert.That(encounter.TargetsFor(actor), Is.EqualTo(new[] { male }));
                    Assert.That(female.HasStatus(StatusId.Invincibility), Is.True);
                    Assert.That(encounter.QuoteDamage(actor, female).State, Is.EqualTo(CombatDamageAdmissionState.Denied));
                    male.ApplyDamage(male.Health - 2, 75, source: actor);
                    ++steps;
                }
                if (probe.Crossed(At + 38))
                {
                    Assert.That(run.Twins!.FirstM!.HasStatus(StatusId.Invincibility), Is.True);
                    run.Twins.FirstF!.ApplyDamage(1, 75, source: actor);
                    ++steps;
                }
                if (probe.Crossed(At + 39))
                {
                    Assert.That(run.Twins!.FirstM!.HasStatus(StatusId.Invincibility), Is.False);
                    Assert.That(encounter.TargetsFor(actor), Is.EqualTo(new[] { run.Twins.FirstM }));
                    Assert.That(run.Twins.FirstF!.Targetable, Is.False);
                    Assert.That(run.Twins.FirstF.HasStatus(StatusId.PassageOfArms), Is.False);
                    ++steps;
                }
                if (probe.Crossed(At + 67))
                {
                    var last = run.Twins!.FirstM!;
                    Assert.That(last.Casting.IsCasting, Is.True);
                    last.ApplyDamage(uint.MaxValue, 75, source: actor);
                    ++steps;
                }
                if (probe.Crossed(At + 67.2f))
                {
                    Assert.That(encounter.TargetsFor(actor), Is.Empty);
                    ++steps;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(steps, Is.EqualTo(7), result.ToString());
    }

    [Test]
    public void LeavingOneTwinAliveDoesNotPassTheDamageCheck()
    {
        var run = new TopRun(TopRun.BeetleHealth, startAtTwins: true);
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(At + 46))
                    run.Twins!.FirstF!.ApplyDamage(uint.MaxValue, 75, source: probe.Member(MainTank));
            }
        });
        Assert.That(result.Deaths.Select(d => d.ActionId), Has.Exactly(8).EqualTo(ActionId.LaserShower), result.ToString());
    }

    [Test]
    public void ManualPlayerCanInterceptANorthLineAtTheFinalSnapshot()
    {
        var stolen = false;
        var result = ScenarioRun.Execute(typeof(TopTwinsOpening), 0, 635, new()
        {
            PlayerRole = MeleeDpsA, Takeovers = [new(At + 18.2f, null)], StopAt = At + 19.5f,
            WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (probe.Crossed(At + 18.31f))
                {
                    var line = ((TopRun)probe.Game.ActiveScenario!).Twins!.Limitless!.State.NorthLine!;
                    probe.Member(MeleeDpsA)!.SetPosition(Vector3.Lerp(line.A!.Position, line.B!.Position, .8f));
                }
                if (probe.Crossed(At + 18.41f))
                    stolen = ((TopRun)probe.Game.ActiveScenario!).Twins!.Limitless!.State.NorthLine!.B == probe.Member(MeleeDpsA);
            }
        });
        Assert.That(stolen, Is.True, result.ToString());
        Assert.That(result.Deaths.Any(d => d.Role == MeleeDpsA && d.ActionId == ActionId.BladedanceHit), Is.True, result.ToString());
    }
}
