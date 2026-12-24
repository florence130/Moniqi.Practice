using System.Numerics;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P5Omega;

namespace AnoMech.Tests;

public sealed class TopOmegaTimingTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void FirstSafeSpotIsOccupiedBeforeTheWeaponsResolve(bool mlm)
    {
        var weapons = new HashSet<(OmegaAttack, OmegaAttack)>();
        for (var seed = 0; seed < 48 && weapons.Count < 4; ++seed)
        {
            var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5Omega);
            run.PrepareP5Strategy(mlm ? TopP5Strategy.Mlm : TopP5Strategy.Standard);
            var result = ScenarioRun.Execute(typeof(TopRun), 0, seed, new()
            {
                CreateScenario = () => run, PlayerRole = (PartyRole)(seed % 8),
                StopAt = 30, FrameSeconds = 1f / 30, WriteArtifactsOnFailure = false,
                Probe = probe =>
                {
                    if (!probe.Crossed(22.8f) || run.P5?.Active is not TopP5OmegaScenario { LastState: { } state }) return;
                    weapons.Add((state.OmegaAttacks[0], state.OmegaAttacks[1]));
                    var tank = probe.Member(PartyRole.MainTank)!;
                    foreach (var member in probe.World.Party.ActiveMembers())
                        Assert.That(Vector3.Distance(member.Position, tank.Position), Is.LessThan(1.6f),
                            $"seed {seed}, {member.Position} late to the first safe spot at {tank.Position}");
                }
            });
            Assert.That(result.Passed, Is.True, () => $"seed {seed} {result}");
        }
        Assert.That(weapons, Has.Count.EqualTo(4));
    }
}
