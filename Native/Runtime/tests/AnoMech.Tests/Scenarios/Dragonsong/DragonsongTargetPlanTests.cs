using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using Moniqi.Control.Protocol;
using static AnoMech.Core.Game.Party.PartyRole;
using DeathShape = AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.PlaystationShape;

namespace AnoMech.Tests;

public sealed class DragonsongTargetPlanTests
{
    private static DragonsongTarget Pin(string id, PartyRole seat, string choice = "yes") =>
        new() { mechanic = id, seat = (int)seat, choice = choice };

    private static DragonsongTarget[] Pins() =>
    [
        Pin("p1.shield", CasterDps), Pin("p1.blaze", MeleeDpsB), Pin("p1.slash", MainTank, "2"),
        Pin("p1.cone", MainTank, "1"), Pin("p1.shape", OffTank, "cross"), Pin("p15.wing", MeleeDpsB, "1"),
        Pin("p2.strength", ShieldHealer, "stack"), Pin("p2.bash", RegenHealer, "left"),
        Pin("p2.sever", PhysRangedDps, "2"), Pin("p2.meteor", MeleeDpsA),
        Pin("p2.swing1", MeleeDpsB), Pin("p2.swing2", MainTank),
        Pin("p3.order", CasterDps, "2"), Pin("p3.arrow", CasterDps, "backward"), Pin("p3.tether", RegenHealer, "drake"),
        Pin("p4.color", MeleeDpsB, "red"), Pin("p4.dive1", MainTank), Pin("p4.dive2", MeleeDpsB),
        Pin("p4.dive3", CasterDps), Pin("p4.dive4", MainTank), Pin("p45.wing", OffTank, "2"),
        Pin("p5.wrath", ShieldHealer, "line1"), Pin("p5.altar", ShieldHealer), Pin("p5.thunder", CasterDps),
        Pin("p5.doom", PhysRangedDps), Pin("p5.shape", PhysRangedDps, "circle"),
        Pin("p6.breath1", MeleeDpsA, "ice"), Pin("p6.vow", MeleeDpsA), Pin("p6.akh", OffTank),
        Pin("p6.afah1", ShieldHealer, "dark"), Pin("p6.afah2", ShieldHealer, "light"),
        Pin("p6.flames", RegenHealer, "stack"), Pin("p6.breath2", CasterDps, "fire"),
        Pin("p7.trinity", CasterDps, "1"), Pin("p7.tower1", CasterDps, "left"),
        Pin("p7.tower2", MeleeDpsB, "left"), Pin("p7.tower3", RegenHealer, "right"),
        Pin("p7.swords", MainTank, "3"),
    ];

    private static DragonsongTargetPlan Resolve(Rng rng, DragonsongTarget[] pins)
    {
        Assert.That(DragonsongTargeting.TryCreate(pins, out var plan, out var error,
            id => rng.Fork("dsr-targets-" + id).Next), Is.True, error);
        foreach (var pin in pins)
            Assert.That(plan.Choice(pin.mechanic, pin.seat), Is.EqualTo(pin.choice), pin.mechanic);
        return plan;
    }

    [Test]
    public void EveryDesktopRowHasAReproducibleCompletionAndLeavesUnrelatedRollsAlone()
    {
        var pins = Pins();
        Assert.That(pins.Select(p => p.mechanic), Is.EquivalentTo(DragonsongTargeting.Rows.Select(r => r.Id)));
        var completions = new HashSet<string>();
        static string Outcome(DragonsongTargetPlan plan, string id) =>
            string.Join("/", Enumerable.Range(0, 8).Select(s => plan.Choice(id, s)));
        for (var seed = 0; seed < 32; seed++)
        {
            var original = new Rng(seed);
            var controlled = new Rng(seed);
            var plan = Resolve(controlled, pins);
            var replay = Resolve(new Rng(seed), pins.Reverse().ToArray());
            foreach (var row in DragonsongTargeting.Rows)
                Assert.That(Outcome(plan, row.Id), Is.EqualTo(Outcome(replay, row.Id)), row.Id);
            var justFlames = Resolve(new Rng(seed), [Pin("p6.flames", RegenHealer, "stack")]);
            Assert.That(Outcome(justFlames, "p6.flames"), Is.EqualTo(Outcome(plan, "p6.flames")));
            completions.Add(Outcome(plan, "p6.flames"));
            var normal = new DragonsongP6State(original, new());
            var configured = new DragonsongP6State(controlled, new(), plan);
            Assert.That((configured.Wings1Left, configured.Wings2Far, configured.OrbLayout, configured.WrothFrom, configured.Tail1),
                Is.EqualTo((normal.Wings1Left, normal.Wings2Far, normal.OrbLayout, normal.WrothFrom, normal.Tail1)));
            Assert.That(controlled.Next(int.MaxValue), Is.EqualTo(original.Next(int.MaxValue)));
        }
        Assert.That(completions.Count, Is.GreaterThan(1));
    }

