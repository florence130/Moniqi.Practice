using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Tests.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class PracticeMedicineGuardTests
{
    [TestCase("P1", 28, 0f), TestCase("P1", 30, -.006f), TestCase("P1.5", 30, -.006f), TestCase("P2", 30, 0f)]
    [TestCase("P3", 30, -.006f), TestCase("P4", 30, 0f), TestCase("P4.5", 28, -.006f)]
    [TestCase("P5", 30, -.006f), TestCase("P6", 30, 0f), TestCase("P7", 30, -.006f)]
    public void EquippedMedicineSurvivesNativeExpiryBeforeTheCharacterTick(string phase, byte job, float nativeRemaining)
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        var gear = CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(job)));
        var native = fake.BattleCharas.Player;
        native.ClassJob = job;
        native.Level = 90;
        native.MaxHealth = native.Health = gear.Practice.MaxHealth;
        native.MaxMana = native.Mana = 10000;
        var opening = game.Catalog.Scenarios.First(s => s.Phase.Zone == DragonsongZone.Instance && s.Phase.Name == phase);
        DragonsongRun run = phase == "P2" ? new DragonsongThordanCheckpoint() : new DragonsongRunFrom(opening);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider
            { RoleOverride = job == 28 ? PartyRole.ShieldHealer : PartyRole.MeleeDpsB }, 0, 0, 2026));
        fake.Frame(.05f, game.Tick);
        fake.Frame(.05f, game.Tick);
        var player = game.Player!;
        Assert.That(DragonsongFight.Of(game.World)?.Phase, Is.EqualTo(phase));
        var transport = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => !game.Paused)
            { JobSync = CombatJobSync.Level90Item605V1 };
        Assert.That(transport.TryBind(player, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
        var synced = CombatSyncedJob.Equipped90(gear, preset!.Action.Formula);
        using var engine = new EmbeddedJobEngine();
        var data = CombatJobNativeData.LoadEmbedded();
        using var model = synced.Create(engine.Dispatch, transport, data.Action, _ => { }, "guard", source!, data,
            true, new Rng(2026).Fork, () => engine.SessionRevision("guard"));
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: phase));
        Assert.That(model.TryUseDsrMedicine(), Is.True, model.Failure);
        void Step(float delta)
        {
            fake.Frame(delta, game.Tick);
            model.Advance(delta, autoEnabled: false);
        }
        for (var i = 0; i < 9; ++i) Step(.1f);
        var grant = player.FindStatus(49, player.GameObjectId)!;
        var slot = native.Statuses.Values.Single(s => s.StatusId == 49);
        Assert.That(slot.Param, Is.EqualTo(job == 28 ? 10607 : 10604));
        var guard = new PracticeJobOverride(() => true);
        var rows = new Status[60];
        rows[grant.Slot] = new() { StatusId = 49, Param = slot.Param, SourceObject = player.GameObjectId };
        string? Check(float seconds)
        {
            rows[grant.Slot].RemainingTime = seconds;
            return guard.ValidatePracticeConsumables(player, player.EntityId, rows, .02f);
        }
        Assert.That(Check(slot.RemainingTime), Is.Null);
        for (var i = 0; i < 300 && grant.RemainingTime > .12f; ++i) Step(.1f);
        Assert.That(grant.RemainingTime, Is.InRange(.012f, .12f));
        Step(grant.RemainingTime - .012f);
        Assert.That(grant.RemainingTime, Is.InRange(.01f, .014f));
        Assert.That(Check(grant.RemainingTime), Is.Null);
        // The guard runs before Game.Tick. The native clock has already advanced this frame.
        Assert.That(Check(nativeRemaining), Is.Null);
        Assert.That(Check(nativeRemaining), Is.Null, "A second owner check in this frame sees the same grant.");
        Step(.02f);
        Assert.That(player.FindStatus(49, player.GameObjectId), Is.Null);
        Assert.That(native.Statuses.Values.Any(s => s.StatusId == 49), Is.False);
        Assert.That(Check(nativeRemaining), Is.Not.Null, "An expired grant cannot attest a stale native slot.");
        Assert.That(guard.ValidatePracticeConsumables(player, player.EntityId, [], .02f), Is.Null);
        Assert.That(model.Resource("TINCTURE"), Is.Zero);
        Assert.That(model.Faulted, Is.False, model.Failure);
    }
}
