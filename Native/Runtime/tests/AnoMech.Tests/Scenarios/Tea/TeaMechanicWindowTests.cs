using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Tea.I1LimitCut;
using AnoMech.Scenarios.Tea.P4PerfectAlexander;

namespace AnoMech.Tests;

public sealed partial class TeaMechanicWindowTests
{
    public enum Window { LimitCut, Word, Sight, Alpha, Beta, Judgment, Prison, Shared, Solo }

    // Only the requested mechanic is scheduled. The production menus and phase selectors are unchanged.
    private sealed class Fragment(Window window, bool numerical = false, bool beginOnOffTank = false) : IScenario
    {
        private TeaStage stage = null!;
        public string Name => window.ToString();
        public IPhase Phase => window == Window.LimitCut ? TeaZone.P1 : TeaZone.P4;
        public IReadOnlyList<IScenarioAi> AiStrats => new TeaP4OpeningScenario().AiStrats;
        public bool CanComplete => false;
        internal readonly List<ActionResolved> Resolved = [];
        internal SimCharacter[] NumberedMembers { get; private set; } = [];
        internal PerfectAlexander Perfect => (PerfectAlexander)stage;
        internal int VulnerableAfterEnd { get; private set; } = -1;
        internal int LockedAfterEnd { get; private set; } = -1;
        internal int Count(TeaSkill action) => Resolved.Count(hit => hit.Action.ActionId == (uint)action);

        public void Run(SimWorld world, int? selectedAi)
        {
            if (window == Window.LimitCut)
            {
                NumberedMembers = world.Rng.Fork("tea.limit-cut").Shuffle(Enumerable.Range(0, 8))
                    .Select(seat => world.Party.Get(seat)!).ToArray();
                stage = new LimitCut(world, numerical: false, route: true);
                stage.Start();
                return;
            }
            var perfect = new PerfectAlexander(world, numerical, route: true);
            stage = perfect;
            Assert.That(perfect.PlaceBoss(), Is.True);
            switch (window)
            {
                case Window.Word: perfect.ScheduleFinalWord(); break;
                case Window.Sight: perfect.ScheduleOpticalSight(); break;
                case Window.Alpha: perfect.ScheduleAlpha(); break;
                case Window.Beta: perfect.ScheduleBeta(); break;
                case Window.Judgment: perfect.ScheduleJudgment(6); break;
                case Window.Prison: perfect.SchedulePrison(); break;
                case Window.Shared:
                case Window.Solo:
                    if (beginOnOffTank) perfect.Ability(world.Party.Get(1)!, Boss(world), 7533, 1);
                    perfect.SchedulePunishment(6, shared: window == Window.Shared);
                    break;
                default: throw new ArgumentOutOfRangeException();
            }
        }
        public void Tick(float delta, float elapsed) => stage.Tick(delta);
        public void OnActionResolved(ActionResolved action)
        {
            Resolved.Add(action);
            stage.Resolved(action);
        }
        public void OnRunEnd(SimWorld world)
        {
            stage.End();
            VulnerableAfterEnd = world.Party.AllMembers().Count(m => m.HasStatus(TeaConstants.StatusId.PhysicalVulnerabilityUp));
            LockedAfterEnd = world.Party.AllMembers().Count(member => member.HasStatus(2165));
        }
    }

    private static SimEnemy Boss(SimWorld world) => world.Children.OfType<SimEnemy>()
        .Single(e => e.BNpcBaseId == TeaConstants.BNpcBaseId.PerfectAlexander);

