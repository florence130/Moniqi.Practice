using System.Globalization;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top;
using AnoMech.Scenarios.Top.P5;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Core.Game.Party.PartyRole;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Tests;

public sealed class TopP6TransitionTests
{
    private const float Check = TopP5.CheckAt;
    private const float Targetable = Check + 55.96f;
    private const float Mechanics = Check + 57.27f;

    private static bool Track(Dictionary<string, string> row, uint actor, uint timeline) =>
        row["kind"] == "ac" && row["id"] == "0x197" && row["actor"] == actor.ToString("X8") &&
        row["p"] == SimTimeline.Params(timeline);

    private static float Offset(Dictionary<string, string> row) =>
        float.Parse(row["t"], CultureInfo.InvariantCulture) - Check;

    private static void RunFromP5(Action<ScenarioProbe, TopRun, FakeBattleCharas> probe, float end,
        bool pass = true, bool mute = false, string? expectedFailure = null)
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P5);
        run.PrepareP5Strategy(TopP5Strategy.Mlm);
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, PlayerRole = MeleeDpsA, StopAt = end, WriteArtifactsOnFailure = false,
            Configure = config => config.SuppressBgm = mute,
            Probe = p =>
            {
                for (var i = 0; i < TopP5.RayTimes.Length; i++)
                    if (p.Crossed(TopP5.RayTimes[i] + 1))
                        ((ICombatEncounter90)run).ConfirmAbility(p.Member(i % 2 == 0 ? OffTank : MainTank)!,
                            run.Boss!, TopP5.Provoke, (uint)i + 1);
                if (p.Crossed(Check - .5f) && pass)
                    run.Boss!.ApplyDamage(run.Boss.Health - TopP5.Health / 5, 75, source: p.Game.Player);
                probe(p, run, (FakeBattleCharas)Natives.BattleCharas);
            }
        });
        Assert.That(result.Failure, Is.Null, result.ToString());
        Assert.That(result.Warnings.Where(w => w.Contains("threw") || w.Contains("cleanup failed")), Is.Empty);
        if (expectedFailure != null)
        {
            Assert.That(result.Deaths, Is.Empty, result.ToString());
            Assert.That(result.MechanicFailures.Single().Reason, Does.Contain(expectedFailure));
        }
        else if (pass) Assert.That(result.Passed, Is.True, result.ToString());
        else Assert.That(result.Deaths.Any(d => d.ActionId == ActionId.BlindFaithFail), Is.True, result.ToString());
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void SuccessfulBlindFaithLinksThreeActorsAndHandsOffTheSameBoss(bool ready, bool mute)
    {
        SimEnemy? previous = null, alpha = null, omegaF = null, final = null;
        uint previousId = 0, alphaId = 0, omegaFId = 0;
        var checks = 0;
        RunFromP5((probe, run, fake) =>
        {
            if (probe.Crossed(Check - 12))
            {
                fake.PacketSpawnFrames = (3, 3);
                if (ready) fake.PreloadedActors.UnionWith([15989, 15990, 15725]);
            }
            if (probe.Crossed(Check - 9))
            {
                fake.PacketSpawnFrames = default;
                previous = run.Boss;
                previousId = previous!.EntityId;
                var actors = probe.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
                alpha = actors.Single(e => e.BNpcBaseId == 15989);
                omegaF = actors.Single(e => e.BNpcBaseId == 15990);
                final = actors.Single(e => e.BNpcBaseId == 15725);
                alphaId = alpha.EntityId;
                omegaFId = omegaF.EntityId;
                Assert.That(Vector3.Distance(alpha.Position, new(0, 0, 1.4f)), Is.LessThan(.001));
                Assert.That(omegaF.Position, Is.EqualTo(Vector3.Zero));
                Assert.That(omegaF.Rotation, Is.Zero.Within(.001));
                Assert.That(final.Rotation, Is.Zero.Within(.001));
                foreach (var actor in new[] { alpha, omegaF, final })
                {
                    Assert.That(actor.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.HiddenUntilShown));
                    Assert.That(actor.Targetable || actor.InEnemyList || actor.SpawnConfig.Engaged, Is.False);
                }
                Assert.That(previous.Targetable && previous.InEnemyList, Is.True);
                Assert.That(previous.HasStatus(StatusId.OmegaF), Is.True);
                Assert.That(previous.Rotation, Is.Zero.Within(.001));
                Assert.That(final.HealthFloor, Is.EqualTo(uint.MaxValue));
                ++checks;
            }
            if (probe.Crossed(Check + 1.1f))
            {
                Assert.That(probe.World.Party.ActiveMembers().Any(m => m.ActionsLocked || m.MovementLocked), Is.False);
                Assert.That(fake.ActionEffects.Any(a => a.Effect.ActionId == 32626), Is.False);
                ++checks;
            }
            if (probe.Crossed(Check + 1.32f))
            {
                Assert.That(fake.ActionEffects.Any(a => a.Effect.ActionId == 32626), Is.True);
                Assert.That(probe.World.Party.ActiveMembers().Count(m => m.HasStatus(2408)), Is.EqualTo(8));
                ++checks;
            }
            if (probe.Crossed(Check + 4))
            {
                Assert.That(run.Boss, Is.SameAs(final));
                Assert.That(previous!.IsActive, Is.True);
                Assert.That(previous.InEnemyList || previous.Targetable || final!.InEnemyList || final.Targetable, Is.False);
                Assert.That(probe.World.Party.ActiveMembers().Count(m => m.ActionsLocked && m.MovementLocked), Is.EqualTo(8));
                Assert.That(probe.World.Party.ActiveMembers().All(m => m.Position.Z > 18 && m.Position.Length() < 20), Is.True);
                var cast = fake.ActionEffects.Single(a => a.Effect.ActionId == 31623);
                Assert.That(cast.Source, Is.EqualTo(previous.EntityId));
                Assert.That(cast.Effect.Targets!.Single().Id, Is.EqualTo(previous.GameObjectId));
                var push = fake.ActionEffects.Single(a => a.Effect.ActionId == 32626);
                Assert.That(push.Effect.Targets!, Has.Count.EqualTo(8));
                Assert.That(push.Effect.Targets!.All(t => t.Effects!.Contains(ActionEffectEntry.StatusGain(2408, 0xC7))), Is.True);
                Assert.That(fake.Timeline.Rows.Any(r => r["kind"] == "weather" && r["id"] == "175"), Is.False);
                // The fake handles warp controls but does not run the fade in 31623.
                // Cover both the native fade and a client that missed it.
                if (ready) fake.Find(previousId)!.IsDrawObjectVisible = false;
                ++checks;
            }
            if (probe.Crossed(Check + 5.3f))
            {
                Assert.That(previous!.Proxy!.IsDrawObjectVisible, Is.False);
                Assert.That(final!.Proxy!.IsDrawObjectVisible, Is.False);
                var hides = fake.Timeline.Rows.Where(r =>
                    Offset(r) >= 0 && Track(r, previousId, ActionTimelineId.WarpStart)).ToArray();
                Assert.That(hides.Length, Is.EqualTo(ready ? 0 : 1));
                if (!ready) Assert.That(Offset(hides.Single()), Is.EqualTo(5.1f).Within(.05));
                ++checks;
            }
            if (probe.Crossed(Check + 51))
            {
                Assert.That(run.P6!.Opened, Is.False);
                Assert.That(alpha!.IsActive && omegaF!.IsActive && previous!.IsActive, Is.True);
                Assert.That(final!.Targetable || final.InEnemyList, Is.False);
                Assert.That(final.Health, Is.EqualTo(TopP6.Health));
                if (ready) fake.Find(final.EntityId)!.IsDrawObjectVisible = true;
                ++checks;
            }
            if (probe.Crossed(Targetable - .15f))
            {
                Assert.That(alpha!.IsActive || omegaF!.IsActive || previous!.IsActive, Is.False);
                Assert.That(run.P6!.Opened || final!.Targetable || final.InEnemyList, Is.False);
                Assert.That(probe.World.Party.ActiveMembers().Count(m => m.ActionsLocked && m.MovementLocked), Is.EqualTo(8));
                ++checks;
            }
            if (probe.Crossed(Mechanics - .5f))
            {
                Assert.That(probe.World.Party.ActiveMembers().Any(m => m.HasStatus(2408)), Is.False);
                Assert.That(probe.World.Party.ActiveMembers().All(m => m.Position.Z < 18), Is.True);
                Assert.That(run.P6!.Elapsed, Is.EqualTo(-.5f).Within(.05));
                Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Game.Player!), Is.EqualTo(new[] { final }));
                ++checks;
            }
            if (!probe.Crossed(Mechanics + 6.2f)) return;
            Assert.That(run.Boss, Is.SameAs(final));
            Assert.That(final!.Targetable && final.InEnemyList && final.Proxy!.IsDrawObjectVisible, Is.True);
            Assert.That(final.HealthFloor, Is.Zero);
            Assert.That(final.CastActionId, Is.EqualTo(ActionId.CosmoMemory));
            Assert.That(run.P6!.Elapsed, Is.EqualTo(6.2f).Within(.08f));
            var rows = fake.Timeline.Rows.Where(r => Offset(r) >= -11.5f).ToArray();
            var camera = rows.Single(r => Track(r, omegaFId, 4574));
            Assert.That(Offset(camera), Is.InRange(2.14f, 2.39f));
            Assert.That(rows.Single(r => Track(r, alphaId, 4573))["t"], Is.EqualTo(camera["t"]));
            Assert.That(rows.Single(r => Track(r, final.EntityId, 4561))["t"], Is.EqualTo(camera["t"]));
            Assert.That(rows.Count(r => Track(r, final.EntityId, ActionTimelineId.WarpEnd)), Is.EqualTo(ready ? 0 : 1));
            float Cue(string kind, string id) => Offset(rows.Single(r => r["kind"] == kind && r["id"] == id));
            Assert.That(Cue("director", "0x8000001A"), Is.EqualTo(Offset(camera)));
            Assert.That(Cue("director", "0x8000001B"), Is.EqualTo(55.91f).Within(.05));
            var lines = rows.Where(r => r["kind"] == "director" && r["id"] == "0x80000023").ToArray();
            Assert.That(lines.Select(r => r["p"]), Is.EqualTo(new[]
            {
                SimTimeline.Params(0x80000023, 0x8BEF, 50), SimTimeline.Params(0x80000023, 0x8BF1, 60),
                SimTimeline.Params(0x80000023, 0x8BF3, 60)
            }));
            Assert.That(lines.Select(Offset), Is.EqualTo(new[] { 14.79f, 37.32f, 46.87f }).Within(.05));
            var wall = rows.Where(r => r["kind"] == "map_effect" && r["id"] == "0").ToArray();
            Assert.That(wall.Select(Offset), Is.EqualTo(new[] { -11.21f, 55.96f }).Within(.05));
            Assert.That(wall[0]["detail"], Does.EndWith("flags=0x80004"));
            Assert.That(wall[1]["detail"], Does.EndWith("flags=0x20001"));
            Assert.That(rows.Any(r => r["kind"] == "map_effect_snapshot"), Is.False);
            Assert.That(Cue("weather", "175"), Is.EqualTo(36.65f).Within(.05));
            if (mute) Assert.That(rows.Any(r => r["kind"] == "bgm"), Is.False);
            else
            {
                Assert.That(Cue("bgm", "1"), Is.EqualTo(2.77f).Within(.05));
                Assert.That(Cue("bgm", "951"), Is.EqualTo(46.16f).Within(.05));
            }
            ++checks;
        }, Mechanics + 6.4f, mute: mute);
        Assert.That(checks, Is.EqualTo(9));
    }

    [TestCase(-9f, false)]
    [TestCase(2.43f, true)]
    [TestCase(39f, true)]
    public void ResetCancelsTheSceneOnEitherSideOfThePhaseHandoff(float at, bool started)
    {
        var reset = false;
        RunFromP5((probe, run, fake) =>
        {
            if (!probe.Crossed(Check + at)) return;
            var staged = probe.World.Children.OfType<SimEnemy>().Where(e =>
                e.IsActive && e.BNpcBaseId is 15989 or 15990 or 15725).ToArray();
            Assert.That(staged, Has.Length.EqualTo(3));
            var party = probe.World.Party.ActiveMembers().ToArray();
            Assert.That(party.Count(m => m.HasStatus(2408)), Is.EqualTo(started ? 8 : 0));
            probe.Game.Reset();
            ((FakeFramework)(object)Plugin.Framework).RunPending();
            probe.Game.Tick(ScenarioRun.FrameSeconds);
            Assert.That(probe.Game.ActiveScenario, Is.Null);
            Assert.That(run.Boss, Is.Null);
            Assert.That(staged.Any(actor => actor.IsActive), Is.False);
            Assert.That(party.Any(m => m.HasStatus(2408)), Is.False);
            Assert.That(Natives.PlayerConditions.StatusAffliction, Is.False);
            var rows = fake.Timeline.Rows;
            int Directors(string id) => rows.Count(row => row["kind"] == "director" && row["id"] == id);
            Assert.That(Directors("0x8000001A"), Is.EqualTo(started ? 1 : 0));
            Assert.That(Directors("0x8000001B"), Is.EqualTo(started ? 1 : 0));
            Assert.That(rows.Last(r => r["kind"] == "map_effect" && r["id"] == "0")["detail"],
                Does.EndWith("flags=0x20001"));
            var rowCount = rows.Count;
            probe.World.Events.Tick(Mechanics + 10);
            Assert.That(rows, Has.Count.EqualTo(rowCount));
            reset = true;
        }, Mechanics + 1);
        Assert.That(reset, Is.True);
    }

    [Test]
    public void ManualPlayerReceivesThePushButKeepsControlAfterTheCamera()
    {
        var checks = 0;
        RunFromP5((probe, run, _) =>
        {
            var player = probe.Game.Player!;
            if (probe.Crossed(Check - 1))
            {
                DebugBotControl.Enabled = false;
                player.StopMoving();
                player.SetPosition(new Vector3(3, 0, -2));
            }
            if (probe.Crossed(Check + 4))
            {
                Assert.That(Natives.PlayerConditions.StatusAffliction, Is.True);
                Assert.That(player.Position.X, Is.EqualTo(3).Within(.01));
                Assert.That(player.Position.Z, Is.GreaterThan(18));
                Assert.That(player.Position.Length(), Is.LessThan(20));
                ++checks;
            }
            if (!probe.Crossed(Mechanics + 4)) return;
            Assert.That(run.Boss!.Targetable, Is.True);
            Assert.That(Natives.PlayerConditions.StatusAffliction, Is.False);
            Assert.That(player.MoveDestination, Is.Null);
            Assert.That(player.Position.Z, Is.GreaterThan(18));
            Assert.That(probe.Member(OffTank)!.Position.Z, Is.EqualTo(3).Within(.2));
            ++checks;
        }, Mechanics + 4.2f);
        Assert.That(checks, Is.EqualTo(2));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MissedCameraWindowOrMissingActorDoesNotDelayOrInterruptCombat(bool stalled)
    {
        var opened = false;
        RunFromP5((probe, run, fake) =>
        {
            if (probe.Crossed(Check + 2))
            {
                if (stalled) probe.World.Events.Advance(1.5f);
                else probe.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 15989).Despawn();
            }
            if (!probe.Crossed(Mechanics + .2f)) return;
            Assert.That(run.P6!.Elapsed, Is.EqualTo(.2f).Within(.06));
            Assert.That(run.Boss!.Targetable && run.Boss.InEnemyList && run.Boss.Proxy!.IsDrawObjectVisible, Is.True);
            Assert.That(probe.World.Party.ActiveMembers().Any(m => m.ActionsLocked || m.MovementLocked), Is.False);
            // P5 helpers can occupy the same native slot before the final spawn.
            var rows = fake.Timeline.Rows.SkipWhile(r => r["kind"] != "spawn" || r["id"] != "15725").ToArray();
            Assert.That(rows.Any(r => r["kind"] == "director" &&
                r["id"] is "0x8000001A" or "0x8000001B" or "0x80000023"), Is.False);
            Assert.That(rows.Any(r => Track(r, run.Boss.EntityId, 4561)), Is.False);
            var show = rows.Single(r => Track(r, run.Boss.EntityId, ActionTimelineId.WarpEnd));
            Assert.That(Offset(show), Is.EqualTo(55.96f).Within(.05f));
            opened = true;
        }, Mechanics + .4f);
        Assert.That(opened, Is.True);
    }

    [Test]
    public void FailedBlindFaithRemovesHiddenActorsWithoutStartingTheScene()
    {
        var checkedFailure = false;
        RunFromP5((probe, run, fake) =>
        {
            if (!probe.Crossed(Check + 3)) return;
            Assert.That(run.P6, Is.Null);
            Assert.That(probe.World.Children.OfType<SimEnemy>().Any(e =>
                e.IsActive && e.BNpcBaseId is 15989 or 15990 or 15725), Is.False);
            Assert.That(fake.Timeline.Rows.Any(r => r["kind"] == "director" && r["id"] == "0x8000001A"), Is.False);
            Assert.That(fake.ActionEffects.Any(a => a.Effect.ActionId == 32626), Is.False);
            checkedFailure = true;
        }, Check + 4, pass: false);
        Assert.That(checkedFailure, Is.True);
    }

    [TestCase(-1f, 3f, "无法生成最终阶段首领")]
    [TestCase(40f, 56.5f, "未找到阿尔法欧米茄")]
    public void LostFinalBodyCannotStartAnEmptyCombatWindow(float removeAt, float verifyAt, string reason)
    {
        var checkedFailure = false;
        RunFromP5((probe, run, fake) =>
        {
            if (probe.Crossed(Check + removeAt))
                probe.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == 15725).Despawn();
            if (!probe.Crossed(Check + verifyAt)) return;
            Assert.That(run.P6?.Opened, Is.Not.True);
            Assert.That(((ICombatEncounter90)run).TargetsFor(probe.Game.Player!), Is.Empty);
            Assert.That(((ICombatEncounter90)run).TargetReturnsIn, Is.Null);
            Assert.That(probe.World.Party.ActiveMembers().Any(m => m.HasStatus(2408)), Is.False);
            Assert.That(probe.World.Children.OfType<SimEnemy>().Any(e =>
                e.IsActive && e.BNpcBaseId is 15989 or 15990 or 15725), Is.False);
            var director = fake.Timeline.Rows.Where(r => r["kind"] == "director").ToArray();
            Assert.That(director.Count(r => r["id"] == "0x8000001B"),
                Is.EqualTo(director.Count(r => r["id"] == "0x8000001A")));
            checkedFailure = true;
        }, Check + verifyAt + .2f, expectedFailure: reason);
        Assert.That(checkedFailure, Is.True);
    }

    [Test]
    public void DirectP6SkipsStagingAndOpensImmediately()
    {
        var run = new TopRun(TopRun.BeetleHealth, checkpoint: TopCheckpoint.P6);
        var checkedOpening = false;
        var result = ScenarioRun.Execute(typeof(TopRun), 0, 635, new()
        {
            CreateScenario = () => run, StopAt = 6.4f, WriteArtifactsOnFailure = false,
            Probe = probe =>
            {
                if (!probe.Crossed(6.1f)) return;
                Assert.That(run.Boss!.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.Visible));
                Assert.That(run.Boss.Targetable && run.Boss.InEnemyList, Is.True);
                Assert.That(run.Boss.CastActionId, Is.EqualTo(ActionId.CosmoMemory));
                Assert.That(probe.World.Party.ActiveMembers().Count(m => m.FindStatus(3444)?.Stacks == 3), Is.EqualTo(8));
                var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
                Assert.That(rows.Any(r => r["kind"] == "spawn" && r["id"] is "15989" or "15990"), Is.False);
                Assert.That(rows.Any(r => r["kind"] == "director" && r["id"] == "0x8000001A"), Is.False);
                checkedOpening = true;
            }
        });
        Assert.That(result.Passed && checkedOpening, Is.True, result.ToString());
    }
}
