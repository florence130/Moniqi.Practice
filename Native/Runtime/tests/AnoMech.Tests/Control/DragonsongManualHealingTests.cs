using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(true)]
    [TestCase(false)]
    public void ManualCosmosCreditsTheActualDragonsongHitOnlyOnce(bool automatic)
    {
        var results = new List<CombatResolutionResult>();
        var model = PrepareP1AreaPlayer("AST", selectedDsr90: true, synced90Settlement: results.Add);
        try
        {
            EnableEncounterFeedback();
            boss.SetPosition(Vector3.UnitX);
            var player = game.Player!;
            void Press(ushort sequence, SimCharacter target)
            {
                var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 25874,
                    target.GameObjectId.Id, SourceSequence: sequence);
                Assert.That(runtime.BeginPlayerModelInput(input, true, () => { }), Is.True);
                Assert.That(runtime.CompletePlayerModelInput(input, () => { }),
                    Is.EqualTo(PlayerActionResponseDisposition.Owned), model.Failure);
            }
            Press(1, boss);
            FeedbackFrames(3);
            Assert.That(recipient.FindStatus(2718, player.GameObjectId), Is.Not.Null);
            EncounterHit(20000, .25f, recipient);
            FeedbackFrames(.5);
            var hit = encounterReceipts.Single();
            Assert.That(hit.HealthDamage, Is.Positive);
            player.ApplyDamage(30000, 7);
            if (!automatic) Press(2, player);
            FeedbackFrames(15);
            var heals = results.Where(h => h.ActionId == 25875 && h.SourceEntityId == player.EntityId).ToArray();
            var own = heals.Single(h => h.TargetEntityId == player.EntityId);
            var other = heals.Single(h => h.TargetEntityId == recipient.EntityId);
            Assert.That(other.NominalAmount, Is.EqualTo(own.NominalAmount + hit.HealthDamage / 2));
            Assert.That(other.AppliedDelta, Is.Positive);
            Assert.That(recipient.FindStatus(2718, player.GameObjectId), Is.Null);
        }
        finally { DisposeP1AreaPlayer(model); }
    }
}