    [TestCase(Window.Shared, 1f / 60)]
    [TestCase(Window.Shared, .1f)]
    [TestCase(Window.Solo, .05f)]
    public void PunishmentKeepsTheCastTargetWhenTheOtherTankProvokes(Window window, float frame)
    {
        var fragment = new Fragment(window);
        var inspected = false;
        var result = ScenarioRun.Execute(typeof(Fragment), 0, 178, new()
        {
            CreateScenario = () => fragment, FrameSeconds = frame, StopAt = 18,
            Probe = probe =>
            {
                if (!probe.Crossed(17)) return;
                var main = probe.World.Party.Get(0)!;
                var off = probe.World.Party.Get(1)!;
                Assert.That(fragment.Perfect.Tank(Boss(probe.World)), Is.SameAs(off));
                var hits = fragment.Resolved.Where(hit => hit.Action.ActionId == (uint)TeaSkill.CapitalHit).ToList();
                Assert.That(hits, Has.Count.EqualTo(3));
                foreach (var hit in hits)
                    Assert.That(hit.Hits, Is.EquivalentTo(window == Window.Shared ? new[] { main, off } : new[] { main }));
                var solo = fragment.Resolved.Single(hit => hit.Action.ActionId == (uint)TeaSkill.Punishment);
                Assert.That(solo.Hits, Is.EqualTo(new[] { main }));
                Assert.That(main.HasStatus(TeaConstants.StatusId.PhysicalVulnerabilityUp), Is.True);
                Assert.That(off.HasStatus(TeaConstants.StatusId.PhysicalVulnerabilityUp), Is.False);
                inspected = true;
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString() + string.Join("\n", result.Deaths));
        Assert.That(inspected, Is.True);
        Assert.That(fragment.VulnerableAfterEnd, Is.Zero);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SharedRouteWaitsForConfirmedProvokeAndOffersShirkOnce(bool confirmed)
    {
        var fragment = new Fragment(Window.Shared, numerical: true);
        var observed = 0;
        var result = ScenarioRun.Execute(typeof(Fragment), 0, 178, new()
        {
            CreateScenario = () => fragment, FrameSeconds = .05f, StopAt = 18,
            Probe = probe =>
            {
                var main = probe.World.Party.Get(0)!;
                var off = probe.World.Party.Get(1)!;
                var stage = fragment.Perfect;
                var boss = Boss(probe.World);
                if (probe.Crossed(7))
                {
                    foreach (var actor in new[] { main, off })
                    {
                        var expected = CombatDefensiveActions.Tank90(actor.Proxy!.ClassJob);
                        Assert.That(stage.Support(actor).Select(order => order.Action), Is.EquivalentTo(new[] { expected.Long, 7531u }));
                        Assert.That(stage.AssignedAbility(actor, boss), Is.Null);
                    }
                    observed++;
                }
                if (probe.Crossed(10.5f))
                {
                    Assert.That(stage.Tank(boss), Is.SameAs(main));
                    Assert.That(stage.AssignedAbility(off, boss), Is.EqualTo(7533));
                    Assert.That(stage.AssignedAbility(main, boss), Is.Null);
                    Assert.That(stage.Support(main), Is.Empty);
                    if (confirmed)
                    {
                        stage.Ability(off, boss, 7533, 2);
                        Assert.That(stage.AssignedAbility(off, boss), Is.Null);
                        Assert.That(stage.Support(main).Single().Recipient, Is.SameAs(off));
                        stage.SupportReleased(main, 7537);
                        Assert.That(stage.Support(main), Is.Empty);
                    }
                    observed++;
                }
                if (!probe.Crossed(17)) return;
                Assert.That(stage.Tank(boss), Is.SameAs(confirmed ? off : main));
                Assert.That(stage.AssignedAbility(off, boss), Is.Null);
                Assert.That(main.HasStatus(TeaConstants.StatusId.PhysicalVulnerabilityUp), Is.True);
                observed++;
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(observed, Is.EqualTo(3));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SoloRouteRequestsOnlyTheCurrentHoldersOwnInvulnerability(bool offTank)
    {
        var fragment = new Fragment(Window.Solo, numerical: true, beginOnOffTank: offTank);
        var checkedRequest = false;
        var result = ScenarioRun.Execute(typeof(Fragment), 0, 178, new()
        {
            CreateScenario = () => fragment, FrameSeconds = .05f, StopAt = 8.8f,
            Probe = probe =>
            {
                if (!probe.Crossed(8)) return;
                var tank = probe.World.Party.Get(offTank ? 1 : 0)!;
                var other = probe.World.Party.Get(offTank ? 0 : 1)!;
                var stage = fragment.Perfect;
                Assert.That(stage.Tank(Boss(probe.World)), Is.SameAs(tank));
                Assert.That(stage.Support(tank).Single().Action, Is.EqualTo(CombatDefensiveActions.Tank90(tank.Proxy!.ClassJob).Invulnerability));
                Assert.That(stage.Support(other), Is.Empty);
                Assert.That(stage.AssignedAbility(other, Boss(probe.World)), Is.Null);
                checkedRequest = true;
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checkedRequest, Is.True);
    }

    [TestCase(178)]
    [TestCase(3)]
    public void LimitCutUsesTheClearedHalfAndChangesRingsAsTheSwordResolves(int seed)
    {
        var fragment = new Fragment(Window.LimitCut);
        float[] swords = [11.4f, 16.1f, 20.8f, 25.4f];
        var checks = 0;
        var result = ScenarioRun.Execute(typeof(Fragment), 0, seed, new()
        {
            CreateScenario = () => fragment, FrameSeconds = .05f, StopAt = 29.9f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                var members = fragment.NumberedMembers;
                Vector2 At(int n) => TeaArena.Flat(members[n - 1]);
                void Check(bool pass, string why) => Assert.That(pass, Is.True,
                    $"seed {seed} at {probe.Time:F2}s {why} {string.Join(' ', members.Select(TeaArena.Flat))}");
                if (probe.Crossed(6.15f))
                {
                    var blasts = fragment.Resolved.Where(a => a.Action.ActionId == (uint)TeaSkill.HawkBlaster).ToArray();
                    Assert.That(blasts, Has.Length.EqualTo(2));
                    var points = blasts.Select(a => new Vector2(a.Origin.Position.X, a.Origin.Position.Z)).ToArray();
                    Check((points[0] + points[1]).Length() < .1f, "opposing blasts");
                    var right = points.Single(p => p.X > 1 || MathF.Abs(p.X) <= 1 && p.Y > 0);
                    for (var i = 1; i <= 8; i++)
                    {
                        var center = i is 1 or 2 or 5 or 6 ? -right : right;
                        Check(Vector2.Distance(At(i), center) <= 10 && Vector2.Dot(At(i), TeaArena.Rotate(center, 90)) < 0,
                            $"number {i} uses the counterclockwise half");
                        Check(i < 5 ? At(i).Length() < 15 : At(i).Length() > 16, $"number {i} on starting ring");
                    }
                    checks++;
                }
                for (var i = 0; i < 4; i++)
                {
                    var odd = 2 * i + 1;
                    var even = odd + 1;
                    if (probe.Crossed(swords[i] - .14f))
                    {
                        var plane = probe.World.Children.OfType<SimEnemy>().Single(e => e.IsActive &&
                            e.BNpcBaseId == TeaConstants.BNpcBaseId.CruiseChaser);
                        Check(Vector2.Distance(At(odd), At(even)) is > 4 and < 6, $"pair {i + 1} spacing");
                        var forward = Vector2.Normalize(At(odd) - TeaArena.Flat(plane));
                        Check(Vector2.Dot(forward, Vector2.Normalize(TeaArena.Rotate(At(odd), 90))) > .95f,
                            $"aircraft behind {odd} along clockwise path");
                        checks++;
                    }
                    if (probe.Crossed(swords[i] + 1.42f))
                    {
                        var plane = probe.World.Children.OfType<SimEnemy>().Single(e => e.IsActive &&
                            e.BNpcBaseId == TeaConstants.BNpcBaseId.CruiseChaser);
                        var target = members[even - 1];
                        Check(new Placement(target.Position, target.Rotation).IsLookingAt(plane.Position), $"number {even} faces the charge");
                        checks++;
                    }
                }
                if (probe.Crossed(14.85f) || probe.Crossed(19.4f))
                {
                    var first = probe.Time < 15 ? 1 : 3;
                    Check(At(first).Length() > 16 && At(first + 1).Length() > 16 &&
                        At(first + 4).Length() < 15 && At(first + 5).Length() < 15, $"change rings after {first}");
                    checks++;
                }
                if (probe.Crossed(26.7f))
                {
                    Check(members.Take(6).All(m => TeaArena.Flat(m).Length() < 1) && At(7).Length() < 12 &&
                        At(8).Length() > 12, "7 returns after the sword while 8 waits for the charge");
                    checks++;
                }
                if (probe.Crossed(29.7f))
                {
                    Check(members.All(m => TeaArena.Flat(m).Length() < 1), "7–8 return after final charge");
                    checks++;
                }
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(checks, Is.EqualTo(13));
    }

    [TestCase(1f / 60)][TestCase(1f / 30)][TestCase(.05f)][TestCase(.1f)]
    public void LimitCutHitsEveryNumberExactlyOnce(float frame)
    {
        for (int seed = 0; seed < 16; seed++)
        {
            var fragment = new Fragment(Window.LimitCut);
            var result = ScenarioRun.Execute(typeof(Fragment), 0, seed, new()
            {
                CreateScenario = () => fragment,
                FrameSeconds = frame,
                StopAt = 29
            });
            var scope = $"seed {seed}, frame {frame:F4}, {result.Elapsed:F2}s, {result.Failure} {result.ArtifactDirectory}";
            Assert.That(result.Passed, Is.True, scope + string.Join("\n", result.Deaths));
            var hits = fragment.Resolved.Where(hit => hit.Action.ActionId is TeaConstants.ActionId.AlphaSword or (uint)TeaSkill.Charge).ToArray();
            Assert.That(hits, Has.Length.EqualTo(8), scope);
            for (var number = 0; number < 8; number++)
            {
                var expected = number % 2 == 0 ? TeaConstants.ActionId.AlphaSword : (uint)TeaSkill.Charge;
                Assert.That(hits[number].Action.ActionId, Is.EqualTo(expected), scope);
                Assert.That(hits[number].Hits, Is.EqualTo(new[] { fragment.NumberedMembers[number] }), $"{scope} number {number + 1}");
            }
            var blasts = fragment.Resolved.Where(hit => hit.Action.ActionId == (uint)TeaSkill.HawkBlaster).ToArray();
            Assert.That(blasts, Has.Length.EqualTo(18), scope);
            Assert.That(blasts.All(hit => hit.Hits.Count == 0), Is.True, scope);
        }
    }

    [TestCase(Window.LimitCut, 178, 29f)]
    [TestCase(Window.LimitCut, 42, 29f)]
    [TestCase(Window.Alpha, 178, 101f)]
    [TestCase(Window.Alpha, 42, 101f)]
    [TestCase(Window.Beta, 178, 201f)]
    [TestCase(Window.Beta, 42, 201f)]
    [TestCase(Window.Judgment, 178, 24f)]
    [TestCase(Window.Judgment, 42, 24f)]
    [TestCase(Window.Prison, 178, 350f)]
    public void OnlyTheSelectedMechanicRuns(Window window, int seed, float stop)
    {
        var fragment = new Fragment(window);
        var frozen = new List<int>();
        var result = ScenarioRun.Execute(typeof(Fragment), 0, seed, new()
        {
            CreateScenario = () => fragment,
            FrameSeconds = .05f,
            StopAt = stop,
            Probe = probe =>
            {
                if (window != Window.Prison || probe.Time < 316.4f) return;
                foreach (var member in probe.World.Party.AllMembers())
                {
                    var role = ((ISimPartyMember)member).Role;
                    if (!member.HasStatus(2165) || frozen.Contains((int)role)) continue;
                    frozen.Add((int)role);
                    Assert.That(member.ActionsLocked, Is.True);
                    Assert.That(member.MovementLocked, Is.True);
                }
            }
        });
        Assert.That(result.Passed, Is.True, $"{result.Elapsed} {result.Failure} {result.ArtifactDirectory}\n" +
            string.Join("\n", result.Deaths.Select(d => $"{d.Time:F2} {d.Role} {d.Cause} {d.ActionId}")) +
            string.Join("\n", result.MechanicFailures) + string.Join("\n", result.Warnings.Take(4)));
        Assert.That(result.Elapsed, Is.GreaterThanOrEqualTo(stop - .05f));
        switch (window)
        {
            case Window.LimitCut:
                Assert.That(fragment.Count(TeaSkill.HawkBlaster), Is.EqualTo(18));
                Assert.That(fragment.Count(TeaSkill.Charge), Is.EqualTo(4));
                Assert.That(fragment.Resolved.Count(hit => hit.Action.ActionId == TeaConstants.ActionId.AlphaSword), Is.EqualTo(4));
                break;
            case Window.Alpha:
                Assert.That(fragment.Count(TeaSkill.Obloquy), Is.EqualTo(1));
                Assert.That(fragment.Count(TeaSkill.Cross), Is.EqualTo(3));
                break;
            case Window.Beta:
                Assert.That(fragment.Count(TeaSkill.Jump), Is.EqualTo(3));
                Assert.That(fragment.Count(TeaSkill.Radiant), Is.EqualTo(1));
                break;
            case Window.Judgment:
                Assert.That(fragment.Count(TeaSkill.AlmightyHit), Is.GreaterThan(0));
                Assert.That(fragment.Count(TeaSkill.Grace), Is.EqualTo(1));
                break;
            case Window.Prison:
                Assert.That(frozen, Is.EqualTo(new[] { 3, 2, 1, 0, 6, 7, 5, 4 }));
                Assert.That(fragment.LockedAfterEnd, Is.Zero);
                break;
        }
    }
}
