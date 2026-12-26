using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class TrainingPlayerCombatTests
{
    [TestCase(3573u, true)]
    [TestCase(36988u, true)]
    [TestCase(2262u, false)]
    [TestCase(7439u, false)]
    public void HotbarCasterFieldUsesOnlyZeroRangeBlackMageFields(uint action, bool expected)
        => Assert.That(LocalPlayerInputHooks.CasterField(action), Is.EqualTo(expected));

    [TestCase(false)]
    [TestCase(true)]
    public void InnCarbuncleAllowsManualSolarBahamutOnDummyWithoutSecondSummon(bool waitForExpiry)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 27;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        void Frames(int count) { for (var i = 0; i < count; i++) fake.Frame(.05f, game.Tick); }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Frames(2);
        game.StartScenario(new(new Training100Scenario(1, false), new LocalPartyProvider { Solo = true }, null, 0, 7));
        Frames(10);
        var player = game.Player!;
        var dummy = ((ICombatEncounter100)game.ActiveScenario!).DamageTargets.Single();
        var real = game.World.SpawnEnemy(new EnemySpawnConfig(13498, Level: 100, EnemyList: EnemyListMode.Never,
            IsHostile: false, ModelCharaId: 411, PetOwnership: new(player.EntityId, 23)))!;
        var identity = fake.BattleCharas.ReadOwnedPets(player.EntityId)!.Single();
        fake.BattleCharas.PetContext = new(player.EntityId, identity, true, identity.EntityId, 23, 2, 5, "inn");
        var model = game.PartyCombat!.Model(player)!;
        var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 36992, dummy.GameObjectId.Id, SourceSequence: 1);
        runtime.ObserveAccepted(input);
        Assert.That(runtime.Prepare(input)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Frames(100);
        var demi = model.Summons.Single();
        Assert.That(demi.State, Is.EqualTo("ready"), demi.Reason);
        Assert.That(demi.PetRow, Is.EqualTo(46));
        Assert.That(demi.Pawn!.EntityId, Is.Not.EqualTo(real.EntityId));
        Assert.That(runtime.Results.Any(hit => hit.ActionId == 36993 && hit.NativeEmitterEntityId == demi.Pawn.EntityId &&
            hit.TargetEntityId == dummy.EntityId && hit.AppliedDelta > 0), Is.True, model.SummonReason);
        Frames(260);
        Assert.That(real.Proxy!.Exists, Is.True);
        Assert.That(fake.BattleCharas.ReadOwnedPets(player.EntityId), Is.EqualTo(new[] { identity }));
        ushort seq = 1;
        void Press(uint action, bool self = false)
        {
            var press = input with { ActionId = action, SourceSequence = ++seq, TargetId = self ? player.GameObjectId.Id : dummy.GameObjectId.Id };
            runtime.ObserveAccepted(press);
            Assert.That(runtime.Prepare(press)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{action} {model.Failure}");
        }
        foreach (var (button, row, attack) in new[] { (25839u, 31, 25853u), (25838u, 30, 25852u), (25840u, 32, 25854u) })
        {
            Press(button);
            Frames(95);
            var primal = model.Summons.SingleOrDefault();
            Assert.That(primal?.PetRow, Is.EqualTo(row), $"{button} {model.SummonReason} {model.Failure}");
            Assert.That(runtime.Results.Any(hit => hit.ActionId == attack && hit.NativeEmitterEntityId == primal!.Pawn!.EntityId &&
                hit.TargetEntityId == dummy.EntityId && hit.AppliedDelta > 0), Is.True, $"{attack} {model.SummonReason} {model.Failure}");
            Frames(45);
        }
        Frames(500);
        foreach (var row in new[] { 10, 46, 14 })
        {
            Press(7427);
            Frames(60);
            Assert.That(model.Summons.Single().PetRow, Is.EqualTo(row));
            if (row != 14) Frames(1200);
        }
        player.ApplyDamage(waitForExpiry ? 12000u : 65000u, 7);
        var before = player.Health;
        Press(25830, true);
        Frames(35);
        Assert.That(player.Health, Is.GreaterThan(before), model.Failure);
        if (waitForExpiry)
        {
            Assert.That(player.FindStatus(2704, player.GameObjectId), Is.Not.Null);
            fake.BattleCharas.Player.Health = player.MaxHealth * 3 / 4;
            Frames(540);
            Assert.That(player.FindStatus(2704, player.GameObjectId), Is.Not.Null);
            Assert.That(player.FindStatus(2705, player.GameObjectId), Is.Null);
            Frames(60);
        }
        Assert.That(player.FindStatus(2704, player.GameObjectId), Is.Null);
        Assert.That(player.FindStatus(2705, player.GameObjectId), Is.Not.Null);
        Frames(310);
        Assert.That(runtime.Results.Count(h => h.ActionId == 25830 && h.ParentExecutionId != null), Is.EqualTo(5));
        Assert.That(player.FindStatus(2705, player.GameObjectId), Is.Null);
    }

    [Test]
    public void ManualAreaBoundariesUseHitboxEdgesAndSheetShapes()
    {
        bool Hits(PlayerTargeting.Area area, float x, float z, float reach = .5f) =>
            area.Hits(Vector3.Zero, 0, Vector3.UnitZ, new(x, 0, z), reach, .5f);
        var cone = new PlayerTargeting.Area(3, 10, 0, false, 25783);
        Assert.That(Hits(cone, 5.6f, 5), Is.True);
        Assert.That(Hits(cone, 7, 5), Is.False);
        Assert.That(Hits(cone with { ActionId = 25781 }, 7, 5), Is.True);
        var line = new PlayerTargeting.Area(4, 10, 4, false);
        Assert.That(Hits(line, 2.3f, 10.8f), Is.True);
        Assert.That(Hits(line, 2.4f, 10.9f), Is.False);
        Assert.That(Hits(line with { Type = 12 }, 0, 10.8f), Is.False);
    }

    [Test, Category("InstalledClientIntegration")]
    public void DragoonComboUsesOneLevel100ModelWithoutRaidAI()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for the installed CN action sheet.");
        using var installed = new Lumina.GameData(path!, new Lumina.LuminaOptions { DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified });
        var original = Plugin.DataManager;
        try
        {
            DalamudServices.Install(nameof(Plugin.DataManager), new DragonsongSourcePlannedActionsTests.InstalledActionSheet(installed));
            DragoonCombo();
        }
        finally { DalamudServices.Install(nameof(Plugin.DataManager), original!); }
    }

    private static void DragoonCombo()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        var trace = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), trace);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        void Frames(int n) { for (int i = 0; i < n; i++) fake.Frame(.05f, game.Tick); }
        Frames(2);
        game.StartScenario(new(new Training100Scenario(1, false) { CloseRange = true },
            new LocalPartyProvider { Solo = true }, null, 0, 7));
        Frames(10);
        Assert.That(game.PartyCombat!.OwnsPlayerJobState, Is.True);
        Assert.That(game.PartyCombat, Is.TypeOf<CombatParty100>());
        var encounter = game.ActiveScenario as ICombatEncounter100;
        Assert.That(encounter, Is.SameAs(game.ActiveScenario).And.Not.Null);
        var dummy = encounter!.DamageTargets.Single();
        var player = game.Player!;
        var context = game.World.DamageContext;
        Assert.That(runtime.TrainingPlayerReady, Is.True);
        Assert.That(runtime.OwnsJobState, Is.True);
        Assert.That(game.PartyCombat!.PlayerGear, Is.EqualTo(CombatGear100.For(22)));
        bool Admitted() => encounter.CanApplyPartyDamage(game.World, player, dummy, 25772, context);
        Assert.That(Admitted(), Is.True);
        var model = game.PartyCombat!.Model(player)!;
        ushort sequence = 0;
        void Press(uint action, bool? follow, bool healing = false)
        {
            SimCharacter target = healing ? player : dummy;
            var offset = runtime.Results.Count;
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action, target.GameObjectId.Id, SourceSequence: ++sequence);
            runtime.ObserveAccepted(input);
            Assert.That(runtime.Prepare(input)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                () => $"Manual action {action} at {Vector3.Distance(player.Position, dummy.Position)}y. {string.Join(Environment.NewLine, trace.Lines.TakeLast(8))}");
            Frames(33);
            var packet = fake.BattleCharas.ActionEffects.Single(e => e.Effect.SourceSequence == sequence && e.Effect.ActionId == action).Effect;
            var effects = packet.Targets!.Single(t => t.Id.Id == target.GameObjectId.Id).Effects!;
            if (!healing && follow is { } combo) Assert.That(effects, Does.Contain(ActionEffectEntry.ActionMarker(action, combo)));
            // The original sequence belongs to the release. The delayed impact has its own damage receipt.
            CheckSettlement(runtime, player, target, action, healing, offset);
            Frames(22);
        }
        Press(75, false);
        Assert.That(game.PartyCombat.Model(player), Is.SameAs(model));
        Press(36955, true);
        Assert.That(player.FindStatus(2720, player.GameObjectId) != null, Is.True);
        player.ApplyDamage(90000, 7);
        Press(7541, false, true);
        Press(25772, true);
        Assert.That(dummy.FindStatus(2719, player.GameObjectId), Is.Not.Null);
        var before = dummy.Health;
        Frames(64);
        Assert.That(dummy.Health, Is.LessThan(before));
        dummy.RemoveStatus(2719, player.GameObjectId);
        var after = dummy.Health;
        var resultIndex = runtime.Results.Count;
        Assert.That(dummy.FindStatus(2719, player.GameObjectId), Is.Null);
        Frames(64);
        Assert.That(dummy.Health, Is.EqualTo(after), () => string.Join(" / ", runtime.Results.Skip(resultIndex)
            .Select(r => $"{r.ActionId} {r.State} {r.Reason} {r.AppliedDelta}")));
        void FinishCombo(uint fourth, int focus)
        {
            Press(fourth, true);
            Press(36952, true);
            Frames(4);
            Assert.That(player.FindStatus(1863, player.GameObjectId), Is.Not.Null, "Draconian Fire granted");
            Press(16479, false);
            Assert.That(player.FindStatus(1863, player.GameObjectId) != null, Is.False, "Draconian Fire consumed");
            Assert.That(model.Resource("FIRSTMINDS_FOCUS"), Is.EqualTo(focus), "Firstminds' Focus");
        }
        FinishCombo(3556, 1);
        Press(36954, true);
        Press(25771, true);
        FinishCombo(3554, 2);
        Press(25773, null);
        Assert.That(model.Resource("FIRSTMINDS_FOCUS"), Is.Zero, "Wyrmwind Thrust consumed both stacks");
        Press(36954, true);
        game.StartScenario(new(new Training100Scenario(1, false) { CloseRange = true },
            new LocalPartyProvider { Solo = true }, null, 0, 8));
        Frames(10);
        Assert.That(game.PartyCombat!.OwnsPlayerJobState, Is.True);
        Assert.That(game.PartyCombat, Is.TypeOf<CombatParty100>());
        Assert.That(game.ActiveScenario as ICombatEncounter100, Is.Not.SameAs(encounter).And.Not.Null);
        Assert.That(Admitted(), Is.False);
        game.Leave();
        Frames(2);
        Assert.That(game.ActiveScenario as ICombatEncounter100, Is.Null);
    }

    private static IEnumerable<TestCaseData> ManualInputs(int level, bool equipped = false)
    {
        TestCaseData Input(int job, uint attack, uint support, int count) => level == 90
            ? new(job, attack, support, count, equipped)
            : new(job, attack, support, count);
        foreach (var job in CombatJobCatalog.Jobs)
        {
            uint attack = job.Key switch
            {
                "PLD" => 9, "WAR" => 31, "DRK" => 3617, "GNB" => 16137,
                "WHM" => 25859, "SCH" => 25865, "AST" => 25871, "SGE" => 24312,
                "MNK" => level == 100 ? 36945u : 53u, "DRG" => 75, "NIN" => 2240,
                "SAM" => level == 100 ? 36963u : 7477u, "RPR" => 24373, "VPR" => 34606,
                "BRD" => 16495, "MCH" => 7411, "DNC" => 15989,
                "BLM" => 141, "SMN" => 3579, "RDM" => 37004, "PCT" => 34650,
                _ => throw new InvalidOperationException(job.Key)
            };
            uint support = job.Key switch
            {
                "WHM" => 120, "SCH" => 190, "AST" => 3594, "SGE" => 24284,
                _ => job.Role switch { "tank" => 7531u, "melee" => 7542u, "ranged" => 7541u, "caster" => 7561u,
                    _ => throw new InvalidOperationException(job.Role) }
            };
            yield return Input((int)job.JobId, attack, support, 1)
                .SetName($"Manual{(equipped ? "Equipment" : "Training")}{level}_{job.Key}");
        }
        if (equipped) yield break;
        yield return Input(37, 16141u, 0u, 3);
        yield return Input(19, 7381u, 0u, 5);
        yield return Input(40, 24315u, 0u, 3);
        yield return Input(23, 25783u, 0u, 3).SetName($"ManualArea{level}_BardCone");
        yield return Input(31, 25786u, 0u, 3).SetName($"ManualArea{level}_MachinistCone");
        yield return Input(40, 24318u, 0u, 3).SetName($"ManualArea{level}_SageLine");
        yield return Input(27, 25826u, 0u, 3).SetName($"ManualArea{level}_SummonerSplash");
        if (level == 90) yield return Input(22, 86u, 0u, 3).SetName("ManualArea90_DragoonLine");
    }

    private static float CastBar(uint action) => action switch
    {
        141 or 37004 => 2f,
        25859 or 25865 or 25871 or 24312 or 3579 or 34650 => 1.5f,
        _ => 0
    };

    private static void CheckSettlement(ClientCombatRuntime runtime, SimPlayer player, SimCharacter target, uint action, bool heal = false, int offset = 0)
    {
        var results = runtime.Results.Skip(offset).Where(r => r.ActionId == action && r.SourceEntityId == player.EntityId &&
            r.TargetEntityId == target.EntityId && r.State == "applied" && r.NominalAmount > 0).ToList();
        Assert.That(results, Is.Not.Empty, () => $"Missing {action} from {player.EntityId} to {target.EntityId}: " +
            string.Join(", ", runtime.Results.Select(r => $"{r.ActionId}:{r.SourceEntityId}->{r.TargetEntityId} {r.State} {r.NominalAmount}")));
        foreach (var r in results)
        {
            var amount = heal ? (long)r.HealthAfter - r.HealthBefore : (long)r.HealthBefore - r.HealthAfter;
            Assert.That(amount, Is.Positive.And.EqualTo(r.AppliedDelta), $"HP delta {action}");
            Assert.That(r.AppliedDelta, Is.EqualTo(Math.Min(r.NominalAmount, heal ? target.MaxHealth - r.HealthBefore : r.HealthBefore)), $"Amount {action}");
        }
    }

    private static ushort SupportStatus(uint action) => action switch
    {
        7531 => 1191, 7542 => 84, 7561 => 167, _ => 0
    };

    private static void CheckInterruptedCast(ClientCombatRuntime runtime, CombatJobModelBridge model, SimEnemy dummy, uint attack, ushort sequence,
        Action<PlayerAction> begin, Action<PlayerAction> interrupt, Func<PlayerAction, PlayerActionResponseDisposition?> finish,
        Action<double> advance)
    {
        var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, attack, dummy.GameObjectId.Id,
            CastBar(attack), sequence);
        var hp = dummy.Health;
        var mana = model.Resource("MANA");
        var offset = runtime.Results.Count;
        begin(input);
        advance(.25);
        Assert.That(model.SourceCanAct, Is.False, "Cast lock acquired before interruption");
        interrupt(input with { Step = PlayerActionStep.Interrupted });
        advance(3);
        Assert.That(finish(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        Assert.That(model.Faulted, Is.False, model.Failure);
        var hits = runtime.Results.Skip(offset).Where(r => r.TargetEntityId == dummy.EntityId && r.State == "applied").ToArray();
        // An independent weapon swing can land during the interrupted spell.
        Assert.That(hits.All(r => r.ActionId == 7), Is.True, () => string.Join(", ", hits.Select(r => r.ActionId)));
        Assert.That(hp - dummy.Health, Is.EqualTo(hits.Sum(r => (long)r.AppliedDelta)), "Only weapon swings can change HP");
        Assert.That(model.Resource("MANA"), Is.EqualTo(mana), "Interrupted cast mana");
    }

    private static unsafe JobGaugeManager ProjectGauge(CombatJobModelBridge model, int job)
    {
        var level = model.Snapshot.GetProperty("level").GetInt32();
        var native = new JobGaugeManager();
        SourceJobGaugeMirror.Project(&native, (uint)job, model.Snapshot,
            dragoon90Profile: model.DsrDragoonNativeStatusProfile, samuraiFollowUps: job == 34 && level == 90,
            localGaugeProfile: level == 100 ? model.LocalGaugeProfile : null);
        return native;
    }

    private static void CheckManualGauge(CombatJobModelBridge model, int job, bool singleTarget, bool spent = false)
    {
        var native = ProjectGauge(model, job);
        if (!singleTarget) return;
        switch (job)
        {
            case 21: Assert.That(native.Warrior.BeastGauge, Is.EqualTo(spent ? 10 : 30)); break;
            case 30: Assert.That(native.Ninja.Ninki, Is.EqualTo(25)); break;
            case 31: Assert.That(native.Machinist.Heat, Is.EqualTo(15)); break;
            case 32: Assert.That(native.DarkKnight.Blood, Is.EqualTo(spent ? 10 : 20)); break;
            case 34: Assert.That(native.Samurai.SenFlags, Is.EqualTo(FFXIVClientStructs.FFXIV.Client.Game.Gauge.SenFlags.Getsu)); break;
            case 37: Assert.That(native.Gunbreaker.Ammo, Is.EqualTo(spent ? 0 : 1)); break;
            case 39: Assert.That(native.Reaper.Soul, Is.EqualTo(30)); break;
        }
    }

    private delegate void ManualPress(uint action, SimCharacter target, float cast, int frames = 70, Action? beforeRelease = null);

    private static void ExerciseFollowUps(ClientCombatRuntime runtime, CombatJobModelBridge model, SimPlayer player,
        SimEnemy dummy, int job, ManualPress press)
    {
        var level = model.Snapshot.GetProperty("level").GetInt32();
        CombatJobModelAction Action(string key) => model.ActionByKey(key) ?? throw new AssertionException(key);
        void Status(ushort id, bool present) => Assert.That(player.FindStatus(id, player.GameObjectId) != null,
            Is.EqualTo(present), $"Status {id}");
        void Resource(string key, int amount) => Assert.That(model.Resource(key), Is.EqualTo(amount), key);
        void Use(string key, bool self = false, int frames = 70, int hits = 1)
        {
            var action = Action(key);
            Assert.That(action.Ready, Is.True, () => $"{key} {action.Availability}");
            var offset = runtime.Results.Count;
            press(action.ActionId, self ? player : dummy, action.CastSeconds, frames);
            if (self || hits == 0) return;
            CheckSettlement(runtime, player, dummy, action.ActionId, offset: offset);
            var applied = runtime.Results.Skip(offset).Where(r => r.ActionId == action.ActionId && r.SourceEntityId == player.EntityId &&
                r.TargetEntityId == dummy.EntityId && r.State == "applied" && r.NominalAmount > 0).ToArray();
            Assert.That(applied, Has.Length.EqualTo(hits), key);
            if (key is "REFULGENT_ARROW" or "DREAM_WITHIN_A_DREAM")
                Assert.That(applied.Select(h => h.CalculationSteps!["hitIndex"]), Is.EqualTo(new[] { 0, 1, 2 }));
            if (key == "DRILL")
            {
                var hit = applied.Single();
                Assert.That(hit.CalculationSteps!["critical"], Is.EqualTo(1));
                Assert.That(hit.CalculationSteps["direct"], Is.EqualTo(1));
            }
        }
        void PetHits(int offset, params uint[] expected)
        {
            var revision = job == 27 ? CombatSmnPetSettlement.Revision : CombatPetSettlement.Revision;
            var hits = runtime.Results.Skip(offset).Where(r => r.FormulaRevision == revision).ToArray();
            Assert.That(hits.Select(h => h.ActionId), Is.EquivalentTo(expected), () =>
                $"{model.PetProfileId} {model.SummonReason} {model.PetCommandReason} " +
                string.Join(", ", runtime.Results.Skip(offset).Select(r => $"{r.ActionId}:{r.State}:{r.FormulaRevision}")));
            foreach (var hit in hits)
            {
                Assert.That(hit.TargetEntityId, Is.EqualTo(dummy.EntityId));
                Assert.That(hit.State, Is.EqualTo("applied"));
                Assert.That(hit.HealthBefore - hit.HealthAfter, Is.Positive.And.EqualTo(hit.NominalAmount));
            }
        }
        switch (job)
        {
            case 20:
                Status(108, true);
                Use(level == 90 ? "TRUE_STRIKE" : "RISING_RAPTOR");
                Status(108, false);
                Status(109, true);
                Use(level == 90 ? "SNAP_PUNCH" : "POUNCING_COEURL");
                Status(109, false);
                Status(107, true);
                break;
            case 23:
                Use("BARRAGE", true);
                Status(128, true);
                Use("REFULGENT_ARROW", hits: 3);
                Status(128, false);
                break;
            case 25:
                Use("BLIZZARD_III");
                Assert.That(ProjectGauge(model, job).BlackMage.ElementStance, Is.EqualTo(-3));
                Use("BLIZZARD_IV");
                Resource("UMBRAL_HEART", 3);
                Use("FIRE_III");
                Assert.That(ProjectGauge(model, job).BlackMage.ElementStance, Is.EqualTo(3));
                Resource("PARADOX", 1);
                Use("FIRE_IV");
                Assert.That(ProjectGauge(model, job).BlackMage.UmbralHearts, Is.EqualTo(2));
                Use("PARADOX");
                Resource("PARADOX", 0);
                break;
            case 27:
                var spender = level == 90 ? "FESTER" : "NECROTIZE";
                Assert.That(Action(spender).Ready, Is.False);
                Use("ENERGY_DRAIN");
                Assert.That(Action("ENERGY_DRAIN").Ready, Is.False);
                Status(2701, true);
                Resource("AETHERFLOW", 2);
                Use("RUIN_IV");
                Status(2701, false);
                Use(spender);
                Resource("AETHERFLOW", 1);
                Use(spender);
                Resource("AETHERFLOW", 0);
                Assert.That(Action(spender).Ready, Is.False);
                var demiOffset = runtime.Results.Count;
                Use(level == 90 ? "SUMMON_BAHAMUT" : "SUMMON_SOLAR_BAHAMUT", frames: 60, hits: 0);
                Use(level == 90 ? "ENKINDLE_BAHAMUT" : "ENKINDLE_SOLAR_BAHAMUT", frames: 280, hits: 0);
                if (level == 90) PetHits(demiOffset, 7428, 7428, 7428, 7428, 7449);
                else PetHits(demiOffset, 36993, 36993, 36993, 36993, 36999);
                break;
            case 30:
                Assert.That(Action("BHAVACAKRA").Ready, Is.False);
                Use("SPINNING_EDGE");
                Use("GUST_SLASH");
                Use("AEOLIAN_EDGE");
                Resource("NINKI", 50);
                Use("BHAVACAKRA");
                Resource("NINKI", 0);
                Assert.That(ProjectGauge(model, job).Ninja.Ninki, Is.Zero);
                Use("DREAM_WITHIN_A_DREAM", hits: 3);
                Use("DOKUMORI");
                Use("SPINNING_EDGE");
                Use("GUST_SLASH");
                Resource("NINKI", 50);
                Use("BUNSHIN", true);
                Resource("NINKI", 0);
                Resource("BUNSHIN", 5);
                Assert.That(player.FindStatus(1954, player.GameObjectId)?.Stacks, Is.EqualTo(5));
                Status(2723, true);
                Use("PHANTOM_KAMAITACHI");
                Status(2723, false);
                Resource("BUNSHIN", 5);
                var bunshinOffset = runtime.Results.Count;
                Use("SPINNING_EDGE");
                CheckSettlement(runtime, player, dummy, 17413, offset: bunshinOffset);
                Resource("BUNSHIN", 4);
                Assert.That(player.FindStatus(1954, player.GameObjectId)?.Stacks, Is.EqualTo(4));
                Resource("NINKI", 20);
                Use("GUST_SLASH");
                Use("AEOLIAN_EDGE");
                Use("SPINNING_EDGE");
                Resource("BUNSHIN", 1);
                Assert.That(player.FindStatus(1954, player.GameObjectId)?.Stacks, Is.EqualTo(1));
                Use("GUST_SLASH");
                Resource("BUNSHIN", 0);
                Status(1954, false);
                break;
            case 31:
                var wildfireOffset = runtime.Results.Count;
                Use("WILDFIRE", frames: 20, hits: 0);
                Status(1946, true);
                Assert.That(dummy.FindStatus(861, player.GameObjectId), Is.Not.Null);
                Status(861, false);
                Use("AIR_ANCHOR", frames: 52);
                Resource("WILDFIRE_HITS", 1);
                Use("DETONATOR", true);
                Status(1946, false);
                Assert.That(dummy.FindStatus(861, player.GameObjectId), Is.Null);
                CheckSettlement(runtime, player, dummy, 2878, offset: wildfireOffset);
                Use("REASSEMBLE", true);
                Status(851, true);
                Use("DRILL");
                Status(851, false);
                Use("BARREL_STABILIZER", true);
                Status(3864, true);
                Resource("HYPERCHARGED", 1);
                Use("HYPERCHARGE", true, 20);
                Status(3864, false);
                Resource("HYPERCHARGED", 0);
                Resource("OVERHEATED", 5);
                Status(2688, true);
                for (var left = 4; left >= 0; left--)
                {
                    Use("BLAZING_SHOT", frames: 33);
                    Resource("OVERHEATED", left);
                    Status(2688, left > 0);
                }
                Assert.That(Action("BLAZING_SHOT").Ready, Is.False);
                // Observe past the original expiry so an early detonation cannot settle twice.
                var detonation = runtime.Results.Skip(wildfireOffset).Single(r => r.ActionId == 2878 && r.State == "applied");
                Assert.That(detonation.CalculationSteps!["critical"], Is.Zero);
                Assert.That(detonation.CalculationSteps["direct"], Is.Zero);
                Use("CHAIN_SAW");
                Resource("BATTERY_GAUGE", 50);
                var queenOffset = runtime.Results.Count;
                Use("AUTOMATON_QUEEN", true, 440);
                Resource("BATTERY_GAUGE", 0);
                PetHits(queenOffset, 17206, 16504, 16504, 16504, 16503, 25787);
                break;
            case 32:
                Use("EDGE_OF_SHADOW");
                var shadowOffset = runtime.Results.Count;
                Use("LIVING_SHADOW", true, 480);
                PetHits(shadowOffset, 17904, 25881, 17908, 17909, level == 90 ? 17915u : 36933u);
                break;
            case 34:
                Assert.That(Action("HISSATSU_SHINTEN").Ready, Is.False);
                Use(level == 90 ? "HAKAZE" : "GYOFU");
                Resource("KENKI", 25);
                Use("HISSATSU_SHINTEN");
                Resource("KENKI", 0);
                Assert.That(ProjectGauge(model, job).Samurai.Kenki, Is.Zero);
                Use("YUKIKAZE");
                Resource("SETSU", 1);
                Resource("GETSU", 1);
                break;
            case 35:
                Status(1249, true);
                Assert.That(Action("VERTHUNDER_III").CastSeconds, Is.Zero);
                Use("VERTHUNDER_III");
                Status(1249, false);
                Assert.That(Action("VERTHUNDER_III").CastSeconds, Is.Positive);
                Assert.That(ProjectGauge(model, job).RedMage.BlackMana, Is.GreaterThan(ProjectGauge(model, job).RedMage.WhiteMana));
                Assert.That(model.Actions(45960).Single().Ready, Is.False);
                Use("MANAFICATION", true);
                Resource("MAGICKED_SWORDPLAY", 3);
                Status(1971, true);
                Assert.That(player.FindStatus(3875, player.GameObjectId)?.Stacks, Is.EqualTo(3));
                dummy.SetPosition(new Vector3(0, 0, 15));
                for (uint sword = 45960; sword <= 45962; sword++)
                {
                    Assert.That(model.NativeMetadata(sword)?.Range, Is.EqualTo(25));
                    Assert.That(model.Actions(sword).Single().Ready, Is.True, $"Manafication {sword}");
                    var start = runtime.Results.Count;
                    press(sword, dummy, 0);
                    CheckSettlement(runtime, player, dummy, sword, offset: start);
                    Resource("MAGICKED_SWORDPLAY", (int)(45962 - sword));
                    if (sword == 45962) Status(3875, false);
                    else Assert.That(player.FindStatus(3875, player.GameObjectId)?.Stacks, Is.EqualTo(45962 - sword));
                }
                dummy.SetPosition(new Vector3(0, 0, 2));
                break;
            case 38:
                Use("FOUNTAIN");
                Use("FLOURISH", true);
                Status(1820, true);
                Status(2699, true);
                Use("FAN_DANCE_III");
                Status(1820, false);
                Status(2699, true);
                Use("FAN_DANCE_IV");
                Status(2699, false);
                break;
            case 39:
                Assert.That(Action("BLOOD_STALK").Ready, Is.False);
                Use("SOUL_SLICE");
                Resource("SOUL", 80);
                Use("BLOOD_STALK");
                Resource("SOUL", 30);
                Status(2587, true);
                Use("GIBBET");
                Status(2587, false);
                Resource("SHROUD", 10);
                Assert.That(ProjectGauge(model, job).Reaper.Shroud, Is.EqualTo(10));
                break;
            case 41:
                Use("VICEWINDER");
                Use("HUNTERS_COIL", frames: 25);
                Status(3657, true);
                Use("TWINFANG_BITE", frames: 25);
                Status(3657, false);
                Use("TWINBLOOD_BITE");
                Resource("COIL_OGCD_READY", 0);
                break;
            case 42:
                Status(3675, true);
                Use("AERO_IN_GREEN");
                Status(3675, false);
                Status(3676, true);
                Use("WATER_IN_BLUE");
                Status(3676, false);
                Resource("PALETTE_GAUGE", 25);
                Assert.That(ProjectGauge(model, job).Pictomancer.Paint, Is.EqualTo(1));
                Use("HOLY_IN_WHITE");
                Assert.That(ProjectGauge(model, job).Pictomancer.Paint, Is.Zero);
                break;
        }
    }

    private static void BreakBarrier(SimPlayer player)
    {
        var shield = player.ConfirmedShieldHp;
        Assert.That(shield, Is.Positive, "Confirmed barrier");
        var hp = player.Health;
        // Enemy damage consumes barriers before applying the remaining HP loss.
        var absorption = Plugin.Game.World.PrepareEnemyDamageAbsorption?.Invoke(player, shield + 10000);
        var execution = Guid.NewGuid();
        Assert.That(absorption?.IsCurrent(), Is.True);
        Assert.That(absorption!.HealthDamage, Is.EqualTo(10000));
        Assert.That(absorption.Commit(execution), Is.True);
        player.ApplyDamage(absorption.HealthDamage, 7, executionId: execution);
        absorption.Confirm(execution);
        Assert.That(player.Health, Is.EqualTo(hp - 10000));
        Assert.That(player.ConfirmedShieldHp, Is.Zero);
    }

    private static void ExerciseHealerFollowUps(ClientCombatRuntime runtime, CombatJobModelBridge model,
        FakeGame fake, SimPlayer player, SimEnemy dummy, int job, ManualPress press)
    {
        var level = model.Snapshot.GetProperty("level").GetInt32();
        CombatJobModelAction Action(string key) => model.ActionByKey(key) ?? throw new AssertionException(key);
        void Use(string key, bool heals = true)
        {
            var action = Action(key);
            Assert.That(action.Ready, Is.True, () => $"{key} {action.Availability}");
            if (heals && player.Health == player.MaxHealth) player.ApplyDamage(30000, 7);
            var offset = runtime.Results.Count;
            press(action.ActionId, player, action.CastSeconds, 35);
            if (heals) CheckSettlement(runtime, player, player, action.ActionId, true, offset);
        }
        switch (job)
        {
            case 24:
            case 33:
                var key = job == 24 ? "TETRAGRAMMATON" : "ESSENTIAL_DIGNITY";
                var charges = (job == 24 ? 1 : 2) + (level == 100 ? 1 : 0);
                for (var i = 0; i < charges; i++) Use(key);
                Assert.That(Action(key).Ready, Is.False, $"{key} charges exhausted");
                break;
            case 28:
                Assert.That(Action("LUSTRATE").Ready, Is.False);
                Use("AETHERFLOW", false);
                Assert.That(ProjectGauge(model, job).Scholar.Aetherflow, Is.EqualTo(3));
                Use("LUSTRATE");
                Assert.That(ProjectGauge(model, job).Scholar.Aetherflow, Is.EqualTo(2));
                break;
            case 40:
                Assert.That(ProjectGauge(model, job).Sage.Addersgall, Is.EqualTo(3));
                var toxikon = Action("TOXIKON_II");
                var offset = runtime.Results.Count;
                press(toxikon.ActionId, dummy, toxikon.CastSeconds);
                CheckSettlement(runtime, player, dummy, toxikon.ActionId, offset: offset);
                Assert.That(ProjectGauge(model, job).Sage.Addersting, Is.EqualTo(2));
                Use("DRUOCHOLE");
                Assert.That(ProjectGauge(model, job).Sage.Addersgall, Is.EqualTo(2));
                Use("EUKRASIA", false);
                Assert.That(ProjectGauge(model, job).Sage.Eukrasia, Is.EqualTo(1));
                Use("EUKRASIAN_DIAGNOSIS");
                Assert.That(ProjectGauge(model, job).Sage.Eukrasia, Is.Zero);
                Assert.That(player.ConfirmedShieldHp, Is.Positive);
                Assert.That(player.FindStatus(2607, player.GameObjectId), Is.Not.Null);
                Assert.That(ProjectGauge(model, job).Sage.Addersting, Is.EqualTo(2));
                BreakBarrier(player);
                fake.Frame(.05f, Plugin.Game.Tick);
                // The plugin runs the control adapter separately after the world frame.
                runtime.Tick();
                Assert.That(player.FindStatus(2607, player.GameObjectId), Is.Null);
                Assert.That(model.ShieldResourceCallbacks, Is.EqualTo(1), model.ShieldFeedbackReason);
                Assert.That(ProjectGauge(model, job).Sage.Addersting, Is.EqualTo(3));
                break;
        }
    }

    private static void ExerciseManualActions(ClientCombatRuntime runtime, CombatJobModelBridge model,
        FakeGame fake, SimPlayer player, SimEnemy[] dummies, int job, uint attack, uint support,
        ManualPress press)
    {
        void Press(uint action, SimCharacter target, float cast, int frames = 70, Action? beforeRelease = null)
        {
            var first = fake.BattleCharas.ActionEffects.Count;
            press(action, target, cast, frames, beforeRelease);
            Assert.That(fake.BattleCharas.ActionEffects.Skip(first).Any(hit => hit.Effect.ActionId == action), Is.True, $"New effect {action}");
        }
        if (attack is 25783 or 25786 or 24318 or 25826 or 86)
        {
            // Select the last enumerated dummy. A splash can reach beyond the initial cast range.
            var splash = attack == 25826;
            dummies[0].SetPosition(new Vector3(0, 0, splash ? 29 : 8));
            dummies[1].SetPosition(new Vector3(8, 0, -4));
            dummies[2].SetPosition(new Vector3(0, 0, splash ? 25 : 5));
            Press(attack, dummies[2], attack is 24318 or 25826 ? 1.5f : 0);
            var victims = runtime.Results.Where(hit => hit.ActionId == attack && hit.State == "applied" && hit.HealthAfter < hit.HealthBefore)
                .Select(hit => hit.TargetEntityId).ToArray();
            Assert.That(victims, Is.EqualTo(new[] { dummies[2].EntityId, dummies[0].EntityId }), $"Ordered hits {attack}");
            CheckSettlement(runtime, player, dummies[2], attack);
            CheckSettlement(runtime, player, dummies[0], attack);
            Assert.That(dummies[1].Health, Is.EqualTo(dummies[1].MaxHealth));
            if (splash)
            {
                var primaryHealth = dummies[2].Health;
                var secondaryHealth = dummies[0].Health;
                dummies[0].SetPosition(new Vector3(0, 0, 22));
                Press(attack, dummies[2], 1.5f, beforeRelease: () => dummies[0].SetPosition(new Vector3(10, 0, 16)));
                Assert.That(dummies[2].Health, Is.LessThan(primaryHealth));
                Assert.That(dummies[0].Health, Is.EqualTo(secondaryHealth), "Target left the splash before cast confirmation");
            }
            return;
        }
        if (dummies.Length == 1 && job is 19 or 21 or 32 or 37) player.ApplyDamage(50000, 7);
        Press(attack, dummies.Length > 1 ? player : dummies[0], CastBar(attack));
        Assert.That(dummies.All(d => d.Health < d.MaxHealth), Is.True, $"Damage {attack}");
        foreach (var dummy in dummies) CheckSettlement(runtime, player, dummy, attack);
        if (dummies.Length == 1)
        {
            (uint second, uint third, string resource, int earned) = job switch
            {
                19 => (15u, 3539u, "DIVINE_MIGHT", 1),
                21 => (37u, 42u, "BEAST_GAUGE", 30),
                22 => (player.Proxy!.Level == 100 ? 36955u : 87u, 25772u, "POWER_SURGE", 1),
                30 => (2242u, 2255u, "NINKI", 25),
                31 => (7412u, 7413u, "HEAT_GAUGE", 15),
                32 => (3623u, 3632u, "BLOOD_GAUGE", 20),
                34 => (7478u, 7481u, "GETSU", 1),
                37 => (16139u, 16145u, "POWDER_GAUGE", 1),
                39 => (24374u, 24375u, "SOUL", 30),
                _ => (0u, 0u, "", 0)
            };
            if (second != 0)
            {
                foreach (var action in new[] { second, third })
                {
                    var first = fake.BattleCharas.ActionEffects.Count;
                    var offset = runtime.Results.Count;
                    Press(action, dummies[0], 0);
                    CheckSettlement(runtime, player, dummies[0], action, offset: offset);
                    if (action is 42 or 3632 or 16139)
                        CheckSettlement(runtime, player, player, action, true, offset);
                    if (action == 16139)
                    {
                        Assert.That(player.ConfirmedShieldHp, Is.Positive, "Brutal Shell barrier");
                        Assert.That(player.FindStatus(1898, player.GameObjectId), Is.Not.Null);
                    }
                    var markers = fake.BattleCharas.ActionEffects.Skip(first).Where(hit => hit.Effect.ActionId == action)
                        .SelectMany(hit => hit.Effect.Targets ?? []).Where(t => t.Id.Id == dummies[0].GameObjectId.Id)
                        .SelectMany(t => t.Effects ?? []).Where(e => e.Type == ActionEffectEntry.ActionMarkerType);
                    Assert.That(markers, Is.EqualTo(new[] { ActionEffectEntry.ActionMarker(action, true) }), $"Combo {action}");
                }
                Assert.That(model.Resource(resource), Is.EqualTo(earned), resource);
            }
        }
        CheckManualGauge(model, job, dummies.Length == 1);
        if (dummies.Length == 1) ExerciseFollowUps(runtime, model, player, dummies[0], job, Press);
        if (dummies.Length == 1 && job is 19 or 21 or 32 or 37)
        {
            var (spender, resource, remaining) = job switch
            {
                19 => (7384u, "DIVINE_MIGHT", 0),
                21 => (3549u, "BEAST_GAUGE", 10),
                32 => (7392u, "BLOOD_GAUGE", 10),
                _ => (16162u, "POWDER_GAUGE", 0)
            };
            if (job is 21 or 32)
            {
                Assert.That(model.Actions(spender).Any(a => a.Ready), Is.False, "Insufficient gauge");
                for (var round = 0; round < (job == 21 ? 1 : 2); round++)
                    foreach (var action in job == 21 ? new uint[] { 31, 37, 42 } : new uint[] { 3617, 3623, 3632 })
                        Press(action, dummies[0], 0);
            }
            Assert.That(model.Actions(spender).Any(a => a.Ready && a.CastSeconds == 0), Is.True, $"Spender {spender}");
            if (job == 19) Assert.That(player.FindStatus(2673, player.GameObjectId), Is.Not.Null, "Divine Might granted");
            var offset = runtime.Results.Count;
            Press(spender, dummies[0], 0);
            CheckSettlement(runtime, player, dummies[0], spender, offset: offset);
            if (job == 19)
            {
                CheckSettlement(runtime, player, player, spender, true, offset);
                Assert.That(player.FindStatus(2673, player.GameObjectId) != null, Is.False, "Divine Might consumed");
            }
            Assert.That(model.Resource(resource), Is.EqualTo(remaining), $"After {spender}");
            CheckManualGauge(model, job, true, spent: true);
        }
        Assert.That(runtime.Capture().settledDirectHits, Is.Positive);
        if (support is 120 or 190 or 3594 or 24284)
        {
            Press(7561, player, 0);
            Assert.That(player.FindStatus(167, player.GameObjectId) != null, Is.True, "Swiftcast granted");
            player.ApplyDamage(30000, 7);
            Press(support, player, 0);
            CheckSettlement(runtime, player, player, support, true);
            Assert.That(player.FindStatus(167, player.GameObjectId) != null, Is.False, "Swiftcast consumed");
            if (job == 28)
            {
                player.ApplyDamage(20000, 7);
                Press(185, player, 2);
                CheckSettlement(runtime, player, player, 185, true);
                BreakBarrier(player);
                var offset = runtime.Results.Count;
                Press(support, player, 1.5f);
                CheckSettlement(runtime, player, player, support, true, offset);
            }
            if (job == 33)
            {
                Press(3606, player, 0);
                Assert.That(player.FindStatus(841, player.GameObjectId), Is.Not.Null, "Lightspeed");
            }
            ExerciseHealerFollowUps(runtime, model, fake, player, dummies[0], job, Press);
        }
        else if (SupportStatus(support) != 0)
        {
            Press(support, player, 0);
            Assert.That(player.ActiveStatusSnapshot.Select(x => x.StatusId), Does.Contain(SupportStatus(support)));
            if (job == 27)
            {
                var offset = runtime.Results.Count;
                Press(attack, dummies[0], 0);
                CheckSettlement(runtime, player, dummies[0], attack, offset: offset);
                Assert.That(player.FindStatus(167, player.GameObjectId) != null, Is.False, "Swiftcast consumed");
            }
        }
        else if (support != 0)
        {
            player.ApplyDamage(60000, 7);
            var injured = player.Health;
            Assert.That(injured, Is.LessThan(player.MaxHealth));
            Press(support, player, support == 7541 ? 0 : 1.5f);
            Assert.That(player.Health, Is.GreaterThan(injured));
            CheckSettlement(runtime, player, player, support, true);
            Assert.That(runtime.Capture().settledDirectHeals, Is.Positive);
        }
    }

    [TestCaseSource(nameof(ManualInputs), new object[] { 100, false })]
    public void DefaultTrainingAppliesManualActions(int job, uint attack, uint support, int count = 1)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)job;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        void Frames(int count) { for (var i = 0; i < count; i++) fake.Frame(.05f, game.Tick); }
        Frames(2);
        game.StartScenario(new(new Training100Scenario(count, false), new LocalPartyProvider { Solo = true }, null, 0, 7));
        Frames(10);
        var player = game.Player!;
        player.SetPosition(Vector3.Zero);
        var dummies = game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
        Assert.That(dummies.Length, Is.EqualTo(count));
        Assert.That(runtime.TrainingPlayerReady, Is.True);
        Assert.That(runtime.Capture().level, Is.EqualTo(100));
        Assert.That(player.MaxHealth, Is.EqualTo(150000));
        ushort sequence = 0;
        CombatJobModelBridge? presented = null;
        fake.UserActions.GaugePresented = owner => presented = owner;
        void Press(uint id, SimCharacter target, float cast, int frames = 70, Action? beforeRelease = null)
        {
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, id, target.GameObjectId.Id, cast, ++sequence);
            Assert.That(runtime.OwnsAction(input), Is.True, $"Ownership {id}");
            runtime.ObserveAccepted(input);
            if (cast > 0) Frames((int)(cast * 20));
            beforeRelease?.Invoke();
            presented = null;
            var result = runtime.Prepare(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })?.Commit();
            Frames(frames);
            Assert.That(presented, Is.SameAs(game.PartyCombat!.Model(game.Player!)!).And.Not.Null, $"Gauge publication {id}");
            Assert.That(result, Is.EqualTo(PlayerActionResponseDisposition.Owned), $"Response {id}");
        }
        var model = game.PartyCombat!.Model(player)!;
        if (CastBar(attack) > 0)
            CheckInterruptedCast(runtime, model, dummies[0], attack, ++sequence, runtime.ObserveAccepted, runtime.ObserveInterrupted,
                input => runtime.Prepare(input)?.Commit(), seconds => Frames((int)(seconds * 20)));
        ExerciseManualActions(runtime, model, fake, player, dummies, job, attack, support, Press);
        Assert.That(game.Status, Is.EqualTo(SessionStatus.Running));
        if (job == 40 && count == 1)
        {
            game.StartScenario(new(new Training100Scenario(count, false),
                new LocalPartyProvider { Solo = true }, null, 0, 8));
            Frames(10);
            Assert.That(runtime.TrainingPlayerReady, Is.True);
            Assert.That(runtime.Results, Is.Empty);
            var next = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive);
            Assert.That(next, Is.Not.SameAs(dummies[0]));
            Press(attack, next, 1.5f);
            Assert.That(next.Health, Is.LessThan(next.MaxHealth));
        }
        game.Leave(); Frames(2);
        Assert.That(runtime.TrainingPlayerReady, Is.False);
    }

    [TestCaseSource(nameof(ManualInputs), new object[] { 90, false })]
    [TestCaseSource(nameof(ManualInputs), new object[] { 90, true })]
    public void SelectedTrainingUsesNumericalPlayer(int job, uint attack, uint support, int count = 1, bool equipped = false)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)job;
        fake.BattleCharas.Player.Level = 90;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 100000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        fake.Frame(.05f, game.Tick);
        game.StartScenario(new(new TrainingScenario(count, 90) { UsesSelectedProfile = true }, new LocalPartyProvider { Solo = true }, null, 0, 7));
        fake.Frame(.05f, game.Tick);
        var player = game.Player!;
        player.SetPosition(Vector3.Zero);
        var dummies = game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
        Assert.That(dummies.Length, Is.EqualTo(count));
        // Substitute only the confirmed native profile and gauge mirror in the headless client.
        System.Reflection.FieldInfo Field(string name) => typeof(ClientCombatRuntime).GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var transport = (OwnedWorldCombatTransport)Field("transport").GetValue(runtime)!;
        Assert.That(transport, Is.Not.Null);
        Assert.That(transport.TryBind(player, out var token), Is.True);
        Assert.That(NpcCombatPresets.TryGet((uint)job, out var preset), Is.True);
        Assert.That(runtime.UsesNumericalDsrSupport90(90, true), Is.True);
        Assert.That(PracticeJobProfile.TryGet((uint)job, 90, out var practice), Is.True);
        var actual = equipped ? CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(
            Core.Combat.CombatAttributeProfileTests.Request((uint)job))) : null;
        var numeric = actual?.Attributes.Numeric ?? ClientCombatRuntime.SelectNumericProfile(true, practice, null);
        var model = runtime.CreatePlayerModel(token!, CombatJobCatalog.Find((uint)job)!, preset!, numeric!, actual, null, true);
        Assert.That(model.AutoProfileId, Is.EqualTo(CombatAutoSettlement.Level90));
        Field("playerModel").SetValue(runtime, model);
        Field("playerModelActor").SetValue(runtime, player);
        Field("playerModelJob").SetValue(runtime, (uint)job);
        runtime.RegisterPlayerActions(model.Actions(), true);
        Assert.That(runtime.TrainingPlayerReady, Is.True);
        ushort seq = 0;
        void Press(uint id, SimCharacter target, float cast, int frames = 70, Action? beforeRelease = null)
        {
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, id, target.GameObjectId.Id, cast, ++seq);
            Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True, $"Ownership {id}");
            Assert.That(model.Faulted, Is.False, $"Begin {id}: {model.Failure}");
            if (cast > 0)
            {
                var wrongTarget = input with { TargetId = target == player ? dummies[0].GameObjectId.Id : player.GameObjectId.Id };
                runtime.InterruptPlayerModel(wrongTarget with { Step = PlayerActionStep.Interrupted }, () => { });
                Assert.That(runtime.CompletePlayerModelInput(wrongTarget with { Step = PlayerActionStep.Resolved }, () => { }),
                    Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
                Assert.That(runtime.CompletePlayerModelInput(input with { Step = PlayerActionStep.Resolved, ActionId = 7 }, () => { }),
                    Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
                model.Advance(cast);
            }
            beforeRelease?.Invoke();
            var response = runtime.CompletePlayerModelInput(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 }, () => { });
            Assert.That(response, Is.EqualTo(PlayerActionResponseDisposition.Owned), $"Action {id} {Field("playerModelFailure").GetValue(runtime)} {model.Failure}");
            if (job == 22 && id is 75 or 87 or 25772)
                Assert.That(fake.BattleCharas.ActionEffects.Any(h => h.Effect.SourceSequence == seq && h.Effect.ActionId == id),
                    Is.True, $"Dragoon feedback before impact {id}");
            // Deliver pet attacks while the summon is still active, as in the frame-driven client.
            if (model.Summons.Count > 0)
            {
                for (var i = 0; i < frames; i++) model.Advance(.05);
            }
            else model.Advance(frames / 20d);
            Assert.That(model.Faulted, Is.False, model.Failure);
        }
        void InterruptCast() => CheckInterruptedCast(runtime, model, dummies[0], attack, ++seq,
                input => Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True),
                input => runtime.InterruptPlayerModel(input, () => { }), input => runtime.CompletePlayerModelInput(input, () => { }),
                seconds => model.Advance(seconds));
        // Keep the original uninterrupted Scholar timeline that exposed the split tick at 12 seconds.
        if (CastBar(attack) > 0 && job != 28) InterruptCast();
        ExerciseManualActions(runtime, model, fake, player, dummies, job, attack, support, Press);
        if (count == 1 && job is 27 or 31 or 32)
        {
            var swings = runtime.Results.Where(r => r.ActionId is 7 or 8 && r.State == "applied").ToArray();
            Assert.That(swings, Is.Not.Empty);
            Assert.That(swings.All(r => r.FormulaRevision == CombatAutoSettlement.Revision &&
                r.TargetEntityId == dummies[0].EntityId && r.HealthBefore - r.HealthAfter == r.NominalAmount), Is.True);
        }
        if (job == 28)
        {
            // Start at full MP so the next natural regeneration tick cannot mask a deduction.
            model.Advance(12);
            Assert.That(model.Resource("MANA"), Is.EqualTo(10000));
            InterruptCast();
            var offset = runtime.Results.Count;
            Press(attack, dummies[0], CastBar(attack));
            CheckSettlement(runtime, player, dummies[0], attack, offset: offset);
        }
        game.Leave(); fake.Frame(.05f, game.Tick);
        Assert.That(runtime.TrainingPlayerReady, Is.False);
    }
}
