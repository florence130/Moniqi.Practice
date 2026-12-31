using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Tea;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;

namespace AnoMech.Tests;

public sealed class Training80Tests
{
    [Test]
    public void NativeSelectionRequiresLocalEquipmentForThisZoneAndJob()
    {
        var solo = CombatGear475.For(22, [22]);
        var party = CombatGear475.For(22, [21, 19, 24, 28, 22, 34, 23, 25]);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(solo, 22, SessionMode.Local, TrainingZone.Instance), Is.True);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(party, 22, SessionMode.Local, TeaZone.Instance), Is.True);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(solo, 22, SessionMode.Local, TeaZone.Instance), Is.False);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(party, 22, SessionMode.Local, TrainingZone.Instance), Is.False);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(null, 22, SessionMode.Local, TeaZone.Instance), Is.False);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(party, 23, SessionMode.Local, TeaZone.Instance), Is.False);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(party, 22, SessionMode.Host, TeaZone.Instance), Is.False);
        Assert.That(PracticeJobOverride.MatchesLevel80Party(solo, 22, SessionMode.Peer, TrainingZone.Instance), Is.False);
    }

    [TestCase("lv80.dummies1", "lv90.dummies1", 80, 90)]
    [TestCase("lv90.dummies1", "lv80.close1", 90, 80)]
    [TestCase("lv80.close1", "lv80.dummies5", 80, 80)]
    [TestCase("lv80.dummies1", "dummies1", 80, 0)]
    [TestCase("dummies1", "movement1", 80, 80)]
    public void SwitchLevel(string current, string next, int selected, int expected) =>
        Assert.That(GameRuntimeControlAdapter.TrainingLevelAfterSwitch(current, next, selected), Is.EqualTo(expected));

    private static IEnumerable<TestCaseData> Inputs()
    {
        foreach (var job in CombatJobCatalog.Jobs)
        {
            uint action = job.Key switch
            {
                "PLD" => 9, "WAR" => 31, "DRK" => 3617, "GNB" => 16137,
                "WHM" => 16533, "SCH" => 16541, "AST" => 16555, "SGE" => 24306,
                "MNK" => 53, "DRG" => 75, "NIN" => 2240, "SAM" => 7477, "RPR" => 24373, "VPR" => 34606,
                "BRD" => 16495, "MCH" => 7411, "DNC" => 15989,
                "BLM" => 141, "SMN" => 3579, "RDM" => 7524, "PCT" => 34650,
                _ => throw new AssertionException("No level 80 opener for " + job.Key)
            };
            yield return new TestCaseData((byte)job.JobId, action).SetName($"Training80_Manual_{job.Key}");
        }
    }

    private static unsafe void ProjectGauge(uint job, CombatJobModelBridge model, bool synced)
    {
        JobGaugeManager gauge = default;
        SourceJobGaugeMirror.Project(&gauge, job, model.Snapshot, synced80: synced);
    }

    [TestCase((byte)28, 186u, 297)]
    [TestCase((byte)24, 16536u, 1873)]
    [TestCase((byte)40, 24298u, 2618)]
    [TestCase((byte)32, 16471u, 1894)]
    public void PartyDefenseMustReachTheOwnedActor(byte job, uint action, int status)
    {
        var fake = FakeGame.Install();
        var actor = fake.BattleCharas.Player;
        actor.ClassJob = job;
        actor.Level = 80;
        actor.Health = actor.MaxHealth = 150000;
        actor.Mana = actor.MaxMana = 10000;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        void Frames(int count)
        {
            for (var i = 0; i < count; ++i) fake.Frame(.05f, dt => { game.Tick(dt); runtime.Tick(); });
        }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Frames(3);
        game.StartScenario(new(new Training80Scenario(1, false) { UsesSelectedProfile = true, CloseRange = true },
            new LocalPartyProvider { Solo = true }, null, 0, 2));
        Frames(12);
        var source = game.Player!;
        var model = runtime.RoomPlayerModel!;
        var skill = model.SelectManualAction(action, allowQueue: false)!;
        Assert.That(skill, Is.Not.Null, model.Failure);
        var press = new PlayerAction(skill.CastSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, action, source.GameObjectId.Id, skill.CastSeconds, 1);
        runtime.ObserveAccepted(press);
        if (skill.CastSeconds > 0) Frames((int)Math.Ceiling(skill.CastSeconds / .05));
        var release = runtime.Prepare(press with { Step = PlayerActionStep.Resolved, CastSeconds = 0 });
        Assert.That(release, Is.Not.Null, runtime.Capture().reason);
        Assert.That(release!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Frames(92);
        var report = $"{model.Failure} applied={model.AppliedBarriers}, rejected={model.RejectedBarriers}, {model.BarrierReason} " +
                     $"HP={source.Health}, shield={source.ConfirmedShieldHp} statuses={string.Join(',', source.ActiveStatusSnapshot.Select(s => s.StatusId))} " +
                     string.Join("\n", log.Warnings.TakeLast(3));
        Assert.That(model.Faulted, Is.False, report);
        Assert.That(source.HasStatusFromAnySource((ushort)status), Is.True, report);
        if (job == 28) Assert.That(source.ConfirmedShieldHp, Is.Positive, report);
        game.Leave();
        Frames(3);
        Assert.That(actor.MaxHealth, Is.EqualTo(150000));
    }

    [TestCaseSource(nameof(Inputs))]
    public void ManualInputUsesOneModelAndOneResponse(byte job, uint action) =>
        CheckManualInput(job, action, action);

    [TestCase((byte)22, 88u, 88u, 75u, 87u)]
    [TestCase((byte)22, 25772u, 88u, 75u, 36955u)]
    [TestCase((byte)22, 25771u, 84u, 75u, 36954u)]
    [TestCase((byte)24, 25859u, 16533u)]
    [TestCase((byte)28, 25865u, 16541u)]
    [TestCase((byte)33, 25871u, 16555u)]
    [TestCase((byte)33, 7442u, 16555u)]
    [TestCase((byte)33, 25871u, 16555u, 3606u)]
    [TestCase((byte)40, 24312u, 24306u)]
    [TestCase((byte)31, 36979u, 2874u)]
    [TestCase((byte)31, 36980u, 2890u)]
    [TestCase((byte)35, 37004u, 7524u)]
    public void Level80ManualTierUsesSyncedDamage(byte job, uint button, uint action, params uint[] setup) =>
        CheckManualInput(job, button, action, setup);

    private static void CheckManualInput(byte job, uint button, uint action, params uint[] setup)
    {
        var fake = FakeGame.Install();
        var actor = fake.BattleCharas.Player;
        actor.ClassJob = job;
        actor.Level = 80;
        actor.Health = actor.MaxHealth = 150000;
        actor.Mana = actor.MaxMana = 10000;
        using var game = new Game();
        var log = TraceLog.Create(() => game.Events.Elapsed);
        DalamudServices.Install(nameof(Plugin.Log), log);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        void Frames(int count)
        {
            for (var i = 0; i < count; ++i) fake.Frame(.05f, dt => { game.Tick(dt); runtime.Tick(); });
        }
        void Start()
        {
            game.StartScenario(new(new Training80Scenario(1, false) { UsesSelectedProfile = true, CloseRange = true },
                new LocalPartyProvider { Solo = true }, null, 0, 2));
            Frames(12);
        }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Frames(3);
        Start();
        var gear = CombatGear475.For(job, [job]);
        var source = game.Player!;
        var model = runtime.RoomPlayerModel!;
        Assert.That(model, Is.Not.Null, runtime.Capture().reason + string.Join("\n", log.Warnings.Take(3)));
        Assert.That(model.BaseNumericProfile, Is.EqualTo(gear.Attributes.Numeric));
        Assert.That(source.MaxHealth, Is.EqualTo(gear.Practice.MaxHealth));
        Assert.That(runtime.CanEnablePlayerAi, Is.False);
        Assert.That(runtime.TrainingPlayerReady, Is.True);
        Assert.That(runtime.Capture().level, Is.EqualTo(80));
        var target = ((ICombatEncounter90)game.ActiveScenario!).TargetsFor(source).Single();
        Assert.That(target.Health, Is.EqualTo(target.MaxHealth));
        ushort sequence = 0;
        foreach (var preceding in setup)
        {
            var prepare = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, preceding,
                target.GameObjectId.Id, SourceSequence: ++sequence);
            runtime.ObserveAccepted(prepare);
            Assert.That(runtime.Prepare(prepare)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Frames(53);
        }
        var skill = model.SelectManualAction(button, allowQueue: false)!;
        Assert.That(skill, Is.Not.Null, model.Failure);
        Assert.That(skill.ActionId, Is.EqualTo(action));
        Assert.That(skill.ComboReady, Is.True);
        if (job == 33 && setup.Contains(3606u))
        {
            Assert.That(skill.CastSeconds, Is.Zero);
            Assert.That(model.LightspeedCastMilliseconds(source, 3596, 1500), Is.Zero);
        }
        Assert.That(model.Actions().Where(a => a.UnlockLevel > 80 && a.Ready && a.ResolvedKey == a.Key), Is.Empty);
        var cast = skill.CastSeconds > 0;
        var press = new PlayerAction(cast ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, button, target.GameObjectId.Id, skill.CastSeconds, ++sequence);
        var effects = fake.BattleCharas.ActionEffects;
        int Count() => effects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == action);
        Assert.That(runtime.OwnsAction(press), Is.True);
        runtime.ObserveAccepted(press);
        if (cast)
        {
            Frames((int)Math.Ceiling(skill.CastSeconds / .05));
            Assert.That(Count(), Is.Zero);
        }
        var release = runtime.Prepare(press with { Step = PlayerActionStep.Resolved, CastSeconds = 0 });
        Assert.That(release, Is.Not.Null, runtime.Capture().reason);
        Assert.That(release!.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(release.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        Assert.That(Count(), Is.EqualTo(1), $"Release of {action}");
        Assert.That(fake.BattleCharas.DirectDamageText.Any(t => t.Source == source.EntityId && t.Action == action), Is.False);
        ProjectGauge(job, model, true);
        Assert.Throws<InvalidOperationException>(() => ProjectGauge(job, model, false));
        var original = new RecastDetail[80];
        if (skill.Kind != "ability")
        {
            var (bindings, warnings) = SourceRecastMirror.Bind([skill], _ => new(57, -1, 1, 1), synced80: true);
            var plan = SourceRecastMirror.Project(job, model.Snapshot, bindings, original, warnings, synced80: true);
            Assert.That(plan.Mapped, Does.Contain(57), string.Join(", ", plan.Unsupported));
            Assert.That(plan.After[57].IsActive, Is.True);
            Assert.Throws<InvalidOperationException>(() => SourceRecastMirror.Project(job, model.Snapshot, bindings, original));
        }
        Frames(40);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(Count(), Is.EqualTo(1));
        var hits = runtime.Results.Where(r => r.ActionId == action && r.SourceEntityId == source.EntityId &&
            r.TargetEntityId == target.EntityId && r.AppliedDelta > 0).ToArray();
        var direct = hits.Single(r => r.FormulaRevision != CombatPeriodicSettlement.DamageRevision);
        var text = fake.BattleCharas.DirectDamageText.Where(t => t.Source == source.EntityId &&
            t.Target == target.EntityId && t.Action == action).ToArray();
        Assert.That(text, Has.Length.EqualTo(1));
        Assert.That(text[0].Amount, Is.EqualTo(direct.NominalAmount));
        if (action == 88)
        {
            Assert.That(target.FindStatus(118, source.GameObjectId), Is.Not.Null);
            Assert.That(target.FindStatus(2719, source.GameObjectId), Is.Null);
            Assert.That(model.Resource("DRG_CHAOS_COMBO_TRACKER"), Is.EqualTo(3));
            Assert.That(model.SettledDirectHits, Is.EqualTo(3));
            Frames(66);
            Assert.That(runtime.Results.Any(r => r.ActionId == 88 && r.TargetEntityId == target.EntityId &&
                r.FormulaRevision == CombatPeriodicSettlement.DamageRevision && r.AppliedDelta > 0), Is.True);
        }
        else Assert.That(hits, Has.Length.EqualTo(1));
        Assert.That(hits, Is.Not.Empty);
        Assert.That(hits[0].HealthBefore - hits[0].HealthAfter, Is.EqualTo(hits[0].AppliedDelta));
        Start();
        Assert.That(runtime.RoomPlayerModel, Is.Not.SameAs(model));
        Assert.That(runtime.RoomPlayerModel!.SettledDirectHits, Is.Zero);
        game.Leave();
        Frames(3);
        Assert.That(runtime.OwnsJobState, Is.False);
        Assert.That(actor.MaxHealth, Is.EqualTo(150000));
        Assert.That(actor.ClassJob, Is.EqualTo(job));
    }
}
