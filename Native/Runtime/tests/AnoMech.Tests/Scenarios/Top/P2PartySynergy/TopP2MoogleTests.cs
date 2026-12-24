using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P2PartySynergy;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.P2PartySynergy.PlaystationSymbol;

namespace AnoMech.Tests;

public sealed class TopP2MoogleTests
{
    private static readonly PartyRole[] Left = [RegenHealer, MainTank, OffTank, MeleeDpsA];
    private static readonly PartyRole[] Right = [MeleeDpsB, PhysRangedDps, CasterDps, ShieldHealer];
    private static readonly PlaystationSymbol[] FromEye = [Circle, Cross, Triangle, Square];

    [Test]
    public void FirstDodgeUsesTheNearFlankBeforeReadingSymbols()
    {
        var before = new Dictionary<PartyRole, Vector2>();
        var after = new Dictionary<PartyRole, Vector2>();
        var result = ScenarioRun.Execute(typeof(TopP2PartySynergyScenario), 2, 635, new()
        {
            StopAt = 15.9f, WriteArtifactsOnFailure = false,
            Overrides = value =>
            {
                var options = (TopP2PartySynergyStateOverrides)value;
                options.AttackDir = Direction.N;
                options.AttackM = OmegaAttack.Sword;
                options.AttackF = OmegaAttack.Staff;
            },
            Probe = probe =>
            {
                if (probe.Crossed(10.8f)) Capture(probe, Direction.N, before);
                if (probe.Crossed(15.7f)) Capture(probe, Direction.N, after);
            }
        });
        Assert.That(result.Passed, Is.True, result.ToString());
        Assert.That(after.Values.Count(p => p.X < 0), Is.EqualTo(4));
        foreach (var (role, point) in before)
            Assert.That(Math.Sign(after[role].X), Is.EqualTo(Math.Sign(point.X)), role.ToString());
    }

