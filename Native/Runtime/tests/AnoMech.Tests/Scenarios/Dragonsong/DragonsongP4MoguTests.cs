using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState;

namespace AnoMech.Tests;

public sealed class DragonsongP4MoguTests
{
    private static readonly PartyRole[] West = [MainTank, MeleeDpsA, MeleeDpsB, RegenHealer];
    private static readonly PartyRole[] East = [OffTank, PhysRangedDps, CasterDps, ShieldHealer];
    private static readonly PartyRole[] Roles = Enum.GetValues<PartyRole>();
    private static readonly PartyRole[] AroundEye = [MainTank, OffTank, RegenHealer, ShieldHealer];
    private static readonly Vector3[] Directions = [new(-1,0,-1), new(1,0,-1), new(1,0,1), new(-1,0,1)];

    [Test]
    public void EveryInitialColourPatternUsesTheTwoQueuesCentreAndOrbSideHandoffs()
    {
        var patterns = 0;
        foreach (var mask in Enumerable.Range(0, 256).Where(i => BitOperations.PopCount((uint)i) == 4))
        {
            var red = Roles.Where(r => (mask & 1 << (int)r) != 0).ToArray();
            var firstContact = new Dictionary<PartyRole, Vector3>();
            var secondContact = new Dictionary<PartyRole, Vector3>();
            var checks = 0;
            var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 1000 + mask, new()
            {
                Overrides = value => ((DragonsongP4EyesStateOverrides)value).InitialRed = red,
                StopAt = 44.9f,
                Probe = p =>
                {
                    if (p.Crossed(ColorsAt - .3f))
                    {
                        foreach (var queue in new[] { West, East })
                        {
                            var row = queue.Select(r => p.Member(r)!.Position).ToArray();
                            Assert.That(row.Select(pos => pos.X * (queue == West ? -1 : 1)), Is.All.GreaterThan(2));
                            Assert.That(row.Max(pos => pos.X) - row.Min(pos => pos.X), Is.LessThan(.7f));
                            Assert.That(row.Select(pos => pos.Z), Is.Ordered.Ascending);
                        }
                        checks++;
                    }
                    if (p.World.Events.Elapsed > ColorsAt && p.World.Events.Elapsed < BlueReadyAt)
                    {
                        foreach (var role in Roles)
                        {
                            var actor = p.Member(role)!;
                            if (!actor.HasStatus(StatusId.BoundAndDetermined)) continue;
                            var contact = p.World.Events.Elapsed < YellowReadyAt ? firstContact : secondContact;
                            contact.TryAdd(role, actor.Position);
                        }
                    }
                    if (p.Crossed(YellowReadyAt - .15f))
                    {
                        foreach (var role in Roles)
                        {
                            var dps = role >= MeleeDpsA;
                            Assert.That(p.Member(role)!.HasStatus(StatusId.Clawbound), Is.EqualTo(dps), $"{mask} {role}");
                            Assert.That(firstContact.ContainsKey(role), Is.EqualTo(red.Contains(role) != dps), role.ToString());
                            if (firstContact.TryGetValue(role, out var at))
                                Assert.That(at.Length(), Is.LessThan(2), $"Initial exchange {role} at {at}");
                        }
                        checks++;
                    }
                    if (p.Crossed(BlueReadyAt - .1f))
                    {
                        foreach (var role in Roles)
                        {
                            Assert.That(p.Member(role)!.HasStatus(StatusId.Clawbound), Is.EqualTo(role < MeleeDpsA));
                            Assert.That(secondContact.TryGetValue(role, out var at), Is.True, role.ToString());
                            Assert.That(at.X * (West.Contains(role) ? -1 : 1), Is.GreaterThan(14), $"Return {role} at {at}");
                        }
                        checks++;
                    }
                    if (p.Crossed(44.5f)) { AssertFormation(p, AroundEye); checks++; }
                }
            });
            Assert.That(run.Passed, Is.True, run.ToString);
            Assert.That(checks, Is.EqualTo(4));
            patterns++;
        }
        Assert.That(patterns, Is.EqualTo(70));
    }

    [Test]
    public void DiveSwappersUseTheActualStruckPositionsWhenTheOutsidePlayersTradePlaces()
    {
        var check = 0;
        var west = new Vector3(-15.8f, 0, -5.1f);
        var east = new Vector3(-4.2f, 0, -5.1f);
        var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 2026, new()
        {
            PlayerRole = MeleeDpsA, StopAt = DiveAt[3] - .1f,
            Overrides = value => ((DragonsongP4EyesStateOverrides)value).DivePicks = [(1, 0), (0, 1), (0, 1), (0, 1)],
            Takeovers = [new(44f, new(east.X, east.Z), Bot: MainTank), new(44f, new(west.X, west.Z), Bot: OffTank)],
            Probe = p =>
            {
                p.World.Teaching.Enabled = true;
                if (p.Crossed(DiveAt[0] + .4f))
                {
                    Assert.That(p.Member(MeleeDpsA)!.MoveDestination, Is.EqualTo(west));
                    Assert.That(p.Member(MeleeDpsB)!.MoveDestination, Is.EqualTo(east));
                    var cue = p.World.Teaching.Read()!;
                    Assert.That(new Vector3(cue.x, 0f, cue.z), Is.EqualTo(west));
                    check++;
                }
                if (p.Crossed(DiveAt[1] - .25f))
                {
                    AssertFormation(p, [MeleeDpsA, MeleeDpsB, RegenHealer, ShieldHealer]);
                    check++;
                }
                if (p.Crossed(DiveAt[2] - .25f))
                {
                    AssertFormation(p, [MeleeDpsA, MeleeDpsB, PhysRangedDps, CasterDps]);
                    check++;
                }
                if (p.Crossed(DiveAt[3] - .25f))
                {
                    AssertFormation(p, [OffTank, MainTank, PhysRangedDps, CasterDps]);
                    check++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(check, Is.EqualTo(4));
    }

    [Test]
    public void BothBlueDpsWaitForTheirSidesSecondBlueOrb()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 2026, new()
        {
            Overrides = value => ((DragonsongP4EyesStateOverrides)value).InitialRed = [MeleeDpsA, MeleeDpsB, PhysRangedDps, CasterDps],
            StopAt = 44.95f,
            Probe = p =>
            {
                if (p.Crossed(25.5f)) p.Member(MeleeDpsB)!.AddStatus(StatusId.BoundAndDetermined, 7.4f);
                if (p.Crossed(32.85f))
                {
                    Assert.That(p.Member(MeleeDpsA)!.HasStatus(StatusId.Fangbound), Is.True);
                    Assert.That(p.Member(MeleeDpsA)!.Position.X, Is.LessThan(-15));
                    Assert.That(p.Member(MeleeDpsB)!.Position.X, Is.LessThan(-15));
                    checks++;
                }
                if (!p.Crossed(44.5f)) return;
                AssertFormation(p, AroundEye);
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    [Test]
    public void DivesReadTheCurrentSlotsAndTheFirstHitPairReturnsInSupportPriority()
    {
        var pairs = (from a in Enumerable.Range(0, 4) from b in Enumerable.Range(0, a) select (a, b)).ToArray();
        for (var i = 0; i < pairs.Length; i++)
        {
            (int, int)[] picks = [pairs[i], pairs[(i + 3) % 6], pairs[(i + 1) % 6], pairs[(i + 5) % 6]];
            var owners = AroundEye.ToArray();
            var first = new List<PartyRole>();
            var checks = 0;
            var run = ScenarioRun.Execute(typeof(DragonsongP4EyesScenario), 0, 189 + i, new()
            {
                Overrides = value => ((DragonsongP4EyesStateOverrides)value).DivePicks = picks,
                StopAt = DiveAt[3] + .5f,
                Probe = p =>
                {
                    for (var wave = 0; wave < 4; wave++)
                    {
                        if (p.Crossed(DiveAt[wave] - .2f)) { AssertFormation(p, owners); checks++; }
                        if (wave == 3 || !p.Crossed(DiveAt[wave] + .15f)) continue;
                        var sorted = owners.Order().ToArray();
                        var (a, b) = picks[wave];
                        var dived = new[] { sorted[a], sorted[b] };
                        if (wave == 0) first.AddRange(dived.Order());
                        var incoming = wave == 0 ? new[] { MeleeDpsA, MeleeDpsB } :
                            wave == 1 ? [PhysRangedDps, CasterDps] : first.ToArray();
                        var clockwise = Array.FindIndex(owners, dived.Contains);
                        var reverse = Array.FindLastIndex(owners, dived.Contains);
                        owners[clockwise] = incoming[0];
                        owners[reverse] = incoming[1];
                    }
                }
            });
            Assert.That(run.Passed, Is.True, run.ToString);
            Assert.That(checks, Is.EqualTo(4));
        }
    }

    private static void AssertFormation(ScenarioProbe p, PartyRole[] owners)
    {
        foreach (var role in Roles)
        {
            var slot = Array.IndexOf(owners, role);
            var actor = p.Member(role)!;
            var delta = actor.Position - DragonsongP4EyesScenario.BlueEye;
            Assert.That(actor.HasStatus(StatusId.Clawbound), Is.EqualTo(slot >= 0), role.ToString());
            if (slot < 0) Assert.That(delta.Length(), Is.LessThan(1), role.ToString());
            else
            {
                Assert.That(delta.X * Directions[slot].X, Is.GreaterThan(3), role.ToString());
                Assert.That(delta.Z * Directions[slot].Z, Is.GreaterThan(3), role.ToString());
            }
        }
    }
}
