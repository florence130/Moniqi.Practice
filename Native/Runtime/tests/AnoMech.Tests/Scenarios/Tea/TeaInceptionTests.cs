using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Tests;

public sealed class TeaInceptionTests
{
    [Test]
    public void PrimeRecoversAMissedRevealBeforeTheStackWithoutBecomingTargetable()
    {
        var scenario = new TeaP3AlexanderPrimeScenario(false, true);
        var revealed = false;
        var result = ScenarioRun.Execute(typeof(TeaP3AlexanderPrimeScenario), 1, 178, new()
        {
            CreateScenario = () => scenario, StopAt = 24.8f + 81f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (scenario.LastState?.Objects.AlexanderPrime is not { } boss || scenario.Elapsed < 79.2f) return;
                var model = ((FakeBattleCharas)Natives.BattleCharas).Find(boss.EntityId)!;
                if (scenario.Elapsed < 79.45f) model.IsDrawObjectVisible = false;
                if (scenario.Elapsed is >= 79.7f and < 79.82f)
                    revealed = model.IsDrawObjectVisible && !boss.Targetable &&
                        Vector3.Distance(boss.Position, boss.ClientPosition!.Value) < .1f;
            }
        });
        Assert.That(result.Passed, Is.True, () => result.ToString());
        Assert.That(revealed, Is.True);
    }

    [TestCase(0, 60)]
    [TestCase(1, 15)]
    public void AStalledTetherModelCatchesUpWithoutChangingTheChase(int strategy, int fps)
    {
        var scenario = new TeaP3AlexanderPrimeScenario(false, true);
        var stalled = false;
        var checkedChase = false;
        var result = ScenarioRun.Execute(typeof(TeaP3AlexanderPrimeScenario), strategy, 178, new()
        {
            CreateScenario = () => scenario, PlayerRole = MeleeDpsA, FrameSeconds = 1f / fps,
            StopAt = 24.8f + 54, WriteArtifactsOnFailure = false,
            Overrides = raw => ((TeaP3AlexanderPrimeStateOverrides)raw).Orb[MeleeDpsA] = true,
            Probe = probe =>
            {
                if (scenario.LastState is not { } state || scenario.Elapsed is < 42.1f or > 44) return;
                var orb = state.Objects.Plasmaspheres[state.OrbHolders.ToList().IndexOf(MeleeDpsA)]!;
                var model = ((FakeBattleCharas)Natives.BattleCharas).Find(orb.EntityId)!;
                if (scenario.Elapsed < 43.5f)
                {
                    model.Teleport(probe.World.Coordinates.ToGlobal(orb.SpawnConfig.Placement.Position), model.Rotation);
                    stalled = true;
                }
                else if (!checkedChase && scenario.Elapsed >= 43.8f)
                {
                    checkedChase = true;
                    Assert.That(Vector3.Distance(orb.Position, orb.SpawnConfig.Placement.Position), Is.InRange(6.0, 7.5));
                    Assert.That(Vector3.Distance(orb.ClientPosition!.Value, orb.Position), Is.LessThan(2f));
                }
            }
        });
        Assert.That(result.Passed, Is.True, () => result.ToString());
        Assert.That(stalled && checkedChase, Is.True);
    }

    [TestCase(0, 60, false)]
    [TestCase(1, 15, false)]
    [TestCase(0, 15, true)]
    [TestCase(1, 60, true)]
    public void TanksCoverAHumanSentenceOnTheCorrectWing(int strategy, int fps, bool lateHeart)
    {
        var scenario = new TeaP3AlexanderPrimeScenario(false, true);
        var north = new Vector2(MathF.Sin(MathF.PI / 8), -MathF.Cos(MathF.PI / 8));
        var spot = new Vector2(north.Y, -north.X) * 17f + north * 6f;
        var stackChecked = false;
        SimEnemy? missing = null;
        var result = ScenarioRun.Execute(typeof(TeaP3AlexanderPrimeScenario), strategy, 178, new()
        {
            CreateScenario = () => scenario, PlayerRole = MeleeDpsA, FrameSeconds = 1f / fps,
            StopAt = 24.8f + 80.3f, WriteArtifactsOnFailure = false,
            Takeovers = [new(24.8f + 77.5f, spot)],
            Overrides = raw =>
            {
                var choices = (TeaP3AlexanderPrimeStateOverrides)raw;
                choices.SacramentSpot = 0;
                choices.Debuff[MeleeDpsA] = InceptionDebuff.SharedSentence;
            },
            Probe = probe =>
            {
                if (scenario.LastState is not { } state) return;
                if (lateHeart && scenario.Elapsed is >= 72.8f and < 73.3f)
                {
                    missing ??= state.Objects.TrueHeart;
                    state.Objects.TrueHeart = null;
                }
                else if (missing != null && scenario.Elapsed < 73.5f)
                    state.Objects.TrueHeart = missing;
                if (scenario.Elapsed < 79.7f || stackChecked) return;
                stackChecked = true;
                var holder = probe.Member(MeleeDpsA)!;
                Assert.That(state.SharedSentence, Is.EqualTo(MeleeDpsA));
                Assert.That(Vector3.Distance(holder.Position, new(spot.X, 0, spot.Y)), Is.LessThan(.1f));
                foreach (var tank in new[] { MainTank, OffTank })
                    Assert.That(Vector3.Distance(probe.Member(tank)!.Position, holder.Position), Is.LessThan(3f));
            }
        });
        Assert.That(result.Passed, Is.True, () => result.ToString());
        if (lateHeart) Assert.That(missing, Is.Not.Null);
        Assert.That(stackChecked, Is.True);
    }
}
