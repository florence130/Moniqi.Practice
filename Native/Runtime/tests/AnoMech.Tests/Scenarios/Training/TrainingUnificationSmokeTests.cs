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
    [TestCase(25u, TestName = "RegisteredDummyPlacesRetracesAndReturnsToLeyLines")]
    [TestCase(27u, TestName = "RegisteredDummyAcceptsTheExistingCarbuncleForSolarBahamut")]
    public void RegisteredDummyExecutesTheSelectedJob(uint job)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = checked((byte)job);
        fake.BattleCharas.Player.Level = 100;
        fake.BattleCharas.Player.MaxHealth = fake.BattleCharas.Player.Health = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        void Frames(int count)
        {
            for (var i = 0; i < count; i++) fake.Frame(.05f, delta => { game.Tick(delta); runtime.Tick(); });
        }
        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Frames(2);
        new TrainingControlDuty(game).Start("dummies1", 7, _ => { });
        Frames(5);
        Assert.That(game.PartyCombat, Is.Null);
        var player = game.Player!;
        var model = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetField("playerModel",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(runtime)!;
        Assert.That(model, Is.Not.Null);
        ushort sequence = 0;
        void Press(uint action, ulong target, Vector3? point = null)
        {
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, action, target,
                SourceSequence: ++sequence, GroundPosition: point);
            if (point.HasValue) fake.PlayerInput.AcceptedGroundAction = (sequence, action, point.Value);
            Assert.That(runtime.OwnsAction(input), Is.True, $"Button {action}");
            runtime.ObserveAccepted(input);
            Assert.That(runtime.Prepare(input)?.Commit(), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                $"Button {action} {model.Failure} {model.SummonReason}");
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