    [TestCase(false, 0, 4, -1)]
    [TestCase(true, 1, 6, -1)]
    [TestCase(false, 1, 2, 2)]
    [TestCase(true, 1, 2, 2)]
    [TestCase(false, 5, 6, 2)]
    [TestCase(true, 5, 6, 1)]
    [TestCase(true, 7, 4, 0)]
    [TestCase(false, 0, 3, 3)]
    public void SymbolAndStackOrderAreReadInTheEyeFrame(bool remote, int first, int second, int exchange)
    {
        var both = Left.Concat(Right).ToArray();
        var eye = Direction.NE;
        var clones = Direction.W;
        var positions = new Dictionary<PartyRole, Vector2>();
        var stacks = new Dictionary<PartyRole, Vector2>();
        var lineup = new Dictionary<PartyRole, Vector2>();
        var marksChecked = 0;
        var run = ScenarioRun.Execute(typeof(TopP2PartySynergyScenario), 2, 635, new()
        {
            PlayerRole = both[first],
            Overrides = value =>
            {
                var options = (TopP2PartySynergyStateOverrides)value;
                options.NewNorthA = eye;
                options.NewNorthB = clones;
                options.Glitch = remote ? GlitchType.Far : GlitchType.Mid;
                options.AttackM = first % 2 == 0 ? OmegaAttack.Sword : OmegaAttack.Shield;
                options.AttackF = second % 2 == 0 ? OmegaAttack.Staff : OmegaAttack.Legs;
                for (var i = 0; i < 4; ++i)
                    options.Symbol[Left[i]] = options.Symbol[Right[i]] = FromEye[i];
                options.Stack[both[first]] = options.Stack[both[second]] = true;
            },
            Probe = probe =>
            {
                if (probe.Crossed(7.8f)) Capture(probe, Direction.N, lineup);
                if (probe.Crossed(8.15f) || probe.Crossed(22.5f) || probe.Crossed(35.1f))
                {
                    var active = marksChecked++ < 2;
                    Sign[] shapes = [Sign.Circle, Sign.Cross, Sign.Triangle, Sign.Square];
                    for (var row = 0; row < 4; ++row)
                    {
                        Assert.That(probe.World.Party.HasMark(shapes[row], probe.Member(Left[row])!), Is.EqualTo(active));
                        Assert.That(probe.World.Party.HasMark((Sign)(remote ? 3 - row : row),
                            probe.Member(Right[row])!), Is.EqualTo(active));
                    }
                }
                if (probe.Crossed(22.5f))
                {
                    var unit = probe.World.Children.OfType<SimEnemy>()
                        .Single(e => e.BNpcBaseId == TopConstants.BNpcBaseId.OpticalUnit);
                    var actual = new Direction(MathF.Atan2(unit.Position.X, -unit.Position.Z));
                    Assert.That(actual.Index(), Is.EqualTo(eye.Index()));
                    Capture(probe, actual, positions);
                }
                if (probe.Crossed(33.2f)) Capture(probe, clones, stacks);
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(marksChecked, Is.EqualTo(3));
        Assert.That(lineup.OrderBy(entry => entry.Value.X).Select(entry => entry.Key), Is.EqualTo(both));
        Assert.That(lineup.Values.All(pos => MathF.Abs(pos.Y - 5.8f) < .15f), Is.True);
        float[] rows = [-16, -5.5f, 5.5f, 16];
        for (var i = 0; i < 4; i++)
        {
            var x = remote && i is 1 or 2 ? 18 : 11;
            Near(positions[Left[i]], new(-x, rows[i]));
            Near(positions[Right[i]], new(x, rows[remote ? 3 - i : i]));
            var west = remote ? new Vector2(-19, 0) : new Vector2(-15, 0);
            var other = remote ? new Vector2(19, 0) : new Vector2(0, 15);
            Near(stacks[Left[i]], exchange == i ? other : west);
            Near(stacks[Right[i]], exchange == i ? west : other);
        }
    }

    [Test]
    public void ExistingAndReassignedManualSignsSurviveTheMoogleWindow()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(TopP2PartySynergyScenario), 2, 103, new()
        {
            Probe = probe =>
            {
                var party = probe.World.Party;
                if (probe.Crossed(7.5f)) party.Mark(Sign.Bind3, probe.Member(MainTank)!);
                if (probe.Crossed(9f))
                {
                    Assert.That(party.HasMark(Sign.Bind3, probe.Member(MainTank)!), Is.True);
                    party.Mark(Sign.Attack1, probe.Member(OffTank)!);
                    ++checks;
                }
                if (probe.Crossed(35.1f))
                {
                    Assert.That(party.HasMark(Sign.Bind3, probe.Member(MainTank)!), Is.True);
                    Assert.That(party.HasMark(Sign.Attack1, probe.Member(OffTank)!), Is.True);
                    ++checks;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(checks, Is.EqualTo(2));
    }

    [Test]
    public void ExistingStrategyIndicesAreStableAndAllCloneCombinationsResolve()
    {
        var strategies = new TopP2PartySynergyScenario().AiStrats;
        Assert.That(strategies.Select(s => s.Name), Is.EqualTo(new[] { "NA pf", "LPDU", "莫古力" }));
        for (var i = 0; i < 8; ++i)
        {
            var result = ScenarioRun.Execute(typeof(TopP2PartySynergyScenario), 2, 100 + i, new()
            {
                PlayerRole = (PartyRole)i,
                Probe = probe =>
                {
                    if (!probe.Crossed(21.5f)) return;
                    var unit = probe.World.Children.OfType<SimEnemy>()
                        .Single(e => e.BNpcBaseId == TopConstants.BNpcBaseId.OpticalUnit);
                    var fromCenter = Vector2.Normalize(new Vector2(unit.Position.X, unit.Position.Z));
                    var facing = new Vector2(MathF.Sin(unit.Rotation), MathF.Cos(unit.Rotation));
                    Assert.That(Vector2.Dot(fromCenter, facing), Is.LessThan(-.999f));
                    Assert.That(new Direction(MathF.Atan2(fromCenter.X, -fromCenter.Y)).Index(), Is.EqualTo(i));
                    if (i == 7) Near(new(unit.Position.X, unit.Position.Z), new(-31.82f, -31.82f));
                },
                Overrides = value =>
                {
                    var options = (TopP2PartySynergyStateOverrides)value;
                    options.NewNorthA = Direction.All[i];
                    options.NewNorthB = Direction.All[(i + 3) % 8];
                    options.Glitch = (i & 4) == 0 ? GlitchType.Mid : GlitchType.Far;
                    options.AttackM = (i & 2) == 0 ? OmegaAttack.Sword : OmegaAttack.Shield;
                    options.AttackF = (i & 1) == 0 ? OmegaAttack.Legs : OmegaAttack.Staff;
                }
            });
            Assert.That(result.Passed, Is.True, result.ToString());
        }
    }

    private static void Capture(ScenarioProbe probe, Direction north, Dictionary<PartyRole, Vector2> output)
    {
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            var position = probe.Member(role)!.Position;
            output[role] = Vector2.Transform(new(position.X, position.Z), Matrix3x2.CreateRotation(-north.RadiansFromNorth));
        }
    }

    private static void Near(Vector2 actual, Vector2 expected) =>
        Assert.That(Vector2.Distance(actual, expected), Is.LessThan(1), $"Expected {expected}, got {actual}");
}
