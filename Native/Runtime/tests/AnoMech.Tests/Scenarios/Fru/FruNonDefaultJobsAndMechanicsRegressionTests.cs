using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using FFXIVClientStructs.FFXIV.Client.Game;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class FruNonDefaultJobsAndMechanicsRegressionTests
{
    private sealed record SwappedSeats : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint job)
        {
            var slots = FruRecordedParty.Create().Roster(job).ToArray();
            int index = Array.FindIndex(slots, slot => slot is PlayerSlot);
            slots[index] = slots[index ^ 1];
            slots[index ^ 1] = new PlayerSlot();
            return slots;
        }
    }

    [TestCase(30, PartyRole.MeleeDpsB, 2259u)]
    [TestCase(19, PartyRole.MainTank, 9u)]
    [TestCase(28, PartyRole.RegenHealer, 3585u)]
    [TestCase(35, PartyRole.PhysRangedDps, 25856u)]
    public void SwappedOpeningRetainsMechanicSeatsAndAllEightJobRotations(byte job, PartyRole role, uint opener)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(2026) with { Party = new SwappedSeats() });
            fake.Frame(.08f, game.Tick);
            var actions = new List<uint>();
            var results = new List<CombatResolutionResult>();
            FruPartyCombat.Of(game)!.ObserveSettlement = results.Add;
            DrivePlayer(game, FruPartyCombat.Of(game)!, (id, _) => actions.Add(id));
            for (int i = 0; i < 500 && scenario.CombatPhase == EdenPhase.Fatebreaker; i++) fake.Frame(.08f, game.Tick);
            Assert.That(game.World.Party.Player!.Role, Is.EqualTo(role));
            Assert.That(actions, Does.Contain(opener));
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
            foreach (var member in game.World.Party.AllMembers())
                Assert.That(results.Count(hit => hit.SourceEntityId == member.EntityId && hit.ActionId != 7 && hit.HealthAfter < hit.HealthBefore),
                    Is.GreaterThan(1), $"Job {member.Proxy!.ClassJob} must deal repeated non-auto damage.");
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    private static void DrivePlayer(Game game, FruPartyCombat driver, Action<uint, Vector3>? onPlayerAction = null)
    {
        ushort testSequence = 0;
        var limitBreak = new LimitBreakHandler();
        bool Submit(uint action, ulong target, float cast, Vector3? point)
        {
            var accepted = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, action, target, cast, ++testSequence, point);
            if (point is { } ground && Natives.PlayerInput is FakeLocalPlayerInput local)
                local.AcceptedGroundAction = (testSequence, action, ground);
            if (game.World.Party.Player is { } currentPlayer)
                onPlayerAction?.Invoke(action, currentPlayer.Position);
            if (LimitBreakHandler.IsLimitBreak(action))
            {
                var party = game.World.Party;
                if (party.Player is not { } player || !LimitBreakHandler.CanUse(party, player, action)) return false;
                if (cast > 0) limitBreak.OnCastStart(accepted.ActionType, action);
                void ReleaseLimitBreak()
                {
                    if (!ReferenceEquals(party.Player, player) || !LimitBreakHandler.CanUse(party, player, action)) return;
                    var released = accepted with { Step = PlayerActionStep.Resolved };
                    JobActions.ApplyEffects(player, action, target, game.World.Rng);
                    limitBreak.OnAction(released);
                }
                if (cast > 0) game.Events.AddUnowned(cast, ReleaseLimitBreak); else ReleaseLimitBreak();
                return true;
            }
            driver.AcceptPlayer(accepted);
            void FinishCast()
            {
                var resolved = accepted with { Step = PlayerActionStep.Resolved };
                driver.ReleasePlayer(resolved);
                ((FakeUserActions)Natives.UserActions).Act(resolved);
            }
            if (cast > 0) game.Events.AddUnowned(cast, FinishCast); else FinishCast();
            return true;
        }
        driver.RequestPlayerInput = (action, player, target, cast) => Submit(action, target.GameObjectId.Id, cast, null);
        driver.RequestPlayerField = (action, player, point, cast) => Submit(action, CombatPlannedNativeInput.GroundTarget, cast, point);
    }

    [TestCase((byte)23, 1079, .08f)]
    [TestCase((byte)23, 92008128, .08f)]
    [TestCase((byte)31, 1079, .04f)]
    [TestCase((byte)31, 92008128, .04f)]
    public void AlternatePhysRangedReplacingDancerClearsFatebreakerBeforeEnrageEvenAtLowFps(byte job, int seed, float frameSeconds)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        fake.BattleCharas.Player.Level = 100;
        var stats = CombatGear100.Find(job)!;
        fake.BattleCharas.Player.Health = stats.Hp / 2;
        fake.BattleCharas.Player.MaxHealth = stats.Hp - 15_000;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = new FruEncounterScenario();
            game.StartScenario(scenario.CreateRun(seed, job));
            fake.Frame(frameSeconds, game.Tick);
            Assert.That(fake.BattleCharas.Player.MaxHealth, Is.EqualTo(stats.Hp),
                "Non-full inn HP on entry must still sync to the encounter BiS MaxHealth.");
            DrivePlayer(game, FruPartyCombat.Of(game)!);
            int maxFrames = (int)Math.Ceiling(185f / frameSeconds);
            for (int i = 0; i < maxFrames && scenario.CombatPhase == EdenPhase.Fatebreaker; i++)
                fake.Frame(frameSeconds, game.Tick);
            Assert.That(scenario.CombatPhase, Is.EqualTo(EdenPhase.Usurper),
                $"Job {job} (seed={seed}, dt={frameSeconds:F2}s) failed to clear Fatebreaker before Burnished Glory enrage.\n" +
                string.Join("\n", log.Lines.Where(l => l.Contains("Kill:") || l.Contains("40128") || l.Contains("[FruMedicine]")).TakeLast(20)));
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void Level100SourceRecastMirrorProjectsMachinistAndBardTraitCooldownReductions()
    {
        using var engine = new EmbeddedJobEngine();
        var original = Enumerable.Range(0, 80)
            .Select(i => new RecastDetail { ActionId = (uint)(10000 + i), IsActive = false, Elapsed = 0, Total = 0 })
            .ToArray();

        engine.Dispatch(new { op = "create", id = "mch100", job = "MCH", level = 100 });
        Assert.That(engine.Dispatch(new { op = "press", id = "mch100", action = "HEATED_SPLIT_SHOT", sequence = "open" }).GetProperty("accepted").GetBoolean(), Is.True);
        engine.Dispatch(new { op = "advance", id = "mch100", seconds = 0.9 });
        Assert.That(engine.Dispatch(new { op = "press", id = "mch100", action = "BARREL_STABILIZER", sequence = "bs" }).GetProperty("accepted").GetBoolean(), Is.True);
        engine.Dispatch(new { op = "advance", id = "mch100", seconds = 0.9 });
        Assert.That(engine.Dispatch(new { op = "press", id = "mch100", action = "DOUBLE_CHECK", sequence = "dc1" }).GetProperty("accepted").GetBoolean(), Is.True);
        engine.Dispatch(new { op = "advance", id = "mch100", seconds = 0.9 });
        var mchAfterCheck = engine.Dispatch(new { op = "press", id = "mch100", action = "DOUBLE_CHECK", sequence = "dc2" }).GetProperty("state");
        var mchActions = new[]
        {
            new CombatJobModelAction("DOUBLE_CHECK", 36979, true, 0, 30, 0, default, Kind: "ability", CooldownKey: "cd_DOUBLE_CHECK", UnlockLevel: 92),
            new CombatJobModelAction("CHECKMATE", 36980, true, 0, 30, 0, default, Kind: "ability", CooldownKey: "cd_CHECKMATE", UnlockLevel: 92),
            new CombatJobModelAction("BLAZING_SHOT", 36978, true, 0, 1.5f, 0, default, CooldownKey: "cd_GCD", UnlockLevel: 68),
        };
        var (mchBindings, _) = SourceRecastMirror.Bind(mchActions,
            id => id == 36979 ? new(11, -1, 3, 3) : id == 36980 ? new(12, -1, 3, 3) : new(57, -1, 1, 1),
            party100: true);
        var beforeBlazing = SourceRecastMirror.Project(31, mchAfterCheck, mchBindings, original, party100: true);
        Assert.That(beforeBlazing.After[11].IsActive, Is.True);
        float elapsedBefore = beforeBlazing.After[11].Elapsed;

        engine.Dispatch(new { op = "advance", id = "mch100", seconds = 0.8 });
        Assert.That(engine.Dispatch(new { op = "press", id = "mch100", action = "HYPERCHARGE", sequence = "hc" }).GetProperty("accepted").GetBoolean(), Is.True);
        engine.Dispatch(new { op = "advance", id = "mch100", seconds = 0.8 });
        Assert.That(engine.Dispatch(new { op = "press", id = "mch100", action = "BLAZING_SHOT", sequence = "bz1" }).GetProperty("accepted").GetBoolean(), Is.True);
        var afterBlazingState = engine.Dispatch(new { op = "advance", id = "mch100", seconds = 1.0 });
        var afterBlazing = SourceRecastMirror.Project(31, afterBlazingState, mchBindings, original, party100: true);
        Assert.That(afterBlazing.After[11].Elapsed - (elapsedBefore + 2.6f), Is.EqualTo(15f).Within(0.05f),
            "Blazing Shot's -15s refund on Double Check (Lv.92) must project into native RecastDetail at Lv.100.");
    }

    [Test]
    public void DragoonKeepsP1OneMinuteBurstAndPublishesOneSharedWeaponskillWithDancePartner()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        fake.Frame(.04f, game.Tick);
        var parties = NpcControlService.For(game);
        var seats = parties.PartySetup();
        var jobs = seats.Select(s => s.job).ToArray();
        jobs[(int)PartyRole.PhysRangedDps] = 38; // This fixture requires a Dancer even when the recommended party uses Machinist.
        int playerRole = Array.FindIndex(seats, s => s.player);
        var setup = new Moniqi.Control.Protocol.ControlCommand
        {
            dutyId = "fru", playerJob = 22, role = playerRole, partyJobs = jobs, dancePartnerSeat = -2
        };
        parties.SetPartySetup(setup);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079) with { Party = parties.CreateEncounterParty() });

        bool prepullDosed = false;
        for (int i = 0; i < 420; i++)
        {
            fake.Frame(.04f, game.Tick);
            if (FruPartyCombat.Of(game) is { } driver) driver.DragoonAiActive = true;
            if (!prepullDosed && FruPartyCombat.Of(game) is { PreparingCountdown: true } prep && prep.TryDragoonMedicine(game.World.Party.Player!))
                prepullDosed = true;
        }
        Assert.That(prepullDosed, Is.True, "Dragoon must be able to take its prepull Tincture during the final 1.6s of countdown.");

        var eden = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        var dancer = game.World.Party.Get(PartyRole.PhysRangedDps)!;
        for (int i = 0; i < 200 && scenario.DamageTargets.Count == 0; i++) fake.Frame(.04f, game.Tick);
        for (int i = 0; i < 250; i++) fake.Frame(.04f, game.Tick);
        Assert.That(player.FindStatus(1824, dancer.GameObjectId), Is.Not.Null, "Dancer partnered player Dragoon.");

        var boss = scenario.DamageTargets.First();
        player.SetPosition(boss.Position);
        var actions = new List<CombatJobConfirmedAction>();
        var model = eden.Model(player)!;
        model.ActionConfirmed += actions.Add;
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 101);
        eden.AcceptPlayer(input);
        Assert.That(eden.ReleasePlayer(input), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        for (int i = 0; i < 15; i++) fake.Frame(.1f, game.Tick);
        model.ActionConfirmed -= actions.Add;
        Assert.That(actions.Count(a => a.ActionId == 75 && a.Caster.EntityId == player.EntityId && a.CasterJob == 22 &&
            a.Kind == "weaponskill" && a.DirectDamage), Is.EqualTo(1));
        Assert.That(player.FindStatus(1824, dancer.GameObjectId), Is.Not.Null);

        // Advance to t ≈ 84.5s of Fatebreaker (right after Utopian Sky return) with GodMode so an idle player doesn't wipe to mechanics.
        game.GodMode = true;
        for (int step = 0; step < 1500 && game.Events.Elapsed < 15f + 84.5f; step++) fake.Frame(.1f, game.Tick);
        Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(15f + 84.5f));
        Assert.That(eden.PlayerBurstWindowOpen(85, 60, 20, .8), Is.True,
            "60s Lance Charge must fire in the t=84.5s post-Utopian-Sky window rather than holding 41s for the 2m burst.");
        Assert.That(eden.PlayerBurstWindowOpen(3555, 60, 20, .8), Is.True,
            "60s Geirskogul must fire in the t=84.5s post-Utopian-Sky window.");
    }

    [TestCase(1079)]
    [TestCase(2027)]
    public void AutomaticPlayerSummonerSurvivesUsurperSinboundHolyAndHoldsCrimsonCycloneDuringMirrorMirror(int seed)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 100;
        var smn = CombatGear100.Find(27)!;
        fake.BattleCharas.Player.Health = fake.BattleCharas.Player.MaxHealth = smn.Hp;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var scenario = FruEncounterScenario.FromStage(EdenPhase.Usurper);
            game.StartScenario(scenario.CreateRun(seed));
            fake.Frame(.04f, game.Tick);
            var cycloneDistances = new List<float>();
            bool usedRadiantAegis = false;
            DrivePlayer(game, FruPartyCombat.Of(game)!, (action, pos) =>
            {
                if (action == 25799) usedRadiantAegis = true;
                if (action == 25835 && scenario.DamageTargets.FirstOrDefault() is { } boss)
                    cycloneDistances.Add(Vector3.Distance(pos, boss.Position) - 0.5f - boss.HitboxRadius);
            });
            // Run through pull countdown (15s), Diamond Dust + Sinbound Holy (19s..62s), and Mirror, Mirror (83s..120s).
            for (int i = 0; i < 3450 && scenario.CombatPhase == EdenPhase.Usurper; i++)
                fake.Frame(.04f, game.Tick);

            var deaths = log.Lines.Where(l => l.Contains("Kill:")).ToArray();
            Assert.That(deaths, Is.Empty, $"Seed {seed} had unexpected Usurper deaths:\n{string.Join("\n", deaths)}");
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
            Assert.That(usedRadiantAegis, Is.True, "AI Summoner must weave Radiant Aegis (25799) for Sinbound Holy / unavoidable stacks.");
            Assert.That(cycloneDistances.All(d => d <= 3.2f), Is.True,
                $"Summoner must never dash across the arena with Crimson Cyclone (25835) from a ranged mechanic spot: {string.Join(", ", cycloneDistances)}");
        }
        finally { DebugBotControl.Enabled = saved; }
    }

    [Test]
    public void TargetedGapClosersAreBlockedForStationaryCastersAndRangedPositions()
    {
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(
            25835, meleeOrTank: false, new(-15.58f, 0, 12.15f), .5f, new(5.1f, 0, 4.3f), 3.5f,
            moveDestination: null, forcedOrMechanicOwned: false, departureAt: null, now: 100f, holdRangedPosition: true), Is.True,
            "Summoner Crimson Cyclone (25835) must be blocked while stationed at a ranged safe spot.");
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(
            7506, meleeOrTank: false, new(0, 0, 14f), .5f, Vector3.Zero, 3.5f,
            moveDestination: null, forcedOrMechanicOwned: false, departureAt: null, now: 100f, holdRangedPosition: true), Is.True,
            "Red Mage Corps-a-corps (7506) must be blocked while stationed at a ranged safe spot.");
        Assert.That(CombatNavigationActions.BlocksTargetedGapCloser(
            25777, meleeOrTank: true, new(0, 0, 12f), .5f, Vector3.Zero, 3.5f,
            moveDestination: null, forcedOrMechanicOwned: false, departureAt: null, now: 100f, holdRangedPosition: true), Is.True,
            "Ninja Forked Raiju (25777) must be recognized and blocked when stationed away from the boss.");
    }

    private sealed class RelativityPull(IScenario mechanic) : IScenario
    {
        public string Name => mechanic.Name;
        public IPhase Phase => FruZone.P3;
        public bool CanComplete => false;
        public IReadOnlyList<IScenarioAi> AiStrats => [];
        public void Run(SimWorld world, int? selectedAi) => mechanic.Run(world, 0);
    }

    [TestCase((byte)22, 92008128)]
    [TestCase((byte)22, 409453342)]
    [TestCase((byte)35, 409453342)]
    [TestCase((byte)38, 1205074526)]
    public void SteeredPlayerInUltimateRelativityBaitsSinboundMeltdownOutwardWithZeroDeaths(byte playerJob, int seed)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = playerJob;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), log);
        var saved = DebugBotControl.Enabled;
        try
        {
            DebugBotControl.Enabled = true;
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var block = new FruP3UltimateRelativityScenario();
            game.StartScenario(new(new RelativityPull(block), FruRecordedParty.Create(), null, 0, seed));
            fake.Frame(.04f, game.Tick);
            game.World.Party.Player!.PlanSteeredArrival = true;
            for (int i = 0; i < 1550; i++) fake.Frame(.04f, game.Tick);
            var deaths = log.Lines.Where(l => l.Contains("Kill:")).ToArray();
            Assert.That(deaths, Is.Empty, $"Job {playerJob} seed {seed} died in Ultimate Relativity:\n{string.Join("\n", deaths)}");
            Assert.That(game.World.Party.ActiveMembers().Count(), Is.EqualTo(8));
        }
        finally { DebugBotControl.Enabled = saved; }
    }
}
