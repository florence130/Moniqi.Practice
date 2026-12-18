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

    private static void InstallSharedSheetIfAvailable()
    {
        if (sharedInstalledData != null)
            DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(sharedInstalledData));
    }

        [TestCase(2026, 22u, false)]
        [TestCase(2026, 27u, true)]
        [TestCase(1079, 27u, true)]
        [TestCase(17709675, 27u, true)]
        public void P7AllThreeCyclesSurviveAkhMornsEdgeWithoutTankOrPartyDeaths(int seed, uint playerJob, bool realisticP6CarryOver)
    {
        var fake = FakeGame.Install();
        InstallSharedSheetIfAvailable();
        fake.BattleCharas.Player.ClassJob = (byte)playerJob;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = playerJob == 27 ? 61688u : 68550u;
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
                var now = (double)game.World.Events.Elapsed;
                tickModels.Invoke(runtime, [now]);
                periodic.Tick(now);
                partyCombat.Update(game.World, ordinaryDecisions: true);
            });
        }

        Assert.That(game.Paused, Is.False, () =>
        {
            var issuesField = typeof(ScenarioSession).GetField("issues", Private)!;
            var issues = ((System.Collections.IEnumerable)issuesField.GetValue(game.LastRun)!).Cast<object>()
                .Select(i => $"{i.GetType().GetProperty("Time")?.GetValue(i):F2}s:{i.GetType().GetProperty("Description")?.GetValue(i)}");
            var heals = runtime.RotationTrace.Where(e => e.Job is 24 or 28).Select(e => $"{e.At:F1}s:{e.Job}:{e.Key}({e.ActionId})");
            var vitals = game.World.Party.AllMembers().Select(m => $"{(m as ISimPartyMember)?.Role}:{m.Health}/{m.MaxHealth}(dead={m.Dead})");
            return $"P7 wiped early at {game.Events.Elapsed:F2}s; deaths=[{string.Join("; ", deaths)}]; issues=[{string.Join("; ", issues)}]; vitals=[{string.Join(", ", vitals)}]; heals=[{string.Join(", ", heals)}]";
        });
        Assert.That(deaths, Is.Empty, () => $"Deaths before 201s: [{string.Join("; ", deaths)}]");
        Assert.That(fight.Progression?.Failed, Is.Not.True);
        Assert.That(game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True, "All 8 party members must survive all three P7 cycles.");
        Assert.That(mainTank.LifeRevision, Is.EqualTo(mtLife), "Main tank must never die in Akh Morn's Edge.");
        Assert.That(offTank.LifeRevision, Is.EqualTo(otLife), "Off tank must never die in Akh Morn's Edge.");
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId == ActionId.AkhMornsEdgeFail), Is.False,
            "No Akh Morn's Edge tower may be left empty.");

        var soilCount = runtime.RotationTrace.Count(e => e.Phase == "P7" && e.Actor == shieldHealer.EntityId && e.ActionId == 188);
        Assert.That(soilCount, Is.GreaterThanOrEqualTo(5),
            "Scholar must preserve Aetherflow and place all 5 Sacred Soils across P7 Akh Morn's Edge (x3) and Gigaflare's Edge (x2).");
        }
        finally
        {
            DebugBotControl.Enabled = previousBotControl;
        }
    }

    [Test]
    public void P6ContinuousIntoP7SurvivesAllThreeAkhMornsEdgeCyclesWithoutDeaths()
    {
        var fake = FakeGame.Install();
        InstallSharedSheetIfAvailable();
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

            var run = new DragonsongRun([new DragonsongP6TouchdownScenario(), new DragonsongP7Scenario()]);
            game.StartScenario(new(run, new LocalPartyProvider(), 0, 0, 17709675));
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

            while (!game.Paused && (p7EnteredAt == null || game.Events.Elapsed - p7EnteredAt.Value < 201f))
            {
                if (game.Events.Elapsed > 520f) break;
                fake.Frame(.05f, dt =>
                {
                    game.Tick(dt);
                    if (fight.Phase == "P7" && p7EnteredAt == null)
                        p7EnteredAt = game.Events.Elapsed;
                    // Once P6 reaches Revenge of the Horde (post-Cauterize & Touchdown, ~157s), finish the twins if player SMN wasn't auto-pressing DPS
                    // so the real P6->P7 interlude (Shockwave + Alternative End) and P7 carry-over execute identically to a live kill.
                    if (!twinKillApplied && fight.Phase == "P6" && fight.LogTime(game.World) >= 161f)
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
                            deaths.Add($"{fight.Phase} {(member as ISimPartyMember)?.Role} job={member.Proxy?.ClassJob} at={game.World.Events.Elapsed:F2}s(log={fight.LogTime(game.World):F1}s)");
                    var now = (double)game.World.Events.Elapsed;
                    tickModels.Invoke(runtime, [now]);
                    periodic.Tick(now);
                    partyCombat.Update(game.World, ordinaryDecisions: true);
                });
            }

            Assert.That(p7EnteredAt, Is.Not.Null, "Continuous run must transition from P6 through the interlude into P7.");
            Assert.That(game.Paused, Is.False, () =>
            {
                var issuesField = typeof(ScenarioSession).GetField("issues", Private)!;
                var issues = ((IEnumerable)issuesField.GetValue(game.LastRun)!).Cast<object>()
                    .Select(i => $"{i.GetType().GetProperty("Time")?.GetValue(i):F2}s:{i.GetType().GetProperty("Description")?.GetValue(i)}");
                var p7Heals = runtime.RotationTrace.Where(e => e.Phase == "P7" && e.Job is 24 or 28).Select(e => $"{e.At - p7EnteredAt!.Value:F1}s:{e.Job}:{e.Key}({e.ActionId})");
                return $"Continuous P6->P7 run wiped at {game.Events.Elapsed:F2}s (hasPlan90={fight.HasFinalRaidPlan90}, faulted={models.Count(m => m.Faulted)}); deaths=[{string.Join("; ", deaths)}]; issues=[{string.Join("; ", issues)}]; p7Heals=[{string.Join(", ", p7Heals)}]";
            });
            Assert.That(deaths, Is.Empty, () => $"Continuous P6->P7 deaths: [{string.Join("; ", deaths)}]");
            Assert.That(game.Events.Elapsed - p7EnteredAt!.Value, Is.GreaterThanOrEqualTo(201f));
            Assert.That(game.World.Party.AllMembers().All(m => m.IsAlive()), Is.True);
        }
        finally
        {
            DebugBotControl.Enabled = previousBotControl;
        }
    }

    [Test]
    public void AkhMornTankRecoveryUsesBenedictionAndPreservesReservedScholarSoilStack()
    {
        var fake = FakeGame.Install();
        InstallSharedSheetIfAvailable();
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
        var fake = FakeGame.Install();
        InstallSharedSheetIfAvailable();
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

    [Test]
    public void UnreadyOutOfOrderSummonerPressIsDeclinedWithoutLatchingPlayerModelFailure()
    {
        var fake = FakeGame.Install();
        InstallSharedSheetIfAvailable();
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
