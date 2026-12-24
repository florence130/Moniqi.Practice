using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P3;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopMonitorTests
{
    [Test]
    public void BossAndThreeHoldersSelectEachSeatExactlyOnce()
    {
        var sides = new HashSet<bool>();
        var loaded = new HashSet<(PartyRole, ushort)>();
        for (var seed = 0; seed < 64; ++seed)
        {
            var opening = new TopMonitorOpening();
            var verified = false;
            var result = ScenarioRun.Execute(typeof(TopMonitorOpening), 0, seed, new()
            {
                CreateScenario = () => opening, PlayerRole = (PartyRole)(seed % 8),
                WriteArtifactsOnFailure = false, StopAt = 12.25f,
                Probe = probe =>
                {
                    if (probe.Crossed(5))
                    {
                        var holder = 0;
                        var other = 0;
                        foreach (var role in TopMoogleAi.Priority)
                        {
                            var sign = opening.Monitors!.State.Loading.ContainsKey(role)
                                ? Sign.Bind1 + holder++ : Sign.Attack1 + other++;
                            Assert.That(probe.World.Party.HasMark(sign, probe.Member(role)!), Is.True);
                        }
                    }
                    if (!probe.Crossed(TopMonitors.FireAt + .25f)) return;
                    var monitors = opening.Monitors!;
                    foreach (var (role, spot) in TopMonitorsAi.Fixed(monitors.State))
                        Assert.That(probe.World.Party.HasMark(spot.Mark, probe.Member(role)!), Is.False);
                    sides.Add(monitors.State.Left);
                    foreach (var (role, status) in monitors.State.Loading) loaded.Add((role, status));
                    Assert.That(monitors.State.Loading.Count, Is.EqualTo(3));
                    Assert.That(monitors.Targets, Is.EquivalentTo(Enum.GetValues<PartyRole>()));
                    Assert.That(probe.World.Party.AllMembers().Any(m =>
                        m.HasStatus(StatusId.PlayerMonitorLeft) || m.HasStatus(StatusId.PlayerMonitorRight)), Is.False);
                    verified = true;
                }
            });
            Assert.That(result.Passed && verified, Is.True, () => $"seed {seed}\n{result}");
        }
        Assert.That(sides.Count, Is.EqualTo(2));
        Assert.That(loaded.Count, Is.EqualTo(16));
    }

    [Test]
    public void TurningAManualMonitorAroundChangesItsActualTargets()
    {
        const int seed = 635;
        var plan = TopMonitorsAi.Fixed(new TopMonitorState(new Rng(seed)));
        var holder = plan.First(kv => kv.Value.Facing.HasValue);
        var opening = new TopMonitorOpening();
        var misdirected = false;
        var result = ScenarioRun.Execute(typeof(TopMonitorOpening), 0, seed, new()
        {
            CreateScenario = () => opening, PlayerRole = holder.Key, StopAt = 12.25f, WriteArtifactsOnFailure = false,
            Takeovers = [new(9.4f, holder.Value.Point, holder.Value.Facing + MathF.PI)],
            Probe = probe =>
            {
                if (probe.Crossed(TopMonitors.FireAt + .15f))
                    misdirected = opening.Monitors!.Targets.Distinct().Count() != 8;
            }
        });
        Assert.That(result.Failure, Is.Null);
        Assert.That(misdirected, Is.True, result.ToString());
        Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.OversampledWaveCannonAoe), Is.True, result.ToString());
    }
}
