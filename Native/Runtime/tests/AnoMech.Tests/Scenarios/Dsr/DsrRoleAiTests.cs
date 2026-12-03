using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Game;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrRoleAiTests
{
    [Test]
    public void NpcInterruptReleasesAnActualActionAndEachTankMustWaitForCooldown()
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(_ => { }); Frame(); duty.Start("P1Knights", 7, _ => { }); Frame();
        var e = ((DsrScenario)game.ActiveScenario!).Encounter;
        var knight = game.World.Children.OfType<AnoMech.Core.SimObjects.SimEnemy>().Single(a => a.BNpcBaseId == 0x3139);
        for (var slot = 0; slot < 2; slot++) game.World.Party.Get(slot)!.SetPosition(knight.Position);
        void Cast() => e.Casts.Add(new Rules.CastState { ActorKey = "SerAdelphel", ActionId = 25296,
            StartedAt = e.Time, EndsAt = e.Time + 4, Interruptible = true });
        var actions = new DsrNpcActions();
        Cast(); Assert.That(actions.TryInterrupt(e, game.World), Is.True);
        Assert.That(e.CurrentCast("SerAdelphel"), Is.Null);
        Cast(); Assert.That(actions.TryInterrupt(e, game.World), Is.True);
        Cast(); Assert.That(actions.TryInterrupt(e, game.World), Is.False);
        e.Casts.Clear();
        for (var frame = 0; frame < 30; frame++) Frame();
        Assert.That(fake.BattleCharas.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "7538"), Is.EqualTo(2));
        game.Leave(); Frame();
    }

    [TestCase(0, false)] [TestCase(3, true)]
    public void RescueBotLimitBreakRequiresAndConsumesTheActualGauge(int bars, bool expected)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { EnableTankMitigation = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame() => fake.Frame(1f / 60f, game.Tick);
        duty.Enter(_ => { }); Frame(); duty.Start("P4Rescue", 7, _ => { }); Frame();
        fake.UserActions.Enable(); game.World.Party.LimitBreak.Set(bars);
        var encounter = ((DsrScenario)game.ActiveScenario!).Encounter;
        for (var second = 0; second < 26; second++) encounter.Advance(1);
        var ai = new DsrMechanicAi(); ai.Update(encounter, game.World); ai.Update(encounter, game.World);
        Assert.That(encounter.LimitBreakUsed, Is.EqualTo(expected));
        Assert.That(game.World.Party.LimitBreak.FilledBars, Is.Zero);
        Assert.That(fake.BattleCharas.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] is "199" or "4240" or "4241" or "17105"), Is.EqualTo(expected ? 1 : 0));
        game.Leave(); Frame();
    }

    private static void Move(Rules.DsrEncounter e, float duration)
    {
        for (var t = 0f; t < duration; t += .15f)
        {
            var goals = DsrMechanicAi.Plan(e);
            var roles = DsrRoleGoals.Plan(e);
            for (var slot = 0; slot < 8; slot++)
            {
                var p = e.Party[slot]; var offset = goals[slot] - p.Position;
                p.Position += offset.Normalized * Math.Min(offset.Length, .9f);
                if (roles.Goals.TryGetValue(slot, out var role) && role.Facing is { } facing) p.Facing = facing;
            }
            e.Advance(.15f);
        }
    }

    [Test]
    public void DoomedNpcWalksIntoCleanseRatherThanAvoidingIt()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P5Thordan); e.SetPaused(false);
        e.Party[4].Doom = true; e.Party[4].Position = new(0, 0);
        e.Hazards.Add(new Rules.Hazard { Label = "净化池", Shape = Rules.Shape.Circle, Origin = new(10, 0), Radius = 4, Resolve = 10 });
        Move(e, 3);
        Assert.That(e.Party[4].Doom, Is.False);
        Assert.That(e.Failures.Any(f => f.Reason.Contains("净化池")), Is.False);
    }

    [Test]
    public void ChainsWalkApartBeyondTheirResolutionDistance()
    {
        var e = new Rules.DsrEncounter(7); e.SetPaused(false);
        for (var slot = 0; slot < 8; slot++) { e.Party[slot].Pair = slot ^ 1; e.Party[slot].Position = new(0, 0); }
        Move(e, 5);
        for (var slot = 0; slot < 8; slot += 2)
            Assert.That(Rules.Vec2.Distance(e.Party[slot].Position, e.Party[slot + 1].Position), Is.GreaterThan(32));
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void MortalVowIsReceivedByExactlyOneEligibleTankAtExpiration(int seed)
    {
        var e = new Rules.DsrEncounter(seed); e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false);
        for (var t = 0; t < 70; t++) e.Advance(1);
        Assert.That(e.MortalVowHolder, Is.GreaterThanOrEqualTo(4));
        Move(e, 7.2f);
        Assert.That(e.MortalVowPasses, Is.EqualTo(1));
        Assert.That(e.MortalVowHolder, Is.Zero);
        Assert.That(e.Failures.Any(f => f.Reason.Contains("需唯一")), Is.False);
    }

    [Test]
    public void FinalTowersUseThreeThreeTwoWithOnlyTanksInTankTower()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P7DragonKing); e.SetPaused(false);
        var towers = new[]
        {
            new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(-10, 0), Radius = 4, RequiredCount = 3, MaxCount = 3, AllowedMask = 252, Resolve = 5 },
            new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(10, 0), Radius = 4, RequiredCount = 3, MaxCount = 3, AllowedMask = 252, Resolve = 5 },
            new Rules.Hazard { Shape = Rules.Shape.Tower, Origin = new(0, 10), Radius = 4, RequiredCount = 2, MaxCount = 2, AllowedMask = 3, TankOnly = true, Resolve = 5 }
        };
        e.Hazards.AddRange(towers); Move(e, 4.8f);
        Assert.That(towers.Select(tower => e.Party.Count(p => tower.Contains(p.Position))), Is.EqualTo(new[] { 3, 3, 2 }));
        Assert.That(e.Party.Where(p => towers[2].Contains(p.Position)).Select(p => p.Slot), Is.EquivalentTo(new[] { 0, 1 }));
    }

    [Test]
    public void FirstDiveWaveExistsAndFirstTowersAreReservedForThirdOrder()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P3Nidhogg); e.SetPaused(false);
        for (var t = 0; t < 38; t++) e.Advance(1);
        Assert.That(e.Cues.Count(cue => cue.Label == "第1跳"), Is.EqualTo(3));
        e.Advance(3);
        var towers = e.Hazards.Where(h => h.ActionId == 26385).ToArray();
        Assert.That(towers, Has.Length.EqualTo(3));
        foreach (var tower in towers)
            Assert.That(e.Party.Where(p => (tower.AllowedMask & (1 << p.Slot)) != 0).All(p => p.JumpOrder == 3), Is.True);
    }

    [Test]
    public void ElementRestrictionAndPlayerControlAreRespected()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P6Dragons);
        e.Party[4].Element = "Boiling"; e.Party[4].Position = new(-10, 0);
        Assert.That(DsrMechanicAi.Plan(e)[4].X, Is.GreaterThanOrEqualTo(0));
        Assert.That(DsrMechanicAi.Plan(e, 4)[4].X, Is.EqualTo(-10));
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void FirstDiveAndItsTowersResolveAfterWalkingTheirAssignments(int seed)
    {
        var e = new Rules.DsrEncounter(seed); e.SelectPhase(Rules.Phase.P3Nidhogg); e.SetPaused(false);
        for (var t = 0; t < 22; t++) e.Advance(1);
        Move(e, 22.2f);
        var failures = e.Failures.Where(f => f.Reason.Contains("龙眼跳跃 1") || f.Reason.Contains("第1轮龙塔") || f.Reason.Contains("暴君之眼分摊")).ToArray();
        Assert.That(failures, Is.Empty, string.Join("; ", failures.Select(f => f.Reason)));
        Assert.That(e.Cues.Count(cue => cue.Label == "第1跳"), Is.EqualTo(3));
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void AllThreeDiveOrdersWalkTheirJumpAssignments(int seed)
    {
        var e = new Rules.DsrEncounter(seed); e.SelectPhase(Rules.Phase.P3Nidhogg); e.SetPaused(false);
        for (var t = 0; t < 22; t++) e.Advance(1);
        Move(e, 44);
        var failures = e.Failures.Where(f => f.Reason.Contains("龙眼跳跃") || f.Reason.Contains("暴君之眼分摊") || f.Reason.Contains("轮龙塔")).ToArray();
        Assert.That(failures, Is.Empty, string.Join("; ", failures.Select(f => f.Reason)));
        Assert.That(e.Cues.Count(cue => cue.Label == "第2跳"), Is.EqualTo(2));
        Assert.That(e.Cues.Count(cue => cue.Label == "第3跳"), Is.EqualTo(3));
    }

    [Test]
    public void ConsecutiveGigaflaresWalkOutsideEachTrainingDistanceThreshold()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P7DragonKing); e.SetPaused(false);
        for (var t = 0; t < 104; t++) e.Advance(1);
        Move(e, 16);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("十亿核爆")), Is.Empty);
        Assert.That(e.Cues.Count(cue => cue.ActionId is 28058 or 28114 or 28115 && cue.Kind == "Resolve"), Is.EqualTo(3));
    }

    [Test]
    public void StationaryPartyStillFailsGigaflareDistance()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P7DragonKing); e.SetPaused(false);
        foreach (var p in e.Party) p.Position = new(0, 0);
        for (var t = 0; t < 120; t++) e.Advance(1);
        Assert.That(e.Failures.Any(f => f.Reason.Contains("十亿核爆")), Is.True);
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void ContinuousExaflaresWalkClearOfStartsAndFollowingExplosions(int seed)
    {
        var e = new Rules.DsrEncounter(seed); e.SelectPhase(Rules.Phase.P7DragonKing); e.SetPaused(false);
        for (var t = 0; t < 57; t++) e.Advance(1);
        Move(e, 22);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("百京核爆")), Is.Empty);
        Assert.That(e.Cues.Count(c => c.Kind == "Resolve" && c.ActionId == 28061), Is.GreaterThanOrEqualTo(15));
    }

    [Test]
    public void StationaryPartyFailsTheFollowingExaflareWaves()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P7DragonKing); e.SetPaused(false);
        foreach (var p in e.Party) p.Position = new(0, 0);
        for (var t = 0; t < 79; t++) e.Advance(1);
        Assert.That(e.Failures.Any(f => f.Reason.Contains("百京核爆·行进")), Is.True);
    }

    [TestCase(1)] [TestCase(7)] [TestCase(19)]
    public void MeteorPreyWalkFarEnoughBetweenDrops(int seed)
    {
        var e = new Rules.DsrEncounter(seed); e.SelectPhase(Rules.Phase.P2Thordan); e.SetPaused(false);
        for (var t = 0; t < 133; t++) e.Advance(1);
        Move(e, 10);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("陨石落点间距")), Is.Empty);
        Assert.That(e.Cues.Count(cue => cue.ActionId == 25577 && cue.Kind == "Resolve"), Is.EqualTo(16));
    }

    [Test]
    public void DualDragonStacksSeparateIntoTwoBalancedRoleGroups()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false);
        e.Hazards.Add(new Rules.Hazard { ActionId = 27972, Shape = Rules.Shape.Stack, Radius = 4, RequiredCount = 4,
            MaxCount = 4, FollowTarget = true, TargetSlot = 2, Resolve = 5, Origin = e.Party[2].Position });
        e.Hazards.Add(new Rules.Hazard { ActionId = 27970, Shape = Rules.Shape.Stack, Radius = 4, RequiredCount = 4,
            MaxCount = 4, FollowTarget = true, TargetSlot = 3, Resolve = 5, Origin = e.Party[3].Position });
        Move(e, 4.8f);
        foreach (var target in new[] { 2, 3 })
        {
            var group = e.Party.Where(p => Rules.Vec2.Distance(p.Position, e.Party[target].Position) <= 4).Select(p => p.Slot).ToArray();
            Assert.That(group, Is.EquivalentTo(Enumerable.Range(0, 8).Where(slot => slot % 2 == target % 2)));
        }
    }

    [Test]
    public void RecentMirageBaiterWalksToAnEligibleColourSwap()
    {
        var e = new Rules.DsrEncounter(7); e.SelectPhase(Rules.Phase.P4Eyes); e.SetPaused(false);
        e.Party[0].EyeColor = "Red"; e.Party[0].Position = new(-10, 0); e.RecordMirageHit(0);
        e.Party[1].EyeColor = "Blue"; e.Party[1].Position = new(10, 0);
        Move(e, 2);
        Assert.That(e.Party[0].EyeColor, Is.EqualTo("Blue"));
        Assert.That(e.Party[1].EyeColor, Is.EqualTo("Red"));
    }
}
