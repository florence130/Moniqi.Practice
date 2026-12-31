using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P4;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopP5Tests
{
    [Test]
    public void MlmDeltaClearsOpeningAttackMarksBeforeReassigningWorldJumps()
    {
        for (var seed = 0; seed < 48; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Delta);
            run.PrepareP5Strategy(TopP5Strategy.Mlm);
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 67.4f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    var party = probe.World.Party;
                    SimCharacter Marked(Sign sign) => party.AllMembers().Single(m => party.HasMark(sign, m));
                    int Count() => party.AllMembers().Count(m => Enum.GetValues<Sign>().Any(sign => party.HasMark(sign, m)));
                    if (probe.Crossed(10.5f))
                    {
                        Assert.That(Count(), Is.EqualTo(6));
                        foreach (var sign in new[] { Sign.Attack1, Sign.Attack2, Sign.Attack3, Sign.Attack4 })
                            Assert.That(Marked(sign), Is.Not.Null, $"{sign}, seed {seed}");
                        Assert.That(Marked(Sign.Bind1).HasStatus(StatusId.HelloDistantWorld), Is.True);
                        Assert.That(Marked(Sign.Bind2).HasStatus(StatusId.HelloNearWorld), Is.True);
                        ++checks;
                    }
                    if (probe.Crossed(30.25f))
                    {
                        Assert.That(Count(), Is.EqualTo(2), $"seed {seed}");
                        Assert.That(Marked(Sign.Bind1).HasStatus(StatusId.HelloDistantWorld), Is.True);
                        Assert.That(Marked(Sign.Bind2).HasStatus(StatusId.HelloNearWorld), Is.True);
                    }
                    if (probe.Crossed(55.16f))
                    {
                        Assert.That(Count(), Is.EqualTo(6));
                        var near = Marked(Sign.Bind2);
                        var far = Marked(Sign.Bind1);
                        Assert.That(party.Find.Closest(near.Position, near), Is.SameAs(Marked(Sign.Attack3)), $"seed {seed}");
                        Assert.That(party.Find.Farest(far.Position, far), Is.SameAs(Marked(Sign.Attack1)), $"seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(56.06f))
                    {
                        var near = Marked(Sign.Attack3);
                        var far = Marked(Sign.Attack1);
                        Assert.That(party.Find.Closest(near.Position, near), Is.SameAs(Marked(Sign.Attack4)), $"seed {seed}");
                        Assert.That(party.Find.Farest(far.Position, far), Is.SameAs(Marked(Sign.Attack2)), $"seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(57.1f))
                    {
                        Assert.That(Count(), Is.Zero);
                        Assert.That(WithStacks(probe.World, 1), Has.Length.EqualTo(6));
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed} {result}");
            Assert.That(checks, Is.EqualTo(4));
        }
    }

    [TestCase("TopRun.P5.Sigma", false)]
    [TestCase("TopRun.P5.Omega", false)]
    [TestCase("TopRun.P5.Sigma", true)]
    [TestCase("TopRun.P5.Omega", true)]
    public void EveryWorldPassHasEightSignsForTheActualBaitsAndJumps(string opening, bool mlm)
    {
        var practice = TopP5Practice.All.Single(p => p.Id == opening);
        var sigma = practice == TopP5Practice.Sigma;
        for (var seed = 0; seed < 32; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: practice.Checkpoint);
            if (mlm) run.PrepareP5Strategy(TopP5Strategy.Mlm);
            Sign[] signs = [mlm ? Sign.Bind2 : Sign.Triangle, mlm ? Sign.Bind1 : Sign.Cross,
                mlm ? Sign.Ignore1 : Sign.Bind1, mlm ? Sign.Ignore2 : Sign.Bind2,
                Sign.Attack1, Sign.Attack2, Sign.Attack3, Sign.Attack4];
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = practice.Duration + .4f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    var party = probe.World.Party;
                    void CheckPass(bool last)
                    {
                        var marks = signs.ToDictionary(sign => sign,
                            sign => party.AllMembers().Single(m => party.HasMark(sign, m)));
                        Assert.That(marks.Values.Distinct().Count(), Is.EqualTo(8));
                        var near = marks[signs[0]];
                        var far = marks[signs[1]];
                        Assert.That(near.HasStatus(StatusId.HelloNearWorld), Is.True);
                        Assert.That(far.HasStatus(StatusId.HelloDistantWorld), Is.True);
                        if (!sigma)
                        {
                            var order = last ? StatusId.SecondInLine : StatusId.FirstInLine;
                            Assert.That(near.HasStatus(order) && far.HasStatus(order), Is.True);
                        }
                        var firstNear = party.Find.Closest(near.Position, near)!;
                        var firstFar = party.Find.Farest(far.Position, far)!;
                        Assert.That(new[] { firstNear, party.Find.Closest(firstNear.Position, firstNear) },
                            Is.EquivalentTo(new[] { marks[mlm ? Sign.Attack4 : Sign.Attack2], marks[Sign.Attack3] }), $"near, seed {seed}");
                        Assert.That(new[] { firstFar, party.Find.Farest(firstFar.Position, firstFar) },
                            Is.EquivalentTo(new[] { marks[Sign.Attack1], marks[mlm ? Sign.Attack2 : Sign.Attack4] }), $"far, seed {seed}");
                        ++checks;
                    }
                    if (probe.Crossed(sigma ? 67.5f : 41.05f)) CheckPass(false);
                    if (!sigma && probe.Crossed(59.05f)) CheckPass(true);
                    if (probe.Crossed(practice.Duration + .2f))
                    {
                        Assert.That(party.AllMembers().Any(m => signs.Any(sign => party.HasMark(sign, m))), Is.False);
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, $"{opening}, seed {seed}: {result}");
            Assert.That(checks, Is.EqualTo(sigma ? 2 : 3));
        }
    }

    [Test]
    public void DeltaMarksFollowBothActualWorldChainsAndExpireAfterTheirLastHit()
    {
        for (var seed = 0; seed < 48; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Delta);
            var assigned = new Dictionary<Sign, SimCharacter>();
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 57.25f, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    var party = probe.World.Party;
                    if (probe.Crossed(10.5f))
                    {
                        foreach (var sign in new[] { Sign.Ignore1, Sign.Ignore2, Sign.Bind1, Sign.Bind2,
                                     Sign.Attack1, Sign.Attack2, Sign.Attack3, Sign.Attack4 })
                            assigned.Add(sign, party.FilledSlots().Single(s => party.HasMark(sign, s.member)).member);
                        Assert.That(assigned.Values.Distinct().Count(), Is.EqualTo(8));
                        Assert.That(assigned[Sign.Ignore1].HasStatus(StatusId.HelloNearWorld), Is.True);
                        Assert.That(assigned[Sign.Ignore2].HasStatus(StatusId.HelloDistantWorld), Is.True);
                        checks++;
                    }
                    void CheckJump(Sign near, Sign nextNear, Sign far, Sign nextFar)
                    {
                        var fromNear = assigned[near];
                        var fromFar = assigned[far];
                        Assert.That(party.Find.Closest(fromNear.Position, fromNear), Is.SameAs(assigned[nextNear]), $"seed {seed} {nextNear}");
                        Assert.That(party.Find.Farest(fromFar.Position, fromFar), Is.SameAs(assigned[nextFar]), $"seed {seed} {nextFar}");
                        checks++;
                    }
                    if (probe.Crossed(55.16f)) CheckJump(Sign.Ignore1, Sign.Attack1, Sign.Ignore2, Sign.Attack3);
                    if (probe.Crossed(56.06f)) CheckJump(Sign.Attack1, Sign.Attack2, Sign.Attack3, Sign.Attack4);
                    if (probe.Crossed(56.8f))
                    {
                        foreach (var (sign, target) in assigned)
                        {
                            Assert.That(party.HasMark(sign, target), Is.True);
                            Assert.That(target.HasStatus(StatusId.QuickeningDynamis), Is.EqualTo(sign is not (Sign.Bind1 or Sign.Bind2)));
                        }
                        checks++;
                    }
                    if (probe.Crossed(57.1f))
                    {
                        foreach (var (sign, target) in assigned) Assert.That(party.HasMark(sign, target), Is.False);
                        checks++;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed} {result}");
            Assert.That(checks, Is.EqualTo(5));
        }
    }

    private static PartyRole[] WithStacks(SimWorld world, int count) =>
        world.Party.FilledSlots().Where(slot => (slot.member.FindStatus(StatusId.QuickeningDynamis)?.Stacks ?? 0) == count)
            .Select(slot => slot.role).ToArray();

    [TestCase("TopRun.P5.Delta", typeof(TopP5DeltaScenario), 58.2f)]
    [TestCase("TopRun.P5.Sigma", typeof(TopP5SigmaScenario), 72.46f)]
    [TestCase("TopRun.P5.Omega", typeof(TopP5OmegaScenario), 63.59f)]
    public void SinglePracticeKeepsOneBossAndEndsOnItsOwnTransfer(string id, Type expected, float returnsAt)
    {
        var selected = TopP5Practice.All.Single(p => p.Id == id);
        for (var seed = 0; seed < 8; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: selected.Checkpoint);
            var contract = (ICombatEncounter90)run;
            SimEnemy? boss = null;
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, StopAt = selected.Duration + 3, PlayerRole = (PartyRole)seed,
                WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (probe.Crossed(.6f))
                    {
                        Assert.That(run.Phase, Is.SameAs(TopZone.P5));
                        Assert.That(run.P5!.Active, Is.TypeOf(expected));
                        Assert.That(run.CanComplete, Is.False);
                        boss = run.Boss!;
                        Assert.That(boss.MaxHealth, Is.EqualTo(TopP5.Health));
                        Assert.That(boss.Health, Is.EqualTo(selected.InitialHealth));
                        Assert.That(boss.HasStatus(StatusId.OmegaF), Is.EqualTo(selected == TopP5Practice.Omega));
                        Assert.That(boss.HasStatus(StatusId.OmegaM), Is.EqualTo(selected != TopP5Practice.Omega));
                        Assert.That(probe.World.Party.LimitBreak.CurrentUnits, Is.EqualTo(selected.Gauge * 10_000).Within(1));
                        Assert.That(contract.TargetWindowRemaining(boss), Is.EqualTo(selected.Departure - .6f).Within(.1f));
                        Assert.That(contract.TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { boss }));
                        if (run.P5.Active is TopP5SigmaScenario sigma)
                        {
                            Assert.That(WithStacks(probe.World, 1), Is.EquivalentTo(sigma.LastState!.DynamisTargets.List));
                            Assert.That(WithStacks(probe.World, 0), Has.Length.EqualTo(2));
                        }
                        else if (run.P5.Active is TopP5OmegaScenario omega)
                        {
                            Assert.That(WithStacks(probe.World, 2), Is.EquivalentTo(omega.LastState!.DoubleDynamicTargets.List));
                            Assert.That(WithStacks(probe.World, 1), Has.Length.EqualTo(4));
                        }
                        else Assert.That(WithStacks(probe.World, 0), Has.Length.EqualTo(8));
                        ++checks;
                    }
                    if (probe.Crossed(selected.Departure + 1))
                    {
                        Assert.That(contract.TargetsFor(probe.Game.Player!), Is.Empty);
                        Assert.That(contract.TargetReturnsIn, Is.EqualTo(returnsAt - selected.Departure - 1).Within(.1f));
                        ++checks;
                    }
                    if (probe.Crossed(returnsAt + .1f))
                    {
                        Assert.That(contract.TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { boss }));
                        Assert.That(contract.TargetWindowRemaining(boss!), Is.EqualTo(selected.Duration - returnsAt - .1f).Within(.1f));
                        ++checks;
                    }
                    if (probe.Crossed(selected.Duration + .25f))
                    {
                        Assert.That(run.Boss, Is.SameAs(boss));
                        Assert.That(boss!.Targetable, Is.False);
                        Assert.That(contract.TargetReturnsIn, Is.Null);
                        Assert.That(run.P5!.Active, Is.Null);
                        Assert.That(run.P5.Passed, Is.Null);
                        Assert.That(run.P6, Is.Null);
                        Assert.That(run.CanComplete, Is.True);
                        Assert.That(TopDynamis.Read(probe.World.Party, selected.LastTransfer), Is.Not.Null);
                        Assert.That(probe.World.Children.OfType<SimEnemy>().Where(e => e != boss && e.IsActive), Is.Empty);
                        Assert.That(probe.World.Children.OfType<SimEventObject>().Where(e => e.IsActive), Is.Empty);
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed}\n{result}\n{string.Join("\n", result.Warnings.TakeLast(4))}");
            Assert.That(checks, Is.EqualTo(4), result.ToString());
        }
    }

    [TestCase("TopRun.P5.Delta")]
    [TestCase("TopRun.P5.Sigma")]
    [TestCase("TopRun.P5.Omega")]
    public void IncompleteTransferCannotPassTheSelectedPractice(string id)
    {
        var selected = TopP5Practice.All.Single(p => p.Id == id);
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: selected.Checkpoint);
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = selected.Duration + 1, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(selected.Duration - .5f)) return;
                var role = WithStacks(probe.World, Math.Min(3, selected.LastTransfer)).First();
                probe.Member(role)!.RemoveStatus(StatusId.QuickeningDynamis);
            }
        });
        Assert.That(result.Passed, Is.False);
        Assert.That(result.MechanicFailures.Select(f => f.Reason), Has.Some.Contains("潜能量"));
        Assert.That(run.CanComplete, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FourTransfersKeepTheBossAndUseTheActualRecipients(bool mlm)
    {
        for (var seed = 0; seed < 12; ++seed)
        {
            var run = new TopP5Opening();
            if (mlm) run.PrepareP5Strategy(TopP5Strategy.Mlm);
            SimEnemy? boss = null;
            PartyRole[] singles = [], doubles = [], triples = [];
            var checks = 0;
            var result = ScenarioRun.Execute(typeof(TopP5Opening), 0, seed, new()
            {
                CreateScenario = () => run, WriteArtifactsOnFailure = false,
                StopAt = TopP5.BlindFaithAt + 12, PlayerRole = (PartyRole)(seed % 8),
                Probe = probe =>
                {
                    if (probe.Crossed(1))
                    {
                        boss = run.Boss!;
                        Assert.That(boss.BNpcBaseId, Is.EqualTo(BNpcBaseId.OmegaMDynamis));
                        Assert.That(WithStacks(probe.World, 0), Has.Length.EqualTo(8));
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.DeltaAt + 57.2f))
                    {
                        Assert.That(run.P5?.Active, Is.TypeOf<TopP5DeltaScenario>());
                        Assert.That(((ICombatEncounter90)run).TargetReturnsIn, Is.Null);
                        singles = WithStacks(probe.World, 1);
                        Assert.That(singles, Has.Length.EqualTo(6));
                        Assert.That(WithStacks(probe.World, 0), Has.Length.EqualTo(2));
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.SigmaAt + 1))
                    {
                        var sigma = ((TopP5SigmaScenario)run.P5!.Active!).LastState!;
                        Assert.That(sigma.DynamisTargets.List, Is.EquivalentTo(singles));
                        Assert.That(WithStacks(probe.World, 1), Is.EquivalentTo(singles));
                        Assert.That(sigma.HandBait.List.All(singles.Contains), Is.True);
                        Assert.That(run.Boss, Is.SameAs(boss));
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.SigmaAt + 71))
                    {
                        doubles = WithStacks(probe.World, 2);
                        Assert.That(doubles, Has.Length.EqualTo(4));
                        Assert.That(WithStacks(probe.World, 1), Has.Length.EqualTo(4));
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.OmegaAt + 2))
                    {
                        var omega = ((TopP5OmegaScenario)run.P5!.Active!).LastState!;
                        Assert.That(omega.DoubleDynamicTargets.List, Is.EquivalentTo(doubles));
                        Assert.That(WithStacks(probe.World, 2), Is.EquivalentTo(doubles));
                        Assert.That(omega.MonitorTargets.List.All(doubles.Contains), Is.True);
                        Assert.That(run.Boss, Is.SameAs(boss));
                        Assert.That(boss!.HasStatus(StatusId.OmegaF), Is.True);
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.OmegaAt + 45))
                    {
                        triples = WithStacks(probe.World, 3);
                        Assert.That(triples, Has.Length.EqualTo(2));
                        Assert.That(WithStacks(probe.World, 2), Has.Length.EqualTo(6));
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.OmegaAt + 47))
                    {
                        var omega = ((TopP5OmegaScenario)run.P5!.Active!).LastState!;
                        Assert.That(omega.HelloWorld2![2..4], Is.EquivalentTo(triples));
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.OmegaAt + 66))
                    {
                        Assert.That(WithStacks(probe.World, 3), Has.Length.EqualTo(8));
                        Assert.That(run.Boss, Is.SameAs(boss));
                        Assert.That(boss!.Targetable, Is.True);
                        Assert.That(probe.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e != boss)
                            .Select(e => e.BNpcBaseId), Is.EqualTo(new[] { BNpcBaseId.OmegaHelper }));
                        Assert.That(probe.World.Children.OfType<SimEventObject>().Where(e => e.IsActive), Is.Empty);
                        ++checks;
                    }
                    if (probe.Crossed(TopP5.BlindFaithAt + 10.5f))
                    {
                        Assert.That(run.P5!.Passed, Is.True);
                        Assert.That(boss!.Targetable, Is.False);
                        ++checks;
                    }
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed}\n{result}\n{string.Join("\n", result.Warnings.TakeLast(4))}");
            Assert.That(result.Warnings.Where(w => w.Contains("threw")), Is.Empty);
            Assert.That(checks, Is.EqualTo(9), result.ToString());
        }
    }

    [Test]
    public void BlueScreenReplacesFinalOmegaOnceAndOnlyAfterSuccess()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P4);
        SimEnemy? old = null, next = null;
        var checks = 0;
        const float gate = TopP4.BlueScreen + 8;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            Configure = config => config.SuppressBgm = false,
            CreateScenario = () => run, StopAt = gate + 19, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var contract = (ICombatEncounter90)run;
                if (probe.Crossed(gate - .5f))
                {
                    old = run.Boss!;
                    old.ApplyDamage(old.Health - 1000, 75, source: probe.Game.Player);
                    ++checks;
                }
                if (probe.Crossed(gate + 4))
                {
                    var fake = (FakeBattleCharas)Natives.BattleCharas;
                    Assert.That(fake.Timeline.Rows.Last(r => r["kind"] == "weather")["id"], Is.EqualTo("89"));
                    Assert.That(fake.ActionEffects.Count(e => e.Effect.ActionId == ActionId.BlueScreenEffect), Is.EqualTo(1));
                    Assert.That(fake.ActionEffects.Any(e => e.Effect.ActionId is ActionId.DynamisAppearanceM or ActionId.DynamisAppearanceF), Is.False);
                    next = run.Boss!;
                    Assert.That(next, Is.Not.SameAs(old));
                    Assert.That(next.MaxHealth, Is.EqualTo(TopP5.Health));
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.Empty);
                    Assert.That(contract.TargetReturnsIn, Is.EqualTo(TopP5.Transition - 1.5f).Within(.1));
                    Assert.That(run.P5!.Elapsed, Is.EqualTo(1.5f - TopP5.Transition).Within(.1));
                    Assert.That(run.Phase, Is.SameAs(TopZone.P5));
                    Assert.That(old!.Targetable, Is.False);
                    ++checks;
                }
                if (probe.Crossed(gate + 18))
                {
                    var fake = (FakeBattleCharas)Natives.BattleCharas;
                    Assert.That(fake.Timeline.Rows.Last(r => r["kind"] == "weather")["id"], Is.EqualTo("174"));
                    Assert.That(fake.Timeline.Rows.Any(r => r["kind"] == "director" &&
                        r["p"] == SimTimeline.Params(0x8000001E, 0x2AC)), Is.True);
                    foreach (var id in new[] { ActionId.DynamisAppearanceM, ActionId.DynamisAppearanceF })
                    {
                        var show = fake.ActionEffects.Single(e => e.Effect.ActionId == id);
                        Assert.That(show.Effect.Targets!.Single().Id.ObjectId, Is.EqualTo(show.Source));
                    }
                    Assert.That(((FakeBgm)Natives.Bgm).PhaseTracks.Last(), Is.EqualTo(BgmId.TopP5));
                    Assert.That(run.Boss, Is.SameAs(next));
                    Assert.That(contract.TargetReturnsIn, Is.Null);
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { next }));
                    Assert.That(old!.IsActive, Is.False);
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Count(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.OmegaMDynamis), Is.EqualTo(1));
                    Assert.That(probe.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.OmegaFDynamis), Is.False);
                    ++checks;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(3));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SecondRayReadsConfirmedEnmityAndDoesNotRetargetTheFirst(bool swap)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5);
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = 13, WriteArtifactsOnFailure = false, PlayerRole = MeleeDpsA,
            Probe = probe =>
            {
                var mt = probe.Member(MainTank)!;
                var ot = probe.Member(OffTank)!;
                var contract = (ICombatEncounter90)run;
                if (probe.Crossed(4))
                {
                    Assert.That(contract.AssignedAbility(ot, run.Boss!), Is.EqualTo(TopP5.Provoke));
                    contract.ConfirmAbility(ot, run.Boss!, TopP5.Provoke, 0);
                    contract.ConfirmAbility(probe.Game.Player!, run.Boss!, TopP5.Provoke, 1);
                    Assert.That(run.P5!.Holder, Is.SameAs(mt));
                    if (swap)
                    {
                        contract.ConfirmAbility(ot, run.Boss!, TopP5.Provoke, 2);
                        contract.ConfirmAbility(mt, run.Boss!, TopP5.Provoke, 2);
                        Assert.That(run.P5.Holder, Is.SameAs(ot));
                        Assert.That(contract.AssignedAbility(ot, run.Boss!), Is.Null);
                    }
                    ++checks;
                }
                if (probe.Crossed(8.5f))
                {
                    Assert.That(mt.HasStatus(StatusId.MagicVulnerabilityUp), Is.True);
                    Assert.That(ot.HasStatus(StatusId.MagicVulnerabilityUp), Is.False);
                    ++checks;
                }
            }
        });
        Assert.That(checks, Is.EqualTo(2), result.ToString());
        Assert.That(result.Passed, Is.EqualTo(swap), result.ToString());
        if (!swap) Assert.That(result.Deaths.Single().ActionId, Is.EqualTo(ActionId.SolarRay_7B01));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public void LostStackCannotBeReplacedByTheNextAssignment(int transfer)
    {
        var run = new TopP5Opening();
        var at = transfer switch { 1 => TopP5.DeltaAt + 58, 2 => TopP5.SigmaAt + 71, _ => TopP5.OmegaAt + 45 };
        var removed = false;
        var result = ScenarioRun.Execute(typeof(TopP5Opening), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = at + 31, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(at)) return;
                var member = probe.Member(WithStacks(probe.World, transfer).First())!;
                member.RemoveStatus(StatusId.QuickeningDynamis);
                removed = true;
            }
        });
        Assert.That(removed, Is.True, result.ToString());
        Assert.That(result.MechanicFailures.Select(f => f.Reason), Has.Some.Contains("潜能量"), result.ToString());
        Assert.That(result.Passed, Is.False);
    }

    [TestCase(false, false, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, false)]
    [TestCase(true, false, true)]
    public void BlindFaithKeepsTheActualGaugeAndStacksThroughDowntime(bool pass, bool loseStack, bool earlyThreshold)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5);
        const float mechanics = TopP5.CheckAt + TopP6Transition.MechanicsAt;
        var checks = 0;
        var tankUsed = false;
        var returns = new[]
        {
            TopP5.DeltaAt + TopP5DeltaScenario.TargetableAgainAt,
            TopP5.SigmaAt + TopP5SigmaScenario.TargetableAgainAt,
            TopP5.OmegaAt + TopP5OmegaScenario.TargetableAgainAt
        };
        var returned = 0;
        SimEnemy? previous = null;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA,
            StopAt = mechanics + TopP6.ConversionAt + 1, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var contract = (ICombatEncounter90)run;
                var party = probe.World.Party;
                if (returned < returns.Length && probe.Crossed(returns[returned] - 4))
                {
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.Empty);
                    Assert.That(contract.TargetReturnsIn, Is.EqualTo(4).Within(.1));
                }
                if (returned < returns.Length && probe.Crossed(returns[returned] + .2f))
                {
                    Assert.That(contract.TargetReturnsIn, Is.Null);
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { run.Boss }));
                    ++returned;
                }
                for (var i = 0; i < TopP5.RayTimes.Length; ++i)
                    if (probe.Crossed(TopP5.RayTimes[i] + 1))
                        contract.ConfirmAbility(probe.Member(i % 2 == 0 ? OffTank : MainTank)!, run.Boss!,
                            TopP5.Provoke, (uint)i + 1);
                if (earlyThreshold && probe.Crossed(TopP5.RayTimes[^1] + 2))
                {
                    var boss = run.Boss!;
                    boss.ApplyDamage(boss.Health - TopP5.Health / 5, 75, source: probe.Game.Player);
                    Assert.That(contract.HoldsOffense(probe.Member(MeleeDpsB)!), Is.False);
                }
                if (probe.Crossed(TopP5.CheckAt - .5f))
                {
                    previous = run.Boss!;
                    Assert.That(WithStacks(probe.World, 3), Has.Length.EqualTo(8));
                    if (loseStack) probe.Member(ShieldHealer)!.RemoveStatus(StatusId.QuickeningDynamis);
                    var left = TopP5.Health / 5 + (pass ? 0u : 1u);
                    if (!earlyThreshold)
                    {
                        Assert.That(contract.UntargetableDurationAfterWindow(previous), Is.Zero);
                        previous.ApplyDamage(previous.Health - left, 75, source: probe.Game.Player);
                    }
                    Assert.That(contract.HoldsOffense(probe.Member(MeleeDpsB)!), Is.EqualTo(pass));
                    Assert.That(contract.UntargetableDurationAfterWindow(previous),
                        Is.EqualTo(pass ? 55.96f : 0).Within(.01f));
                    ++checks;
                }
                if (probe.Crossed(TopP5.CheckAt + .5f))
                {
                    Assert.That(run.P5!.Passed, Is.EqualTo(pass));
                    Assert.That(contract.TargetReturnsIn, Is.Null);
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.Empty);
                    if (pass) party.LimitBreak.SetManualUnits(24_000);
                    ++checks;
                }
                if (!pass) return;
                if (probe.Crossed(TopP5.CheckAt + 4))
                {
                    Assert.That(run.Phase, Is.SameAs(TopZone.P6));
                    Assert.That(run.P5, Is.Null);
                    Assert.That(previous!.IsActive && !previous.Targetable, Is.True);
                    Assert.That(run.Boss!.MaxHealth, Is.EqualTo(TopP6.Health));
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.Empty);
                    Assert.That(contract.TargetReturnsIn, Is.EqualTo(55.96f - 4).Within(.1));
                    Assert.That(party.LimitBreak.CurrentUnits, Is.InRange(24_000, 24_440));
                    Assert.That(WithStacks(probe.World, 3), Has.Length.EqualTo(loseStack ? 7 : 8));
                    ++checks;
                }
                if (probe.Crossed(mechanics + .5f))
                {
                    Assert.That(previous!.IsActive, Is.False);
                    Assert.That(contract.TargetReturnsIn, Is.Null);
                    Assert.That(contract.TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { run.Boss }));
                    Assert.That(party.LimitBreak.FilledBars, Is.EqualTo(2));
                    // Isolate the subsequent status check from the separate low-gauge failure case.
                    party.LimitBreak.SetManualUnits(30_000);
                    ++checks;
                }
                if (probe.Crossed(mechanics + 8))
                    tankUsed = party.TryAssignedLimitBreak(probe.Member(MainTank)!, default);
                if (probe.Crossed(mechanics + TopP6.ConversionAt + .5f))
                {
                    if (!loseStack)
                        Assert.That(party.AllMembers().All(m => m.HasStatus(StatusId.BrilliantDynamis)), Is.True);
                    ++checks;
                }
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString());
        Assert.That(result.Passed, Is.EqualTo(pass && !loseStack), result.ToString());
        Assert.That(returned, Is.EqualTo(3));
        Assert.That(checks, Is.GreaterThanOrEqualTo(pass ? loseStack ? 4 : 5 : 2), result.ToString());
        if (pass) Assert.That(tankUsed, Is.True, result.ToString());
        if (!pass) Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.BlindFaithFail), Is.True, result.ToString());
        if (loseStack) Assert.That(result.MechanicFailures.Select(f => f.Reason), Has.Some.Contains("潜能量"));
    }
}
