using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState;

namespace AnoMech.Tests;

public sealed class DragonsongP3PatternTests
{
    private static readonly PartyRole[] FixedOrder = [PartyRole.MainTank, PartyRole.OffTank, PartyRole.RegenHealer,
        PartyRole.ShieldHealer, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps];

    private static IEnumerable<TestCaseData> FullPatterns()
    {
        for (var mask = 1; mask <= 6; mask++)
            foreach (var lash in new[] { false, true })
                foreach (var seed in new[] { 11, 29, 73, 101 })
                    yield return new TestCaseData(mask, lash, seed).SetName($"P3 arrows {mask}, lash {lash}, seed {seed}");
    }

    [TestCaseSource(nameof(FullPatterns))]
    public void EveryObservedArrowGroupCombinationClearsTheCompleteMechanic(int mask, bool lash, int seed)
    {
        var result = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, seed, new ScenarioRunOptions
        {
            Overrides = value =>
            {
                var options = (DragonsongP3DiveFromGraceStateOverrides)value;
                options.ArrowGroups = mask;
                options.LashFirst = lash;
            },
        });
        Assert.That(result.Passed, result.ToString());
    }

    [TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)][TestCase(5)][TestCase(6)]
    public void VisibleAssignmentSetsHaveTheSelectedGroupsAndThreeDistinctLetters(int mask)
    {
        var state = new DragonsongP3DiveFromGraceState(new Rng(2026), new() { JumpOrder = FixedOrder, ArrowGroups = mask });
        foreach (var order in new[] { 1, 2, 3 })
        {
            var roles = state.InOrder(order).ToArray();
            var kinds = roles.Select(r => state.Kind[r]).ToArray();
            Assert.That(roles.Length, Is.EqualTo(order == 2 ? 2 : 3));
            if ((mask & (1 << (order - 1))) == 0) Assert.That(kinds, Is.All.EqualTo(JumpKind.High));
            else
            {
                Assert.That(kinds.Count(k => k == JumpKind.Forward), Is.EqualTo(1));
                Assert.That(kinds.Count(k => k == JumpKind.Backward), Is.EqualTo(1));
                foreach (var role in roles)
                {
                    if (order == 2) Assert.That(state.SecondLeft(role), Is.EqualTo(state.Kind[role] == JumpKind.Backward));
                    else Assert.That(state.Letter(role), Is.EqualTo(state.Kind[role] switch
                    {
                        JumpKind.Forward => 90f, JumpKind.Backward => 270f, _ => 180f,
                    }));
                }
            }
            if (order != 2) Assert.That(roles.Select(state.Letter), Is.EquivalentTo(new[] { 90f, 180f, 270f }));
            else Assert.That(roles.Count(state.SecondLeft), Is.EqualTo(1));
        }
    }

    [TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)][TestCase(5)][TestCase(6)]
    public void MoguJumpersAndSoakersFollowTheVisibleAssignments(int mask)
    {
        var first = (mask & 1) != 0 ? new[] { 1, 0, 2 } : [0, 1, 2];
        var second = (mask & 2) != 0 ? new[] { 4, 3 } : [3, 4];
        var third = (mask & 4) != 0 ? new[] { 6, 5, 7 } : [5, 6, 7];
        int[][] jumpers = [first, second, third];
        int[][] soakers = [third, [first[2], first[0]], [second[1], first[1], second[0]]];
        int[][] bearings = [[90, 180, 270], [326, 39], [90, 180, 270]];
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            StopAt = 66,
            Overrides = value =>
            {
                var settings = (DragonsongP3DiveFromGraceStateOverrides)value;
                settings.JumpOrder = FixedOrder;
                settings.ArrowGroups = mask;
            },
            Probe = p =>
            {
                for (var wave = 0; wave < 3; wave++)
                {
                    var jump = p.Crossed(JumpAt[wave] - .06f);
                    var soak = p.Crossed(TowersAt[wave] - .06f);
                    var bait = p.Crossed(GeirskogulAimAt(wave) - .06f);
                    if (!jump && !soak && !bait) continue;
                    var seats = jump ? jumpers[wave] : soakers[wave];
                    for (var i = 0; i < seats.Length; i++)
                    {
                        var role = FixedOrder[seats[i]];
                        var member = p.Member(role)!;
                        var axis = Bearing(bearings[wave][i], 1);
                        Assert.That(Vector3.Dot(Vector3.Normalize(member.Position), axis), Is.GreaterThan(.97f), $"{role} at {p.Time}");
                        if (jump && (mask & (1 << wave)) != 0 && bearings[wave][i] != 180)
                            Assert.That(MathF.Sin(member.Rotation), Is.EqualTo(-1).Within(.001f), $"{role} at {p.Time}");
                        if (bait) Assert.That(Vector3.Dot(member.Position, axis), Is.GreaterThan(wave == 1 ? 12f : 9f));
                    }
                    checks++;
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(9));
    }

    [Test]
    public void DefaultGenerationReproducesSeedsAndCanSelectEveryObservedGroupCombination()
    {
        var masks = new HashSet<int>();
        var assignments = FixedOrder.ToDictionary(r => r, _ => new HashSet<(int, JumpKind)>());
        for (var seed = 0; seed < 256; seed++)
        {
            var first = new DragonsongP3DiveFromGraceState(new Rng(seed));
            var second = new DragonsongP3DiveFromGraceState(new Rng(seed));
            Assert.That(first.Order, Is.EquivalentTo(second.Order));
            Assert.That(first.Kind, Is.EquivalentTo(second.Kind));
            foreach (var role in FixedOrder) assignments[role].Add((first.Order[role], first.Kind[role]));
            var mask = Enumerable.Range(1, 3).Where(n => first.InOrder(n).Any(r => first.Kind[r] != JumpKind.High)).Sum(n => 1 << (n - 1));
            masks.Add(mask);
        }
        Assert.That(masks, Is.EquivalentTo(Enumerable.Range(1, 6)));
        foreach (var role in FixedOrder) Assert.That(assignments[role], Has.Count.EqualTo(9), role.ToString());
    }

    [TestCase(false)][TestCase(true)]
    public void ExistingExplicitRoleOrderKeepsItsHistoricalSecondArrowOverride(bool secondArrows)
    {
        var state = new DragonsongP3DiveFromGraceState(new Rng(2026), new() { JumpOrder = FixedOrder, SecondArrows = secondArrows });
        Assert.That(state.Kind[PartyRole.MainTank], Is.EqualTo(JumpKind.High));
        Assert.That(state.Kind[PartyRole.OffTank], Is.EqualTo(JumpKind.Forward));
        Assert.That(state.Kind[PartyRole.RegenHealer], Is.EqualTo(JumpKind.Backward));
        Assert.That(state.InOrder(2).All(r => state.Kind[r] != JumpKind.High), Is.EqualTo(secondArrows));
        Assert.That(state.InOrder(3).All(r => state.Kind[r] == JumpKind.High), Is.True);
    }

    [TestCase(false)][TestCase(true)]
    public void SecondArrowOptionConstrainsOnlyItsOwnNumberGroup(bool arrows)
    {
        var masks = new HashSet<int>();
        for (var seed = 0; seed < 256; seed++)
        {
            var state = new DragonsongP3DiveFromGraceState(new Rng(seed), new() { SecondArrows = arrows });
            Assert.That(state.InOrder(2).All(r => state.Kind[r] != JumpKind.High), Is.EqualTo(arrows));
            masks.Add(Enumerable.Range(1, 3).Where(n => state.InOrder(n).Any(r => state.Kind[r] != JumpKind.High)).Sum(n => 1 << (n - 1)));
        }
        Assert.That(masks, Is.EquivalentTo(arrows ? new[] { 2, 3, 6 } : new[] { 1, 4, 5 }));
    }

    private static IEnumerable<TestCaseData> NewTowerFamilies()
    {
        foreach (var counts in new[] { new[] { 1, 1, 3, 3 }, new[] { 1, 2, 2, 3 } })
            for (var mask = 1; mask <= 6; mask++)
                foreach (var lash in new[] { false, true })
                    yield return new TestCaseData(counts, mask, lash);
    }

    [TestCaseSource(nameof(NewTowerFamilies))]
    public void NewlyObservedTowerFamiliesClearWithEveryArrowGroupAndBothWheels(int[] counts, int mask, bool lash)
    {
        var result = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 20261108, new ScenarioRunOptions
        {
            Overrides = value =>
            {
                var options = (DragonsongP3DiveFromGraceStateOverrides)value;
                options.FourTowerCounts = counts;
                options.ArrowGroups = mask;
                options.LashFirst = lash;
            },
        });
        Assert.That(result.Passed, result.ToString());
    }

    [Test]
    public void DefaultTowerGenerationCoversAllObservedFamiliesAndTheirPermutations()
    {
        var layouts = new HashSet<string>();
        var families = new HashSet<string>();
        for (var seed = 0; seed < 2048; seed++)
        {
            var state = new DragonsongP3DiveFromGraceState(new Rng(seed));
            Assert.That(state.FourTowerCounts.Sum(), Is.EqualTo(8));
            Assert.That(state.FourTowerCounts, Is.All.InRange(1, 4));
            layouts.Add(string.Concat(state.FourTowerCounts));
            families.Add(string.Concat(state.FourTowerCounts.Order()));
        }
        Assert.That(families, Is.EquivalentTo(new[] { "1124", "1133", "1223", "2222" }));
        Assert.That(layouts.Count, Is.EqualTo(31));
    }

    [TestCase(0)][TestCase(7)][TestCase(-1)]
    public void UnsupportedTrainingPatternCannotSilentlyGenerateAnotherAssignment(int mask)
        => Assert.Throws<ArgumentOutOfRangeException>(() => new DragonsongP3DiveFromGraceState(new Rng(2026), new() { ArrowGroups = mask }));
}
