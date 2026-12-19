using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class TrainingUnificationSmokeTests
{
    private sealed class RegisteredTraining : IDisposable
    {
        internal readonly FakeGame Fake = FakeGame.Install();
        internal readonly Game Game;
        internal readonly ClientCombatRuntime Runtime;
        internal readonly CombatJobModelBridge Model;
        internal SimPlayer Player => Game.Player!;
        internal SimEnemy Dummy => Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);

        internal RegisteredTraining(uint job)
        {
            Fake.BattleCharas.Player.ClassJob = checked((byte)job);
            Fake.BattleCharas.Player.Level = 100;
            Fake.BattleCharas.Player.MaxHealth = Fake.BattleCharas.Player.Health = 150000;
            Game = new();
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            Runtime = new(Game);
            Game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
            Frames(2);
            new TrainingControlDuty(Game).Start("dummies1", 7, _ => { });
            Frames(5);
            Assert.That(Game.PartyCombat, Is.Null);
            Model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel",
                BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Runtime)!;
            Assert.That(Model, Is.Not.Null);
        }

        internal void Frames(int count)
        {
            for (var i = 0; i < count; i++) Fake.Frame(.05f, delta => { Game.Tick(delta); Runtime.Tick(); });
        }

        internal PlayerActionResponseDisposition? Commit(PlayerAction input) =>
            Runtime.Prepare(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 })?.Commit();

        public void Dispose()
        {
            Runtime.Dispose();
            Game.Dispose();
        }
    }

    [Test]
    public void QueuedLeyLinesKeepsTheConfirmedPointWhileThePlayerWalks()
    {
        using var run = new RegisteredTraining(25);
        var player = run.Player;
        player.SetPosition(Vector3.Zero);
        var addle = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 7560, run.Dummy.GameObjectId.Id, SourceSequence: 1);
        run.Runtime.ObserveAccepted(addle);
        Assert.That(run.Commit(addle), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        run.Frames(6);
        var point = player.Proxy!.Position;
        var field = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 3573, CombatDsrLeyLinesRules.GroundTarget,
            SourceSequence: 2, GroundPosition: point);
        run.Fake.PlayerInput.AcceptedGroundAction = (2, 3573, point);
        Assert.That(run.Model.Actions(3573).Any(a => a.Ready), Is.False, "Press during animation lock.");
        run.Runtime.ObserveAccepted(field);
        Assert.That(run.Commit(field), Is.EqualTo(PlayerActionResponseDisposition.Owned));
        player.SetPosition(Vector3.UnitX * 8);
        run.Frames(26);
        Assert.That(player.FindStatus(737, player.GameObjectId), Is.Not.Null, run.Model.Failure);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Null);
        player.SetPosition(Vector3.Zero);
        run.Frames(8);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
        Assert.That(run.Fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId &&
            e.Effect.ActionId == 3573 && e.Effect.SourceSequence == 2), Is.EqualTo(1));
    }

    [TestCase("interrupt")]
    [TestCase("new-window")]
    [TestCase("release")]
    public void ManualMovementWaitsForItsOwnRelease(string completion)
    {
        using var run = new RegisteredTraining(24);
        var player = run.Player;
        player.SetPosition(Vector3.Zero);
        var dash = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 37008, player.GameObjectId.Id, SourceSequence: 1);
        run.Runtime.ObserveAccepted(dash);
        Assert.That(player.IsForcedMoving, Is.False, "Admission must not start movement.");
        if (completion == "interrupt") run.Runtime.ObserveInterrupted(dash with { Step = PlayerActionStep.Interrupted });
        if (completion == "new-window") run.Game.World.SetDamageContext("another phase");
        Assert.That(run.Commit(dash), Is.EqualTo(completion == "release" ?
            PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain));
        run.Frames(18);
        Assert.That(player.Position.Length(), Is.EqualTo(completion == "release" ? 15 : 0).Within(.01f));
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
    }

    [Test]
    public void InterruptedCastCannotReleaseFromAnEnginePrediction()
    {
        using var run = new RegisteredTraining(25);
        var spell = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 152, run.Dummy.GameObjectId.Id,
            2.5f, SourceSequence: 1);
        run.Runtime.ObserveAccepted(spell);
        run.Frames(50);
        Assert.That(run.Model.AwaitingInputResponse, Is.True);
        run.Runtime.ObserveInterrupted(spell with { Step = PlayerActionStep.Interrupted });
        Assert.That(run.Commit(spell), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        run.Frames(32);
        Assert.That(run.Runtime.Results.Any(r => r.ActionId == 152 && r.AppliedDelta > 0), Is.False);
        Assert.That(run.Fake.BattleCharas.ActionEffects.Any(e => e.Source == run.Player.EntityId &&
            e.Effect.ActionId == 152 && e.Effect.SourceSequence == 1), Is.False);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
    }

    [Test]
    public void CastCannotHitTheNextDamageWindow()
    {
        using var run = new RegisteredTraining(25);
        var spell = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 152, run.Dummy.GameObjectId.Id, 2.5f, SourceSequence: 1);
        run.Runtime.ObserveAccepted(spell);
        run.Frames(50);
        run.Game.World.SetDamageContext("next pull");
        Assert.That(run.Commit(spell), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
        run.Frames(32);
        Assert.That(run.Runtime.Results.Any(r => r.ActionId == 152 && r.AppliedDelta > 0), Is.False);
        Assert.That(run.Model.Faulted, Is.False, run.Model.Failure);
    }

    [TestCase(25u, TestName = "RegisteredDummyPlacesRetracesAndReturnsToLeyLines")]
    [TestCase(27u, TestName = "RegisteredDummyAcceptsTheExistingCarbuncleForSolarBahamut")]
    [TestCase(24u, 7432u, (ushort)1218, TestName = "RegisteredDummyConfirmsDivineBenisonOnce")]
    [TestCase(19u, 36920u, (ushort)3830, TestName = "RegisteredDummyConfirmsGuardianOnce")]
    [TestCase(19u, 3540u, (ushort)1362, TestName = "RegisteredDummyConfirmsDivineVeilOnce")]
    [TestCase(25u, 7560u, (ushort)1203, TestName = "RegisteredDummyConfirmsAddleOnce")]
    public void RegisteredDummyExecutesTheSelectedJob(uint job, uint support = 0, ushort status = 0)
    {
        using var run = new RegisteredTraining(job);
        var (fake, game, runtime, player, model) = (run.Fake, run.Game, run.Runtime, run.Player, run.Model);
        void Frames(int count) => run.Frames(count);
        ushort sequence = 0;
        PlayerAction Press(uint action, ulong target, Vector3? point = null)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action, target,
                SourceSequence: ++sequence, GroundPosition: point);
            if (point.HasValue) fake.PlayerInput.AcceptedGroundAction = (sequence, action, point.Value);
            Assert.That(runtime.OwnsAction(input), Is.True, $"Button {action}");
            runtime.ObserveAccepted(input);
            Assert.That(runtime.Prepare(input)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                $"Button {action} {model.Failure} {model.SummonReason}");
            return input;
        }

        if (support != 0)
        {
            SimCharacter target = support == 7560
                ? game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable) : player;
            var released = Press(support, target.GameObjectId.Id);
            Frames(20);
            Assert.That(model.Faulted, Is.False, model.Failure);
            var confirmed = target.FindStatus(status, player.GameObjectId);
            Assert.That(confirmed, Is.Not.Null, $"Missing status {status} after {support}");
            var shield = target.ConfirmedShieldHp;
            if (target == player) Assert.That(shield, Is.Positive);
            var revision = confirmed!.Revision;
            Assert.That(runtime.Prepare(released)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Frames(20);
            Assert.That(target.FindStatus(status, player.GameObjectId)?.Revision, Is.EqualTo(revision));
            Assert.That(target.ConfirmedShieldHp, Is.EqualTo(shield));
            return;
        }

        if (job == 27)
        {
            var dummy = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
            var real = game.World.SpawnEnemy(new EnemySpawnConfig(13498, Level: 100, EnemyList: EnemyListMode.Never,
                IsHostile: false, ModelCharaId: 411, PetOwnership: new(player.EntityId, 23)))!;
            var pet = fake.BattleCharas.ReadOwnedPets(player.EntityId)!.Single();
            fake.BattleCharas.PetContext = new(player.EntityId, pet, true, pet.EntityId, 23, 2, 5, "inn");
            Press(36992, dummy.GameObjectId.Id);
            Frames(100);
            var demi = model.Summons.Single();
            Assert.That(demi.PetRow, Is.EqualTo(46));
            Assert.That(demi.Pawn!.EntityId, Is.Not.EqualTo(real.EntityId));
            Assert.That(runtime.Results.Any(hit => hit.ActionId == 36993 && hit.NativeEmitterEntityId == demi.Pawn.EntityId &&
                hit.TargetEntityId == dummy.EntityId && hit.AppliedDelta > 0), Is.True, model.SummonReason);
            Frames(260);
            Assert.That(real.Proxy!.Exists, Is.True);
            Assert.That(fake.BattleCharas.ReadOwnedPets(player.EntityId), Is.EqualTo(new[] { pet }));
            return;
        }

        player.SetPosition(Vector3.Zero);
        Press(3573, CombatDsrLeyLinesRules.GroundTarget, player.Proxy!.Position);
        Frames(24);
        Assert.That(player.FindStatus(737, player.GameObjectId), Is.Not.Null);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
        var moved = new Vector3(8, 0, 0);
        player.SetPosition(moved);
        Frames(8);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Null);
        Press(36988, CombatDsrLeyLinesRules.GroundTarget, player.Proxy.Position);
        Frames(24);
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
        player.SetPosition(Vector3.Zero);
        Frames(8);
        Press(7419, player.GameObjectId.Id);
        Frames(18);
        Assert.That(Vector3.Distance(player.Position, moved), Is.LessThan(.01f));
        Assert.That(player.FindStatus(738, player.GameObjectId), Is.Not.Null);
    }

    [Test]
    public unsafe void DefaultLv100TrainingUsesTheSelectedProfileModel()
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 25;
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
        new TrainingControlDuty(game).Start("dummies1", 7, _ => { });
        Frames(2);
        Assert.That(game.PartyCombat, Is.Null, "Training must not create the second CombatParty100 owner.");
        Assert.That(game.ActiveScenario, Is.InstanceOf<TrainingScenario>());
        Assert.That(game.ActiveScenario, Is.Not.InstanceOf<ICombatEncounter100>());
        FieldInfo Field(string name) => typeof(ClientCombatRuntime).GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        runtime.Tick();
        var model = (CombatJobModelBridge?)Field("playerModel").GetValue(runtime);
        Assert.That(model, Is.Not.Null, "The registered training entry must bind its own model.");
        var player = game.Player!;
        player.SetPosition(Vector3.Zero);
        var dummy = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
        var gear = CombatGear100.Find(25, 100)!;
        Assert.That(model!.LocalGaugeProfile, Is.EqualTo(CombatJobActionPolicy.Level100GaugeProfile("BLM")));
        Assert.That(model.LocalGaugeProfile, Is.Not.Null);
        var buffer = new JobGaugeManager();
        SourceJobGaugeMirror.Project(&buffer, 25, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
        var (bindings, warnings) = SourceRecastMirror.Bind(model.Actions(),
            id => id == 152 ? new NativeRecastGroups(57, -1, 1, 1) : null, party100: true);
        var recasts = SourceRecastMirror.Project(25, model.Snapshot, bindings, new RecastDetail[80], warnings, party100: true);
        Assert.That(recasts.Mapped, Does.Contain(57));
        Assert.That(model.AutoProfileId, Is.EqualTo(CombatAutoSettlement.Level100));
        Assert.That(runtime.directHitsEnabledOrFalseForSmoke(), Is.True);
        var captured = runtime.Capture();
        Assert.That(captured.level, Is.EqualTo(100));
        Assert.That(captured.weaponDamage, Is.EqualTo(146));
        Assert.That(captured.state, Is.EqualTo("active"));
        var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 152, dummy.GameObjectId.Id,
            2.5f, SourceSequence: 1);
        Assert.That(runtime.OwnsAction(input), Is.True);
        Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True);
        model.Advance(2.5);
        var released = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
        Assert.That(runtime.CompletePlayerModelInput(released, () => { }),
            Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Failure);
        model.Advance(3.0);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(runtime.Results.Any(r => r.ActionId == 152 && r.State == "applied" && r.AppliedDelta > 0), Is.True);
        Assert.That(model.TryUseMedicineItem(gear.MedicineItem + 1), Is.False,
            "A potion belonging to another job must not enter the local model.");
        Assert.That(model.TryUseMedicineItem(gear.MedicineItem), Is.True, model.Failure);
        model.Advance(1.0);
        Assert.That(model.Resource("TINCTURE"), Is.GreaterThan(0),
            "A local manual potion press must grant the model's tincture resource.");
    }
}

internal static class TrainingUnificationSmokeProbe
{
    public static bool directHitsEnabledOrFalseForSmoke(this ClientCombatRuntime runtime) =>
        (bool)(typeof(ClientCombatRuntime).GetField("directHitsEnabled", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(runtime) ?? false);
}
