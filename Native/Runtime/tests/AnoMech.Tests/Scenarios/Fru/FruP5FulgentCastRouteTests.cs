using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Tests;

public sealed class FruP5FulgentCastRouteTests
{
    private sealed class BladePull(FruP5FulgentBladeScenario blade) : IScenario
    {
        public string Name => blade.Name;
        public IPhase Phase => FruZone.P5;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        internal readonly List<ActionResolved> Snapshots = [];
        public void Run(SimWorld world, int? selectedAi) => blade.Run(world, 0);
        public void OnActionResolved(ActionResolved action) => Snapshots.Add(action);
    }

    private FakeGame fake = null!;
    private Game game = null!;
    private bool savedControl;

    [SetUp]
    public void SetUp()
    {
        savedControl = DebugBotControl.Enabled;
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 35;
        fake.BattleCharas.Player.Level = 100;
        Assert.That(CombatGear100.TryStats(35, out var stats), Is.True);
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = stats.Hp;
        game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        DebugBotControl.Enabled = true;
    }

    [TearDown]
    public void TearDown()
    {
        try { game.Dispose(); }
        finally { DebugBotControl.Enabled = savedControl; }
    }

    private void Until(float time)
    {
        var frames = (int)MathF.Ceiling((time - game.Events.Elapsed) / .04f) + 2;
        for (var i = 0; i < frames && game.Events.Elapsed < time; i++) fake.Frame(.04f, game.Tick);
        Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(time));
    }

    [Test]
    public void StandalonePlayerKeepsItsBladeRouteThroughClientCombatTicks()
    {
        const float frame = .06f;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = 53_183;
        using var combat = new AnoMech.Control.ClientCombatRuntime(game);
        fake.Frame(frame, game.Tick);
        // The headless client has no native zone guard to accept the pre-pull AI toggle.
        typeof(AnoMech.Control.ClientCombatRuntime).GetField("localPlayerAiEnabled",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(combat, true);
        Assert.That(combat.PlayerAiEnabled, Is.True);
        var duty = new FruControlDuty(game, developmentEntry: false);
        duty.Start(nameof(FruP5FulgentBladeScenario), 1079, result => Assert.That(result.Succeeded, Is.True));
        void Frame() => fake.Frame(frame, dt => { game.Tick(dt); combat.Tick(); });
        Frame();
        Assert.That(game.ActiveScenario, Is.TypeOf<FruP5FulgentBladeScenario>());
        Assert.That(FruPartyCombat.Of(game), Is.Null);
        var player = game.Player!;
        var start = player.Position;
        for (int i = 0; i < 390 && !game.Paused; i++) Frame();
        Assert.Multiple(() =>
        {
            Assert.That(game.Events.Elapsed, Is.GreaterThan(23f));
            Assert.That(Vector3.Distance(player.Position, start), Is.GreaterThan(5f));
            Assert.That(player.Health, Is.GreaterThan(0u));
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        });
    }

    [Test]
    public void EndingFulgentBladeReleasesPandorasPersistentTankFacing()
    {
        var blade = new FruP5FulgentBladeScenario();
        game.StartScenario(new(new BladePull(blade), FruRecordedParty.Create(), null, 0, 1079));
        Until(2f);
        var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.SpawnConfig.BNpcBaseId == BNpcBaseId.Pandora);
        var tank = game.World.Party.Get(PartyRole.MainTank)!;
        boss.CancelCast(CastCancelReason.Cancelled);
        tank.StopMoving();
        tank.SetPosition(new Vector3(0, 0, 10));
        boss.SetRotation(MathF.PI);
        Until(5f);
        Assert.That(MathF.Cos(boss.Rotation), Is.GreaterThan(.95f));
        blade.EndEncounterBlock();
        boss.SetRotation(MathF.PI);
        Until(7f);
        Assert.That(MathF.Cos(boss.Rotation), Is.LessThan(-.95f));
    }

    [TestCase(0, 0, false)] [TestCase(1, 2, true)]
    [TestCase(2, 1, false)] [TestCase(3, 3, true)] [TestCase(2, 1, true)]
    public void BoundedWaitsClearEveryStripAndLeaveTwoSeparateLightParties(int pocket, int rotation, bool mirror)
    {
        var blade = new FruP5FulgentBladeScenario();
        var settings = (FruP5FulgentBladeStateOverrides)blade.SettingsOverrides;
        settings.PositionIndex = pocket;
        settings.RotationIndex = rotation;
        settings.Mirrored = mirror;
        var pull = new BladePull(blade);
        game.StartScenario(new(pull, FruRecordedParty.Create(), null, 0, 1079));
        Until(18f);
        var party = game.World.Party.AllMembers().ToArray();
        var center = party.Select(m => m.Position).Aggregate(Vector3.Zero, (sum, position) => sum + position) / 8;
        string direction = MathF.Abs(center.X) > MathF.Abs(center.Z) ? (center.X > 0 ? "东" : "西") : (center.Z > 0 ? "南" : "北");
        int briefings = 0;
        game.World.Teaching.DrainBriefings((_, _, title, instruction) =>
        {
            Assert.That(title, Is.EqualTo("光尘之剑 · 连续直线"));
            Assert.That(instruction(PartyRole.MeleeDpsA), Does.Contain($"偏{direction}集合").And.Contain("向两边推进"));
            briefings++;
        });
        Assert.That(briefings, Is.EqualTo(1));
        var casters = party.OfType<SimPartyNpc>().Where(n => n.ClassJob is 24 or 28 or 39).ToArray();
        Assert.That(casters, Has.Length.EqualTo(3));
        foreach (var step in Enumerable.Range(0, 6))
        {
            var previous = FruP5FulgentBladeState.HitAt(0, step);
            Until(previous - .08f);
            Assert.That(casters.All(n => n.MoveDestination == null), Is.True, $"Still at the safe point for wave {step}");
            Until(previous + .081f);
            var now = game.Events.Elapsed;
            var origins = casters.Select(n => n.Position).ToArray();
            foreach (var npc in casters)
            {
                Assert.That(npc.MoveDestination, Is.Not.Null);
                Assert.That(npc.CastMoveSpeed, Is.EqualTo(AiManager.RunSpeed));
                var budget = npc.CastMoveBudget(now);
                Assert.That(budget, Is.GreaterThan(.5f));
                Assert.That(npc.TryPauseNavigationForCast(now, budget + 1f), Is.False);
                Assert.That(npc.TryPauseNavigationForCast(now, budget + .38f), Is.True);
            }
            Assert.That(party.Except(casters).All(m => m.CastMoveDeadline == null), Is.True);
            Until(now + .16f);
            Assert.That(casters.Select(n => n.Position), Is.EqualTo(origins));
        }
        Until(34.05f);
        game.World.Teaching.DrainBriefings((_, _, title, instruction) =>
        {
            Assert.That(title, Is.EqualTo("死亡轮回 · 四四分摊"));
            foreach (var role in Enum.GetValues<PartyRole>())
            {
                var at = game.World.Party.Get(role)!.Position;
                bool onLeft = center.X * at.Z - center.Z * at.X > 0;
                Assert.That(onLeft, Is.EqualTo((int)role % 2 == 0));
                Assert.That(instruction(role), Does.Contain("左右各点一人").And.Contain("面向场中").And.Contain(
                    onLeft ? "左组（MT、H1、D1、D3）" : "右组（ST、H2、D2、D4）"));
            }
            briefings++;
        });
        Assert.That(briefings, Is.EqualTo(2));
        Until(35.2f);
        var strips = pull.Snapshots.Where(s => s.Action.ActionId is ActionId.PathOfLightFirst or ActionId.PathOfDarknessFirst
            or ActionId.PathOfLightRest or ActionId.PathOfDarknessRest).ToArray();
        Assert.That(strips.Count(s => s.Action.ActionId is ActionId.PathOfLightFirst or ActionId.PathOfDarknessFirst), Is.EqualTo(12));
        Assert.That(strips.Any(s => s.Action.ActionId == ActionId.PathOfLightRest), Is.True);
        Assert.That(strips.Any(s => s.Action.ActionId == ActionId.PathOfDarknessRest), Is.True);
        Assert.That(strips.SelectMany(s => s.Hits), Is.Empty);
        var left = pull.Snapshots.Single(s => s.Action.ActionId == ActionId.AkhMornPandoraLeft).Hits;
        var right = pull.Snapshots.Single(s => s.Action.ActionId == ActionId.AkhMornPandoraRight).Hits;
        Assert.That(left, Has.Count.EqualTo(4));
        Assert.That(right, Has.Count.EqualTo(4));
        Assert.That(left.Concat(right), Is.EquivalentTo(party));
        Assert.That(party.Count(m => m.IsAlive()), Is.EqualTo(8));
    }

    [TestCase(true)] [TestCase(false)]
    public void SamuraiBladeRouteReservesOnlyTheTimeLeftAfterPlayerTravel(bool automated)
    {
        fake.BattleCharas.Player.ClassJob = 34;
        var blade = new FruP5FulgentBladeScenario();
        var pull = new BladePull(blade);
        game.StartScenario(new(pull, FruRecordedParty.Create(), null, 0, 1079));
        Until(.08f);
        var player = game.World.Party.Player!;
        player.PlanSteeredArrival = true;
        DebugBotControl.Enabled = automated;
        Until(FruP5FulgentBladeState.HitAt(0, 0) + .081f);
        if (!automated)
        {
            Assert.That(player.CastMoveDeadline, Is.Null);
            return;
        }
        var now = game.Events.Elapsed;
        Assert.That(player.CastMoveSpeed, Is.EqualTo(AiManager.SteeredRunSpeed));
        var budget = player.CastMoveBudget(now);
        Assert.That(budget, Is.Positive);
        Assert.That(player.TryPauseNavigationForCast(now, budget + 1), Is.False);
        Assert.That(player.TryPauseNavigationForCast(now, budget + .2f), Is.True);
        Until(35.2f);
        Assert.That(pull.Snapshots.Where(s => s.Action.ActionId is ActionId.PathOfLightFirst or ActionId.PathOfDarknessFirst or
            ActionId.PathOfLightRest or ActionId.PathOfDarknessRest).SelectMany(s => s.Hits), Does.Not.Contain(player));
        Assert.That(pull.Snapshots.Where(s => s.Action.ActionId is ActionId.AkhMornPandoraLeft or ActionId.AkhMornPandoraRight)
            .SelectMany(s => s.Hits).Count(h => h == player), Is.EqualTo(1));
    }

    [Test]
    public void SteeredDragoonClearsBothPolarizingEchoSequencesAndJoinsEachAkhMorn()
    {
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = FruDragoonPlayer.Gear.Hp;
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        game.StartScenario(scenario.CreateRun(1079));
        var combatStart = FruTestPull.FinishCountdown(fake, game, scenario);
        float CombatTime() => game.Events.Elapsed - combatStart;
        fake.Timeline.Clock = CombatTime;
        Until(combatStart + .08f);
        var player = game.World.Party.Player!;
        Assert.That(player.Role, Is.EqualTo(PartyRole.MeleeDpsB));
        Assert.That(player.PlanSteeredArrival, Is.True);
        var travelling = new List<float>();
        for (int i = 0; i < 4100 && CombatTime() < 246 && !game.Paused; i++)
            fake.Frame(.065f, dt =>
            {
                game.Tick(dt);
                if (AnoMech.Control.ClientCombatRuntime.PlayerMustTravel(player)) travelling.Add(CombatTime());
                // Reproduce the slower client walk during both sets of aimed lines and echoes.
                if (CombatTime() is (> 71 and < 96) or (> 184 and < 207) && fake.PlayerInput.SteerDirection is { } direction)
                    fake.PlayerInput.Steer(direction, Math.Min(fake.PlayerInput.SteerSpeed, AiManager.SteeredRunSpeed));
            });
        var packets = fake.Timeline.Rows.Where(r => r["kind"] == "ability").ToArray();
        var echoes = packets.Where(r => r["id"] is "40119" or "40120").ToArray();
        Assert.That(echoes, Has.Length.EqualTo(16), () => string.Join("\n", fake.Timeline.Rows.TakeLast(15).Select(r => string.Join(" ", r.Values))));
        Assert.That(echoes.Select(r => r["detail"]), Is.All.EqualTo("hits=0"));
        var aimedLines = packets.Where(r => r["id"] is "40317" or "40318").ToArray();
        Assert.That(aimedLines, Has.Length.EqualTo(16));
        // In the field Stardiver was pressed .705s after the last aimed line snapshot of the second sequence.
        float finalLine = float.Parse(aimedLines[^1]["t"], System.Globalization.CultureInfo.InvariantCulture);
        Assert.That(travelling.Any(t => Math.Abs(t - finalLine - .705f) < .04f), Is.True,
            "The jump admission must see the player already travelling at the observed Stardiver press");
        foreach (var wave in aimedLines.Chunk(2))
            Assert.That(wave.Count(r => r["detail"].Contains("Player")), Is.EqualTo(1), "DRG must share one aimed line in each wave");
        var circles = packets.Where(r => r["id"] is "40311" or "40312").ToArray();
        Assert.That(circles, Has.Length.EqualTo(6));
        foreach (var pair in circles.Chunk(2))
        {
            Assert.That(pair.All(r => r["detail"].StartsWith("hits=4 [")), Is.True);
            var recipients = pair.SelectMany(r => r["detail"][8..^1].Split(' ')).ToArray();
            Assert.That(recipients.Distinct().Count(), Is.EqualTo(8), "The two stacks must cover different light parties");
            Assert.That(recipients.Count(name => name == "Player"), Is.EqualTo(1));
        }
        Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
    }

    [Test]
    public void FreshPandoraEntrySpendsFourReapingsThenCommunioAndHealersHitDuringTheRolls()
    {
        var scenario = FruEncounterScenario.FromStage(EdenPhase.Pandora);
        game.StartScenario(scenario.CreateRun(1079));
        var combatStart = FruTestPull.FinishCountdown(fake, game, scenario);
        var boss = scenario.DamageTargets.Single();
        var driver = FruPartyCombat.Of(game)!;
        ushort sequence = 0;
        driver.RequestPlayerInput = (action, player, target, cast) =>
        {
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                FFXIVClientStructs.FFXIV.Client.Game.ActionType.Action, action, target.GameObjectId.Id, cast, ++sequence);
            driver.AcceptPlayer(input);
            void Finish() => driver.ReleasePlayer(input with { Step = PlayerActionStep.Resolved });
            if (cast > 0) game.Events.AddUnowned(cast, Finish); else Finish();
            return true;
        };
        List<(float At, CombatResolutionResult Hit)> damage = [];
        driver.ObserveSettlement = hit =>
        {
            if (hit.TargetEntityId == boss.EntityId && hit.AppliedDelta > 0 && hit.HealthBefore - hit.HealthAfter == hit.AppliedDelta)
                damage.Add((game.Events.Elapsed - combatStart, hit));
        };
        CombatJobModelBridge? reaper = null;
        driver.ObserveRecordedInput = (input, model, _) => { if (input.Seat == PartyRole.MeleeDpsB) reaper = model; };
        var funded = false;
        for (int i = 0; i < 34 * 25; i++)
        {
            fake.Frame(.04f, game.Tick);
            if (game.World.Party.Get(PartyRole.MeleeDpsB)!.Casting is { IsCasting: true, ActionId: 24398 } &&
                reaper?.Resource("ENSHROUDED") == 1 && reaper.Resource("LEMURE_SHROUD") == 1) funded = true;
        }
        Assert.That(funded, Is.True);
        Assert.That(reaper!.Resource("ENSHROUDED"), Is.Zero);
        Assert.That(reaper.Resource("LEMURE_SHROUD"), Is.Zero);
        var communio = damage.Single(h => h.Hit.ActionId == 24398);
        Assert.That(communio.Hit.SourceEntityId, Is.EqualTo(game.World.Party.Get(PartyRole.MeleeDpsB)!.EntityId));
        var reapings = damage.Where(h => h.Hit.ActionId is 24395 or 24396 && h.At < communio.At).ToArray();
        Assert.That(reapings, Has.Length.EqualTo(4));
        Assert.That(communio.At, Is.LessThan(34f));
        foreach (var (role, action) in new[] { (PartyRole.RegenHealer, 25859u), (PartyRole.ShieldHealer, 25865u) })
            Assert.That(damage.Any(h => h.At is > 23.5f and < 26.8f && h.Hit.ActionId == action &&
                h.Hit.SourceEntityId == game.World.Party.Get(role)!.EntityId), Is.True, $"{role} hit during the opening rolls");
        Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
    }
}
