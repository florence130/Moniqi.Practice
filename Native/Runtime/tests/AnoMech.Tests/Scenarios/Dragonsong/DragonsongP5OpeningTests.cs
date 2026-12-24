using System.Globalization;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

// The P4.5 to P5 transition against the FFLogs kills: the spear's end and Haurchefant's line, then P5
// opening on the fallen trio and Thordan, Incarnation raising them, the lines, the swings, the music.
public class DragonsongP5OpeningTests
{
    private const float Lead = DragonsongP5WrathOfTheHeavensScenario.IntroLead;

    private static FakeBattleCharas Fake => (FakeBattleCharas)Natives.BattleCharas;

    private static IEnumerable<SimEnemy> Actors(ScenarioProbe p, uint baseId)
        => p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && e.BNpcBaseId == baseId);

    private static float[] Rows(string kind, string id) => Fake.Timeline.Rows
        .Where(r => r["kind"] == kind && r["id"] == id).Select(r => float.Parse(r["t"], CultureInfo.InvariantCulture)).ToArray();

    [Test]
    public void WrathOpensOnTheFallenTrioAndIncarnationRaisesThem()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP5WrathOfTheHeavensScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(1f))
                {
                    Assert.That(Actors(p, BNpcBaseId.DarkscaleFallen).Count(), Is.EqualTo(1));
                    Assert.That(Actors(p, BNpcBaseId.VidofnirFallen).Count(), Is.EqualTo(1));
                    Assert.That(Actors(p, BNpcBaseId.KingThordanP5).Single().Targetable, Is.False, "Thordan is still coming down.");
                    checks++;
                }
                if (p.Crossed(Lead + 1f))
                {
                    Assert.That(Actors(p, BNpcBaseId.KingThordanP5).Single().Targetable, Is.True);
                    Assert.That(p.World.Children.OfType<SimTether>().Count(t => t.IsActive && t.TetherId == TetherId.Incarnation), Is.EqualTo(3));
                    checks++;
                }
                if (p.Crossed(Lead + 13f))
                {
                    Assert.That(Actors(p, BNpcBaseId.DarkscaleFallen).Concat(Actors(p, BNpcBaseId.VidofnirFallen)), Is.Empty);
                    Assert.That(p.World.Children.OfType<SimTether>().Count(t => t.IsActive && t.TetherId == TetherId.Incarnation), Is.Zero);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));

        Assert.That(Rows("yell", NpcYellId.VileDragons.ToString()), Is.EqualTo(new[] { Lead + 4.05f }).Within(0.05f));
        foreach (var answer in new[] { NpcYellId.ThyBidding, NpcYellId.InTheNameOfThordan, NpcYellId.GloryBeToTheFury })
            Assert.That(Rows("yell", answer.ToString()).Single(), Is.InRange(Lead + 4.6f, Lead + 5.3f));
        Assert.That(Rows("yell", NpcYellId.ToMeMyServants.ToString()), Has.Length.EqualTo(1));
        Assert.That(Rows("yell", NpcYellId.ImperialGlory.ToString()), Has.Length.EqualTo(1));
        // Silent through the opening; the track starts MusicLead before P5 0, as in both clears.
        Assert.That(Rows("bgm", "925").First(), Is.EqualTo(Lead - DragonsongP5WrathOfTheHeavensScenario.MusicLead).Within(0.05f));
        // Retail's three swings in this block (14.3, 17.4, 65.5), not one every 3.12s.
        Assert.That(Fake.ActionEffects.Count(x => x.Effect.ActionId == DragonsongAutoAttack.Id.KingThordan), Is.EqualTo(3));
    }

    // After the second trio King Thordan is burned at the centre to P5's end, as in every kill.
    [Test]
    public void DeathRunsToPhaseFivesEnd()
    {
        var end = 0f;
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (!p.World.Events.IsEmpty) end = p.Time;
                if (p.Crossed(45.5f)) Assert.That(Actors(p, BNpcBaseId.MeteorCircle).Count(m => m.IsAlive()), Is.EqualTo(8));
                if (p.Crossed(56.5f)) Assert.That(Actors(p, BNpcBaseId.MeteorCircle).Count(m => m.IsAlive()), Is.Zero);
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        int Count(uint id) => Fake.ActionEffects.Count(x => x.Effect.ActionId == id);
        Assert.Multiple(() =>
        {
            Assert.That(Rows("ability", DragonsongAutoAttack.Id.KingThordan.ToString()),
                Is.EqualTo(new[] { 148.23f - 80f, 163.57f - 80f }).Within(.05f),
                "The timed slow clear includes the swing after the third Might, before surrender.");
            Assert.That(Count(ActionId.AncientQuaga), Is.EqualTo(1));
            Assert.That(Count(ActionId.HeavenlyHeel), Is.EqualTo(1));
            Assert.That(Count(ActionId.AscalonsMight), Is.EqualTo(3), "Video 2 and the slowest kill: three after the Heel.");
            Assert.That(Count(ActionId.ThordanDefeated), Is.EqualTo(1));
            Assert.That(Rows("yell", NpcYellId.IYield.ToString()), Has.Length.EqualTo(1));
            Assert.That(Rows("yell", NpcYellId.Naive.ToString()), Has.Length.EqualTo(1));
            Assert.That(end, Is.EqualTo(AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState.NextPhaseAt).Within(0.3f));
        });
    }

    [Test]
    public void RescueEndsWithTheSpearDownHaurchefantsLineAndTheRewind()
    {
        var checks = 0;
        var end = 0f; // the last moment the block still had something queued
        var run = ScenarioRun.Execute(typeof(DragonsongP45RescueScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (!p.World.Events.IsEmpty) end = p.Time;
                if (p.Crossed(42f))
                {
                    Assert.That(Actors(p, BNpcBaseId.SpearOfTheFury).Single().Targetable, Is.True);
                    checks++;
                }
                if (p.Crossed(52f))
                {
                    Assert.That(Actors(p, BNpcBaseId.SpearOfTheFury).All(s => !s.IsAlive()), Is.True);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
        Assert.That(Rows("yell", NpcYellId.HaurchefantUnharmed.ToString()), Is.EqualTo(new[] { 55.6f }).Within(0.05f));
        Assert.That(Rows("voice", "8201191"), Is.Empty);
        Assert.That(end, Is.EqualTo(64.78f).Within(0.3f), "The block holds through the rewind for P5 to take over.");
    }

    [Test]
    public void RescueSpearPulsesTwentySevenTimesAndPierceShowsItsLoggedBar()
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP45RescueScenario), 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var pulses = Fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == ActionId.Shockwave.ToString())
            .Select(r => float.Parse(r["t"], CultureInfo.InvariantCulture)).ToArray();
        var pierce = Fake.Timeline.Rows.Single(r => r["kind"] == "cast" && r["id"] == ActionId.Pierce.ToString());
        Assert.Multiple(() =>
        {
            Assert.That(pulses, Has.Length.EqualTo(27), "Every FFLogs kill: 27 Shockwaves, P4.5 29.42 to 57.2.");
            Assert.That(pulses.Last(), Is.EqualTo(43.16f).Within(0.1f));
            Assert.That(pierce["detail"], Does.StartWith("cast=10.7"), "Pierce's logged bar is 10.7s.");
        });
    }

    [Test]
    public void ThordanStaysTargetableAfterTheSurrenderAndP6FollowsAtTheLoggedGap()
    {
        const float Defeat = AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState.DefeatAt;
        const float Untargetable = AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState.SurrenderUntargetableAt;
        const float P6Zero = AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensState.P6ZeroAt;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.DragonsongP5DeathOfTheHeavensScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                var thordan = Actors(p, BNpcBaseId.KingThordanP5).SingleOrDefault();
                if (p.Crossed(Defeat + 0.5f)) { Assert.That(thordan?.Targetable, Is.True, "Retail keeps him targetable 5.6-7.0s after 26215."); checks++; }
                if (p.Crossed(Untargetable + 0.2f)) { Assert.That(thordan?.Targetable ?? false, Is.False); checks++; }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
        Assert.Multiple(() =>
        {
            Assert.That(P6Zero - Defeat, Is.InRange(15.8f, 17.35f), "26215 to P6 0 is 16.1-17.6s in the kills; the dragons are targetable 0.3s before.");
            Assert.That(P6Zero - Untargetable, Is.EqualTo(10.6f - 0.3f).Within(0.05f), "P6 0 = untargetable + 10.60; the dragons 0.3s earlier.");
            Assert.That(Rows("yell", NpcYellId.Naive.ToString()).Single(), Is.LessThan(Untargetable + 0.5f).And.GreaterThan(Defeat));
        });
    }
}
