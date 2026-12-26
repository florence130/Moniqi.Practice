using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using System.Globalization;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP2StrengthOfTheWardScenarioTests
{
    [TestCase(0)][TestCase(1)][TestCase(2)][TestCase(3)][TestCase(4)][TestCase(5)]
    [TestCase(7)][TestCase(8)][TestCase(13)][TestCase(31)][TestCase(42)][TestCase(2026)]
    public void TwoUnmarkedPlayersPassTheirLinesToOppositeTanksWhoStillShareRage(int seed)
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var duty = new DragonsongRun([new DragonsongP2StrengthOfTheWardScenario()]);
        duty.ConfigureTargets([
            new() { mechanic = "p2.bash", seat = (int)PartyRole.RegenHealer, choice = "left" },
            new() { mechanic = "p2.bash", seat = (int)PartyRole.MeleeDpsA, choice = "right" },
            new() { mechanic = "p2.strength", seat = (int)PartyRole.CasterDps, choice = "stack" },
        ]);
        var ids = new Dictionary<PartyRole, ulong>();
        var checkedLines = 0;
        Vector3 north = default, right = default;
        PartyRole[] unmarked = [PartyRole.RegenHealer, PartyRole.MeleeDpsA, PartyRole.CasterDps];
        var towersChecked = false;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
        {
            CreateScenario = () => duty, StopAt = lead + 56f,
            Probe = p =>
            {
                if (p.Crossed(lead + 40f))
                {
                    var knights = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
                        e.BNpcBaseId is BNpcBaseId.SerJanlenoux or BNpcBaseId.SerAdelphel).ToArray();
                    Assert.That(knights, Has.Length.EqualTo(2));
                    foreach (var actor in knights) Assert.That(actor.Position.Length(), Is.EqualTo(10f).Within(.01f));
                }
                if (p.Crossed(lead + 49.35f))
                {
                    north = Vector3.Normalize(p.Member(unmarked[1])!.Position);
                    right = new Vector3(-north.Z, 0, north.X);
                    for (var i = 0; i < 3; i++)
                        Assert.That(Vector3.Dot(p.Member(unmarked[i])!.Position, right), Is.EqualTo((i - 1) * 1.1f).Within(.1f));
                }
                if (p.Crossed(lead + 51.95f))
                {
                    for (var i = 0; i < 3; i++)
                    {
                        var tower = Vector3.Normalize(north + (i - 1) * right) * DragonsongP2StrengthOfTheWardScenario.TowerRadius;
                        Assert.That(Vector3.Distance(p.Member(unmarked[i])!.Position, tower), Is.LessThan(2f));
                    }
                    towersChecked = true;
                }
                if (!p.Crossed(lead + 44.7f) && !p.Crossed(lead + 49.35f)) return;
                foreach (var role in Enum.GetValues<PartyRole>()) ids[role] = p.Member(role)!.GameObjectId.Id;
                var beams = p.World.Children.OfType<SimTether>().Where(t => t.IsActive && t.TetherId == TetherId.HolyShieldBash).ToArray();
                Assert.That(beams, Has.Length.EqualTo(2));
                foreach (var (knight, original, tank) in new[]
                {
                    (BNpcBaseId.SerJanlenoux, PartyRole.RegenHealer, PartyRole.MainTank),
                    (BNpcBaseId.SerAdelphel, PartyRole.MeleeDpsA, PartyRole.OffTank),
                })
                {
                    var beam = beams.Single(t => (t.A as SimEnemy)?.BNpcBaseId == knight);
                    Assert.That(beam.A!.Position.Length(), Is.EqualTo(10f).Within(.01f));
                    var events = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows
                        .Where(row => row["actor"] == beam.A.EntityId.ToString("X8") && row["id"] == "0x23").ToArray();
                    Assert.That(events.First()["p"], Is.EqualTo(SimTimeline.Params(0, TetherId.HolyShieldBash,
                        p.Member(original)!.GameObjectId.ObjectId, 15)));
                    if (p.Time > lead + 49)
                        Assert.That(beam.B, Is.SameAs(p.Member(tank)), $"Knight {knight} at {p.Time:F2}");
                    else Assert.That(beam.B, Is.SameAs(p.Member(original)), $"Premature intercept at {p.Time:F2}");
                }
                checkedLines++;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checkedLines, Is.EqualTo(2));
        Assert.That(towersChecked, Is.True);
        var hits = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Select(e => e.Effect).ToArray();
        var tanks = new[] { ids[PartyRole.MainTank], ids[PartyRole.OffTank] };
        Assert.That(hits.Where(h => h.ActionId == ActionId.HolyShieldBash).SelectMany(h => h.Targets!).Select(t => t.Id.Id),
            Is.EquivalentTo(tanks));
        Assert.That(hits.Single(h => h.ActionId == ActionId.DragonsRageAoe).Targets!.Select(t => t.Id.Id),
            Is.EquivalentTo(tanks.Concat([ids[PartyRole.RegenHealer], ids[PartyRole.MeleeDpsA], ids[PartyRole.CasterDps]])));
    }

    [Test]
    public void WithoutAnInterceptTheKnightChargesTheActualNonTank()
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        PartyRole? holder = null;
        ulong victim = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, 2026, new()
        {
            PlayerRole = PartyRole.MainTank, StopAt = lead + 51.1f, WriteArtifactsOnFailure = false,
            Takeovers = [new(lead + 43.5f, Vector2.Zero)],
            Probe = p =>
            {
                if (!p.Crossed(lead + 49.5f)) return;
                var beam = p.World.Children.OfType<SimTether>().Single(t => t.IsActive && t.TetherId == TetherId.HolyShieldBash &&
                    (t.A as SimEnemy)?.BNpcBaseId == BNpcBaseId.SerJanlenoux);
                holder = Enum.GetValues<PartyRole>().Single(role => p.Member(role) == beam.B);
                victim = beam.B!.GameObjectId.Id;
            },
        });
        Assert.That(run.Failure, Is.Null, run.ToString);
        Assert.That(holder, Is.Not.Null.And.Not.EqualTo(PartyRole.MainTank).And.Not.EqualTo(PartyRole.OffTank));
        Assert.That(((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Where(e => e.Effect.ActionId == ActionId.HolyShieldBash)
            .Select(e => e.Effect.AnimationTarget?.Id), Does.Contain(victim));
        Assert.That(run.Deaths.Any(d => d.ActionId == ActionId.HolyShieldBash && d.Role == holder), Is.True, run.ToString);
    }

    [TestCase(2026)][TestCase(7)][TestCase(31)]
    public void EachHalfStacksMercyBaitAndDodgesBeforeConesResolve(int seed)
    {
        Vector2[] baitedAxes = [];
        var checkedBait = false;
        var checkedDodge = false;
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, seed, new()
        {
            StopAt = lead + 40.5f,
            Probe = p =>
            {
                if (p.Crossed(lead + DragonsongP2StrengthOfTheWardState.MercyConesAt))
                {
                    var spots = p.World.Party.AllMembers()
                        .Select(m => new Vector2(m.Position.X, m.Position.Z))
                        .ToArray();
                    Assert.That(spots.Select(s => s.Length()), Has.All.InRange(8f, 12f));
                    var dirs = spots.Select(Vector2.Normalize).ToArray();
                    var firstHalf = dirs.Where(d => Vector2.Dot(d, dirs[0]) > 0f).ToArray();
                    var secondHalf = dirs.Where(d => Vector2.Dot(d, dirs[0]) <= 0f).ToArray();
                    Assert.That(firstHalf, Has.Length.EqualTo(4));
                    Assert.That(secondHalf, Has.Length.EqualTo(4));
                    Assert.That(firstHalf.All(d => Vector2.Dot(d, firstHalf[0]) >= MathF.Cos(MathF.PI / 180f)), Is.True);
                    Assert.That(secondHalf.All(d => Vector2.Dot(d, secondHalf[0]) >= MathF.Cos(MathF.PI / 180f)), Is.True);
                    Assert.That(Vector2.Dot(firstHalf[0], secondHalf[0]), Is.LessThanOrEqualTo(-MathF.Cos(MathF.PI / 180f)));
                    baitedAxes = [firstHalf[0], secondHalf[0]];
                    checkedBait = true;
                }
                if (p.Crossed(lead + DragonsongP2StrengthOfTheWardState.MercyConesAt + 1.1f))
                {
                    var spots = p.World.Party.AllMembers()
                        .Select(m => new Vector2(m.Position.X, m.Position.Z))
                        .ToArray();
                    Assert.That(spots.Select(s => s.Length()), Has.All.LessThan(18f));
                    foreach (var dir in spots.Select(Vector2.Normalize))
                        foreach (var axis in baitedAxes)
                            Assert.That(Vector2.Dot(dir, axis), Is.LessThan(MathF.Cos(20f * MathF.PI / 180f)));
                    checkedDodge = true;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(checkedBait, Is.True);
        Assert.That(checkedDodge, Is.True);
        var mercyEffects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
            .Where(e => e.Effect.ActionId == ActionId.AscalonsMercyConcealedAoe)
            .ToArray();
        Assert.That(mercyEffects, Has.Length.EqualTo(16));
        Assert.That(mercyEffects.Sum(e => e.Effect.Targets?.Count ?? 0), Is.EqualTo(0));
    }

    [Test]
    public void StayingInBaitedMercyConeDies()
        => Negative<DragonsongP2StrengthOfTheWardScenario>(PartyRole.CasterDps)
            .FreezeAt(DragonsongP2StrengthOfTheWardState.MercyConesAt + DragonsongP2StrengthOfTheWardScenario.IntroLead)
            .ShouldKill(ActionId.AscalonsMercyConcealedAoe, PartyRole.CasterDps);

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

    [Test]
    public void AllFiveImpactsFollowGuerriqueForEveryGapAndCardinal()
    {
        const float lead = DragonsongP2StrengthOfTheWardScenario.IntroLead;
        var combinations = new HashSet<(int Gap, float Bearing)>();
        for (var seed = 0; seed < 500 && combinations.Count < 16; seed++)
        {
            var state = new DragonsongP2StrengthOfTheWardState(new AnoMech.Scenarios.Rng(seed));
            if (!combinations.Add((state.SafeGap, state.GuerriqueBearing))) continue;
            var expected = Bearing(state.GuerriqueBearing, 7);
            Assert.That(state.GuerriqueBearing, Is.AnyOf(0f, 90f, 180f, 270f));
            var impacts = new List<AoeQuery>();
            void Record(AoeQuery query)
            {
                if (query.ActionId is >= ActionId.HeavyImpactFirst and <= ActionId.HeavyImpactFirst + 4)
                    impacts.Add(query);
            }
            AoeQuery.Evaluated += Record;
            try
            {
                var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, seed, new()
                {
                    StopAt = lead + 41,
                    Probe = p =>
                    {
                        if (!p.Crossed(lead + 28)) return;
                        var actors = p.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
                        var knight = actors.Single(e => e.BNpcBaseId == BNpcBaseId.SerGuerrique);
                        Assert.That(knight.Position, Is.EqualTo(expected));
                        Assert.That(actors.Single(e => e.CastActionId == ActionId.HeavyImpactFirst).Position, Is.EqualTo(expected));
                    },
                });
                Assert.That(run.Passed, Is.True, run.ToString);
                Assert.That(impacts.Select(q => q.ActionId), Is.EqualTo(Enumerable.Range(25558, 5).Select(i => (uint)i)));
                Assert.That(impacts.Select(q => q.Source.Position), Has.All.EqualTo(expected));
            }
            finally { AoeQuery.Evaluated -= Record; }
        }
        Assert.That(combinations.Count, Is.EqualTo(16));
    }

    [Test]
    public void HealerStayingFifteenYalmsFromGuerriqueDiesToTheThirdRing()
    {
        const int seed = 2026;
        var state = new DragonsongP2StrengthOfTheWardState(new AnoMech.Scenarios.Rng(seed));
        var at = Bearing(state.GuerriqueBearing + 180, 8);
        Negative<DragonsongP2StrengthOfTheWardScenario>(PartyRole.RegenHealer).Seed(seed)
            .TeleportAt(35.2f + DragonsongP2StrengthOfTheWardScenario.IntroLead, new(at.X, at.Z))
            .ShouldKill(ActionId.HeavyImpactFirst + 2, PartyRole.RegenHealer);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CollapseGrowsOneOmenPerHelperOrKeepsTheSheetTell(bool available)
    {
        var run = ScenarioRun.Execute(typeof(DragonsongP2StrengthOfTheWardScenario), 0, 31, new()
        {
            BeforeScenario = _ => ((FakeGroundVfx)Natives.GroundVfx).Unavailable = !available,
            StopAt = DragonsongP2StrengthOfTheWardScenario.IntroLead + 50,
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        var fake = (FakeBattleCharas)Natives.BattleCharas;
        var casts = fake.Timeline.Rows.Where(r => r["kind"] == "cast" && r["id"] == ActionId.DimensionalCollapseAoe.ToString()).ToList();
        Assert.That(casts, Has.Count.EqualTo(8));
        Assert.That(casts.Select(c => c["omen_delay"]), Has.All.EqualTo(available ? "25.5" : "0.0"));
        Assert.That(fake.ActionEffects.Count(e => e.Effect.ActionId == ActionId.DimensionalCollapseAoe), Is.EqualTo(8));
        var omens = ((FakeGroundVfx)Natives.GroundVfx).Omens;
        Assert.That(omens.Select(o => o.Position).Distinct().Count(), Is.EqualTo(available ? 8 : 0));
        foreach (var omen in omens)
        {
            Assert.That(omen.Name, Is.EqualTo("d1025_sp11_zignzan0c"));
            Assert.That(omen.Radii, Is.EqualTo(new float[] { 3, 4, 5, 6, 7, 8, 9 }));
            Assert.That(omen.Releases, Is.EqualTo(1));
        }
    }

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
