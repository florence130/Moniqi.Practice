using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Top;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class PeerCombatFeedbackTests
{
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void MissingClemencyReceiptCannotHoldTheSeatOrReleaseLate(bool eden, bool absentAtTimeout)
    {
        static PlayerAction Clemency(TestClient c, PlayerActionStep step, ushort sequence) =>
            new(step, ActionType.Action, 3541, c.Game.Player!.GameObjectId.Id,
                step == PlayerActionStep.CastStarted ? 1.5f : 0, sequence);
        CheckRoom(eden, [(PartyRole.OffTank, 19)],
        [
            (23, 1, c =>
            {
                c.Fake.UserActions.Act(Clemency(c, PlayerActionStep.CastStarted, 123));
                Assert.That(LocalModel(c).AwaitingInputResponse, Is.True);
            }),
            (24, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.AwaitingInputResponse, Is.True);
                if (!absentAtTimeout) return;
                c.Fake.BattleCharas.PlayerUnavailable = true;
                try
                {
                    c.Game.Events.Tick(3f);
                    Assert.That(model.AwaitingInputResponse, Is.False, model.Failure);
                }
                finally { c.Fake.BattleCharas.PlayerUnavailable = false; }
                c.Multiplayer.PeerCombatRuntime!.Tick();
                Assert.That(LocalModel(c), Is.SameAs(model));
            }),
            (27, 1, c =>
            {
                var model = LocalModel(c);
                Assert.That(model.AwaitingInputResponse, Is.False, model.Failure);
                c.Fake.UserActions.Act(Clemency(c, PlayerActionStep.Resolved, 123));
                Assert.That(model.AwaitingInputResponse, Is.False);
                var boss = Boss(c);
                c.Game.Player!.SetPosition(boss.Position);
                Assert.That(c.Multiplayer.PeerCombatRuntime!.PrepareNativeButton(9), Is.Null);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 9,
                    boss.GameObjectId.Id, 0, 124));
            }),
            (29, 0, c =>
            {
                var results = c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>().ToArray();
                Assert.That(results.Count(r => r.Input == 123 && r.ActionId == 3541), Is.Zero);
                Assert.That(results.Count(r => r.Input == 124 && r.ActionId == 9), Is.EqualTo(1));
            })
        ], end: 30, hostJob: 21, roomId: eden ? null : "top." + TopControlDuty.Opening);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void TankCanUseTheNextSkillAfterRoomCatchUpWithoutRefillingRampart(bool buttonFirst)
    {
        CheckRoom(false, [(PartyRole.OffTank, 21)],
        [
            (23, 1, c =>
            {
                var runtime = c.Multiplayer.PeerCombatRuntime!;
                Assert.That(runtime.CurrentPlayerModel, Is.Not.Null);
                Assert.That(runtime.PrepareNativeButton(7531), Is.Null);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 7531,
                    c.Game.Player!.GameObjectId.Id, 0, 121));
            }),
            (25, 1, c =>
            {
                var runtime = c.Multiplayer.PeerCombatRuntime!;
                var model = runtime.CurrentPlayerModel!;
                Assert.That(runtime.PrepareNativeButton(7531), Is.EqualTo("技能尚未冷却。"));
                var previous = model.Snapshot.GetProperty("time").GetDouble();
                c.Game.Events.Advance(31.25f);
                if (buttonFirst) Assert.That(runtime.PrepareNativeButton(31), Is.Null);
                runtime.Tick();
                Assert.That(runtime.CurrentPlayerModel, Is.SameAs(model));
                Assert.That(model.Snapshot.GetProperty("time").GetDouble() - previous, Is.EqualTo(31.25).Within(.001));
                Assert.That(runtime.PrepareNativeButton(7531), Is.EqualTo("技能尚未冷却。"));
                Assert.That(runtime.PrepareNativeButton(31), Is.Null);
                var boss = Boss(c);
                c.Game.Player!.SetPosition(boss.Position);
                c.Fake.UserActions.Act(new(PlayerActionStep.Resolved, ActionType.Action, 31,
                    boss.GameObjectId.Id, 0, 122));
            }),
            (27, 0, c => Assert.That(c.StreamTaken.Select(t => t.Message).OfType<PeerCombatResultMessage>()
                .Count(r => r.ActionId == 31 && r.Input == 122), Is.EqualTo(1)))
        ], end: 28, roomId: "top." + TopControlDuty.Opening);
    }
}
