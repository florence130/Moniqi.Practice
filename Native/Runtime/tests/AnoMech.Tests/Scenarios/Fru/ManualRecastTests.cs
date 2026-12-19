using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class ManualRecastTests
{
    [TestCase("too-early")]
    [TestCase("no-commit")]
    [TestCase("new-window")]
    [TestCase("wrong-target")]
    [TestCase("interrupt")]
    [TestCase("insufficient-mp")]
    [TestCase("duplicate")]
    [TestCase("abandoned-replaced")]
    public void InvalidOrRepeatedRequestCannotSpendTwice(string reason)
    {
        var fake = FakeGame.Install();
        var casting = reason == "interrupt";
        fake.BattleCharas.Player.ClassJob = casting ? (byte)28 : (byte)32;
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10000;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        void Wait(double seconds)
        {
            while (seconds > .00001) { fake.Frame((float)Math.Min(.05, seconds), game.Tick); seconds -= .05; }
        }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Wait(.1);
        game.StartScenario(new(new Training100Scenario(1, false), new LocalPartyProvider { Solo = true }, null, 0, 7));
        Wait(.3);
        var target = ((ICombatEncounter100)game.ActiveScenario!).DamageTargets.Single();
        var player = game.Player!;
        player.SetPosition(target.Position);
        Wait(.05);
        var driver = game.PartyCombat!;
        var model = driver.Model(player)!;
        var hits = new List<CombatResolutionResult>();
        driver.ObserveSettlement = hits.Add;
        var skill = model.Actions(casting ? 25865u : 16469u).Single(a => a.Ready);
        PlayerAction Input(ushort seq) => new(casting ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, skill.ActionId, target.GameObjectId.Id, skill.CastSeconds, seq);
        PlayerActionResponseDisposition? Release(PlayerAction input) =>
            runtime.Prepare(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })?.Commit();
        var count = reason == "insufficient-mp" ? 3 : 1;
        for (ushort seq = 1; seq <= count; seq++)
        {
            if (seq > 1) Wait(1.05);
            var first = Input(seq);
            runtime.ObserveAccepted(first);
            var recast = casting ? CombatJobActionPolicy.GcdRemaining(model) : 1;
            Wait(skill.CastSeconds);
            Assert.That(Release(first), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            if (seq == count) Wait(recast - skill.CastSeconds - (reason == "too-early" ? .6 : .12));
        }
        var next = Input(12);
        runtime.ObserveAccepted(next);
        if (casting)
        {
            runtime.ObserveInterrupted(next with { Step = PlayerActionStep.Interrupted });
            Wait(2);
            Assert.That(Release(next), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
            var fresh = Input(13);
            runtime.ObserveAccepted(fresh);
            Wait(skill.CastSeconds);
            Assert.That(Release(fresh), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            count++;
        }
        else if (reason == "abandoned-replaced")
        {
            var replacement = Input(13);
            runtime.ObserveAccepted(replacement);
            Assert.That(Release(replacement), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Assert.That(Release(next), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
            count++;
        }
        else if (reason is "new-window" or "duplicate")
        {
            Assert.That(Release(next), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            if (reason == "new-window") game.World.SetDamageContext("new-window");
            else
            {
                runtime.ObserveAccepted(Input(13));
                Assert.That(Release(Input(13)), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
                Assert.That(Release(next), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
                count++;
            }
        }
        else if (reason != "no-commit")
            Assert.That(Release(reason == "wrong-target" ? next with { TargetId = player.GameObjectId.Id } : next),
                Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        Wait(2);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(hits.Count(h => h.SourceEntityId == player.EntityId && h.TargetEntityId == target.EntityId &&
            h.ActionId == skill.ActionId && h.HealthAfter < h.HealthBefore), Is.EqualTo(count));
        if (reason is "duplicate" or "abandoned-replaced")
            Assert.That(fake.BattleCharas.ActionEffects.Where(p => p.Source == player.EntityId && p.Effect.ActionId == skill.ActionId)
                .Select(p => p.Effect.SourceSequence), Is.EqualTo(new[] { 1, reason == "duplicate" ? 12 : 13 }));
        if (!casting) Assert.That(model.Resource("MANA"), Is.InRange(10000 - count * 3000, 10599 - count * 3000));
    }

    private static IEnumerable<TestCaseData> Buttons()
    {
        foreach (var job in CombatJobCatalog.Jobs)
        {
            (int first, int second) = job.Key switch
            {
                "PLD" => (9, 15), "WAR" => (31, 37), "DRK" => (16469, 16469), "GNB" => (16137, 16139),
                "WHM" => (25859, 25859), "SCH" => (25865, 25865), "AST" => (25871, 25871), "SGE" => (24312, 24312),
                "MNK" => (36945, 36946), "DRG" => (75, 36955), "NIN" => (2240, 2242), "SAM" => (36963, 7478),
                "RPR" => (24373, 24374), "VPR" => (34606, 34608), "BRD" => (16495, 16495),
                "MCH" => (7411, 7412), "DNC" => (15989, 15990), "BLM" => (141, 141), "SMN" => (3579, 3579),
                "RDM" => (37004, 25856), "PCT" => (34650, 34651), _ => throw new InvalidOperationException(job.Key)
            };
            foreach (var scene in new[] { "Training", "Eden", "Training90" })
            {
                if (scene == "Training90") (first, second) = job.Key switch
                {
                    "MNK" => (53, 54), "DRG" => (75, 87), "SAM" => (7477, 7478), _ => (first, second)
                };
                yield return new TestCaseData((byte)job.JobId, (uint)first, (uint)second, scene)
                    .SetName($"ManualRecast_{scene}_{job.Key}");
            }
        }
    }

    [TestCaseSource(nameof(Buttons))]
    public void ConsecutiveManualPresses(byte job, uint first, uint second, string scene)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = job;
        var preset = scene == "Training90";
        var registered = scene == "Training";
        fake.BattleCharas.Player.Level = preset ? (byte)90 : (byte)100;
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10000;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        // Drive the same input clock without invoking native job-gauge writes in a fake client.
        var advance = typeof(ClientCombatRuntime).GetMethod("AdvanceForPlayerInput",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.CreateDelegate<Action<double>>(runtime);
        void Frame(float seconds)
        {
            fake.Frame(seconds, delta =>
            {
                game.Tick(delta);
                if (registered) runtime.Tick();
            });
            if (preset) advance(game.Events.Elapsed);
        }
        void Wait(float seconds)
        {
            while (seconds > .05f) { Frame(.05f); seconds -= .05f; }
            if (seconds > .00001f) Frame(seconds);
        }
        if (scene == "Eden")
        {
            game.ZoneIn(FruZone.Instance, SessionMode.Local);
            var encounter = new FruEncounterScenario();
            game.StartScenario(encounter.CreateRun(1079));
            for (int i = 0; i < 240 && encounter.DamageTargets.Count == 0; i++) Wait(.1f);
        }
        else
        {
            game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
            Wait(.1f);
            if (preset) game.StartScenario(new(new TrainingScenario(1, 90) { UsesSelectedProfile = true },
                new LocalPartyProvider { Solo = true }, null, 0, 7));
            else new TrainingControlDuty(game).Start("dummies1", 7, _ => { });
        }
        Wait(.3f);
        var target = preset || registered ? game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable) :
            ((ICombatEncounter100)game.ActiveScenario!).DamageTargets.Single();
        var player = game.Player!;
        player.SetPosition(target.Position);
        Wait(.05f);
        var hits = new List<CombatResolutionResult>();
        CombatJobModelBridge model;
        System.Reflection.FieldInfo Field(string name) => typeof(ClientCombatRuntime).GetField(name,
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        if (registered)
        {
            Assert.That(game.PartyCombat, Is.Null);
            model = (CombatJobModelBridge)Field("playerModel").GetValue(runtime)!;
        }
        else if (preset)
        {
            // The fake game cannot confirm equipment through the live client.
            var transport = (OwnedWorldCombatTransport)Field("transport").GetValue(runtime)!;
            Assert.That(transport.TryBind(player, out var token), Is.True);
            Assert.That(NpcCombatPresets.TryGet(job, out var baseline), Is.True);
            Assert.That(PracticeJobProfile.TryGet(job, 90, out var practice), Is.True);
            model = runtime.CreatePlayerModel(token!, CombatJobCatalog.Find(job)!, baseline!,
                ClientCombatRuntime.SelectNumericProfile(true, practice, null)!, null, null, true);
            Field("playerModel").SetValue(runtime, model);
            Field("playerModelActor").SetValue(runtime, player);
            Field("playerModelJob").SetValue(runtime, (uint)job);
            runtime.RegisterPlayerActions(model.Actions(), true);
        }
        else
        {
            model = game.PartyCombat!.Model(player)!;
            game.PartyCombat.ObserveSettlement = hits.Add;
        }
        PlayerAction Input(uint id, ushort seq, float cast = 0) => new(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, id, target.GameObjectId.Id, cast, seq);
        float recast = 0;
        float Press(uint id, ushort seq)
        {
            var skill = model.Actions(id).First(a => a.Key == a.ResolvedKey);
            var input = Input(id, seq, skill.CastSeconds);
            Assert.That(runtime.OwnsAction(input), Is.True);
            if (preset) Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True);
            else runtime.ObserveAccepted(input);
            if (seq == 23) recast = job == 32 ? 1f : (float)CombatJobActionPolicy.GcdRemaining(model);
            Wait(skill.CastSeconds);
            var resolved = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            var result = preset ? runtime.CompletePlayerModelInput(resolved, () => { }) : runtime.Prepare(resolved)?.Commit();
            Assert.That(result, Is.EqualTo(PlayerActionResponseDisposition.Owned),
                $"{id} at {game.Events.Elapsed}: {skill.Availability}, {model.Failure}");
            return skill.CastSeconds;
        }
        var cast = Press(first, 23);
        Assert.That(recast, Is.GreaterThan(0));
        // Do not wait for Ready. The client already accepted the second request near the recast edge.
        Wait(recast - cast - .075f);
        Press(second, 24);
        Wait(2f);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(fake.BattleCharas.ActionEffects.Where(p => p.Source == player.EntityId &&
            (p.Effect.ActionId == first || p.Effect.ActionId == second)).Select(p => p.Effect.SourceSequence),
            Is.EqualTo(new[] { 23, 24 }), "Only the two accepted presses may animate, including after impact.");
        if (preset || registered) hits.AddRange(runtime.Results);
        Assert.That(hits.Where(h => h.SourceEntityId == player.EntityId && h.TargetEntityId == target.EntityId &&
            (h.ActionId == first || h.ActionId == second) && h.State == "applied" && h.HealthAfter < h.HealthBefore)
            .Select(h => h.ActionId), Is.EqualTo(new[] { first, second }));
    }
}
