using System.Numerics;
using AnoMech.Core.Game.Party;
using System.Globalization;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP2StrengthOfTheWardScenarioTests
{
    [TestCase(2026)][TestCase(7)][TestCase(31)]
    public void OuterPartySeparatesMercyBearingsBeforeTheThirdRingResolves(int seed)
    {
        var checkedBearings = false;
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, seed, new()
        {
            StopAt = lead + 40f,
            Probe = p =>
            {
                if (!p.Crossed(lead + 36.6f)) return;
                var outer = p.World.Party.AllMembers().Where(m => m.Position.Length() > 18f).Select(m => Vector3.Normalize(m.Position)).ToArray();
                Assert.That(outer.Length, Is.EqualTo(6));
                foreach (var (bearing, index) in outer.Select((v, i) => (v, i)))
                    Assert.That(outer.Skip(index + 1).All(other => Vector3.Dot(bearing, other) < MathF.Cos(MathF.PI / 9)), Is.True);
                checkedBearings = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(checkedBearings, Is.True);
    }

    [Test]
    public void SourceTanksHoldBothCleaveDirectionsWhileTheTowerPartyReturns()
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, 2026, new()
        {
            StopAt = lead + 58f,
            Probe = p =>
            {
                if (p.Crossed(.5f))
                    p.World.Numbers = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P2", [], [])
                        { SourceOwnsActions = true, SourceOwnsP1Support = true };
                if (p.Crossed(lead + 54.7f))
                {
                    foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
                        Assert.That(p.World.Party.Get(role)!.Position.Length(), Is.GreaterThan(19));
                    Assert.That(p.World.Party.Get(PartyRole.MeleeDpsA)!.Position.Length(), Is.LessThan(10));
                    checks++;
                }
                if (p.Crossed(lead + 57.5f))
                {
                    foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank })
                        Assert.That(p.World.Party.Get(role)!.Position.Length(), Is.LessThan(12));
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(2));
    }

    // The healers wait 13y out in their gap; staying there catches ring 3 (12-18y) at 36.8s.
    [Test]
    public void HealerStayingOutDiesToTheThirdRing()
        => Negative<DragonsongP2StrengthOfTheWardScenario>(PartyRole.RegenHealer)
            .FreezeAt(33.5f + DragonsongP2StrengthOfTheWardScenario.IntroLead)
            .ShouldKill(ActionId.HeavyImpactFirst + 2, PartyRole.RegenHealer);

    // A non-tank who never reaches their tower leaves it empty: Eternal Conviction kills everyone.
    [Test]
    public void AnEmptyTowerWipes()
        => Negative<DragonsongP2StrengthOfTheWardScenario>(PartyRole.ShieldHealer)
            .FreezeAt(49.0f + DragonsongP2StrengthOfTheWardScenario.IntroLead)
            .ShouldKill(ActionId.EternalConviction, AllBut());

    // Ser Grinnaux's eight void zones (all three logs): four 18y out on the diagonals of Thordan's
    // bearing, four 8-9y out on its cardinals, beginning at P2 log 48.87s; the Mogu spots clear them.
    [Test]
    public void DimensionalCollapseLaysEightVoidZonesAroundThordansBearing()
    {
        var checks = 0;
        foreach (var seed in new[] { 2026, 7, 31 })
        {
            var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, seed, new()
            {
                Probe = p =>
                {
                    if (!p.Crossed(DragonsongP2StrengthOfTheWardState.DimensionalCollapseAt + DragonsongP2StrengthOfTheWardScenario.IntroLead + 1f)) return;
                    var zones = p.World.Children.OfType<SimEnemy>()
                        .Where(e => e.IsActive && e.IsCasting && e.CastActionId == ActionId.DimensionalCollapseAoe)
                        .Select(e => new Vector2(e.Position.X, e.Position.Z)).ToList();
                    Assert.That(zones, Has.Count.EqualTo(8));
                    var outer = zones.Where(z => z.Length() > 15f).ToList();
                    var inner = zones.Where(z => z.Length() < 10f).ToList();
                    Assert.That(outer.Select(z => z.Length()), Has.All.EqualTo(18f).Within(0.01f));
                    Assert.That(inner.Select(z => z.Length()), Has.All.InRange(7.99f, 9.01f));
                    Assert.That(inner, Has.Count.EqualTo(4));
                    // Each outer zone sits 45° between two inner ones.
                    foreach (var o in outer)
                        Assert.That(inner.Min(i => MathF.Acos(Vector2.Dot(Vector2.Normalize(i), Vector2.Normalize(o)))),
                            Is.EqualTo(MathF.PI / 4f).Within(0.01f));
                    checks++;
                }
            });
            Assert.That(run.Passed, Is.True, run.ToString);
        }
        Assert.That(checks, Is.EqualTo(3));
    }

    // The opening against video 2: Thordan's speech box before the first Mercy, the eight knights on a
    // ring while Strength of the Ward is cast, "帝王的荣耀！" with its voice, the knights leaving
    // before Thordan, and the first four landing on their spots.
    [Test]
    public void TheOpeningSpeaksThenSummonsTheEightKnightsWhoLeaveBeforeThordan()
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        uint[] eight = [BNpcBaseId.SerVellguine, BNpcBaseId.SerPaulecrain, BNpcBaseId.SerIgnasse, BNpcBaseId.SerGuerrique,
            BNpcBaseId.SerHermenost, BNpcBaseId.SerAdelphel, BNpcBaseId.SerJanlenoux, BNpcBaseId.SerGrinnaux];
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, 2026, new()
        {
            Probe = p =>
            {
                if (!p.Crossed(lead + DragonsongP2StrengthOfTheWardState.SummonAt + 1f)) return;
                var ring = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive && eight.Contains(e.BNpcBaseId)).ToList();
                Assert.That(ring.Select(e => e.BNpcBaseId), Is.EquivalentTo(eight));
                Assert.That(ring.Select(e => new Vector2(e.Position.X, e.Position.Z).Length()), Has.All.EqualTo(9f).Within(0.01f));
                checks++;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(1));
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        var talk = rows.Where(r => r["kind"] == "battletalk" && r["id"] == "32601").ToList();
        Assert.That(talk, Has.Count.EqualTo(1));
        Assert.That(float.Parse(talk[0]["t"], CultureInfo.InvariantCulture), Is.EqualTo(0.15f).Within(0.05f));
        var glory = rows.Where(r => r["kind"] == "yell" && r["id"] == NpcYellId.ImperialGloryP2.ToString()).ToList();
        Assert.That(glory, Has.Count.EqualTo(1));
        Assert.That(float.Parse(glory[0]["t"], CultureInfo.InvariantCulture), Is.EqualTo(lead + DragonsongP2StrengthOfTheWardState.GloryAt).Within(0.05f));
    }
}
