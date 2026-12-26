using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Tests.NegativeRun;

namespace AnoMech.Tests;

public class DragonsongP6ScenarioTests
{
    [TestCase(31, false)]
    [TestCase(2026, true)]
    public void WrothFlamesMarksAllEightByStatusAndReleasesOnlyItsOwnSigns(int seed, bool manual)
    {
        const float start = DragonsongP6State.FlamesAt - 62f;
        const float end = DragonsongP6State.FlamesResolveAt - 62f;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, seed, new()
        {
            StopAt = end + .5f, PlayerRole = PartyRole.MeleeDpsB,
            Probe = p =>
            {
                var party = p.World.Party;
                var player = p.Member(PartyRole.MeleeDpsB)!;
                if (p.Crossed(start - .2f))
                {
                    if (manual) party.Mark(Sign.Square, player);
                    ++checks;
                }
                if (p.Crossed(start + .2f))
                {
                    var members = party.AllMembers().ToArray();
                    Assert.That(members, Has.Length.EqualTo(8));
                    foreach (var member in members)
                    {
                        var sign = Enum.GetValues<Sign>().Single(s => party.HasMark(s, member));
                        if (manual && member == player) Assert.That(sign, Is.EqualTo(Sign.Square));
                        else if (member.HasStatus(StatusId.SpreadingFlames)) Assert.That(sign, Is.InRange(Sign.Attack1, Sign.Attack4));
                        else if (member.HasStatus(StatusId.EntangledFlames)) Assert.That(sign, Is.InRange(Sign.Bind1, Sign.Bind2));
                        else Assert.That(sign, Is.InRange(Sign.Ignore1, Sign.Ignore2));
                    }
                    ++checks;
                }
                if (p.Crossed(end + .3f))
                {
                    foreach (var member in party.AllMembers())
                    foreach (var sign in Enum.GetValues<Sign>())
                        Assert.That(party.HasMark(sign, member), Is.EqualTo(manual && member == player && sign == Sign.Square));
                    ++checks;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }

    [TestCase(false, false)][TestCase(false, true)]
    [TestCase(true, false)][TestCase(true, true)]
    public void OnlyNidhoggTelegraphsHotWingOrTailAndHelpersStillRelease(bool second, bool tail)
    {
        var phase = second ? typeof(DragonsongP6TouchdownScenario) : typeof(DragonsongP6WrothFlamesScenario);
        var at = second ? DragonsongP6State.Tail2CastAt - 107f : DragonsongP6State.Tail1CastAt - 62f;
        var tell = tail ? ActionId.HotTail : ActionId.HotWing;
        var helper = tail ? ActionId.HotTailAoe : ActionId.HotWingAoe;
        var observed = false;
        var staged = false;
        var run = ScenarioRun.Execute(phase, 0, 2026, new()
        {
            StopAt = at + 7.2f,
            Overrides = raw =>
            {
                var forced = (DragonsongP6StateOverrides)raw;
                forced.Tail1 = forced.Tail2 = tail;
            },
            Probe = p =>
            {
                if (second && p.Crossed(at - .15f))
                {
                    foreach (var member in p.World.Party.ActiveMembers())
                        Assert.That(MathF.Abs((member.MoveDestination ?? member.Position).Z), Is.EqualTo(8.875f).Within(.1f));
                    staged = true;
                }
                if (!p.Crossed(at + .5f)) return;
                var boss = p.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.NidhoggP6);
                Assert.That(boss.Proxy!.CastActionId, Is.EqualTo(tell));
                Assert.That(boss.Casting.Total, Is.EqualTo(5.2f).Within(.01f));
                if (second)
                    foreach (var member in p.World.Party.ActiveMembers())
                        Assert.That(MathF.Abs((member.MoveDestination ?? member.Position).Z), Is.EqualTo(tail ? 15.75f : 2f).Within(.1f));
                observed = true;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(observed, Is.True);
        Assert.That(staged, Is.EqualTo(second));
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows.Where(r => r["id"] == helper.ToString()).ToArray();
        Assert.That(rows.Where(r => r["kind"] == "cast"), Is.Empty);
        var releases = rows.Where(r => r["kind"] == "ability").ToArray();
        Assert.That(releases, Has.Length.EqualTo(tail ? 1 : 2));
        foreach (var row in releases)
            Assert.That(float.Parse(row["t"], CultureInfo.InvariantCulture), Is.EqualTo(at + DragonsongP6State.TailAoeCast).Within(.1f));
    }

    [Test]
    public void FirstBreathKeepsEachOppositePairAndExchangesOnlyTheTwoMatchingColours()
    {
        var roles = Enum.GetValues<PartyRole>().Where(r => !r.IsTank()).ToArray();
        foreach (var mask in Enumerable.Range(0, 64).Where(m => BitOperations.PopCount((uint)m) == 3))
        {
            var colours = roles.Select((r, i) => (r, fire: (mask & 1 << i) != 0)).ToDictionary(p => p.r, p => p.fire);
            Vector3 Spot(PartyRole r) => DragonsongP6MoguAi.FirstBreathTetherSpot(r, colours);
            var groups = roles.GroupBy(Spot).ToArray();
            Assert.That(groups, Has.Length.EqualTo(3));
            foreach (var pair in groups)
                Assert.That(pair.Select(r => colours[r]), Is.EquivalentTo(new[] { true, false }));
            Assert.That(Spot(PartyRole.MeleeDpsA).X, Is.Zero);
            Assert.That(Spot(PartyRole.MeleeDpsA).Z, Is.InRange(8f, 11f));
            Assert.That(Spot(PartyRole.RegenHealer).X, Is.Negative);
            Assert.That(Spot(PartyRole.ShieldHealer).X, Is.Positive);
            foreach (var (anchor, flex) in new[] { (PartyRole.MeleeDpsA, PartyRole.MeleeDpsB),
                (PartyRole.RegenHealer, PartyRole.PhysRangedDps), (PartyRole.ShieldHealer, PartyRole.CasterDps) })
                Assert.That(Spot(anchor) == Spot(flex), Is.EqualTo(colours[anchor] != colours[flex]), $"tethers {mask}");
        }
    }

    [TestCase(1)]
    [TestCase(2026)]
    [TestCase(11)]
    public void FirstAfahScholarReachesBothDragonsAfterTheVowAndKeepsFourPerStack(int seed)
    {
        var observed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WyrmsbreathScenario), 0, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsB,
            Probe = probe =>
            {
                probe.World.Numbers ??= new DragonsongFight("P6", [], []);
                var fight = DragonsongFight.Of(probe.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
                if (!probe.Crossed(DragonsongP6State.AkhAfah1CastAt + DragonsongP6State.DescentLead + 2.5f)) return;
                var pos = probe.Member(PartyRole.ShieldHealer)!.Position;
                Assert.That(Vector3.Distance(pos, DragonsongP6State.Nidhogg), Is.LessThan(24f));
                Assert.That(Vector3.Distance(pos, DragonsongP6State.Hraesvelgr), Is.LessThan(24f));
                observed = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(observed, Is.True);
    }

    [TestCase(false, DragonGlow.Both)] [TestCase(false, DragonGlow.Nidhogg)] [TestCase(false, DragonGlow.Hraesvelgr)]
    [TestCase(true, DragonGlow.Both)] [TestCase(true, DragonGlow.Nidhogg)] [TestCase(true, DragonGlow.Hraesvelgr)]
    public void AllTwentyTetherPatternsResolveAtTheMoguSpots(bool second, DragonGlow glow)
    {
        var roles = Enum.GetValues<PartyRole>().Where(role => !role.IsTank()).ToArray();
        var phase = second ? typeof(DragonsongP6TouchdownScenario) : typeof(DragonsongP6WyrmsbreathScenario);
        var hit = second ? DragonsongP6State.Breaths2At - 107f : DragonsongP6State.Breaths1At + DragonsongP6State.DescentLead;
        foreach (var mask in Enumerable.Range(0, 1 << roles.Length).Where(bits => BitOperations.PopCount((uint)bits) == 3))
        {
            var tethers = roles.Select((role, index) => (role, fire: (mask & (1 << index)) != 0)).ToDictionary(pair => pair.role, pair => pair.fire);
            var observed = false;
            var stretched = false;
            var temperatures = false;
            var run = ScenarioRun.Execute(phase, 0, 2026 + mask, new()
            {
                Overrides = raw =>
                {
                    var forced = (DragonsongP6StateOverrides)raw;
                    forced.Tethers1 = forced.Tethers2 = tethers;
                    forced.Glow1 = forced.Glow2 = glow;
                },
                StopAt = hit + 11.45f,
                Probe = p =>
                {
                    if (p.Crossed(hit - .12f))
                    {
                        var lines = p.World.Children.OfType<SimTether>().Where(t => t.IsActive).ToArray();
                        Assert.That(lines, Has.Length.EqualTo(6));
                        foreach (var role in roles)
                        {
                            var line = lines.Single(l => l.A == p.Member(role));
                            Assert.That(line.TetherId, Is.EqualTo(tethers[role] ? TetherId.FlameBreath : TetherId.IceBreath), role.ToString());
                        }
                        stretched = true;
                    }
                    if (p.Crossed(hit + .8f))
                        foreach (var role in roles)
                            Assert.That(p.Member(role)!.HasStatus(StatusId.PhysicalVulnerabilityUp), Is.True, role.ToString());
                    if (p.Crossed(hit + 11.25f))
                    {
                        foreach (var role in roles)
                        {
                            var member = p.Member(role)!;
                            Assert.That(member.HasStatus(StatusId.Pyretic), Is.EqualTo(second && tethers[role]));
                            Assert.That(member.HasStatus(StatusId.DeepFreeze), Is.EqualTo(second && !tethers[role]));
                            Assert.That(member.HasStatus(StatusId.Boiling) || member.HasStatus(StatusId.Freezing), Is.False);
                        }
                        temperatures = true;
                    }
                    if (!p.Crossed(hit + .12f)) return;
                    foreach (var role in roles)
                    {
                        var member = p.Member(role)!;
                        var point = DragonsongHelpers.Flat(member.Position);
                        Assert.That(point.Length(), Is.LessThan(20f));
                        Assert.That(member.HasStatus(StatusId.FireResistanceDown), Is.EqualTo(!second || tethers[role]));
                        Assert.That(member.HasStatus(StatusId.IceResistanceDown), Is.EqualTo(!second || !tethers[role]));
                        if (!second)
                        {
                            Assert.That(member.HasStatus(StatusId.Boiling) || member.HasStatus(StatusId.Freezing), Is.False);
                            Assert.That(Vector3.Distance(point, DragonsongP6MoguAi.FirstBreathTetherSpot(role, tethers)), Is.LessThan(.15f));
                            continue;
                        }
                        var north = role is PartyRole.RegenHealer or PartyRole.MeleeDpsA or PartyRole.PhysRangedDps;
                        Assert.That(point.Z < 0, Is.EqualTo(north), role.ToString());
                        if (role is PartyRole.RegenHealer or PartyRole.ShieldHealer)
                        {
                            Assert.That(MathF.Abs(point.X), Is.LessThan(.1f));
                            Assert.That(MathF.Abs(point.Z), Is.GreaterThan(19f));
                        }
                        else Assert.That(point.X > 0, Is.EqualTo(north), role.ToString());
                        Assert.That(member.HasStatus(tethers[role] ? StatusId.Boiling : StatusId.Freezing), Is.True);
                    }
                    observed = true;
                }
            });
            Assert.That(run.Passed, Is.True, () => $"mask={mask}, {glow}: {run}");
            Assert.That(stretched && observed && temperatures, Is.True);
            var cones = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects
                .Where(e => e.Effect.ActionId is ActionId.FlameBreath or ActionId.IceBreath).ToArray();
            Assert.That(cones, Has.Length.EqualTo(6));
            Assert.That(cones.Select(c => c.Effect.Targets!.Count), Is.All.EqualTo(second ? 1 : 2));
        }
    }

    [TestCase(3.4f, .05f)] [TestCase(3.4f, .2f)]
    [TestCase(4.3f, .05f)] [TestCase(4.3f, .2f)]
    public void OpeningStacksOverlapAndTheRecordedSteeringClearsBothPoolsInTime(float speed, float delay)
    {
        Vector3 first = new(-19.8f, 0, -10.2f), second = new(-17.25f, 0, -14.25f), third = new(-12.25f, 0, -19.1f);
        var position = DragonsongP6MoguAi.FirstStackExitSide(first, second);
        Vector3 At(float seconds, Vector3 destination, float rate)
        {
            var delta = destination - position;
            return position = delta.Length() <= seconds * rate ? destination : position + Vector3.Normalize(delta) * seconds * rate;
        }
        var times = DragonsongP6State.AkhMornAt;
        Assert.That(Vector3.Distance(position, first), Is.LessThan(5.6f));
        Assert.That(MathF.Abs(position.X), Is.GreaterThan(11.5f));
        var turn = times[1] - .35f + delay;
        At(turn - times[0] - DragonsongP6MoguAi.FirstStackDepartureDelay - delay, second, speed);
        At(times[1] - turn, third, speed);
        Assert.That(Vector3.Distance(position, first), Is.LessThan(6f));
        Assert.That(Vector3.Distance(position, second), Is.LessThan(5f));
        var firstArms = times[0] + DragonsongP6State.FirstPoolArmingDelay;
        At(firstArms - times[1], third, speed);
        Assert.That(Vector3.Distance(position, first), Is.GreaterThan(6.5f));
        At(times[1] + DragonsongP6State.RepeatPoolArmingDelay - firstArms, third, speed);
        Assert.That(Vector3.Distance(position, second), Is.GreaterThan(6.5f));
    }

    [TestCase(22.8f, 8.46f, true)] [TestCase(28f, 8.46f, false)] [TestCase(22.8f, 7f, false)]
    public void FirstWrothPoolReservesSprintOnlyWhenTheEarlierWingCanBeWalked(float distance, float untilHit, bool canWalk)
        => Assert.That(DragonsongP6MoguAi.CanWalkToFirstWings(Vector3.Zero, new(distance, 0, 0), untilHit), Is.EqualTo(canWalk));

    [TestCase(7506u, 78.6f, true)]
    [TestCase(16480u, 78.6f, true)]
    [TestCase(16478u, 79.6f, true)]
    [TestCase(96u, 81.6f, true)]
    [TestCase(3555u, 78.6f, false)]
    [TestCase(3556u, 79.6f, false)]
    [TestCase(16480u, 74f, false)]
    [TestCase(16480u, 82.1f, false)]
    public void WrothPoolDivesRespectTheEscapeEvenInsideTheDragonHitbox(uint action, float clock, bool held)
    {
        var dragon = new Vector3(-22, 0, 0);
        // full288-seed2026-b: Stardiver during the third crossing interrupted the local seat's travel.
        Assert.That(DragonsongP6MoguAi.JumpDisplacesMechanic(action, clock, new Vector3(-10.01f, 0, 11.14f), dragon, 19.5f), Is.EqualTo(held));
    }

    [TestCase(7506u, 50.5f, true)]
    [TestCase(7506u, 120.5f, false)]
    [TestCase(16527u, 50.5f, false)]
    [TestCase(16480u, 15.3f, true)]
    [TestCase(96u, 16f, true)]
    [TestCase(16478u, 15.3f, false)]
    [TestCase(25771u, 15.3f, false)]
    [TestCase(96u, 19f, false)]
    [TestCase(16480u, 27f, false)]
    [TestCase(16480u, 103f, true)]
    [TestCase(16480u, 155f, true)]
    [TestCase(16480u, 169.2f, false)]
    public void WyrmsbreathJumpKeepsTheActualTetherSpotUntilSnapshot(uint action, float clock, bool held)
    {
        var spot = new Vector3(.1f, 0, 17.7f);
        var dragon = new Vector3(-22f, 0, 0);
        Assert.That(DragonsongP6MoguAi.JumpDisplacesMechanic(action, clock, spot, dragon, 19.5f), Is.EqualTo(held));
        Assert.That(DragonsongP6MoguAi.JumpDisplacesMechanic(action, clock, dragon + new Vector3(17f,0,0), dragon, 19.5f), Is.False);
    }

    [TestCase(2026)]
    [TestCase(1)]
    [TestCase(17709675)]
    [TestCase(1079)]
    [TestCase(20261220)]
    public void SecondAfahDepartureStartsAfterVowWithTimeForTheSteeredSeat(int seed)
    {
        const float offset = 62f;
        const PartyRole local = PartyRole.MeleeDpsB;
        var sawHandoff = false;
        var sawDeparture = false;
        var sawGather = false;
        var spot = DragonsongP6MoguAi.AkhAfahSpot(local, true, second: true);
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, seed, new ScenarioRunOptions
        {
            PlayerRole = local,
            BeforeScenario = world => world.Numbers = new DragonsongFight("P6", [], [])
                { SourceOwnsActions = true, SourceOwnsP6Healing = true },
            StopAt = DragonsongP6State.AkhAfah2At + .25f - offset,
            Probe = probe =>
            {
                var member = probe.Member(local)!;
                if (probe.Crossed(DragonsongP6State.PassAt[1] - .05f - offset))
                {
                    var mt = probe.Member(PartyRole.MainTank)!;
                    Assert.That(Vector3.Distance(mt.Position, probe.Member(PartyRole.OffTank)!.Position), Is.LessThan(5f));
                    foreach (var role in Enum.GetValues<PartyRole>().Where(r => !r.IsTank()))
                    {
                        var distance = Vector3.Distance(mt.Position, probe.Member(role)!.Position);
                        Assert.That(distance, Is.InRange(5.01f, 15f), $"{role} must clear the pass but stay within healing range");
                    }
                    sawHandoff = true;
                }
                if (probe.Crossed(DragonsongP6State.PassAt[1] + .55f - offset))
                {
                    Assert.That(Vector3.Distance(member.MoveDestination ?? member.Position, spot), Is.LessThan(.5f));
                    var available = DragonsongP6State.AkhAfah2At - offset - probe.Time - .5f;
                    Assert.That(Vector3.Distance(member.Position, spot), Is.LessThan(3.4f * available));
                    foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA })
                    {
                        var companion = probe.Member(role)!;
                        var assigned = DragonsongP6MoguAi.AkhAfahSpot(role, true, second: true);
                        Assert.That(Vector3.Distance(companion.MoveDestination ?? companion.Position, assigned),
                            Is.LessThan(.5f), $"{role} should start returning immediately after the second Vow transfer");
                    }
                    sawDeparture = true;
                }
                if (probe.Crossed(97f - offset))
                {
                    foreach (var role in Enum.GetValues<PartyRole>())
                        Assert.That(Vector3.Distance(probe.Member(role)!.Position,
                            DragonsongP6MoguAi.AkhAfahSpot(role, true, second: true)), Is.LessThan(.5f), role.ToString());
                    sawGather = true;
                }
                if (!probe.Crossed(DragonsongP6State.AkhAfah2At - .25f - offset)) return;
                foreach (var healer in new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer })
                {
                    var centre = probe.Member(healer)!.Position;
                    Assert.That(Enum.GetValues<PartyRole>().Count(role => Vector3.Distance(probe.Member(role)!.Position, centre) <= 4f), Is.EqualTo(4));
                }
                foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
                {
                    var position = probe.Member(role)!.Position;
                    foreach (var dragon in new[] { DragonsongP6State.Nidhogg, DragonsongP6State.Hraesvelgr })
                        Assert.That(Vector3.Distance(position, dragon), Is.LessThanOrEqualTo(19f + 3f + .5f), role.ToString());
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(sawHandoff && sawDeparture && sawGather, Is.True);
    }

    [TestCase(2026)]
    [TestCase(1)]
    [TestCase(11)]
    public void TouchdownRecoveryKeepsBothLanesInGroupHealRangeAfterPyretic(int seed)
    {
        const float offset = 107f;
        var checkedLanding = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, seed, new ScenarioRunOptions
        {
            StopAt = 164f - offset,
            Probe = probe =>
            {
                probe.World.Numbers ??= new AnoMech.Scenarios.Dragonsong.DragonsongFight("P6", [], []);
                var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
                if (!probe.Crossed(DragonsongP6State.TouchdownAoeAt - offset - .3f)) return;
                var group = Enum.GetValues<PartyRole>().Select(role => probe.Member(role)!.Position).ToArray();
                foreach (var position in group)
                {
                    Assert.That(position.Z, Is.LessThan(-17));
                    Assert.That(group.Max(other => Vector3.Distance(position, other)), Is.LessThan(15));
                }
                checkedLanding = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(checkedLanding, Is.True);
    }

    [TestCase(1)]
    [TestCase(2026)]
    [TestCase(11)]
    public void SecondBreathStagingPreservesTheVowAndReachesTheCentreBeforeTetherAssignment(int seed)
    {
        const float offset = 107f;
        var sawPass = false;
        var sawTethers = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsB,
            StopAt = DragonsongP6State.Breaths2At - offset + 1.3f,
            Probe = probe =>
            {
                probe.World.Numbers ??= new AnoMech.Scenarios.Dragonsong.DragonsongFight("P6", [], []);
                var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
                var local = probe.Member(PartyRole.MeleeDpsB)!;
                if (probe.Crossed(DragonsongP6State.PassAt[2] - offset - .2f))
                {
                    sawPass = true;
                    Assert.That(local.Position.Length(), Is.LessThan(1f).Or.InRange(9f, 11f));
                }
                if (!probe.Crossed(DragonsongP6State.Tethers2At - offset - .1f)) return;
                sawTethers = true;
                Assert.That(local.Position.Length(), Is.LessThan(1f));
            }
        });
        Assert.That(sawPass && sawTethers, Is.True);
        Assert.That(run.Passed, Is.True, run.ToString());
    }

    [Test]
    public void AkhAfahMeleeReachKeepsBothGroupsInsideTheirOwnFourYalmCircle()
    {
        var roles = Enum.GetValues<PartyRole>();
        foreach (var healer in new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer })
        {
            var centre = DragonsongP6MoguAi.AkhAfahSpot(healer, true);
            Assert.That(roles.Count(r => Vector3.Distance(DragonsongP6MoguAi.AkhAfahSpot(r, true), centre) < 3.4f), Is.EqualTo(4));
        }
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.MeleeDpsB })
            Assert.That(Vector3.Distance(DragonsongP6MoguAi.AkhAfahSpot(role, true), DragonsongP6State.Hraesvelgr) + .3f, Is.LessThan(22f));
    }

    [Test]
    public void BothPlumesKeepMtInsideAndStOutsideForEverySafeStrip()
    {
        foreach (var left in new[] { false, true })
        foreach (var far in new[] { false, true })
        {
            void Check(Func<PartyRole, Vector3> at)
            {
                var mt = at(PartyRole.MainTank);
                var st = at(PartyRole.OffTank);
                Assert.That(st.Length(), Is.GreaterThan(mt.Length()));
                Assert.That(Vector3.Distance(mt, st), Is.GreaterThan(10f));
                var ordered = Enum.GetValues<PartyRole>().OrderBy(r => Vector3.Distance(at(r), DragonsongP6State.Hraesvelgr));
                Assert.That((far ? ordered.Reverse() : ordered).Take(2),
                    Is.EquivalentTo(new[] { PartyRole.MainTank, PartyRole.OffTank }));
            }
            foreach (var lane in new[] { -1, 1 })
                Check(r => DragonsongP6MoguAi.Wings1Spot(r, lane, left, far));
            foreach (var tail in new[] { false, true })
            foreach (var selected in new[] { false, true })
                Check(r => DragonsongP6MoguAi.Wings2Spot(r, tail, left, far, selected));
        }
    }

    [Test]
    public void HallowedPlumeMeleeReachRetainsBothTankBaitsAndTenYalmClearance()
    {
        foreach (var tail in new[] { false, true })
        foreach (var left in new[] { false, true })
        foreach (var far in new[] { false, true })
        {
            Vector3 Spot(PartyRole r) => DragonsongP6MoguAi.Wings2Spot(r, tail, left, far, true);
            foreach (var healer in new[] { PartyRole.ShieldHealer, PartyRole.RegenHealer })
                foreach (var tankRole in new[] { PartyRole.MainTank, PartyRole.OffTank })
                    Assert.That(Vector3.Distance(Spot(healer), Spot(tankRole)), Is.LessThan(29f));
            var byRange = Enum.GetValues<PartyRole>().OrderBy(r => Vector3.Distance(Spot(r), DragonsongP6State.Hraesvelgr));
            Assert.That((far ? byRange.Reverse() : byRange).Take(2), Is.EquivalentTo(new[] { PartyRole.MainTank, PartyRole.OffTank }));
            foreach (var tank in new[] { PartyRole.MainTank, PartyRole.OffTank })
                foreach (var r in Enum.GetValues<PartyRole>().Where(r => r != tank))
                    Assert.That(Vector3.Distance(Spot(r), Spot(tank)), Is.GreaterThan(10.6f));
            var mt = Spot(PartyRole.MainTank);
            Assert.That(Math.Min(Vector3.Distance(mt, DragonsongP6State.Nidhogg), Vector3.Distance(mt, DragonsongP6State.Hraesvelgr)) + .3f, Is.LessThan(22f));
        }
    }

    [Test]
    public void FourthStackExitSideKeepsTheRecordedLocalSeatInTheStackAndOutsideTheBurningPool()
    {
        Vector3[] path = [new(-18f,0,5f), new(-10.5f,0,5f), new(-10.5f,0,12.5f), new(-3f,0,12.5f), new(2f,0,2f)];
        Vector3[] cross = [new(-7,0,-13),new(-13,0,-19),new(-19,0,-7)];
        var fourth = new Vector3(-2.9f,0,12.4f);
        var spot = DragonsongP6MoguAi.FourthStackExitSide(path, cross);
        Assert.That(Vector3.Distance(spot, path[3]), Is.EqualTo(2.5f).Within(.01f));
        static Vector3 Towards(Vector3 from, Vector3 to, float distance) => from + Vector3.Normalize(to-from) * MathF.Min(distance, Vector3.Distance(from,to));
        Vector3 AfterExit(Vector3 aim, float distance)
        {
            var atDeparture = Towards(new(-10.5f,0,12.7f), aim, 6.5f);
            return Towards(atDeparture, path[4], distance);
        }
        Assert.That(Vector3.Distance(AfterExit(path[3], 6.4f), fourth), Is.LessThan(6f));
        Assert.That(Vector3.Distance(AfterExit(spot, 6.4f), fourth), Is.GreaterThan(6.6f));
        Assert.That(Vector3.Distance(Towards(spot, path[4], .35f * 8.3f), fourth), Is.LessThan(6f));
        Assert.That(DragonsongP6MoguAi.FourthStackExitSide(path, [path[4]]), Is.EqualTo(path[3]));
    }

    [Test]
    public void ThirdStackApproachLeavesRoomForTheNativePlayerBeforeThePoolBurns()
    {
        var cross = DragonsongP6State.OrbLayouts[2][0];
        var first = new Vector3(-18, 0, 5);
        var second = new Vector3(-10.5f, 0, 5);
        var third = new Vector3(-10.5f, 0, 12.5f);
        Assert.That(DragonsongP6MoguAi.ThirdStackApproach(first, second, third, new(-3, 0, 12.5f), cross), Is.Null,
            "The recorded route makes the local seat wait for the cross at the centre of the third pool");
        var fourth = new Vector3(-18, 0, 12.5f);
        var approach = DragonsongP6MoguAi.ThirdStackApproach(first, second, third, fourth, cross);
        Assert.That(approach, Is.Not.Null);
        var atSnapshot = approach!.Value;
        Assert.That(Vector3.Distance(atSnapshot, third), Is.LessThan(6));
        var travelled = 4.3f * (1.2f - .1f);
        var earlyExit = atSnapshot + Vector3.Normalize(fourth - atSnapshot) * travelled;
        Assert.That(Vector3.Distance(earlyExit, third), Is.GreaterThan(6.6f));
    }

    [TestCase(0, false)] [TestCase(0, true)]
    [TestCase(1, false)] [TestCase(1, true)]
    [TestCase(2, false)] [TestCase(2, true)]
    [TestCase(3, false)] [TestCase(3, true)]
    public void ThirdStackApproachExistsOnEveryOrbLayout(int layout, bool tail)
    {
        var checkedPlan = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsB,
            StopAt = .25f,
            Probe = probe =>
            {
                if (checkedPlan) return;
                var fight = new AnoMech.Scenarios.Dragonsong.DragonsongFight("P6", [], []);
                probe.World.Numbers = fight;
                fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
                var state = new DragonsongP6State(probe.World.Rng, new() { OrbLayout = layout, Tail1 = tail, AkhMornTarget = PartyRole.MeleeDpsA });
                new DragonsongP6MoguAi(62f).Run(state, probe.World);
                var path = fight.CurrentP6SupportPath(probe.World);
                Assert.That(path, Has.Count.EqualTo(4));
                Assert.That(DragonsongP6MoguAi.ThirdStackApproach(path[0], path[1], path[2], path[3],
                    DragonsongP6State.OrbLayouts[layout][0]), Is.Not.Null);
                checkedPlan = true;
            }
        });
        Assert.That(checkedPlan && run.Passed, Is.True, run.ToString);
    }

    [TestCase(0, false)] [TestCase(0, true)]
    [TestCase(1, false)] [TestCase(1, true)]
    [TestCase(2, false)] [TestCase(2, true)]
    [TestCase(3, false)] [TestCase(3, true)]
    public void WrothFlameSlotActualRouteMeetsBothDeadlinesAcrossDebuffAssignments(int layout, bool tail)
    {
        const PartyRole local = PartyRole.MeleeDpsB;
        var checkedRoutes = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new ScenarioRunOptions
        {
            PlayerRole = local, StopAt = .25f,
            Probe = probe =>
            {
                if (!probe.Crossed(.1f)) return;
                var others = Enum.GetValues<PartyRole>().Where(r => r != local).ToArray();
                foreach (var lane in new[] { -1, 0, 1 })
                for (var category = 0; category < 3; category++)
                foreach (var bait in new[] { local, PartyRole.MeleeDpsA })
                {
                    var order = others.ToList();
                    order.Insert(new[] { 3, 5, 7 }[category], local);
                    var state = new DragonsongP6State(probe.World.Rng, new()
                    {
                        OrbLayout = layout, Tail1 = tail, AkhMornTarget = bait, WrothLane = lane,
                        Spreading = order.Take(4).ToArray(), Entangled = order.Skip(4).Take(2).ToArray(),
                    });
                    var plan = DragonsongP6MoguAi.PlanAkhMorn(state, local, bait != local);
                    Assert.That(plan, Is.Not.Null);
                    Assert.That(plan!.Path.Distinct().Count(), Is.EqualTo(5));
                    var towardEdge = -Math.Sign(state.Orbs[1].Average(o => o.Z));
                    var safeHalf = lane == -1 ? 1 : -1;
                    var along = plan.Path.Select(p => p.X * safeHalf).ToArray();
                    var outward = plan.Path.Select(p => p.Z * towardEdge).ToArray();
                    Assert.That(along[0], Is.GreaterThan(18));
                    Assert.That(along, Is.Ordered.Descending);
                    Assert.That(outward[0], Is.InRange(6f, 11f));
                    Assert.That(outward.Take(3), Is.Ordered.Ascending);
                    Assert.That(outward[2], Is.GreaterThan(18));
                    Assert.That(outward[3], Is.LessThan(outward[2]));
                    Assert.That(plan.Departures[2], Is.GreaterThan(plan.FirstCrossAt));
                    Assert.That(plan.Path[4], Is.EqualTo(Vector3.Zero));
                    Assert.That(state.Spreading.Select(r => plan.Flames[r].X * towardEdge), Is.All.LessThan(0));
                    Assert.That(state.Entangled.Select(r => plan.Flames[r].X * towardEdge), Is.All.GreaterThan(0));
                    if (tail) Assert.That(plan.Flames.Values.Select(p => p.Z * towardEdge), Is.All.LessThan(-8f));
                    checkedRoutes++;
                    var from = plan.Path[4];
                    var goal = plan.Flames[local];
                    var distance = Vector3.Distance(from, goal);
                    Assert.That(distance, Is.LessThanOrEqualTo(16.53f));
                    var snapshot = distance < .01f ? goal : Vector3.Lerp(from, goal, Math.Min(1, 13.6f / distance));
                    Assert.That(tail ? Math.Abs(snapshot.Z) > 8.8f : Math.Abs(snapshot.Z) < 3.2f, Is.True);
                    foreach (var pair in state.Entangled)
                        Assert.That(plan.Flames.Count(s => state.Unmarked(s.Key) && s.Value == plan.Flames[pair]), Is.EqualTo(1));
                    foreach (var spread in state.Spreading)
                        Assert.That(plan.Flames.Where(s => s.Key != spread).All(s => Vector3.Distance(s.Value, plan.Flames[spread]) > 5f), Is.True);
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        Assert.That(checkedRoutes, Is.EqualTo(18));
    }

    [TestCase(PartyRole.MeleeDpsB)]
    [TestCase(PartyRole.ShieldHealer)]
    public void WrothFlameSlotKeepsTheRecordedSlowPlayerAndPartnerTogether(PartyRole local)
    {
        var spreads = new[] { PartyRole.OffTank, PartyRole.MeleeDpsA, PartyRole.PhysRangedDps, PartyRole.CasterDps };
        Dictionary<PartyRole, Vector3> spots = new()
        {
            [PartyRole.OffTank] = new(-18,0,-12), [PartyRole.MeleeDpsA] = new(-12,0,-12),
            [PartyRole.PhysRangedDps] = new(-6,0,-12), [PartyRole.CasterDps] = new(0,0,-12),
            [PartyRole.MainTank] = new(9,0,-12), [PartyRole.RegenHealer] = new(9,0,-12),
            [PartyRole.ShieldHealer] = new(18,0,-12), [PartyRole.MeleeDpsB] = new(18,0,-12),
        };
        var start = new Vector3(1.68f, 0, 2.45f);
        Assert.That(DragonsongP6MoguAi.AssignReachableFlameSlot(spots, spreads, local, start, true), Is.True);
        Assert.That(spots[local], Is.EqualTo(new Vector3(9,0,-12)));
        Assert.That(spots[PartyRole.ShieldHealer], Is.EqualTo(spots[PartyRole.MeleeDpsB]));
        Assert.That(spots[PartyRole.RegenHealer], Is.EqualTo(spots[PartyRole.MainTank]));
        Assert.That(spreads.Select(r => spots[r].X), Is.EqualTo(new float[] { -18, -12, -6, 0 }));
        var atSnapshot = start + Vector3.Normalize(spots[local] - start) * (3.4f * 4f);
        Assert.That(atSnapshot.Z, Is.LessThan(-9f));
    }

    [TestCase(false)] [TestCase(true)]
    public void WrothFlameSlotKeepsAllFourSpreadsSeparateAcrossBothStrips(bool tail)
    {
        float z = tail ? 12 : 0;
        var roles = Enum.GetValues<PartyRole>();
        var spreads = roles.Take(4).ToArray();
        float[] x = [-18, -12, -6, 0, 9, 9, 18, 18];
        var spots = roles.ToDictionary(r => r, r => new Vector3(x[(int)r], 0, z));
        var start = new Vector3(2,0,tail ? -2 : 2);
        Assert.That(DragonsongP6MoguAi.AssignReachableFlameSlot(spots, spreads, spreads[0], start, tail), Is.True);
        Assert.That(spots[spreads[0]].X, Is.EqualTo(0));
        Assert.That(spreads.Select(r => spots[r].X), Is.EquivalentTo(x.Take(4)));
        Assert.That(roles.Skip(4).Select(r => spots[r].X), Is.EqualTo(x.Skip(4)));
        var snapshot = spots.ToArray();
        Assert.That(DragonsongP6MoguAi.AssignReachableFlameSlot(spots, spreads, spreads[0], new(20,0,-19), tail), Is.False);
        Assert.That(spots, Is.EquivalentTo(snapshot));
    }

    [TestCase(-13f, true)]
    [TestCase(-4f, false)]
    public void ThirdPoolExitChecksTheWholeSegmentBeforeTheFirstCross(float fromX, bool safe)
    {
        var stack = new Vector3(-13.1f, 0, -19.5f);
        var next = new Vector3(-6.3f, 0, -16.6f);
        var result = DragonsongP6MoguAi.ThirdPoolExitBeforeCross(new Vector3(fromX, 0, -18.4f), stack, next,
            DragonsongP6State.OrbLayouts[0][0]);
        Assert.That(result.HasValue, Is.EqualTo(safe));
        if (result is { } lead) Assert.That(Vector3.Distance(stack, lead), Is.EqualTo(2f).Within(.01f));
    }

    [TestCase(1)] [TestCase(2026)] [TestCase(1447249357)]
    public void SelectedWrothPlayerWaitsForTheFirstHitThenMovesWithTheParty(int seed)
    {
        var checkedDeparture = false;
        var checkedFinalSprint = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, seed, new ScenarioRunOptions
        {
            PlayerRole = PartyRole.MeleeDpsB,
            StopAt = DragonsongP6State.AkhMornAt[3] - 62f + 1.3f,
            Probe = probe =>
            {
                probe.World.Numbers ??= new AnoMech.Scenarios.Dragonsong.DragonsongFight("P6", [], []);
                if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World) is { } fight)
                {
                    fight.SourceOwnsActions = true;
                    fight.SourceOwnsP6Healing = true;
                    fight.SourceOwnsP1Support = true;
                }
                if (probe.Crossed(DragonsongP6State.AkhMornAt[3] - 62f + .2f))
                {
                    checkedFinalSprint = true;
                    Assert.That(probe.Member(PartyRole.MeleeDpsB)!.HasStatus(50), Is.True);
                }
                if (probe.Crossed(DragonsongP6State.AkhMornAt[0] - 62f + .3f))
                    Assert.That(probe.Member(PartyRole.MeleeDpsB)!.MoveDestination, Is.Null);
                if (!probe.Crossed(DragonsongP6State.AkhMornAt[0] - 62f + DragonsongP6MoguAi.FirstStackDepartureDelay + .08f)) return;
                checkedDeparture = true;
                Assert.That(probe.Member(PartyRole.MeleeDpsB)!.MoveDestination, Is.Not.Null);
                Assert.That(probe.Member(PartyRole.OffTank)!.MoveDestination, Is.Not.Null);
            }
        });
        Assert.That(checkedDeparture && checkedFinalSprint, Is.True);
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [TestCase(1)] [TestCase(2026)] [TestCase(1447249357)]
    public void SelectedSourceMeleeSpreadPreservesEveryMechanic(int seed)
    {
        var observed = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WyrmsbreathScenario), 0, seed, new ScenarioRunOptions
        {
            Probe = probe =>
            {
                if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World) is { } fight)
                {
                    fight.SourceOwnsActions = true;
                    fight.SourceOwnsP6Healing = true;
                }
                if (probe.Crossed(27f))
                {
                    observed = true;
                    var roles = Enum.GetValues<PartyRole>();
                    foreach (var role in roles.Where(r => r.IsDps()))
                        foreach (var other in roles.Where(r => r != role))
                            Assert.That(Vector3.Distance(probe.Member(role)!.Position, probe.Member(other)!.Position), Is.GreaterThan(5f));
                }
            }
        });
        Assert.That(observed, Is.True);
        Assert.That(run.Passed, Is.True, run.ToString);
    }

    [TestCase(1)] [TestCase(2026)] [TestCase(1447249357)]
    public void TouchdownBurnKeepsTheFinalVowAndBothDragonsInReach(int seed)
    {
        const float offset = 107f;
        var passChecked = false;
        var reachChecked = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, seed, new ScenarioRunOptions
        {
            StopAt = 170f - offset,
            Probe = probe =>
            {
                probe.World.Numbers ??= new AnoMech.Scenarios.Dragonsong.DragonsongFight("P6", [], []);
                var fight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(probe.World)!;
                fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
                if (probe.Crossed(DragonsongP6State.PassAt[3] - offset + .1f))
                {
                    Assert.That(Enum.GetValues<PartyRole>().Count(role => DragonsongP6Vows.VowOn(probe.Member(role)!) != null), Is.EqualTo(1));
                    passChecked = true;
                }
                if (!probe.Crossed(169.5f - offset)) return;
                foreach (var role in Enum.GetValues<PartyRole>())
                {
                    var position = probe.Member(role)!.Position;
                    Assert.That(Vector3.Distance(position, Vector3.Zero), Is.LessThan(22f), role.ToString());
                    Assert.That(Vector3.Distance(position, new Vector3(0, 0, 25)), Is.LessThan(22f), role.ToString());
                }
                reachChecked = true;
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(passChecked && reachChecked, Is.True);
    }

    [TestCase(PartyRole.MeleeDpsA)] [TestCase(PartyRole.MeleeDpsB)]
    public void SelectedMeleeHoldingAndVowSpreadStayInsideMeleeReach(PartyRole role)
    {
        foreach (var position in new[] { DragonsongP6MoguAi.WyrmsbreathHoldingSpot(role, true),
                     DragonsongP6MoguAi.MortalVowSpreadSpot(role) })
            Assert.That(Math.Min(Vector3.Distance(position, new Vector3(-22, 0, 0)),
                Vector3.Distance(position, new Vector3(22, 0, 0))), Is.LessThan(22f));
    }

    [Test]
    public void FirstVowKeepsSupportsApartAtCentreAndIsolatesEverySouthernDps(
        [Values(PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps, PartyRole.CasterDps)] PartyRole target,
        [Values] bool selected)
    {
        var at = DragonsongP6State.DescentLead + DragonsongP6State.VowApplyAt;
        var checkedSpread = false;
        var checkedVow = false;
        var run = ScenarioRun.Execute(typeof(DragonsongP6WyrmsbreathScenario), 0, 2026, new()
        {
            PlayerRole = target, StopAt = at + .5f,
            Overrides = raw => ((DragonsongP6StateOverrides)raw).VowFirst = target,
            Probe = p =>
            {
                if (selected)
                {
                    p.World.Numbers ??= new DragonsongFight("P6", [], []);
                    var fight = DragonsongFight.Of(p.World)!;
                    fight.SourceOwnsActions = fight.SourceOwnsP6Healing = true;
                }
                var roles = Enum.GetValues<PartyRole>();
                Vector3 Spot(PartyRole role) => DragonsongHelpers.Flat(p.Member(role)!.Position);
                if (p.Crossed(at - .1f))
                {
                    foreach (var role in roles)
                    {
                        if (role.IsDps()) Assert.That(Spot(role).Z, Is.GreaterThan(7f));
                        else Assert.That(Spot(role).Length(), Is.LessThan(3f));
                        foreach (var other in roles.Where(r => r != role))
                            Assert.That(Vector3.Distance(Spot(role), Spot(other)), Is.GreaterThan(role.IsDps() ? 5f : 2f), $"{role} / {other}");
                    }
                    Assert.That(Spot(PartyRole.MeleeDpsA).X, Is.LessThan(-6f));
                    Assert.That(Spot(PartyRole.CasterDps).X, Is.EqualTo(0f).Within(.5f));
                    Assert.That(Spot(PartyRole.PhysRangedDps).X, Is.LessThan(Spot(PartyRole.MeleeDpsA).X));
                    Assert.That(Spot(PartyRole.MeleeDpsB).X, Is.GreaterThan(8f));
                    checkedSpread = true;
                }
                if (!p.Crossed(at + .3f)) return;
                Assert.That(roles.Where(r => DragonsongP6Vows.VowOn(p.Member(r)!) != null), Is.EquivalentTo(new[] { target }));
                Assert.That(roles.Any(r => p.Member(r)!.HasStatus(StatusId.Suppuration)), Is.False);
                checkedVow = true;
            }
        });
        Assert.That(run.Passed && checkedSpread && checkedVow, Is.True, run.ToString);
    }

    // D1 is poisoned and walks off before the first pass: the vow goes off with nobody in it.
    [TestCase(1447249357)]
    [TestCase(1)]
    [TestCase(2026)]
    public void MortalVowWithNobodyToTakeItEnragesNidhoggWithoutKillingThePartyOnTheSpot(int seed)
    {
        var opening = new DragonsongP6WyrmsbreathScenario();
        var observed = false;
        var run = ScenarioRun.Execute(opening.GetType(), 0, seed, new()
        {
            CreateScenario = () => opening,
            PlayerRole = PartyRole.MeleeDpsA,
            Overrides = o => ((DragonsongP6StateOverrides)o).VowFirst = PartyRole.MeleeDpsA,
            Takeovers = [new(57f, new Vector2(0, 18))],
            StopAt = 62.8f,
            Probe = p =>
            {
                if (!p.Crossed(62.4f)) return;
                Assert.That(opening.CurrentState.Vows.DarkEnraged, Is.True);
                Assert.That(p.World.Party.ActiveMembers().Any(m => DragonsongP6Vows.VowOn(m) != null), Is.False);
                Assert.That(p.Member(PartyRole.MeleeDpsA)!.HasStatus(StatusId.MortalAtonement), Is.True);
                observed = true;
            },
        });
        Assert.That(run.Passed && observed, Is.True, run.ToString);
    }

    // The off tank stays where Akh Morn's first stack landed: its pool burns under it.
    [Test]
    public void StayingInAnAkhMornPoolDies()
        => Negative<DragonsongP6WrothFlamesScenario>(PartyRole.OffTank)
            .Overrides<DragonsongP6StateOverrides>(o => { o.AkhMornTarget = PartyRole.MainTank; o.WrothLane = 0; o.OrbLayout = 1; })
            .TeleportAt(75.9f - 62f, new(-19.8f, -10.4f))
            .ShouldDieOfStatus(DragonsongP6State.AkhMornBleeding, PartyRole.OffTank);

    [TestCase(-1, true)] [TestCase(1, true)]
    [TestCase(-1, false)] [TestCase(1, false)]
    public void WrongDiveLeavesTheOriginalTemperatureAndAddsTheMatchingPeriodicHit(int side, bool fire)
    {
        var receipts = new List<EnemyDamageConfirmation>();
        var observed = false;
        var action = fire ? ActionId.CauterizeNidhogg : ActionId.CauterizeHraesvelgr;
        var role = fire ? PartyRole.MeleeDpsA : PartyRole.CasterDps;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, 2026, new()
        {
            PlayerRole = role, StopAt = 156f - 107f,
            Takeovers = [new(146f - 107f, new(side * (fire ? 12 : -12), -3))],
            BeforeScenario = world =>
            {
                world.Numbers = DragonsongNumbers.For("P6");
                DragonsongFight.Of(world)!.SourceOwnsActions = true;
                world.PrepareEnemyDamageAbsorption = (_, amount) => new(Math.Min(1u, amount), () => true, _ => true, _ => { }, _ => Assert.Fail());
                world.EnemyDamageConfirmed += hits => receipts.AddRange(hits.Where(h =>
                    h.ActionId == action && h.Target.Actor is ISimPartyMember p && p.Role == role));
            },
            Overrides = raw =>
            {
                var o = (DragonsongP6StateOverrides)raw;
                o.FinalNidhoggSide = side;
                o.Tethers2 = new Dictionary<PartyRole, bool>
                {
                    [PartyRole.MeleeDpsA] = true, [PartyRole.MeleeDpsB] = true, [PartyRole.PhysRangedDps] = true,
                    [PartyRole.CasterDps] = false, [PartyRole.RegenHealer] = false, [PartyRole.ShieldHealer] = false,
                };
            },
            Probe = p =>
            {
                if (!p.Crossed(152.65f - 107f)) return;
                foreach (var seat in Enum.GetValues<PartyRole>())
                {
                    var member = p.Member(seat)!;
                    var dots = member.ActiveStatuses.Where(s => s.StatusId is StatusId.Burns or StatusId.Frostbite).ToArray();
                    Assert.That(dots.Length, Is.EqualTo(seat.IsTank() || seat == role ? 1 : 0), seat.ToString());
                    Assert.That(member.HasStatus(StatusId.Pyretic), Is.EqualTo(seat == role && fire), seat.ToString());
                    Assert.That(member.HasStatus(StatusId.DeepFreeze), Is.EqualTo(seat == role && !fire), seat.ToString());
                    if (seat != role) continue;
                    Assert.That(dots[0].StatusId, Is.EqualTo(fire ? StatusId.Burns : StatusId.Frostbite));
                    Assert.That(dots[0].RemainingTime, Is.InRange(26f, 27f));
                }
                observed = true;
            },
        });
        Assert.That(run.Passed && observed, Is.True, run.ToString);
        var original = receipts.Single(h => h.PeriodicApplication == null);
        Assert.That(receipts.Count(h => h.PeriodicApplication == original.ExecutionId), Is.GreaterThanOrEqualTo(1));
    }

    [TestCase(9700u, 10000u, 0)] [TestCase(9699u, 10000u, -1)]
    [TestCase(10000u, 9700u, 0)] [TestCase(10000u, 9699u, 1)]
    public void RetailAkhAfahComparesBothHealthPercentagesAtTheThreePointBoundary(uint dark, uint light, int empowered)
        => Assert.That(DragonsongP6ScenarioBase.AkhAfahHealthLead(dark, 10000, 2 * light, 20000), Is.EqualTo(empowered));

    [TestCase(false)] [TestCase(true)]
    public void RetailDragonHeadingStaysBroadsideDuringTargetedReleases(bool wroth)
    {
        var run = ScenarioRun.Execute(wroth ? typeof(DragonsongP6WrothFlamesScenario) : typeof(DragonsongP6WyrmsbreathScenario), 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString());
        var expected = wroth
            ? new[] { ActionId.AkhMornFirst, ActionId.AkhMornRest, ActionId.AkhAfahNidhoggAoe, ActionId.AkhAfahHraesvelgrAoe }
            : new[] { ActionId.MortalVowApply, ActionId.AkhAfahNidhoggAoe, ActionId.AkhAfahHraesvelgrAoe };
        foreach (var action in expected)
        {
            var hits = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Where(e => e.Effect.ActionId == action).ToList();
            Assert.That(hits, Has.Count.EqualTo(action == ActionId.AkhMornRest ? 3 : 1), $"action {action}");
            foreach (var hit in hits)
                Assert.That(hit.Effect.Rotation, Is.EqualTo(action == ActionId.AkhAfahHraesvelgrAoe ? -MathF.PI / 2 : MathF.PI / 2).Within(.001f), $"action {action}");
        }
    }

    [TestCase(PartyRole.MeleeDpsA, PartyRole.MeleeDpsA)]
    [TestCase(PartyRole.MeleeDpsB, PartyRole.MeleeDpsA)]
    [TestCase(PartyRole.MeleeDpsB, PartyRole.MeleeDpsB)]
    [TestCase(PartyRole.MeleeDpsA, PartyRole.MeleeDpsB)]
    public void WrothBaitAndFollowerTakeAllFourStacks(PartyRole local, PartyRole bait)
    {
        var fight = new DragonsongFight("P6", [], []) { SourceOwnsActions = true, SourceOwnsP1Support = true, SourceOwnsP6Healing = true };
        bool? sprintBeforeFirstPool = null;
        var snapshots = new List<(Vector3 Center, int InRange)>();
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new ScenarioRunOptions
        {
            PlayerRole = local,
            BeforeScenario = world => world.Numbers = fight,
            Overrides = settings => ((DragonsongP6StateOverrides)settings).AkhMornTarget = bait,
            StopAt = DragonsongP6State.AkhMornAt[^1] + DragonsongP6State.RepeatPoolArmingDelay + .2f - 62f,
            Probe = probe =>
            {
                if (probe.Crossed(DragonsongP6State.AkhMornAt[0] - 62f - 1f))
                {
                    Assert.That(DragonsongFight.Of(probe.World), Is.SameAs(fight));
                    sprintBeforeFirstPool = probe.Member(local)!.HasStatus(50);
                }
                foreach (var at in DragonsongP6State.AkhMornAt)
                {
                    if (!probe.Crossed(at - 62f)) continue;
                    var center = probe.Member(bait)!.Position;
                    snapshots.Add((center, probe.World.Party.ActiveMembers().Count(member => Vector3.Distance(member.Position, center) <= 6f)));
                }
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString());
        if (local == bait) Assert.That(sprintBeforeFirstPool, Is.True, "The marked player needs Sprint before the first pool lands.");
        Assert.That(snapshots.Select(snapshot => snapshot.InRange), Is.EqualTo(new[] { 8, 8, 8, 8 }));
        var distances = snapshots.Zip(snapshots.Skip(1), (a, b) => Vector3.Distance(a.Center, b.Center)).ToArray();
        Assert.That(distances[0], Is.LessThan(6f));
        Assert.That(distances.Skip(1), Is.All.GreaterThan(6f));
    }

    [Test]
    public void ScarletPriceAppearsInThreeReadableWavesBeforeTheirOwnCross()
    {
        var observed = new List<int>();
        var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026, new ScenarioRunOptions
        {
            Probe = p =>
            {
                foreach (var time in new[] { 66.75f, 66.95f, 68.97f, 72.16f, 79.99f, 82.09f, 85.05f })
                    if (p.Crossed(time - 62f)) observed.Add(p.World.Children.OfType<AnoMech.Core.SimObjects.SimEnemy>()
                        .Count(e => e.BNpcBaseId == BNpcBaseId.ScarletPrice && e.IsActive));
            }
        });
        var rows = ((FakeBattleCharas)Natives.BattleCharas).Timeline.Rows;
        var births = rows.Where(r => r["kind"] == "spawn" && r["id"] == BNpcBaseId.ScarletPrice.ToString()).ToArray();
        var rises = rows.Where(r => r["kind"] == "ac" && r["id"] == "0x197" && r["p"] == SimTimeline.Params(4562)).ToArray();
        Assert.That(births, Has.Length.EqualTo(9));
        Assert.That(rises.Select(r => r["actor"]), Is.EquivalentTo(births.Select(r => r["actor"])));
        for (var i = 0; i < births.Length; i++)
        {
            var wave = i / 3;
            var born = float.Parse(births[i]["t"], CultureInfo.InvariantCulture) + 62f;
            var rise = rises.Single(r => r["actor"] == births[i]["actor"]);
            var visible = float.Parse(rise["t"], CultureInfo.InvariantCulture) + 62f;
            Assert.That(born, Is.EqualTo(DragonsongP6State.OrbBirthAt[wave]).Within(.05f));
            var next = wave < 2 ? DragonsongP6State.OrbBirthAt[wave + 1] : DragonsongP6State.OrbCastAt[0];
            Assert.That(visible, Is.InRange(born, next - .5f));
        }
        Assert.That(observed, Is.EqualTo(new[] { 0, 3, 6, 9, 6, 3, 0 }));
        Assert.That(run.Passed, Is.True, run.ToString());
    }

    [TestCase(false, false)] [TestCase(false, true)]
    [TestCase(true, false)] [TestCase(true, true)]
    public void RetailWingEmitsAtTheDragonAndHitsOnlyTheIndicatedHalf(bool left, bool far)
    {
        foreach (var second in new[] { false, true })
        {
            var hits = new List<AnoMech.Core.Game.AoeQuery>();
            void Record(AnoMech.Core.Game.AoeQuery q)
            {
                if (q.ActionId is ActionId.HallowedWingsAoeLeft or ActionId.HallowedWingsAoeRight) hits.Add(q);
            }
            AnoMech.Core.Game.AoeQuery.Evaluated += Record;
            try
            {
                var run = ScenarioRun.Execute(second ? typeof(DragonsongP6TouchdownScenario) : typeof(DragonsongP6WyrmsbreathScenario), 0, 2026,
                    new ScenarioRunOptions { StopAt = second ? 14f : 55f, Overrides = o =>
                    {
                        var state = (DragonsongP6StateOverrides)o;
                        state.Wings1Left = state.Wings2Left = left;
                        state.Wings1Far = state.Wings2Far = far;
                    } });
                Assert.That(run.Passed, Is.True, run.ToString());
                var id = left ? ActionId.HallowedWingsAoeLeft : ActionId.HallowedWingsAoeRight;
                var fx = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Single(e => e.Effect.ActionId == id).Effect;
                Assert.That(fx.Rotation, Is.EqualTo(-MathF.PI / 2).Within(.001f));
                Assert.That(fx.Position.X, Is.EqualTo(122f).Within(.01f));
                Assert.That(fx.Position.Z, Is.EqualTo(100f).Within(.01f));
                Assert.That(hits, Is.Not.Empty);
                foreach (var hit in hits)
                {
                    Assert.That(hit.ActionId, Is.EqualTo(id));
                    foreach (var x in new[] { -19f, 0f, 19f })
                        foreach (var z in new[] { -19f, -.25f, .25f, 19f })
                            Assert.That(hit.SignedDistance(new(x, 0, z)) < 0, Is.EqualTo(left == (z > 0)), $"({x},{z})");
                }
            }
            finally { AnoMech.Core.Game.AoeQuery.Evaluated -= Record; }
        }
    }

    [TestCase(-1, -1)] [TestCase(0, -1)] [TestCase(1, -1)]
    [TestCase(-1, 1)] [TestCase(0, 1)] [TestCase(1, 1)]
    public void RetailWrothDiveAndPartyRouteCoverAllSixEntrances(int lane, int from)
    {
        for (var quadrant = 0; quadrant < 4; quadrant++)
        {
            var run = ScenarioRun.Execute(typeof(DragonsongP6WrothFlamesScenario), 0, 2026,
                new ScenarioRunOptions { Overrides = o =>
                {
                    var state = (DragonsongP6StateOverrides)o;
                    state.WrothLane = lane;
                    state.WrothFrom = from;
                    state.OrbLayout = quadrant;
                } });
            Assert.That(run.Passed, Is.True, $"lane {lane}, from {from}, quadrant {quadrant}: {run}");
            var fx = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects.Single(e => e.Effect.ActionId == ActionId.CauterizeHraesvelgr).Effect;
            Assert.That(fx.Position.X, Is.EqualTo(100 + lane * 11).Within(.01f));
            Assert.That(fx.Position.Z, Is.EqualTo(100 + from * 34).Within(.01f));
            Assert.That(MathF.Cos(fx.Rotation), Is.EqualTo(-from).Within(.001f));
        }
    }

    // The dragons' own timelines: both land as P6 opens, Nidhogg flies up on his own (hide/mon_sp004)
    // before his dive and is shown again (warp_end2) at the lane and at home, both fly up
    // (hide/mon_sp002) before the double dive, both land for Touchdown, and Nidhogg leaves on his own
    // as Hraesvelgr dies.
    [Test]
    public void DragonsLandFlyUpAndLeaveOnTheirOwnTimelines()
    {
        const uint landing = 4561, takeOff = 4574, nidhoggRises = 4576, shown = 7748, nidhoggLeaves = 4578;
        var opening = Timelines(typeof(DragonsongP6WyrmsbreathScenario), out _);
        // Sent once the models are drawn, which the fakes never report: at the 1s deadline.
        const float drawn = 1.1f;
        const float lead = DragonsongP6State.DescentLead;
        Assert.That(opening.Count(r => r.Id == landing && r.T < drawn), Is.EqualTo(2));
        Assert.That(opening.Where(r => r.Id == nidhoggRises).Select(r => r.T),
            Is.EqualTo(new[] { DragonsongP6State.NidhoggTakesOffAt + lead }).Within(drawn));
        Assert.That(opening.Where(r => r.Id == shown).Select(r => r.T), Is.EqualTo(new[]
        {
            DragonsongP6State.NidhoggTakesOffAt + DragonsongP6State.TakeOffShows + lead,
            DragonsongP6State.CauterizeNCastAt + DragonsongP6State.CauterizeLands + DragonsongP6State.NidhoggHomeAfterDive + lead,
        }).Within(0.1f));
        var end = Timelines(typeof(DragonsongP6TouchdownScenario), out var touchdowns);
        const float offset = 107f;
        Assert.That(end.Where(r => r.Id == takeOff && r.T < 60f).Select(r => r.T),
            Is.EqualTo(new[] { DragonsongP6State.BothTakeOffAt - offset, DragonsongP6State.BothTakeOffAt - offset }).Within(drawn));
        Assert.That(touchdowns, Is.EqualTo(2));
        Assert.That(end.Where(r => r.Id == nidhoggLeaves).Select(r => r.T),
            Is.EqualTo(new[] { DragonsongP6State.NidhoggFallsAt - offset }).Within(0.1f));
    }

    private static List<(float T, uint Id)> Timelines(Type type, out int touchdowns)
    {
        var run = ScenarioRun.Execute(type, 0, 2026);
        Assert.That(run.Passed, Is.True, run.ToString);
        var fake = (FakeBattleCharas)Natives.BattleCharas;
        touchdowns = fake.ActionEffects.Count(x => x.Effect.ActionId == ActionId.Touchdown);
        return fake.Timeline.Rows.Where(r => r["kind"] == "ac" && r["id"] == "0x197")
            .Select(r => (float.Parse(r["t"], CultureInfo.InvariantCulture), Convert.ToUInt32(r["p"], 16))).ToList();
    }
}
