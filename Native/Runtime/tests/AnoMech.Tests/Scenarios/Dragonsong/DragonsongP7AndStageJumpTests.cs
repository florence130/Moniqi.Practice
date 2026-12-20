using System.Collections;
using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina;
using Lumina.Data;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP7AndStageJumpTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    private static GameData? sharedInstalledData;

    private static FakeGame InstallWithDragonKing()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.PreloadedActors.Add(BNpcBaseId.DragonKingThordan);
        return fake;
    }

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var sqpack = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!string.IsNullOrWhiteSpace(sqpack) && Directory.Exists(sqpack))
            sharedInstalledData = new GameData(sqpack, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        sharedInstalledData?.Dispose();
        sharedInstalledData = null;
    }

    private static void InstallRequiredActionSheet()
    {
        if (sharedInstalledData == null)
            Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for the installed-CN action ranges and combat model integration tests.");
        DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(sharedInstalledData));
    }

    [Category("InstalledClientIntegration")]
    [TestCase(2026, 22u, false)]
    [TestCase(2026, 27u, true)]
    [TestCase(1079, 27u, true)]
    [TestCase(17709675, 27u, true)]
    public void P7AllThreeCyclesSurviveAkhMornsEdgeWithoutTankOrPartyDeaths(int seed, uint playerJob, bool realisticP6CarryOver)
    {
        var fake = InstallWithDragonKing();
        InstallRequiredActionSheet();
        fake.BattleCharas.Player.ClassJob = (byte)playerJob;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = playerJob == 27 ? 61688u : 68550u;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;

        var previousBotControl = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        try
        {
        using var game = new Game { GodMode = false };
        var trace = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), trace);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);

        using var runtime = new ClientCombatRuntime(game);
        typeof(ClientCombatRuntime).GetField("nextRunDirectHits", Private)!.SetValue(runtime, (game.World, true));

        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);

        var run = new DragonsongRunFrom(new DragonsongP7Scenario());
        game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, seed));
        fake.Frame(.05f, game.Tick);

        var fight = DragonsongFight.Of(game.World)!;
        Assert.That(fight.Phase, Is.EqualTo("P7"));

        var owned = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true,
            () => game.LastRun is { Ended: false, Paused: false })
        {
            ObserveRegisteredSummonerPet = true,
            JobSync = CombatJobSync.Level90Item605V1,
            DamageAdmissionPolicy = (src, tgt, act, cat) => DragonsongFight.QuoteOutgoingDamage(game.World, src, tgt, cat, act),
            EncounterTargetEffectPolicy = tgt => fight.EncounterTargetEffects(tgt)
        };
        game.World.PrepareEnemyDamageAbsorption = owned.PrepareEncounterShieldAbsorption;

        typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
        typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, owned);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        typeof(ClientCombatRuntime).GetMethod("ConfigureShieldFeedback", Private)!.Invoke(runtime, [owned]);
        typeof(ClientCombatRuntime).GetMethod("ConfigureIncomingFeedback", Private)!.Invoke(runtime, [owned]);
        typeof(ClientCombatRuntime).GetMethod("ConfigureResurrectionFeedback", Private)!.Invoke(runtime, [owned]);
        using var periodic = new CombatPeriodicResolutionService(owned, _ => { });
        typeof(ClientCombatRuntime).GetField("periodic", Private)!.SetValue(runtime, periodic);

        var partyCombat = new DragonsongPartyCombat(runtime, ordinaryDecisionBudget: 2);
        typeof(ClientCombatRuntime).GetField("dragonsongCombat", Private)!.SetValue(runtime, partyCombat);

        fight.SourceOwnsActions = true;
        fight.SourceOwnsP1Support = true;
        fight.SourceOwnsP6Healing = true;
        fight.BenchmarkPlayer = game.Player;

        var partyJobs = game.World.Party.AllMembers().Select(m => (uint)m.Proxy!.ClassJob).ToArray();
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            Assert.That(NpcCombatPresets.TryGet(bot.ClassJob, out var preset), Is.True);
            var composed = CombatConfiguredPartyAttributes.ComposeNpc(preset!, partyJobs);
            var fedHp = CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset!, composed);
            var botNative = fake.BattleCharas.Find(bot.EntityId)!;
            botNative.MaxHealth = botNative.Health = fedHp;
            botNative.MaxMana = botNative.Mana = 10000;
        }

        var modelFactory = typeof(ClientCombatRuntime).GetMethod("Model", Private)!;
        var models = new List<CombatJobModelBridge>();
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
        {
            Assert.That(NpcCombatPresets.TryGet(bot.ClassJob, out var preset), Is.True);
            var model = (CombatJobModelBridge?)modelFactory.Invoke(runtime, [bot, preset!]);
            Assert.That(model, Is.Not.Null);
            models.Add(model!);
        }

        Assert.That(owned.TryBind(game.Player!, out var playerToken), Is.True);
        Assert.That(NpcCombatPresets.TryGet(playerJob, out var playerPreset), Is.True);
        var playerModel = runtime.CreatePlayerModel(playerToken!, CombatJobCatalog.Find(playerJob)!, playerPreset!, playerPreset!.Profile, null, null, selectedDsr90: true);
        typeof(ClientCombatRuntime).GetField("playerModel", Private)!.SetValue(runtime, playerModel);
        typeof(ClientCombatRuntime).GetField("playerModelActor", Private)!.SetValue(runtime, game.Player);
        typeof(ClientCombatRuntime).GetField("playerModelJob", Private)!.SetValue(runtime, playerJob);
        runtime.RegisterPlayerActions(playerModel.Actions(), selectedDsr90: true);
        models.Add(playerModel);

        fight.InitializeFinalRaidPlan(game.World, models);

        var mainTank = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        var offTank = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
        var shieldHealer = (SimPartyNpc)game.World.Party.Get(PartyRole.ShieldHealer)!;
        var thordan = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);

        if (realisticP6CarryOver)
        {
            var liveModels = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime)
                .GetField("liveJobModels", Private)!.GetValue(runtime)!;
            var recharging = (Dictionary<(SimCharacter, uint), List<float>>)typeof(DragonsongFight)
                .GetField("recharging", Private)!.GetValue(fight)!;

            // P6 Cauterize happens ~75s before P7 0.0s: BOTH tanks used Invulnerability there
            // (Paladin 420s -> ~345s remaining; Warrior 240s -> ~165s remaining, NOT ready for Akh Morn 2 at ~110s, ready for Akh Morn 3 at ~190s).
            var pldModel = liveModels[offTank];
            Assert.That(owned.TryBind(offTank, out var pldToken), Is.True);
            Assert.That(pldModel.Press("HALLOWED_GROUND", "carry-p6-pld-invuln", [pldToken!], true, true) && pldModel.CompleteInput("carry-p6-pld-invuln"), Is.True);
            for (var i = 0; i < 3; i++) pldModel.Advance(25, false);
            offTank.RemoveStatus(82);
            recharging[(offTank, 30u)] = [345f];

            var warModel = liveModels[mainTank];
            Assert.That(owned.TryBind(mainTank, out var warToken), Is.True);
            Assert.That(warModel.Press("HOLMGANG", "carry-p6-war-invuln", [warToken!], true, true) && warModel.CompleteInput("carry-p6-war-invuln"), Is.True);
            for (var i = 0; i < 3; i++) warModel.Advance(25, false);
            mainTank.RemoveStatus(409);
            recharging[(mainTank, 43u)] = [165f];

            Assert.That(fight.RechargingAt(offTank, DragonsongFight.Move.Invulnerability, 200f), Is.True);
            Assert.That(fight.RechargingAt(mainTank, DragonsongFight.Move.Invulnerability, 120f), Is.True);
            Assert.That(fight.RechargingAt(mainTank, DragonsongFight.Move.Invulnerability, 188f), Is.False);

            // Scholar entered P7 from P6 Alternative End with 0 Aetherflow stacks and ~1.8s left on Aetherflow cooldown.
            var schModel = liveModels[shieldHealer];
            Assert.That(owned.TryBind(shieldHealer, out var schToken), Is.True);
            Assert.That(owned.TryBind(thordan, out var thordanToken), Is.True);
            Assert.That(schModel.Press("RUIN_II", "carry-p6-sch-pull", [thordanToken!], false, true) && schModel.CompleteInput("carry-p6-sch-pull"), Is.True);
            schModel.Advance(2.6, false);
            Assert.That(schModel.Press("AETHERFLOW", "carry-p6-sch-af", [schToken!], true, true) && schModel.CompleteInput("carry-p6-sch-af"), Is.True);
            schModel.Advance(1.0, false);
            for (var s = 0; s < 3; s++)
            {
                Assert.That(schModel.Press("ENERGY_DRAIN", $"carry-p6-sch-ed{s}", [thordanToken!], false, true) && schModel.CompleteInput($"carry-p6-sch-ed{s}"), Is.True);
                schModel.Advance(1.0, false);
            }
            schModel.Advance(27.0, false);
            schModel.Advance(27.2, false);
            Assert.That(schModel.Resource("AETHERFLOW"), Is.Zero);
            Assert.That(DragonsongFight.SecondsToSourceCooldown(schModel, "cd_AETHERFLOW"), Is.InRange(1.0, 3.0));
        }

        var mtLife = mainTank.LifeRevision;
        var otLife = offTank.LifeRevision;
        var tickModels = typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!;

        var deaths = new List<string>();
        var fails = new List<string>();
        var seenDead = new HashSet<SimCharacter>();
        var swaps = new List<(float At, PartyRole Role)>();
        var tankHits = new List<string>();
        var previousHp = new[] { mainTank.Health, offTank.Health };
        var tanks = new[] { mainTank, offTank };
        var healerModels = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime)
            .GetField("liveJobModels", Private)!.GetValue(runtime)!;
        var regenHealer = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        var meteorResources = new List<string>();
        string TankTrace()
        {
            var actions = runtime.RotationTrace.Where(e => e.Job is 19 or 21 && (e.ActionId == 7533 ||
                e.At is >= 16 and <= 38 or >= 103 and <= 119 or >= 184 and <= 200)).Select(e => $"{e.At:F2} {e.Job} {e.Key}");
            return $"Swaps {string.Join(", ", swaps)}. Tank plan {string.Join(", ", actions)}. " +
                $"Tanks {string.Join(", ", tankHits)}. Meteors {string.Join(", ", meteorResources)}. " +
                string.Join(" ", trace.Warnings.Where(s => s.Contains("Missed")));
        }
        game.World.Failed += (reason, freeze) => fails.Add($"{game.World.Events.Elapsed:F2}s freeze={freeze}: {reason}");

        // Run past all three Exaflare / Trinity / Akh Morn's Edge (5, 6, 7 hits) / Gigaflare cycles up to 201s (before Morn Afah sacrifices at ~210.7s).
        while (game.Events.Elapsed < 201f && !game.Paused)
        {
            fake.Frame(.05f, dt =>
            {
                game.Tick(dt);
                foreach (var member in game.World.Party.AllMembers())
                    if (member.Dead && seenDead.Add(member))
                        deaths.Add($"{(member as ISimPartyMember)?.Role} job={member.Proxy?.ClassJob} at={game.World.Events.Elapsed:F2}s");
                if (game.Paused) return;
                var now = (double)game.World.Events.Elapsed;
                tickModels.Invoke(runtime, [now]);
                periodic.Tick(now);
                partyCombat.Update(game.World, ordinaryDecisions: true);
                if (fight.Holder(thordan) is ISimPartyMember holder && (swaps.Count == 0 || swaps[^1].Role != holder.Role))
                    swaps.Add(((float)now, holder.Role));
                for (var i = 0; i < tanks.Length; i++)
                {
                    var tank = tanks[i];
                    if (previousHp[i] != tank.Health && now is >= 30 and <= 38 or >= 106 and <= 119 or >= 189 and <= 201)
                        tankHits.Add($"{now:F2} {tank.Role} {previousHp[i]}->{tank.Health} [{string.Join('/', tank.ActiveStatusSnapshot.Select(s => s.StatusId))}]");
                    previousHp[i] = tank.Health;
                }
                if (now is >= 134 and <= 148 && meteorResources.Count <= (int)now - 134)
                    meteorResources.Add($"{now:F2} SCH mp={healerModels[shieldHealer].Resource("MANA")} flow={healerModels[shieldHealer].Resource("AETHERFLOW")} " +
                        $"WHM mp={healerModels[regenHealer].Resource("MANA")} lilies={healerModels[regenHealer].Resource("LILLIES")}");
            });
        }

        Assert.That(game.Paused, Is.False, () =>
        {
            var issuesField = typeof(ScenarioSession).GetField("issues", Private)!;
            var issues = ((System.Collections.IEnumerable)issuesField.GetValue(game.LastRun)!).Cast<object>()
                .Select(i => $"{i.GetType().GetProperty("Time")?.GetValue(i):F2}s:{i.GetType().GetProperty("Description")?.GetValue(i)}");
            var heals = runtime.RotationTrace.Where(e => e.Job is 24 or 28).Select(e => $"{e.At:F1}s:{e.Job}:{e.Key}({e.ActionId})");
            var vitals = game.World.Party.AllMembers().Select(m => $"{(m as ISimPartyMember)?.Role}:{m.Health}/{m.MaxHealth}(dead={m.Dead})");
            return $"P7 wiped early at {game.Events.Elapsed:F2}s; deaths=[{string.Join("; ", deaths)}]; issues=[{string.Join("; ", issues)}]; vitals=[{string.Join(", ", vitals)}]; {TankTrace()} heals=[{string.Join(", ", heals)}]";
        });
        Assert.That(deaths, Is.Empty, () => $"Deaths before 201s: [{string.Join("; ", deaths)}] {TankTrace()}");
        Assert.That(models.Where(m => m.Faulted).Select(m => m.Failure), Is.Empty);
        Assert.That(swaps.Select(x => x.Role), Is.EqualTo(Enumerable.Range(0, 8)
            .Select(i => i % 2 == 0 ? PartyRole.MainTank : PartyRole.OffTank)), TankTrace);
        Assert.That(runtime.RotationTrace.Count(e => e.Phase == "P7" && e.ActionId == 7533),
            Is.EqualTo(7), TankTrace);
        Assert.That(runtime.RotationTrace.Where(e => e.Actor == offTank.EntityId && e.Key == "SENTINEL")
            .Select(e => e.At).FirstOrDefault(), Is.InRange(104d, 111d),
            () => $"An active first-cycle Rampart must leave Sentinel for the second train. {TankTrace()}");
        Assert.That(fight.Progression?.Failed, Is.Not.True);
        Assert.That(game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True, "All 8 party members must survive all three P7 cycles.");
        Assert.That(mainTank.LifeRevision, Is.EqualTo(mtLife), "Main tank must never die in Akh Morn's Edge.");
        Assert.That(offTank.LifeRevision, Is.EqualTo(otLife), "Off tank must never die in Akh Morn's Edge.");
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.AkhMornsEdgeFail), Is.False,
            "No Akh Morn's Edge tower may be left empty.");

        var soilCount = runtime.RotationTrace.Count(e => e.Phase == "P7" && e.Actor == shieldHealer.EntityId && e.ActionId == 188);
        Assert.That(soilCount, Is.GreaterThanOrEqualTo(5),
            () => "Scholar must place five Sacred Soils for towers and Gigaflares. " +
                string.Join(", ", runtime.RotationTrace.Where(e => e.Actor == shieldHealer.EntityId && e.ActionId is 188 or 166 or 167 or 189 or 3583 or 7434 or 3587)
                    .Select(e => $"{e.At:F2} {e.Key}")) + " " + string.Join(" ", trace.Warnings.Where(s => s.Contains("HealerField"))));
        }
        finally
        {
            DebugBotControl.Enabled = previousBotControl;
        }
    }

    [Test, Category("InstalledClientIntegration")]
    public void P6ContinuousIntoP7SurvivesAllThreeAkhMornsEdgeCyclesWithoutDeaths()
        => ExerciseContinuousDragons(startAtDescent: false, continueToKing: true);

    [TestCase(17709675, null)]
    [TestCase(2026, PartyRole.MeleeDpsB)]
    [TestCase(1079, PartyRole.PhysRangedDps)]
    [TestCase(20261220, PartyRole.CasterDps)]
    [Category("InstalledClientIntegration")]
    public void P6DescentThroughScriptedTwinKillKeepsVowsCooldownsAndAllEightPlayersIntoTheLastP7Tower(int seed, PartyRole? first)
        => ExerciseContinuousDragons(startAtDescent: true, seed, first, continueToKing: true);

    [TestCase(17709675, null)]
    [TestCase(2026, PartyRole.MeleeDpsB)]
    [TestCase(1079, PartyRole.PhysRangedDps)]
    [TestCase(20261220, PartyRole.CasterDps)]
    [Category("InstalledClientIntegration")]
    public void P6FromDescentKeepsAllEightThroughBothBreathsWrothAndTheFourthVowPass(int seed, PartyRole? first)
        => ExerciseContinuousDragons(startAtDescent: true, seed, first);

    private static void ExerciseContinuousDragons(bool startAtDescent, int seed = 17709675, PartyRole? first = null,
        bool continueToKing = false)
    {
        var fake = InstallWithDragonKing();
        InstallRequiredActionSheet();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 61688;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;

        var previousBotControl = DebugBotControl.Enabled;
        DebugBotControl.Enabled = true;
        try
        {
            using var game = new Game { GodMode = false };
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            DalamudServices.Install(nameof(Plugin.Game), game);

            using var runtime = new ClientCombatRuntime(game);
            typeof(ClientCombatRuntime).GetField("nextRunDirectHits", Private)!.SetValue(runtime, (game.World, true));

            game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
            fake.Frame(.05f, game.Tick);

            var opening = new DragonsongP6WyrmsbreathScenario();
            if (first != null) ((DragonsongP6StateOverrides)opening.SettingsOverrides).VowFirst = first;
            var run = startAtDescent
                ? new DragonsongRun([opening, new DragonsongP6WrothFlamesScenario(), new DragonsongP6TouchdownScenario(), new DragonsongP7Scenario()])
                : new DragonsongRun([new DragonsongP6TouchdownScenario(), new DragonsongP7Scenario()]);
            game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, seed));
            fake.Frame(.05f, game.Tick);

            var fight = DragonsongFight.Of(game.World)!;
            Assert.That(fight.Phase, Is.EqualTo("P6"));

            var owned = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true,
                () => game.LastRun is { Ended: false, Paused: false })
            {
                ObserveRegisteredSummonerPet = true,
                JobSync = CombatJobSync.Level90Item605V1,
                DamageAdmissionPolicy = (src, tgt, act, cat) => DragonsongFight.QuoteOutgoingDamage(game.World, src, tgt, cat, act),
                EncounterTargetEffectPolicy = tgt => fight.EncounterTargetEffects(tgt)
            };
            game.World.PrepareEnemyDamageAbsorption = owned.PrepareEncounterShieldAbsorption;

            typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
            typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, owned);
            typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
            typeof(ClientCombatRuntime).GetMethod("ConfigureShieldFeedback", Private)!.Invoke(runtime, [owned]);
            typeof(ClientCombatRuntime).GetMethod("ConfigureIncomingFeedback", Private)!.Invoke(runtime, [owned]);
            typeof(ClientCombatRuntime).GetMethod("ConfigureResurrectionFeedback", Private)!.Invoke(runtime, [owned]);
            using var periodic = new CombatPeriodicResolutionService(owned, _ => { });
            typeof(ClientCombatRuntime).GetField("periodic", Private)!.SetValue(runtime, periodic);

            var partyCombat = new DragonsongPartyCombat(runtime, ordinaryDecisionBudget: 2);
            typeof(ClientCombatRuntime).GetField("dragonsongCombat", Private)!.SetValue(runtime, partyCombat);

            fight.SourceOwnsActions = true;
            fight.SourceOwnsP1Support = true;
            fight.SourceOwnsP6Healing = true;
            fight.BenchmarkPlayer = game.Player;

            var partyJobs = game.World.Party.AllMembers().Select(m => (uint)m.Proxy!.ClassJob).ToArray();
            foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            {
                Assert.That(NpcCombatPresets.TryGet(bot.ClassJob, out var preset), Is.True);
                var composed = CombatConfiguredPartyAttributes.ComposeNpc(preset!, partyJobs);
                var fedHp = CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset!, composed);
                var botNative = fake.BattleCharas.Find(bot.EntityId)!;
                botNative.MaxHealth = botNative.Health = fedHp;
                botNative.MaxMana = botNative.Mana = 10000;
            }

            var modelFactory = typeof(ClientCombatRuntime).GetMethod("Model", Private)!;
            var models = new List<CombatJobModelBridge>();
            foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            {
                Assert.That(NpcCombatPresets.TryGet(bot.ClassJob, out var preset), Is.True);
                models.Add((CombatJobModelBridge)modelFactory.Invoke(runtime, [bot, preset!])!);
            }

            Assert.That(owned.TryBind(game.Player!, out var playerToken), Is.True);
            Assert.That(NpcCombatPresets.TryGet(27, out var smnPreset), Is.True);
            var playerModel = runtime.CreatePlayerModel(playerToken!, CombatJobCatalog.Find(27)!, smnPreset!, smnPreset!.Profile, null, null, selectedDsr90: true);
            typeof(ClientCombatRuntime).GetField("playerModel", Private)!.SetValue(runtime, playerModel);
            typeof(ClientCombatRuntime).GetField("playerModelActor", Private)!.SetValue(runtime, game.Player);
            typeof(ClientCombatRuntime).GetField("playerModelJob", Private)!.SetValue(runtime, 27u);
            runtime.RegisterPlayerActions(playerModel.Actions(), selectedDsr90: true);
            models.Add(playerModel);

            fight.InitializeFinalRaidPlan(game.World, models);

            var tickModels = typeof(ClientCombatRuntime).GetMethod("TickModels", Private)!;
            var deaths = new List<string>();
            var seenDead = new HashSet<SimCharacter>();
            float? p7EnteredAt = null;
            var twinKillApplied = false;
            var recipients = new List<PartyRole>();
            var incoming = new List<string>();
            var tankHits = new Queue<string>();
            var firstTowerIntervention = false;
            var firstTowerAquaveil = false;
            var firstTowerWarriorVeil = false;
            var firstTowerOath = new List<string>();
            var thirdCycleRampart = new Dictionary<uint, (SimStatus Status, long Revision)>();
            var trinityBaits = new List<PartyRole>();
            float? beforeFirstImpact = null, afterFirstImpact = null;
            var snapshots = new Queue<string>();
            var balance = new List<string>();
            var nextSnapshot = 0f;
            float? firstDeath = null;
            game.World.EnemyDamageConfirmed += hits =>
            {
                foreach (var hit in hits)
                {
                    if (startAtDescent || fight.Phase == "P7" && ActionId.GigaflaresEdgeAoe.Contains(hit.ActionId))
                        incoming.Add($"{fight.LogTime(game.World):F2} {hit.ActionId} {(hit.Target.Actor as ISimPartyMember)?.Role} {hit.HealthBefore}->{hit.HealthAfter}");
                    if (fight.Phase == "P7" && hit.ActionId == ActionId.TrinityBoth && hit.Target.Actor is ISimPartyMember bait)
                        trinityBaits.Add(bait.Role);
                    if (fight.Phase != "P7" || hit.Target.Actor is not ISimPartyMember { Role: PartyRole.MainTank or PartyRole.OffTank } seat) continue;
                    if (seat.Role == PartyRole.MainTank && hit.ActionId == ActionId.AkhMornsEdgeTankTowerRest &&
                        fight.LogTime(game.World) < 38f && game.World.Party.Get(PartyRole.OffTank) is { } offTank &&
                        hit.Target.Actor.FindStatus(1174, offTank.GameObjectId) is { IsActive: true })
                        firstTowerIntervention = true;
                    if (hit.ActionId == ActionId.AkhMornsEdgeTankTowerRest &&
                        fight.LogTime(game.World) is > 37f and < 38f && game.World.Party.Get(PartyRole.RegenHealer) is { } healer &&
                        hit.Target.Actor.FindStatus(2708, healer.GameObjectId) is { IsActive: true })
                    {
                        if (seat.Role == PartyRole.OffTank) firstTowerAquaveil = true;
                        if (seat.Role == PartyRole.MainTank) firstTowerWarriorVeil = true;
                    }
                    if (seat.Role == PartyRole.OffTank && fight.LogTime(game.World) is { } at &&
                        (hit.ActionId == ActionId.TrinityLight && at is > 181 and < 183 ||
                         hit.ActionId == ActionId.AkhMornsEdgeTankTowerRest && at is > 198 and < 199) &&
                        hit.Target.Actor.FindStatus(1191, hit.Target.Actor.GameObjectId) is { IsActive: true } rampart)
                        thirdCycleRampart[hit.ActionId] = (rampart, rampart.Revision);
                    var active = string.Join(",", hit.Target.Actor.ActiveStatusSnapshot.Select(s => $"{s.StatusId}:{s.RemainingTime:F1}"));
                    tankHits.Enqueue($"{fight.LogTime(game.World):F2} {hit.ActionId} {seat.Role} {hit.HealthBefore}->{hit.HealthAfter} [{active}]");
                    if (tankHits.Count > 20) tankHits.Dequeue();
                }
            };

            while (!game.Paused && (p7EnteredAt == null || game.Events.Elapsed - p7EnteredAt.Value < 210f))
            {
                if (game.Events.Elapsed > 520f) break;
                if (!continueToKing && (fight.Phase != "P6" || fight.LogTime(game.World) >= 164f)) break;
                fake.Frame(.05f, dt =>
                {
                    game.Tick(dt);
                    if (startAtDescent && fight.Phase == "P6")
                    {
                        if (firstDeath == null && fight.LogTime(game.World) is { } clock && clock >= nextSnapshot)
                        {
                            nextSnapshot = clock + .24f;
                            var members = game.World.Party.AllMembers().ToArray();
                            if (clock is >= 33f and <= 107f &&
                                (balance.Count == 0 || clock % 2 < .25f || clock is >= 105f and < 106.1f))
                            {
                                var dragons = game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive &&
                                    e.BNpcBaseId is BNpcBaseId.NidhoggP6 or BNpcBaseId.HraesvelgrP6).ToArray();
                                if (dragons.Length == 2)
                                {
                                    double Pct(uint id) => dragons.Single(e => e.BNpcBaseId == id).Health * 100.0 /
                                        dragons.Single(e => e.BNpcBaseId == id).MaxHealth;
                                    balance.Add($"{clock:F2}:{Pct(BNpcBaseId.NidhoggP6) - Pct(BNpcBaseId.HraesvelgrP6):F2}");
                                }
                            }
                            var holder = members.FirstOrDefault(m => DragonsongP6Vows.VowOn(m) != null);
                            var nearby = holder == null ? "-" : string.Join("/", members.Where(m => m != holder &&
                                Vector3.Distance(holder.Position, m.Position) <= 5f).Select(m => (m as ISimPartyMember)?.Role));
                            var seats = members.Where(m => m == holder || m is ISimPartyMember { Role: PartyRole.MainTank or PartyRole.OffTank }
                                || clock is >= 121f and <= 128f && m is ISimPartyMember { Role: PartyRole.MeleeDpsA or PartyRole.MeleeDpsB });
                            snapshots.Enqueue($"{clock:F2} vow={DragonsongP6Vows.VowOn(holder ?? game.Player!)?.RemainingTime:F2} in={nearby} dark={opening.CurrentState.Vows.DarkEnraged} " +
                                string.Join(" ", seats.Select(m => $"{(m as ISimPartyMember)?.Role}@{m.Position.X:F1},{m.Position.Z:F1}={m.Health}+{m.ConfirmedShieldHp}")));
                            if (snapshots.Count > 38) snapshots.Dequeue();
                        }
                        foreach (var member in game.World.Party.AllMembers())
                            if (member is ISimPartyMember seat && DragonsongP6Vows.VowOn(member) != null &&
                                (recipients.Count == 0 || recipients[^1] != seat.Role))
                                recipients.Add(seat.Role);
                    }
                    if (fight.Phase == "P7" && p7EnteredAt == null)
                        p7EnteredAt = game.Events.Elapsed;
                    if (fight.Phase == "P7" && fight.LogTime(game.World) is { } kingClock)
                    {
                        if (kingClock is >= 29.9f and < 33.5f && game.World.Party.Get(PartyRole.OffTank) is { } paladin &&
                            models.FirstOrDefault(m => m.SourceActor.GameObjectId == paladin.GameObjectId.Id) is { } paladinModel)
                        {
                            var sheltron = paladin.FindStatus(2674, paladin.GameObjectId) != null;
                            var gauge = $"{paladinModel.Resource("OATH_GAUGE")}/{sheltron}";
                            if (firstTowerOath.Count == 0 || !firstTowerOath[^1].EndsWith(":" + gauge))
                                firstTowerOath.Add($"{kingClock:F2}:{gauge}");
                        }
                        var forecast = fight.TrinityTankImpactAt - game.World.Events.Elapsed + kingClock;
                        if (kingClock is >= 18.80f and < 18.90f) beforeFirstImpact = forecast;
                        if (kingClock is >= 19.80f and < 19.90f) afterFirstImpact = forecast;
                    }
                    // The fake host has no manual player rotation. Finish both dragons after
                    // Touchdown and keep the same world, statuses and job recasts for P7.
                    if (continueToKing && !twinKillApplied && fight.Phase == "P6" && fight.LogTime(game.World) >= 161f)
                    {
                        var dragons = game.World.Children.OfType<SimEnemy>()
                            .Where(e => e.IsActive && e.IsAlive() && e.BNpcBaseId is BNpcBaseId.NidhoggP6 or BNpcBaseId.HraesvelgrP6)
                            .ToArray();
                        if (dragons.Length > 0)
                        {
                            twinKillApplied = true;
                            foreach (var dragon in dragons)
                                dragon.ApplyDamage(dragon.Health, 7, source: game.Player);
                        }
                    }
                    foreach (var member in game.World.Party.AllMembers())
                        if (member.Dead && seenDead.Add(member))
                        {
                            firstDeath ??= game.World.Events.Elapsed;
                            deaths.Add($"{fight.Phase} {(member as ISimPartyMember)?.Role} job={member.Proxy?.ClassJob} at={game.World.Events.Elapsed:F2}s(log={fight.LogTime(game.World):F1}s)");
                        }
                    if (game.Paused) return;
                    var now = (double)game.World.Events.Elapsed;
                    tickModels.Invoke(runtime, [now]);
                    periodic.Tick(now);
                    partyCombat.Update(game.World, ordinaryDecisions: true);
                });
            }

            if (startAtDescent)
            {
                string Diagnostic() =>
                    $"phase={fight.Phase}, time={fight.LogTime(game.World):F2}, paused={game.Paused}, deaths=[{string.Join(", ", deaths)}], oath=[{string.Join(", ", firstTowerOath)}], " +
                    $"vows=[{string.Join(", ", recipients)}], recent damage=[{string.Join(" | ", incoming.TakeLast(24))}], " +
                    $"support=[{string.Join(", ", runtime.RotationTrace.Where(e => e.Job is 19 or 21 or 24 or 28 && e.At > (firstDeath ?? game.World.Events.Elapsed) - 32f).Select(e => $"{e.At - (p7EnteredAt ?? 0f):F1}:{e.Job}:{e.Key}"))}]\n" +
                    string.Join("\n", tankHits) + "\n" +
                    $"Nidhogg minus Hraesvelgr (pp)=[{string.Join(", ", balance)}]\n" + string.Join("\n", snapshots);
                Assert.That(deaths, Is.Empty, Diagnostic);
                Assert.That(game.Paused, Is.False, Diagnostic);
                if (!continueToKing) Assert.That(fight.LogTime(game.World), Is.GreaterThanOrEqualTo(164f), Diagnostic);
                Assert.That(recipients.First(), Is.EqualTo(first ?? PartyRole.MeleeDpsA), Diagnostic);
                Assert.That(recipients, Is.EqualTo(opening.CurrentState.VowChain), Diagnostic);
                Assert.That(opening.CurrentState.Vows.DarkEnraged || opening.CurrentState.Vows.LightEnraged, Is.False);
                Assert.That(models.Where(m => m.Faulted).Select(m => m.Failure), Is.Empty);
                if (!continueToKing) return;
                if (seed == 2026)
                {
                    Assert.That(firstTowerWarriorVeil, Is.True, Diagnostic);
                    Assert.That(firstTowerIntervention, Is.False, "The Paladin has only 75 Oath before Holy Sheltron on this run.");
                    Assert.That(thirdCycleRampart.Keys, Is.EquivalentTo(new[] { ActionId.TrinityLight, ActionId.AkhMornsEdgeTankTowerRest }), Diagnostic);
                    Assert.That(thirdCycleRampart.Values.Distinct().Count(), Is.EqualTo(1),
                        "The same Rampart must protect the second light sword and the seventh rear tower on the recorded low-HP run.");
                }
                if (seed == 17709675)
                {
                    Assert.That(firstTowerIntervention, Is.True, "Paladin must cover the Warrior during the repeated first-tower hits.");
                    Assert.That(firstTowerAquaveil, Is.True, "Aquaveil must protect the Paladin through the fifth hit.");
                    Assert.That(runtime.RotationTrace.Any(e => e.Phase == "P7" && e.Job == 19 && e.ActionId == 7382), Is.True);
                }
            }

            Assert.That(p7EnteredAt, Is.Not.Null, () =>
            {
                var issuesField = typeof(ScenarioSession).GetField("issues", Private)!;
                var issues = ((IEnumerable)issuesField.GetValue(game.LastRun)!).Cast<object>()
                    .Select(i => $"{i.GetType().GetProperty("Time")?.GetValue(i):F2}s:{i.GetType().GetProperty("Description")?.GetValue(i)}");
                var modelFailures = models.Where(m => m.Faulted).Select(m => m.Failure ?? "<no failure>");
                return $"Continuous run must transition from P6 through the interlude into P7. paused={game.Paused}; phase={fight.Phase}; elapsed={game.Events.Elapsed:F2}; issues=[{string.Join("; ", issues)}]; deaths=[{string.Join("; ", deaths)}]; faulted={models.Count(m => m.Faulted)}; modelFailures=[{string.Join(" | ", modelFailures)}]";
            });
            Assert.That(game.Paused, Is.False, () =>
            {
                var issuesField = typeof(ScenarioSession).GetField("issues", Private)!;
                var issues = ((IEnumerable)issuesField.GetValue(game.LastRun)!).Cast<object>()
                    .Select(i => $"{i.GetType().GetProperty("Time")?.GetValue(i):F2}s:{i.GetType().GetProperty("Description")?.GetValue(i)}");
                var p7Heals = runtime.RotationTrace.Where(e => e.Phase == "P7" && e.Job is 24 or 28).Select(e => $"{e.At - p7EnteredAt!.Value:F1}s:{e.Job}:{e.Key}({e.ActionId})");
                var p7TankActions = runtime.RotationTrace.Where(e => e.Phase == "P7" && e.Job is 19 or 21)
                    .Select(e => $"{e.At - p7EnteredAt!.Value:F1}s:{e.Job}:{e.Key}({e.ActionId})");
                var p7Vitals = game.World.Party.AllMembers().Select(m =>
                    $"{(m as ISimPartyMember)?.Role}:{m.Proxy?.ClassJob}:{m.Health}/{m.MaxHealth}:shield={m.ConfirmedShieldHp}:dead={m.Dead}:statuses={string.Join(",", m.ActiveStatusSnapshot.Select(s => $"{s.StatusId}:{s.RemainingTime:F1}"))}");
                return $"Continuous P6->P7 run wiped at {game.Events.Elapsed:F2}s (hasPlan90={fight.HasFinalRaidPlan90}, faulted={models.Count(m => m.Faulted)}); deaths=[{string.Join("; ", deaths)}]; issues=[{string.Join("; ", issues)}]; recent flares=[{string.Join(" | ", incoming.TakeLast(24))}]; p7Heals=[{string.Join(", ", p7Heals)}]; p7TankActions=[{string.Join(", ", p7TankActions)}]; p7Vitals=[{string.Join(" | ", p7Vitals)}]";
            });
            Assert.That(deaths, Is.Empty, () => $"Continuous P6->P7 deaths: [{string.Join("; ", deaths)}]");
            Assert.That(models.Where(m => m.Faulted).Select(m => m.Failure), Is.Empty);
            Assert.That(runtime.RotationTrace.Count(e => e.Phase == "P7" && e.ActionId == 7533), Is.EqualTo(7));
            Assert.That(game.Events.Elapsed - p7EnteredAt!.Value, Is.GreaterThanOrEqualTo(210f));
            Assert.That(beforeFirstImpact, Is.EqualTo(19.34f).Within(.1f), "The second sword must not overwrite the first forecast.");
            Assert.That(afterFirstImpact, Is.EqualTo(23.36f).Within(.1f), "Refresh the tank forecast once the first sword has landed.");
            PartyRole[] order = [PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps,
                PartyRole.CasterDps, PartyRole.RegenHealer, PartyRole.ShieldHealer];
            Assert.That(trinityBaits, Is.EqualTo(Enumerable.Range(0, 16).Select(i => order[i % order.Length])),
                "Each of the eight pairs must land on the planned proximity bait, including the last pair before enrage.");
            Assert.That(game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True);
        }
        finally
        {
            DebugBotControl.Enabled = previousBotControl;
        }
    }

    [Test, Category("InstalledClientIntegration")]
    public void AkhMornTankRecoveryUsesBenedictionAndPreservesReservedScholarSoilStack()
    {
        var fake = InstallWithDragonKing();
        InstallRequiredActionSheet();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 90;

        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);

        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(new DragonsongRunFrom(new DragonsongP7Scenario()), new LocalPartyProvider(), 0, 0, 2026));
        fake.Frame(.05f, game.Tick);

        var fight = DragonsongFight.Of(game.World)!;
        var owned = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true)
        {
            JobSync = CombatJobSync.Level90Item605V1,
            DamageAdmissionPolicy = (src, tgt, act, cat) => DragonsongFight.QuoteOutgoingDamage(game.World, src, tgt, cat, act),
            EncounterTargetEffectPolicy = tgt => fight.EncounterTargetEffects(tgt)
        };
        typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
        typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, owned);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);

        foreach (var member in game.World.Party.AllMembers())
        {
            member.StopMoving();
            member.SetPosition(Vector3.Zero);
            if (member is SimPartyNpc bot)
            {
                var native = fake.BattleCharas.Find(bot.EntityId)!;
                native.MaxMana = native.Mana = 10000;
            }
        }
        var pendingVitals = (HashSet<SimPartyNpc>)typeof(ClientCombatRuntime).GetField("pendingVitals", Private)!.GetValue(runtime)!;
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>()) pendingVitals.Add(bot);
        typeof(ClientCombatRuntime).GetMethod("InitializeNpcVitals", Private)!.Invoke(runtime, []);

        var modelFactory = typeof(ClientCombatRuntime).GetMethod("Model", Private)!;
        var models = game.World.Party.AllMembers().OfType<SimPartyNpc>()
            .Select(bot =>
            {
                NpcCombatPresets.TryGet(bot.ClassJob, out var preset);
                return (CombatJobModelBridge)modelFactory.Invoke(runtime, [bot, preset!])!;
            }).ToArray();

        fight.SourceOwnsActions = true;
        fight.InitializeFinalRaidPlan(game.World, models);
        fight.AkhMornTankWindow = (0f, 10f);
        DragonsongFight.ReserveSoil(game.World, 15f);

        var whm = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        var sch = (SimPartyNpc)game.World.Party.Get(PartyRole.ShieldHealer)!;
        var mt = (SimPartyNpc)game.World.Party.Get(PartyRole.MainTank)!;
        var mtNative = fake.BattleCharas.ActorAt(mt.Proxy!.Slot)!;

        // 1. WHM emergency Benediction (140) when tank effective HP drops below 45%.
        mtNative.Health = (uint)(mt.MaxHealth * .35);
        NpcCombatPresets.TryGet(whm.ClassJob, out var whmPreset);
        object?[] whmArgs = [whm, whmPreset!, null];
        Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, whmArgs)!, Is.True);
        var whmPlan = (DsrNpcSupportPlan)whmArgs[2]!;
        Assert.That(whmPlan.Target, Is.SameAs(mt));
        Assert.That(whmPlan.Cast.ActionId, Is.EqualTo(140u));

        // 2. SCH holds its final Aetherflow stack for Sacred Soil when tank is at 55% (> 30%, < 72%), using Adloquium (185) instead of Lustrate (189).
        var liveModels = (Dictionary<SimPartyNpc, CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels", Private)!.GetValue(runtime)!;
        var schModel = liveModels[sch];
        var thordan = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
        Assert.That(owned.TryBind(sch, out var schToken), Is.True);
        Assert.That(owned.TryBind(thordan, out var bossToken), Is.True);
        Assert.That(schModel.Press("RUIN_II", "sch-pull", [bossToken!], false, true) && schModel.CompleteInput("sch-pull"), Is.True);
        schModel.Advance(2.6);
        Assert.That(schModel.Press("AETHERFLOW", "sch-af", [schToken!], true, true) && schModel.CompleteInput("sch-af"), Is.True);
        schModel.Advance(1.0);
        Assert.That(schModel.Press("ENERGY_DRAIN", "sch-ed1", [bossToken!], false, true) && schModel.CompleteInput("sch-ed1"), Is.True);
        schModel.Advance(1.0);
        Assert.That(schModel.Press("ENERGY_DRAIN", "sch-ed2", [bossToken!], false, true) && schModel.CompleteInput("sch-ed2"), Is.True);
        schModel.Advance(1.0);
        Assert.That(schModel.Resource("AETHERFLOW"), Is.EqualTo(1));
        DragonsongFight.Clock(game.World, 33f);
        fight.AkhMornTankWindow = (0f, 40f);
        DragonsongFight.ReserveSoil(game.World, 15f);

        mtNative.Health = (uint)(mt.MaxHealth * .55);
        NpcCombatPresets.TryGet(sch.ClassJob, out var schPreset);
        object?[] schArgs = [sch, schPreset!, null];
        Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, schArgs)!, Is.True);
        var schPlan = (DsrNpcSupportPlan)schArgs[2]!;
        Assert.That(schPlan.Target, Is.SameAs(mt));
        Assert.That(schPlan.Cast.ActionId, Is.EqualTo(185u), "Scholar must heal with Adloquium rather than spending the reserved Sacred Soil stack on Lustrate.");
        Assert.That(schModel.Resource("AETHERFLOW"), Is.EqualTo(1));

        // 3. When WHM is actively casting Cure II (135) on MainTank (48% HP), Scholar splits its direct heal onto OffTank (58% HP).
        var ot = (SimPartyNpc)game.World.Party.Get(PartyRole.OffTank)!;
        var otNative = fake.BattleCharas.ActorAt(ot.Proxy!.Slot)!;
        mtNative.Health = (uint)(mt.MaxHealth * .48);
        otNative.Health = (uint)(ot.MaxHealth * .58);
        whm.Casting.NativeCast(135u, ActionType.Action, 0f, 1.92f, false, targetId: mt.GameObjectId);
        try
        {
            object?[] splitArgs = [sch, schPreset!, null];
            Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, splitArgs)!, Is.True);
            var splitPlan = (DsrNpcSupportPlan)splitArgs[2]!;
            Assert.That(splitPlan.Target, Is.SameAs(ot), "Scholar must heal the uncovered OffTank while WHM is already casting Cure II on MainTank.");
            ot.AddStatus(409, 8f);
            object?[] protectedArgs = [sch, schPreset!, null];
            Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, protectedArgs)!, Is.True);
            Assert.That(((DsrNpcSupportPlan)protectedArgs[2]!).Target, Is.SameAs(mt), "A protected off-tank can wait through the next cast.");
            ot.RemoveStatus(409);
        }
        finally
        {
            whm.Casting.Cancel(CastCancelReason.Interrupted);
        }

        // A late Holmgang still covers the last repeat. The raw 1 HP must not
        // turn a single exposed tank into a group-heal request or steal Benediction.
        fight.AkhMornTankWindow = (0f, game.World.Events.Elapsed + 2f);
        mtNative.Health = 1;
        otNative.Health = ot.MaxHealth / 4;
        mt.AddStatus(409, 2.5f);
        try
        {
            foreach (var (healer, preset) in new[] { (whm, whmPreset), (sch, schPreset) })
            {
                object?[] args = [healer, preset!, null];
                Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, args)!, Is.True);
                var plan = (DsrNpcSupportPlan)args[2]!;
                Assert.That(plan.Target, Is.SameAs(ot));
                if (healer == whm) Assert.That(plan.Cast.ActionId, Is.EqualTo(140u));
            }
        }
        finally
        {
            mt.RemoveStatus(409);
            fight.AkhMornTankWindow = (0f, 40f);
        }

        // After Flames the healers are moving, the off-tank is exposed and
        // the last Aetherflow must still be available for the next field.
        mtNative.Health = mt.MaxHealth;
        otNative.Health = ot.MaxHealth * 3 / 5;
        sch.MoveTo(sch.Position + Vector3.UnitX * 4);
        fight.AkhMornTankWindow = (0, game.World.Events.Elapsed + 6.3f);
        var nextFlare = fight.SecondGigaflareAt;
        fight.SecondGigaflareAt = 138.42f;
        try
        {
            foreach (var expected in new[] { 16542u, 7434u })
            {
                object?[] args = [sch, schPreset!, null];
                Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, args)!, Is.True);
                var plan = (DsrNpcSupportPlan)args[2]!;
                Assert.That(plan.Cast.ActionId, Is.EqualTo(expected));
                Assert.That(plan.Target, Is.SameAs(expected == 16542u ? sch : ot));
                Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("BeginModel", Private)!.Invoke(runtime, [sch, plan.Cast])!, Is.True);
                Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("ResolveModel", Private)!.Invoke(runtime, [sch, plan.Target, plan.Cast])!, Is.True);
                schModel.Advance(1.1);
                sch.StopMoving();
                Assert.That(schModel.Resource("AETHERFLOW"), Is.EqualTo(1));
            }
            Assert.That(ot.FindStatus(1220, sch.GameObjectId), Is.Not.Null);
        }
        finally
        {
            fight.SecondGigaflareAt = nextFlare;
            sch.StopMoving();
        }

        // 4. Temporary MaxHP buffs (Warrior Thrill of Battle +20%, Scholar Protraction +10%) must NOT inflate IDutyNumbers.HpScale incoming enemy damage.
        mtNative.Health = mtNative.MaxHealth;
        var baseHp = mt.MaxHealth;
        var baseScale = ((AnoMech.Core.EnemyActions.IDutyNumbers)fight).HpScale(mt);
        var warModel = liveModels[mt];
        Assert.That(owned.TryBind(mt, out var warToken), Is.True);
        Assert.That(warModel.Press("THRILL_OF_BATTLE", "war-thrill-scale", [warToken!], true, true) && warModel.CompleteInput("war-thrill-scale"), Is.True);
        warModel.Advance(0.8, false);
        Assert.That(mt.MaxHealth, Is.GreaterThan(baseHp), "Thrill of Battle must raise live MaxHealth by +20%.");
        Assert.That(mt.BaseMaxHealth, Is.EqualTo(baseHp), "BaseMaxHealth must preserve unbuffed MaxHealth during Thrill of Battle.");
        Assert.That(((AnoMech.Core.EnemyActions.IDutyNumbers)fight).HpScale(mt), Is.EqualTo(baseScale).Within(1e-5f),
            "HpScale must use BaseMaxHealth so Thrill of Battle / Protraction never multiply incoming enemy damage.");
        warModel.Advance(11.0, false);
        Assert.That(mt.MaxHealth, Is.EqualTo(baseHp));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void StageJumpResetsPlayerAiDecisionClockQueuesAndRestoresPlayerVitals(bool wipeBeforeJump)
    {
        var fake = InstallWithDragonKing();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 90;
        const uint originalMaxHp = 53183;
        const uint encounterMaxHp = 61688;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = originalMaxHp;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;

        using var game = new Game { GodMode = false };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);

        var tempDir = Directory.CreateTempSubdirectory("dsr-jump-").FullName;
        try
        {
            using var runtime = new ClientCombatRuntime(game);
            var duty = new DragonsongControlDuty(game, tempDir);
            duty.Enter(r => Assert.That(r.Succeeded, Is.True));
            fake.Frame(.05f, game.Tick);

            ControlOutcome? started = null;
            duty.Start(nameof(DragonsongRun), 2026, r => started = r);
            fake.Frame(.05f, game.Tick);
            Assert.That(started?.Succeeded, Is.True);

            var player = game.Player!;
            Assert.That(player.Proxy!.TrySetDragonsongPlayerMaxHealth(player.EntityId, originalMaxHp, encounterMaxHp), Is.True);
            typeof(ClientCombatRuntime).GetField("dragonsongPlayerHealth", Private)!
                .SetValue(runtime, (player.Proxy, player.EntityId, originalMaxHp, encounterMaxHp));
            typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);

            // Simulate a late pull (t = 272.5s) advancing playerAiInput's internal decision clock and idle trackers.
            var aiInputField = typeof(ClientCombatRuntime).GetField("playerAiInput", Private)!;
            var run1AiInput = (CombatAutomaticInput)aiInputField.GetValue(runtime)!;
            run1AiInput.Tick(272.5f, true, () => (true, 10, 11));
            Assert.That(run1AiInput.Accepted, Is.EqualTo(1));

            // Before resetting, a t = 0.05s tick on the stale clock would be completely blocked until 272.6s!
            var blockedProbe = 0;
            run1AiInput.Tick(.05f, true, () => { blockedProbe++; return (true, 11, 12); });
            Assert.That(blockedProbe, Is.Zero, "Precondition: stale CombatAutomaticInput blocks t=0.05s when nextDecision is 272.6s.");

            typeof(ClientCombatRuntime).GetField("playerAiIdleLoggedAt", Private)!.SetValue(runtime, 268f);
            typeof(ClientCombatRuntime).GetField("lastPlayerAiRequest", Private)!.SetValue(runtime, (25798u, player.GameObjectId.Id, (ushort)88));
            typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.SetValue(runtime, "stale-failure");

            if (wipeBeforeJump)
            {
                fake.BattleCharas.Player.Mana = 1200;
                player.Die(ActionId.AkhMornsEdgeFail, "simulated wipe");
                game.World.Fail("Simulated P7 wipe", freeze: true);
                for (var i = 0; i < 120 && !game.Paused; i++) fake.Frame(.05f, game.Tick);
                Assert.That(game.Paused, Is.True);
                Assert.That(player.Dead, Is.True);
            }
            else
            {
                fake.BattleCharas.Player.Health = 19000;
                fake.BattleCharas.Player.Mana = 2400;
            }

            // Switch stage to P7 (exact console "切阶段" flow): despawns Run 1 party, clears models, and starts Run 2 at t = 0.
            ControlOutcome? jumped = null;
            duty.Jump(nameof(DragonsongP7Scenario), 1079, r => jumped = r);
            fake.Frame(.05f, dt =>
            {
                game.Tick(dt);
                runtime.Tick();
            });
            Assert.That(jumped?.Succeeded, Is.True);

            var run2Player = game.Player!;
            Assert.That(game.Paused, Is.False);
            Assert.That(run2Player.Dead, Is.False);
            Assert.That(fake.BattleCharas.Player.MaxHealth, Is.EqualTo(originalMaxHp), "Teardown must restore original max HP before Run 2 re-applies sync.");
            Assert.That(fake.BattleCharas.Player.Health, Is.EqualTo(fake.BattleCharas.Player.MaxHealth), "Mid-pull damaged HP must restore to 100% on stage switch.");
            Assert.That(fake.BattleCharas.Player.Mana, Is.EqualTo(10000u), "Spent MP must restore to 10,000 on stage switch.");

            Assert.That(typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime), Is.Null);
            Assert.That(typeof(ClientCombatRuntime).GetField("lastPlayerAiRequest", Private)!.GetValue(runtime), Is.Null);
            Assert.That(((ICollection)typeof(ClientCombatRuntime).GetField("playerPlannedSupportInputs", Private)!.GetValue(runtime)!).Count, Is.Zero);
            Assert.That(((ICollection)typeof(ClientCombatRuntime).GetField("playerP1SupportInputs", Private)!.GetValue(runtime)!).Count, Is.Zero);

            var run2AiInput = (CombatAutomaticInput)aiInputField.GetValue(runtime)!;
            Assert.That(run2AiInput, Is.Not.SameAs(run1AiInput));
            run2AiInput.Tick(.05f, true, () => (true, 20, 21));
            Assert.That(run2AiInput.Accepted, Is.EqualTo(1), "Fresh stage-switched CombatAutomaticInput must immediately accept actions at t=0.05s.");
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }
    }

    [Test, Category("InstalledClientIntegration")]
    public void UnreadyOutOfOrderSummonerPressIsDeclinedWithoutLatchingPlayerModelFailure()
    {
        var fake = InstallWithDragonKing();
        InstallRequiredActionSheet();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxMana = fake.BattleCharas.Player.Mana = 10000;

        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);

        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(DragonsongZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(new DragonsongRunFrom(new DragonsongP7Scenario()), new LocalPartyProvider(), 0, 0, 2026));
        fake.Frame(.05f, game.Tick);

        var fight = DragonsongFight.Of(game.World)!;
        fight.SourceOwnsActions = true;
        fight.SourceOwnsP1Support = true;

        var owned = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true,
            () => game.LastRun is { Ended: false, Paused: false })
        {
            ObserveRegisteredSummonerPet = true,
            JobSync = CombatJobSync.Level90Item605V1,
            DamageAdmissionPolicy = (src, tgt, act, cat) => DragonsongFight.QuoteOutgoingDamage(game.World, src, tgt, cat, act),
            EncounterTargetEffectPolicy = tgt => fight.EncounterTargetEffects(tgt)
        };
        var player = game.Player!;
        player.SetPosition(Vector3.Zero);
        Assert.That(owned.TryBind(player, out var playerToken), Is.True);
        Assert.That(NpcCombatPresets.TryGet(27, out var smnPreset), Is.True);

        typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
        typeof(ClientCombatRuntime).GetField("transport", Private)!.SetValue(runtime, owned);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);

        var model = runtime.CreatePlayerModel(playerToken!, CombatJobCatalog.Find(27)!, smnPreset!, smnPreset!.Profile, null, null, selectedDsr90: true);
        typeof(ClientCombatRuntime).GetField("playerModel", Private)!.SetValue(runtime, model);
        typeof(ClientCombatRuntime).GetField("playerModelActor", Private)!.SetValue(runtime, player);
        typeof(ClientCombatRuntime).GetField("playerModelJob", Private)!.SetValue(runtime, 27u);
        runtime.RegisterPlayerActions(model.Actions(), selectedDsr90: true);

        var thordan = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == BNpcBaseId.DragonKingThordan);
        var failureField = typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!;

        // 1. Out-of-order manual press of Deathflare (3582) when Demi-Bahamut is not active in a fresh stage-switched model:
        //    must be cleanly declined without latching playerModelFailure.
        var prematureDeathflare = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3582, thordan.GameObjectId.Id, SourceSequence: 501);
        Assert.That(runtime.BeginPlayerModelInput(prematureDeathflare, false, () => { }), Is.True);
        Assert.That(failureField.GetValue(runtime), Is.Null, "Unready native press must not permanently latch playerModelFailure.");
        Assert.That(runtime.CompletePlayerModelInput(prematureDeathflare, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        Assert.That(failureField.GetValue(runtime), Is.Null);
        Assert.That(model.Faulted, Is.False);

        // 2. Subsequent legal skills (Summon Carbuncle 25798 -> Ruin III 3579) still resolve and deal confirmed boss damage!
        var summonCarbuncle = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 25798, player.GameObjectId.Id, 1.5f, SourceSequence: 502);
        Assert.That(runtime.BeginPlayerModelInput(summonCarbuncle, false, () => { }), Is.True);
        model.Advance(1.6, false);
        Assert.That(runtime.CompletePlayerModelInput(summonCarbuncle with { Step = PlayerActionStep.Resolved }, () => { }),
            Is.EqualTo(PlayerActionResponseDisposition.Owned));
        model.Advance(1.0, false);

        var hpBefore = thordan.Health;
        var ruin = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 3579, thordan.GameObjectId.Id, 1.5f, SourceSequence: 503);
        Assert.That(runtime.BeginPlayerModelInput(ruin, false, () => { }), Is.True);
        model.Advance(1.6, false);
        Assert.That(runtime.CompletePlayerModelInput(ruin with { Step = PlayerActionStep.Resolved }, () => { }),
            Is.EqualTo(PlayerActionResponseDisposition.Owned));
        model.Advance(2.0, false);

        Assert.That(failureField.GetValue(runtime), Is.Null);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(thordan.Health, Is.LessThan(hpBefore), "Player skills must continue dealing real damage after a declined press.");
    }
}
