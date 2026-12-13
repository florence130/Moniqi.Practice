using System.Globalization;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

// How P2, P3, P6 and P7 end against the FFLogs kills: the boss falls at the logged moment and the block
// holds until the next phase's first event, so a full run hands over on time.
public class DragonsongPhaseEndingTests
{
    private static SimEnemy? Actor(ScenarioProbe p, uint baseId)
        => p.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && e.BNpcBaseId == baseId);

    [Test]
    public void ThordanFallsAfterOneBroadSwingAndP2HoldsForNidhogg()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP2UltimateEndScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(DragonsongP2UltimateEndState.DefeatAt - 0.2f))
                {
                    Assert.That(Actor(p, BNpcBaseId.KingThordan)?.IsAlive(), Is.True);
                    checks++;
                }
                if (p.Crossed(DragonsongP2UltimateEndState.DefeatAt + 0.2f))
                {
                    Assert.That(Actor(p, BNpcBaseId.KingThordan)?.IsAlive() ?? false, Is.False);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(DragonsongP2UltimateEndState.EndAt));
    }

    [Test]
    public void NidhoggFallsDuringRevengeOfTheHordeAndP3HoldsForTheEyes()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(DragonsongP3DiveFromGraceState.RevengeOfTheHordeAt + 0.5f))
                {
                    var nidhogg = Actor(p, BNpcBaseId.Nidhogg);
                    Assert.That(nidhogg?.IsCasting, Is.True);
                    Assert.That(nidhogg!.CastActionId, Is.EqualTo(ActionId.RevengeOfTheHordeP3));
                    checks++;
                }
                if (p.Crossed(DragonsongP3DiveFromGraceState.NidhoggFallsAt + 0.2f))
                {
                    Assert.That(Actor(p, BNpcBaseId.Nidhogg)?.IsAlive() ?? false, Is.False);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(DragonsongP3DiveFromGraceState.EndAt));
    }

    [Test]
    public void NidhoggTurnsTargetableWithFinalChorusNotAtP3Zero()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP3DiveFromGraceScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(1.0f)) { Assert.That(Actor(p, BNpcBaseId.Nidhogg)?.Targetable, Is.False); checks++; }
                if (p.Crossed(DragonsongP3DiveFromGraceState.NidhoggTargetableAt + 0.2f)) { Assert.That(Actor(p, BNpcBaseId.Nidhogg)?.Targetable, Is.True); checks++; }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    // Block time = P6 time - 107.
    [Test]
    public void TheDragonsFallAndTheInterludePlaysBeforeP7()
    {
        const float offset = 107f;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(DragonsongP6State.HraesvelgrFallsAt - offset + 0.2f))
                {
                    // Nidhogg is never logged dying: he goes untargetable and leaves on his own timeline.
                    Assert.That(Actor(p, BNpcBaseId.NidhoggP6) is { IsActive: true, Targetable: true }, Is.False);
                    Assert.That(Actor(p, BNpcBaseId.HraesvelgrP6)?.IsAlive() ?? false, Is.False);
                    checks++;
                }
                if (p.Crossed(180f - offset))
                {
                    var tethers = p.World.Children.OfType<SimTether>().Where(t => t.IsActive).Select(t => t.TetherId).ToList();
                    Assert.That(tethers, Is.EquivalentTo(new[] { TetherId.LeftEyeToEstinien, TetherId.RightEyeToEstinien }));
                    checks++;
                }
                if (p.Crossed(DragonsongP6State.ShockwaveAt - offset))
                {
                    // The Dragon-king came with Thordan, transparent until its timeline fades it in.
                    Assert.That(Actor(p, BNpcBaseId.KingThordanP5), Is.Not.Null);
                    Assert.That(Actor(p, BNpcBaseId.DragonKingThordan), Is.Not.Null);
                    checks++;
                }
                if (p.Crossed(DragonsongP6State.AlternativeEndAt - offset + 0.5f))
                {
                    // Thordan's transformation: the Dragon-king stands at his spot, untargetable.
                    var dragonKing = Actor(p, BNpcBaseId.DragonKingThordan);
                    Assert.That(dragonKing, Is.Not.Null);
                    Assert.That(dragonKing!.Targetable, Is.False);
                    Assert.That(Actor(p, BNpcBaseId.KingThordanP5), Is.Not.Null);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(4));
        Assert.That(run.Elapsed, Is.GreaterThanOrEqualTo(DragonsongP6State.EndAt - offset));
        // The three raidwides hit the party (Resentment, Shockwave, Alternative End).
        var hits = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Select(x => x.Effect.ActionId).ToHashSet();
        Assert.That(hits, Is.SupersetOf(new[] { ActionId.Resentment, ActionId.ShockwaveP7, ActionId.AlternativeEnd }));
        // Alphinaud's call, Estinien's cry and Alphinaud's three lines, in order, as balloons over the speakers
        // (retail: balloon plus log line), with no BattleTalk box.
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        Assert.That(rows.Any(r => r["kind"] == "battletalk" && uint.Parse(r["id"]) >= (1u << 30)), Is.False);
        var lines = rows.Where(r => r["kind"] == "yell_balloon").Select(r => uint.Parse(r["id"])).ToList();
        Assert.That(lines, Is.EqualTo(new[] { NpcYellId.CallEstinien, NpcYellId.EstinienCry, NpcYellId.ThatIsThordan, NpcYellId.FusionPath, NpcYellId.CarryEstinien }));
    }

    // Thordan appears with his transformation timeline and the Dragon-king starts its half with him;
    // helpers, not Thordan, cast Shockwave and Alternative End, and nothing warps him in or out.
    [Test]
    public void ThordanTransformsWithTheDragonKingAndHelpersCastTheRaidwides()
    {
        const float offset = 107f;
        uint thordan = 0, dragonKing = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(DragonsongP6State.TransformAt - offset - 0.1f))
                {
                    foreach (var id in new[] { BNpcBaseId.KingThordanP5, BNpcBaseId.DragonKingThordan })
                    {
                        var prepared = Actor(p, id)!;
                        Assert.That(prepared.SpawnConfig.Visibility, Is.EqualTo(SpawnVisibility.HiddenUntilPopIn));
                        Assert.That(prepared.Targetable, Is.False);
                        var earlyReveal = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Any(r =>
                            r["kind"] == "ac" && r["id"] == "0x24" && r["actor"] == prepared.EntityId.ToString("X8") &&
                            float.Parse(r["t"], CultureInfo.InvariantCulture) >= DragonsongP6State.TransformAt - offset - 2f);
                        Assert.That(earlyReveal, Is.False);
                    }
                }
                if (p.Crossed(DragonsongP6State.TransformAt - offset + 1.1f))
                {
                    thordan = Actor(p, BNpcBaseId.KingThordanP5)!.EntityId;
                    var king = Actor(p, BNpcBaseId.DragonKingThordan)!;
                    Assert.That(king.Targetable, Is.False);
                    dragonKing = king.EntityId;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        // From the transformation on: an entity id can be one a fallen dragon had.
        List<(float At, string Id)> Timelines(uint actor) => rows.Where(r => r["kind"] == "ac" && r["id"] == "0x197" && r["actor"] == actor.ToString("X8"))
            .Select(r => (float.Parse(r["t"], CultureInfo.InvariantCulture), r["p"])).Where(r => r.Item1 >= DragonsongP6State.TransformAt - offset - 0.1f).ToList();
        Assert.That(Timelines(thordan).Select(t => t.Id), Is.EqualTo(new[] { "0x11DE" }), "hide/mon_sp002 only");
        Assert.That(Timelines(dragonKing).Select(t => t.Id), Is.EqualTo(new[] { "0x11DD" }), "hide/mon_sp001 only");
        Assert.That(Timelines(thordan)[0].At, Is.EqualTo(Timelines(dragonKing)[0].At));
        foreach (var actor in new[] { thordan, dragonKing })
        {
            var shownAt = rows.Where(r => r["kind"] == "ac" && r["id"] == "0x24" && r["actor"] == actor.ToString("X8"))
                .Select(r => float.Parse(r["t"], CultureInfo.InvariantCulture)).Where(t => t >= DragonsongP6State.TransformAt - offset - 2f);
            Assert.That(shownAt, Is.EqualTo(new[] { Timelines(actor)[0].At }));
            Assert.That(Timelines(actor)[0].At, Is.EqualTo(DragonsongP6State.TransformAt - offset).Within(1.05f));
        }
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        foreach (var raidwide in new[] { ActionId.ShockwaveP7, ActionId.AlternativeEnd })
        {
            var casts = effects.Where(e => e.Effect.ActionId == raidwide).ToList();
            Assert.That(casts, Is.Not.Empty);
            Assert.That(casts.Select(e => e.Source), Has.None.EqualTo(thordan).And.None.EqualTo(dragonKing));
        }
    }

    // The absorption as logged: each eye flies into King Thordan (25587 aimed at him), and two helpers,
    // not Thordan, cast 29365 and 25588 at him (their hide timelines on his skeleton hid him in game).
    [Test]
    public void TheEyesFlyIntoThordanAndHeStaysForAlternativeEnd()
    {
        const float offset = 107f;
        uint thordanEntity = 0, leftEye = 0, rightEye = 0;
        GameObjectId thordanObject = default;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Crossed(DragonsongP6State.LeftEyeFliesAt - offset - 0.1f))
                {
                    var thordan = Actor(p, BNpcBaseId.KingThordanP5)!;
                    (thordanEntity, thordanObject) = (thordan.EntityId, thordan.GameObjectId);
                    (leftEye, rightEye) = (Actor(p, BNpcBaseId.LeftEye)!.EntityId, Actor(p, BNpcBaseId.RightEye)!.EntityId);
                    Assert.That(p.World.Children.OfType<SimTether>().Count(t => t.IsActive), Is.EqualTo(2));
                    checks++;
                }
                if (p.Crossed(DragonsongP6State.RightEyeFliesAt - offset + 0.1f))
                {
                    Assert.That(p.World.Children.OfType<SimTether>().Count(t => t.IsActive), Is.Zero);
                    checks++;
                }
                if (p.Crossed(DragonsongP6State.RightEyeFliesAt + DragonsongP6State.EyeFlightSeconds - offset + 0.1f))
                {
                    // The eyes themselves (eye-model actors without a name may still be playing the absorption).
                    Assert.That(p.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && (e.EntityId == leftEye || e.EntityId == rightEye)), Is.False);
                    checks++;
                }
                if (p.Crossed(DragonsongP6State.AlternativeEndAt - offset))
                {
                    Assert.That(Actor(p, BNpcBaseId.KingThordanP5), Is.Not.Null);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(4));
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        var flights = effects.Where(e => e.Effect.ActionId == 25587).ToList();
        Assert.That(flights.Select(e => e.Source), Is.EquivalentTo(new[] { leftEye, rightEye }));
        Assert.That(flights.Select(e => e.Effect.AnimationTarget), Is.All.EqualTo(thordanObject));
        var absorption = effects.Where(e => e.Effect.ActionId is 29365 or 25588).ToList();
        Assert.That(absorption, Has.Count.EqualTo(2));
        Assert.That(absorption.Select(e => e.Source), Has.None.EqualTo(thordanEntity));
        Assert.That(absorption.Select(e => e.Effect.AnimationTarget), Is.All.EqualTo(thordanObject));
    }

    // The Dragon-king falls once the last Trinity lands, before Morn Afah's Edge.
    [Test]
    public void TheDragonKingFallsAfterTheLastTrinity()
    {
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP7Scenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (p.Time > 150f && checks == 0 && Actor(p, BNpcBaseId.DragonKingThordan)?.IsAlive() == false)
                {
                    Assert.That(p.World.Children.OfType<SimEnemy>().Any(e => e.IsActive && e.IsCasting && e.CastActionId == ActionId.MornAfahsEdge), Is.False);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(1));
    }
}