    [Test]
    public void StateConstructorsReceivePinnedAssignmentsAndKeepCoupledMechanicsLegal()
    {
        var rng = new Rng(42);
        var plan = Resolve(rng, Pins());
        var knights = new DragonsongP1KnightsState(rng, new(), plan);
        Assert.That(knights.ShieldBashFirstHolder, Is.EqualTo(CasterDps));
        Assert.That(knights.HeavensblazeTarget, Is.EqualTo(MeleeDpsB));
        Assert.That(knights.SecondSlashMarked, Does.Contain(MainTank));
        Assert.That(knights.FirstConeTarget, Is.EqualTo(MainTank));
        Assert.That(knights.Playstation[OffTank], Is.EqualTo(AnoMech.Scenarios.Dragonsong.P1Knights.PlaystationShape.Cross));
        var openingWing = new DragonsongP1PureOfHeartState(plan.BaitPairs("p15.wing")).BaitPairs[0];
        Assert.That(new[] { openingWing.Item1, openingWing.Item2 }, Does.Contain(MeleeDpsB));
        var strength = new DragonsongP2StrengthOfTheWardState(rng, plan);
        Assert.That(strength.RageTarget, Is.EqualTo(ShieldHealer));
        Assert.That(strength.LeftBashTarget, Is.EqualTo(RegenHealer));
        Assert.That(strength.RightBashTarget, Is.Not.EqualTo(strength.LeftBashTarget));
        Assert.That(strength.Leapers, Has.None.EqualTo(strength.LeftBashTarget));
        Assert.That(strength.Leapers, Has.None.EqualTo(strength.RightBashTarget));
        Assert.That(new DragonsongP2SanctityOfTheWardState(rng, plan).SecondSever, Is.EqualTo(PhysRangedDps));
        var meteors = new DragonsongP2SanctityMeteorsState(rng, plan);
        Assert.That(meteors.Prey, Does.Contain(MeleeDpsA));
        Assert.That(meteors.PreyOnSupports, Is.False);
        Assert.That(new DragonsongP2UltimateEndState(rng, true, plan).Faced, Is.EqualTo(new[] { MeleeDpsB, MainTank }));
        var dives = new DragonsongP3DiveFromGraceState(rng, targets: plan);
        Assert.That(dives.Order[CasterDps], Is.EqualTo(2));
        Assert.That(dives.Kind[CasterDps], Is.EqualTo(JumpKind.Backward));
        Assert.That(new DragonsongP4EyesState(rng, targets: plan).InitialRed, Does.Contain(MeleeDpsB));
        var wing = new DragonsongP1PureOfHeartState(plan.BaitPairs("p45.wing")).BaitPairs[1];
        Assert.That(new[] { wing.Item1, wing.Item2 }, Does.Contain(OffTank));
        var wrath = new DragonsongP5WrathOfTheHeavensState(rng, targets: plan);
        Assert.That(wrath.SpiralTargets[0], Is.EqualTo(ShieldHealer));
        Assert.That(wrath.AltarTarget, Is.EqualTo(ShieldHealer));
        Assert.That(wrath.Thunderstruck, Does.Contain(CasterDps));
        var death = new DragonsongP5DeathOfTheHeavensState(rng, targets: plan);
        Assert.That(death.Dooms, Does.Contain(PhysRangedDps));
        Assert.That(death.Shapes[PhysRangedDps], Is.EqualTo(AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens.PlaystationShape.Circle));
    }

    [Test]
    public void BothTanksCanInterceptEveryPinnedSoulTetherPair([Range(0, 3)] int drake)
    {
        var nonTanks = Enum.GetValues<PartyRole>().Where(r => !r.IsTank()).ToArray();
        foreach (var bossTarget in nonTanks)
        foreach (var drakeTarget in nonTanks.Where(r => r != bossTarget))
        {
            var dive = new DragonsongP3DiveFromGraceScenario();
            ((DragonsongP3DiveFromGraceStateOverrides)dive.SettingsOverrides).TetheringDrake = drake;
            var duty = new DragonsongRun([dive]);
            duty.ConfigureTargets([Pin("p3.tether", bossTarget, "boss"), Pin("p3.tether", drakeTarget, "drake")]);
            PartyRole?[] holders = [];
            var seed = 7100 + 100 * drake + 10 * (int)bossTarget + (int)drakeTarget;
            var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, seed, new()
            {
                CreateScenario = () => duty, StopAt = 86f,
                Probe = p =>
                {
                    if (p.Crossed(84f))
                        holders = [.. p.World.Children.OfType<SimTether>()
                            .Where(t => t.IsActive && t.TetherId == DragonsongConstants.TetherId.HolyShieldBash)
                            .Select(t => (t.B as ISimPartyMember)?.Role)];
                },
            });
            Assert.That(run.Passed, Is.True, () => $"Boss={bossTarget}, drake={drakeTarget}. {run}");
            Assert.That(holders, Is.EquivalentTo(new PartyRole?[] { MainTank, OffTank }), $"seed={seed}");
        }
    }

    [Test]
    public void HorizontalLineupRollsAllDoomGroupsAndEverySeatCanBaitACircle()
    {
        var groups = new HashSet<int>();
        var baiters = new HashSet<PartyRole>();
        for (var seed = 0; seed < 2048; seed++)
        {
            var state = new DragonsongP5DeathOfTheHeavensState(new Rng(seed));
            var row = state.Dooms.Order().ToArray();
            groups.Add(row.Sum(r => 1 << (int)r));
            state.SnapshotCircles(r => new Vector3((int)r * 2.1f, 0, -3.5f));
            var pair = state.Shapes.Where(s => s.Value == DeathShape.Circle).Select(s => s.Key).ToArray();
            Assert.That(pair, Is.EquivalentTo(new[] { row[0], row[^1] }), $"seed {seed}");
            baiters.UnionWith(pair);
        }
        Assert.That(groups, Has.Count.EqualTo(70));
        Assert.That(baiters, Is.EquivalentTo(Enum.GetValues<PartyRole>()));
    }

    [Test]
    public void DeathCirclesFollowTheMostSeparatedDoomsExceptForExplicitlyPinnedShapes()
    {
        foreach (var seed in Enumerable.Range(0, 24))
        foreach (var pins in new DragonsongTarget[][]
        {
            [],
            [Pin("p5.doom", MainTank)],
            [Pin("p5.shape", MainTank, "circle")],
            [Pin("p5.doom", MainTank), Pin("p5.shape", MainTank, "square")],
        })
        {
            var rng = new Rng(seed);
            var plan = Resolve(rng, pins);
            var state = new DragonsongP5DeathOfTheHeavensState(rng, targets: plan);
            var dooms = state.Dooms.OrderBy(r => r).ToArray();
            var rest = state.Shapes.Where(kv => !state.Dooms.Contains(kv.Key)).ToArray();
            var fixedShape = pins.SingleOrDefault(p => p.mechanic == "p5.shape")?.choice;
            // All four stand east of centre. Sorting by radius would pick
            // both on the east end. A pinned square cannot be a circle bait.
            var positions = dooms.Zip(fixedShape == "square" ? new float[] { 1, 10, 4, 13 } : [6, 10, 4, 13])
                .ToDictionary(pair => pair.First, pair => new Vector3(pair.Second, 0, 2));
            state.SnapshotCircles(role => positions[role]);
            Assert.That(state.Shapes.Where(kv => kv.Value == DeathShape.Circle).Select(kv => kv.Key),
                Is.EquivalentTo(new[] { fixedShape == "circle" ? MainTank : dooms[2], dooms[3] }));
            if (fixedShape == "square") Assert.That(state.Shapes[MainTank], Is.EqualTo(DeathShape.Square));
            Assert.That(dooms.Select(r => state.Shapes[r]),
                Is.EquivalentTo(new[] { DeathShape.Circle, DeathShape.Circle, DeathShape.Triangle, DeathShape.Square }));
            Assert.That(state.Shapes.Where(kv => !state.Dooms.Contains(kv.Key)), Is.EquivalentTo(rest));
        }
    }

    [Test]
    public void NewRunCopiesTheRequestAndDoesNotLeakPinsToAnotherStart()
    {
        foreach (var configured in new[] { true, false })
        {
            var wroth = new DragonsongP6WrothFlamesScenario();
            var duty = new DragonsongRun([wroth]);
            var pins = configured ? Pins() : [];
            duty.ConfigureTargets(pins);
            if (configured) pins.Single(p => p.mechanic == "p6.akh").seat = (int)MainTank;
            var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026,
                new() { CreateScenario = () => duty, StopAt = 1.2f });
            Assert.That(run.Passed, Is.True, run.ToString);
            if (!configured)
            {
                Assert.That(duty.Targets, Is.Null);
                continue;
            }
            var state = wroth.CurrentState;
            Assert.That(state.AkhMornTarget, Is.EqualTo(OffTank));
            Assert.That(state.Tethers1[MeleeDpsA], Is.False);
            Assert.That(state.Tethers2[CasterDps], Is.True);
            Assert.That(state.FirstDarkAfah, Is.EqualTo(ShieldHealer));
            Assert.That(state.SecondDarkAfah, Is.EqualTo(RegenHealer));
            Assert.That(state.Entangled, Does.Contain(RegenHealer));
            Assert.That(state.VowChain, Is.EqualTo(new[] { MeleeDpsA, MainTank, OffTank, MeleeDpsB, MeleeDpsA }));
        }
    }

    [Test]
    public void BothAkhAfahsHitTheConfiguredHealersAndTheirActualFourPersonGroups()
    {
        var duty = new DragonsongRun([new DragonsongP6WyrmsbreathScenario(), new DragonsongP6WrothFlamesScenario(),
            new DragonsongP6TouchdownScenario()]);
        duty.ConfigureTargets([Pin("p6.afah1", ShieldHealer, "dark"), Pin("p6.afah2", ShieldHealer, "light")]);
        var ids = new Dictionary<PartyRole, ulong>();
        var vulnerable = new HashSet<PartyRole>();
        var applications = new List<(PartyRole Role, float At)>();
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026, new()
        {
            CreateScenario = () => duty,
            StopAt = 114,
            Probe = p =>
            {
                if (p.Crossed(1f))
                    foreach (var role in Enum.GetValues<PartyRole>()) ids[role] = p.Member(role)!.GameObjectId.Id;
                if (p.Time is not (> 38f and < 45f or > 107f and < 114f)) return;
                foreach (var role in ids.Keys)
                {
                    if (p.Member(role)!.HasStatus(DragonsongConstants.StatusId.MagicVulnerabilityUp))
                    {
                        if (vulnerable.Add(role)) applications.Add((role, p.Time));
                    }
                    else if (vulnerable.Remove(role))
                        Assert.That(p.Time - applications.Last(a => a.Role == role).At, Is.EqualTo(3f).Within(.1f));
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(applications.Where(a => a.At < 45f).Select(a => a.Role), Is.EquivalentTo(ids.Keys));
        Assert.That(applications.Where(a => a.At > 107f).Select(a => a.Role), Is.EquivalentTo(ids.Keys));
        Assert.That(vulnerable, Is.Empty);
        var packets = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        var dark = packets.Where(e => e.Effect.ActionId == DragonsongConstants.ActionId.AkhAfahNidhoggAoe).ToArray();
        var light = packets.Where(e => e.Effect.ActionId == DragonsongConstants.ActionId.AkhAfahHraesvelgrAoe).ToArray();
        Assert.That(dark.Select(e => e.Effect.AnimationTarget?.Id), Is.EqualTo(new[] { ids[ShieldHealer], ids[RegenHealer] }));
        Assert.That(light.Select(e => e.Effect.AnimationTarget?.Id), Is.EqualTo(new[] { ids[RegenHealer], ids[ShieldHealer] }));
        for (var i = 0; i < 2; i++)
        {
            var first = dark[i].Effect.Targets!.Select(t => t.Id.Id).ToArray();
            var second = light[i].Effect.Targets!.Select(t => t.Id.Id).ToArray();
            Assert.That(first, Has.Length.EqualTo(4));
            Assert.That(second, Has.Length.EqualTo(4));
            Assert.That(first.Concat(second), Is.EquivalentTo(ids.Values));
        }
    }

    [TestCase(false)][TestCase(true)]
    public void LocalCountdownRetryKeepsTheChosenPlanAndDesktopRestartCanReplaceOrClearIt(bool reroll)
    {
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var duty = new DragonsongControlDuty(game, null);
        void Frame() => fake.Frame(.05f, game.Tick);
        DragonsongRun Pull()
        {
            Frame();
            Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
            Frame();
            return (DragonsongRun)game.ActiveScenario!;
        }
        duty.Enter(result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frame();
        var pin = Pin("p1.shield", CasterDps);
        duty.Start(nameof(DragonsongRun), 311, [pin], result => Assert.That(result.Succeeded, Is.True, result.Message), reroll);
        var first = Pull();
        Assert.That(game.World.Rng.Seed, Is.EqualTo(311));
        Assert.That(first.Targets!.One("p1.shield"), Is.EqualTo(CasterDps));
        pin.seat = (int)MeleeDpsB;
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        var seed = game.World.Rng.Seed;
        Assert.That(seed == 311, Is.EqualTo(!reroll));
        game.RefreshPreparedParty();
        Assert.That(game.World.Rng.Seed, Is.EqualTo(seed));
        var retry = Pull();
        Assert.That(game.World.Rng.Seed, Is.EqualTo(seed));
        Assert.That(game.RerollOnRetry, Is.EqualTo(reroll));
        Assert.That(retry, Is.Not.SameAs(first));
        Assert.That(retry.Targets!.One("p1.shield"), Is.EqualTo(CasterDps));
        duty.Restart(311, [pin], result => Assert.That(result.Succeeded, Is.True, result.Message));
        Assert.That(Pull().Targets!.One("p1.shield"), Is.EqualTo(MeleeDpsB));
        duty.Restart(311, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Assert.That(Pull().Targets, Is.Null);
    }

    [Test]
    public void DragonKingBaitAndLeftTowerFollowPinnedSeatsOnTheLiveTriangle()
    {
        var duty = new DragonsongRun([new DragonsongP7Scenario()]);
        duty.ConfigureTargets(Pins());
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongRun), 0, 2026, new()
        {
            CreateScenario = () => duty, StopAt = 32f,
            Probe = p =>
            {
                if (p.Crossed(18.95f))
                {
                    Assert.That(p.Member(CasterDps)!.Position.Length(), Is.LessThan(.4f));
                    checks++;
                }
                if (!p.Crossed(30.1f) && !p.Crossed(31.6f)) return;
                var boss = p.World.Children.OfType<SimEnemy>().Single(b => b.BNpcBaseId == DragonsongConstants.BNpcBaseId.DragonKingThordan);
                var left = boss.Placement().MoveForward(4).MoveRight(-6.93f).Position;
                Assert.That(Vector3.Distance(left, p.Member(CasterDps)!.Position), Is.LessThan(4));
                Assert.That(p.World.Party.ActiveMembers().Count(m => Vector3.Distance(left, m.Position) < 4), Is.EqualTo(3));
                var formation = p.World.Party.ActiveMembers().Select(m => m.Position).ToArray();
                Assert.That(formation.Distinct().Count(), Is.EqualTo(8));
                checks++;
            },
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
    }
}
