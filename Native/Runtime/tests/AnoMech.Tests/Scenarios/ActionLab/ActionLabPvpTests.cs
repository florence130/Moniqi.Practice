using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.ActionLab;
using Arena = AnoMech.Tests.ActionLabTests.Arena;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ActionLabPvpTests
{
    private static uint Amount(ActionEffectEntry hit) => hit.Value + ((hit.Param4 & 0x40) != 0 ? (uint)hit.Param3 << 16 : 0);
    private static ActionEffectData Fire(Arena a, int index, uint id)
    {
        var run = a.Run;
        a.WaitFor(run.Book.Cell(index));
        var slot = run.Slot(index);
        Assert.That(slot.Action, Is.EqualTo(id), $"slot {index}");
        Assert.That(slot.Enabled, Is.True, $"{id} remaining {slot.Remaining}");
        Assert.That(slot.Icon, Is.EqualTo(Natives.Data.Action(id)!.Icon));
        var packets = a.Fake.BattleCharas.ActionEffects;
        var before = packets.Count;
        Assert.That(run.OfferAction(id), Is.True, $"offer {id}");
        Assert.That(run.OfferAction(id), Is.False, "Do not dispatch the click and indexed hotkey twice.");
        a.Until(() => packets.Count > before);
        var effect = packets.Skip(before).Single(p => p.Effect.ActionId == id).Effect;
        Assert.That(effect.SpellId, Is.EqualTo(id));
        return effect;
    }

    [Test]
    public void AllJobsHaveDistinctNativeCellsAndNoMissingVariantRows()
    {
        using var a = new Arena();
        a.Begin();
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var book = new ActionBook(a.Player, Natives.Data, job);
            var kit = new ActionKit();
            kit.Equip(book);
            var actions = Enumerable.Range(0, book.CellCount).Select(i => kit.Slot(i, 0)).Where(c => c.Action != 0).ToArray();
            Assert.That(actions.Length, Is.EqualTo(book.Loadout.Buttons.Length + ActionLoadout.Common.Length + 1), job.Key);
            Assert.That(actions.Select(c => c.Action), Is.Unique, job.Key);
            Assert.That(book.RoleActions, Has.Length.EqualTo(3));
            foreach (var entry in actions)
            {
                Assert.That(entry.Icon, Is.Positive, $"{job.Key} {entry.Action}");
                Assert.That(book.Map(entry.Action, 0), Is.Not.Null);
            }
            Assert.That(book.Map(75, 0), Is.Null);
            foreach (uint id in new uint[] { 29054, 29055, 29056, 29711, 16478 })
                Assert.That(book.Map(id, 0), Is.Null, $"{job.Key} {id}");
            foreach (var id in book.Loadout.JobActions)
                Assert.That(book.Row(id).Icon, Is.Positive, $"{job.Key} {id}");
        }
    }

    [Test]
    public void DragoonSlotsReplaceInPlaceAndConfirmOneNativeEffectForEachTarget()
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        Assert.That(run.ProjectHotbar, Is.True);
        Assert.That(Enumerable.Range(0, 12).Select(i => run.Slot(i).Action),
            Is.EqualTo(new uint[] { 29486, 29491, 29490, 29493, 29494, 29496, 29497, 29057, 43248, 0, 0, 0 }));
        Assert.That(run.Slot(12).Action, Is.Zero);
        Assert.That(run.OfferAction(29492), Is.False);
        Assert.That(run.OfferAction(41450), Is.False);
        Assert.That(run.OfferAction(75), Is.False);
        foreach (uint id in new uint[] { 29486, 29487, 29488, 41449 })
        {
            var single = Fire(a, 0, id);
            Assert.That(single.AnimationLock, Is.EqualTo(.60f).Within(.001f));
            Assert.That(single.Targets, Has.Count.EqualTo(1));
            Assert.That(single.AnimationTarget, Is.EqualTo(run.DamageTargets[0].GameObjectId));
        }
        Assert.That(run.Slot(0).Action, Is.EqualTo(29486));
        var receipts = new List<(uint Sequence, byte Index, uint Hp)>();
        foreach (var target in run.DamageTargets)
            a.Fake.BattleCharas.Find(target.Proxy!.EntityId)!.EffectResultReceipt = (seq, i, hp) => receipts.Add((seq, i, hp));
        var before = run.ActionDamage;
        var line = Fire(a, 1, 29491);
        Assert.That(line.Targets, Has.Count.EqualTo(2));
        Assert.That(receipts.Select(r => r.Sequence).Distinct().Count(), Is.EqualTo(1));
        Assert.That(receipts.Select(r => r.Index), Is.EqualTo(new[] { 0, 1 }));
        Assert.That(receipts.Select(r => r.Hp), Is.EqualTo(line.Targets!.Select(t => run.DamageTargets.Single(e => e.GameObjectId == t.Id).Health)));
        Assert.That(line.Targets!.Sum(t => (long)Amount(t.Effects!.Single(e => e.Type == 3))), Is.EqualTo(run.ActionDamage - before));
        Assert.That(a.Player.FindStatus(3177, a.Player.GameObjectId), Is.Not.Null);
        Assert.That(run.Slot(0).Action, Is.EqualTo(41450));
        Assert.That(run.Slot(0).Remaining, Is.Positive);
        Assert.That(run.Slot(1).Highlight, Is.True);
        Assert.That(run.OfferAction(29491), Is.False);
        Fire(a, 0, 41450);
        Assert.That(a.Player.FindStatus(4302, a.Player.GameObjectId), Is.Null);
        Fire(a, 1, 29492);
        Assert.That(run.Slot(1).Action, Is.EqualTo(29491));
        Assert.That(run.Slot(1).Remaining, Is.Positive);
        Assert.That(a.Player.FindStatus(3177, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Fake.BattleCharas.DirectDamageText, Is.Empty);
        Assert.That(a.Execute("reset").Succeeded, Is.True);
        Assert.That(run.ProjectHotbar, Is.False);
        Assert.That(run.Slot(0).Action, Is.Zero);
    }

    [Test]
    public void RepeatedElusiveJumpOnlyReleasesTheLeapThenWyrmwindWithoutPveOrReplay()
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        Fire(a, 0, 29486);
        var before = a.Fake.BattleCharas.ActionEffects.Count;
        for (int i = 0; i < 100; ++i)
        {
            var slot = run.Slot(4);
            Assert.That(slot.Action, Is.AnyOf(29494u, 29495u));
            Assert.That(run.OfferAction(16478), Is.False);
            run.OfferAction(slot.Action);
            a.Frames(1);
        }
        Assert.That(a.Fake.BattleCharas.ActionEffects.Skip(before).Select(p => p.Effect.ActionId),
            Is.EqualTo(new uint[] { 29494, 29495 }));
        Assert.That(run.Slot(4).Remaining, Is.InRange(15f, 16f));
        Assert.That(run.Slot(4).Total, Is.EqualTo(20));
        Assert.That(run.Kit.Queued, Is.Null);
    }

    [Test]
    public void DarkKnightPaysOncePerBloodActionAndKeepsTheNextStageUntilRearmed()
    {
        using var a = new Arena(32);
        a.Begin();
        var run = a.Run;
        var player = a.Player;
        foreach (uint id in new uint[] { 41434, 41435, 41436 })
        {
            var before = player.Health;
            Fire(a, 2, 29091);
            Assert.That(player.Health, Is.EqualTo(before - 12000));
            Assert.That(player.FindStatus(3033, player.GameObjectId), Is.Not.Null);
            Fire(a, 0, id);
            Assert.That(player.FindStatus(3033, player.GameObjectId), Is.Null);
            Assert.That(run.Slot(0).Action, Is.EqualTo(29085));
        }
        Assert.That(player.FindStatus(4289, player.GameObjectId), Is.Null);
        Fire(a, 1, 41438);
        Assert.That(run.Drained, Is.Positive);
        a.Fake.BattleCharas.Player.Health = 12000;
        Assert.That(run.Slot(2).Enabled, Is.False);
        Assert.That(run.OfferAction(29091), Is.False);
        Fire(a, 6, 29097);
        Assert.That(player.Health, Is.EqualTo(1));
        Assert.That(player.FindStatus(3039, player.GameObjectId), Is.Not.Null);
        Assert.That(run.Slot(0).Action, Is.EqualTo(41434));
        Fire(a, 6, 41437);
        Assert.That(player.Health, Is.GreaterThan(1));
        Assert.That(run.Slot(6).Total, Is.EqualTo(105));
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(player.FindStatus(3039, player.GameObjectId), Is.Null);
        Assert.That(a.Run.Slot(0).Action, Is.EqualTo(29085));
    }

    [Test]
    public void DarkKnightEarthStaysAtItsOriginalPositionAndShieldExpiryDoesNotGrantDarkArts()
    {
        using var a = new Arena(32);
        a.Begin();
        var player = a.Player;
        var first = a.Run.DamageTargets[0];
        Fire(a, 4, 29093);
        Assert.That(a.Run.Slot(4).Charges, Is.EqualTo(1));
        Assert.That(a.Run.Slot(4).Total, Is.EqualTo(16));
        Fire(a, 5, 29094);
        Assert.That(player.FindStatus(3037, player.GameObjectId), Is.Not.Null);
        player.SetPosition(new Vector3(0, 0, 14));
        a.Frames(1);
        Assert.That(player.FindStatus(3037, player.GameObjectId), Is.Null);
        Fire(a, 5, 29095);
        Assert.That(first.FindStatus(1345, player.GameObjectId), Is.Not.Null);
        a.Frames(160);
        Assert.That(player.FindStatus(1308, player.GameObjectId), Is.Null);
        Assert.That(player.FindStatus(3034, player.GameObjectId), Is.Null);
    }

    [Test]
    public void DarkKnightConfirmedBarrierBreakGrantsOneFreeShadowbringer()
    {
        using var a = new Arena(32);
        a.Begin(ActionLabDuty.Duel);
        Fire(a, 0, 29085);
        Fire(a, 4, 29093);
        a.Until(() => a.Player.FindStatus(3034, a.Player.GameObjectId) != null);
        uint before = a.Player.Health;
        Fire(a, 2, 29091);
        Assert.That(a.Player.Health, Is.EqualTo(before));
        Assert.That(a.Player.FindStatus(3034, a.Player.GameObjectId), Is.Null);
    }

    [Test]
    public void DarkKnightRefusedReleaseNeverChargesHealth()
    {
        using var a = new Arena(32);
        a.Begin();
        uint before = a.Player.Health;
        ((FakeBattleChara)a.Player.Proxy!).ActionEffectReceiptOverride = _ => 0;
        a.Press(ActionButton.Job3);
        a.Until(() => a.Run.State == LabState.Failed);
        Assert.That(a.Player.Health, Is.EqualTo(before));
        Assert.That(a.Player.FindStatus(3033, a.Player.GameObjectId), Is.Null);
    }

    [Test]
    public void BardWalkingCastAndPitchPerfectRestoreChargesAndSongsAccelerateWeaponskills()
    {
        using var a = new Arena(23);
        a.Begin();
        var run = a.Run;
        var first = Fire(a, 2, 41464);
        var parts = first.Targets!.Single().Effects!.Where(e => e.Type == 3).ToArray();
        Assert.That(parts.Length, Is.EqualTo(4));
        Assert.That(parts.Sum(e => (long)Amount(e)), Is.EqualTo(run.ActionDamage));
        Assert.That(run.Slot(2).Charges, Is.Zero);
        Assert.That(run.Slot(2).Total, Is.EqualTo(12));
        a.WaitFor(ActionButton.Light);
        a.Press(ActionButton.Light);
        a.Fake.PlayerInput.MovementInputActive = true;
        Assert.That(a.Player.Casting.ActionId, Is.EqualTo(29391));
        Assert.That(a.Player.Casting.Total, Is.EqualTo(1.5f));
        Assert.That(run.Slot(0).Remaining, Is.EqualTo(2.5f).Within(.001f));
        a.Player.SetPosition(new Vector3(.2f, 0, 4));
        a.Frames(24);
        Assert.That(run.Attacks, Is.EqualTo(1));
        a.Until(() => run.Attacks == 2);
        a.Fake.PlayerInput.MovementInputActive = false;
        Assert.That(a.Fake.BattleCharas.ActionEffects.Last(p => p.Effect.ActionId == 29391).Effect.AnimationLock, Is.EqualTo(.10f).Within(.001f));
        Assert.That(run.Slot(2).Remaining, Is.InRange(3.7f, 4.1f));
        Fire(a, 3, 29395);
        Assert.That(run.Slot(0).Action, Is.EqualTo(29392));
        Assert.That(a.Player.FindStatus(3137, a.Player.GameObjectId), Is.Not.Null);
        Fire(a, 0, 29392);
        Assert.That(run.Slot(2).Charges, Is.EqualTo(1));
        Assert.That(a.Player.FindStatus(3137, a.Player.GameObjectId), Is.Null);
        Fire(a, 1, 29393);
        Assert.That(run.Slot(1).Action, Is.EqualTo(29394));
        Assert.That(run.Kit.Next(false, run.Now).Windup, Is.EqualTo(1.275f).Within(.001f));
        Fire(a, 1, 29394);
        Assert.That(run.Slot(0).Total, Is.EqualTo(2.125f).Within(.001f));
        Assert.That(run.Slot(1).Total, Is.EqualTo(20));
        Fire(a, 6, 29401);
        Fire(a, 6, 41467);
        Assert.That(run.Slot(6).Total, Is.EqualTo(120));
        Assert.That(a.Player.FindStatus(4312, a.Player.GameObjectId), Is.Null);
    }

    [Test]
    public void DarkKnightPlungeClosesDistanceAndSouleaterHeals()
    {
        using var a = new Arena(32);
        a.Begin();
        var target = a.Run.DamageTargets[0];
        a.Run.SelectedTarget = target.GameObjectId.Id;
        a.Player.SetPosition(new Vector3(0, 0, 12));
        Fire(a, 3, 29092);
        a.Until(() => !a.Player.IsForcedMoving && a.Player.Position.Z < 5);
        Assert.That(target.FindStatus(1306, a.Player.GameObjectId), Is.Not.Null);
        a.Fake.BattleCharas.Player.Health -= 10000;
        foreach (uint id in new uint[] { 29085, 29086, 29087 }) Fire(a, 0, id);
        Assert.That(a.Run.Drained, Is.Positive);
        Assert.That(a.Run.Slot(3).Total, Is.EqualTo(12));
    }

    [Test]
    public void BardRepellingShotHoldsTheTargetAndEnablesInstantPitchPerfect()
    {
        using var a = new Arena(23);
        a.Begin();
        var target = a.Run.DamageTargets[0];
        a.Run.SelectedTarget = target.GameObjectId.Id;
        Fire(a, 4, 29399);
        a.Until(() => !a.Player.IsForcedMoving && a.Player.Position.Z > 12);
        Assert.That(target.FindStatus(1345, a.Player.GameObjectId), Is.Not.Null);
        Assert.That(a.Run.Kit.Next(false, a.Run.Now).Windup, Is.Zero);
        Fire(a, 0, 29392);
        Assert.That(a.Run.Slot(0).Action, Is.EqualTo(29391));
        Assert.That(a.Run.Landed, Is.EqualTo(2));
    }

    [Test]
    public void BardStepCancelsOnlyItsOwnCastAndPaeanProtectsOnce()
    {
        using var a = new Arena(23);
        a.Begin();
        var player = a.Player;
        a.Press(ActionButton.Light);
        a.Frames(5);
        Assert.That(player.Casting.IsCasting, Is.True);
        a.Press(ActionButton.Step);
        a.Frames(35);
        Assert.That(player.Casting.IsCasting, Is.False);
        Assert.That(a.Run.Attacks, Is.Zero);
        Fire(a, 5, 29400);
        player.AddStatus(1345, 5);
        a.Frames(1);
        Assert.That(player.FindStatus(1345), Is.Null);
        Assert.That(player.FindStatus(2178, player.GameObjectId), Is.Not.Null);
        player.AddStatus(1345, 5);
        a.Frames(1);
        Assert.That(player.FindStatus(1345), Is.Not.Null);
    }

    [Test]
    public void HighJumpAndElusiveJumpTravelAndGrantOnlyTheirOwnFollowUps()
    {
        using var a = new Arena();
        a.Begin();
        a.Player.SetPosition(new Vector3(0, 0, 11));
        var target = a.Run.DamageTargets[0];
        a.Run.SelectedTarget = target.GameObjectId.Id;
        Fire(a, 3, 29493);
        Assert.That(a.Player.FindStatus(3176, a.Player.GameObjectId), Is.Not.Null);
        a.Until(() => !a.Player.IsForcedMoving && a.Player.Position.Z < 5);
        Fire(a, 0, 29489);
        Assert.That(a.Player.FindStatus(3176, a.Player.GameObjectId), Is.Null);
        var from = a.Player.Position;
        Fire(a, 4, 29494);
        a.Until(() => !a.Player.IsForcedMoving && a.Player.Position.Z > 12);
        Assert.That(Vector3.Distance(a.Player.Position, from), Is.LessThanOrEqualTo(15.01f));
        Assert.That(a.Player.Position.Length(), Is.LessThan(ActionLabScenario.Radius));
        Assert.That(a.Player.FindStatus(3178, a.Player.GameObjectId), Is.Not.Null);
        Fire(a, 4, 29495);
        Assert.That(a.Player.FindStatus(3178, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Run.Slot(4).Action, Is.EqualTo(29494));
        Assert.That(a.Run.Landed, Is.EqualTo(3));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SkyHighLocksOtherActionsAndLandsOnceWithAShield(bool manual)
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        Fire(a, 6, 29497);
        Assert.That(run.OfferAction(29486), Is.False);
        Assert.That(run.Slot(6).Action, Is.EqualTo(29499));
        Assert.That(a.Player.FindStatus(3180, a.Player.GameObjectId), Is.Not.Null);
        if (manual) Fire(a, 6, 29499);
        a.Until(() => !run.Book.Rotation.Airborne);
        a.Frames(4);
        Assert.That(a.Fake.BattleCharas.ActionEffects.Count(p => p.Effect.ActionId == 29499), Is.EqualTo(1));
        Assert.That(run.Slot(6).Enabled, Is.False);
        Assert.That(run.Slot(6).Action, Is.EqualTo(29497));
        Assert.That(a.Player.FindStatus(3180, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Player.FindStatus(3181, a.Player.GameObjectId), Is.Not.Null);
        Assert.That(a.Fake.BattleCharas.Player.ShieldPercent, Is.Positive);
        Assert.That(a.Execute("restart").Succeeded, Is.True);
        Assert.That(a.Fake.BattleCharas.Player.ShieldPercent, Is.Zero);
        Assert.That(a.Player.FindStatus(3181, a.Player.GameObjectId), Is.Null);
        Assert.That(a.Run.Slot(6).Enabled, Is.True);
    }

    [Test]
    public void ChaoticSpringHealsForActualMissingHpAndARefusedReceiptDoesNotSettle()
    {
        using var a = new Arena();
        a.Begin();
        var run = a.Run;
        a.Fake.BattleCharas.Player.Health -= 101;
        var effect = Fire(a, 2, 29490);
        Assert.That(effect.Targets, Has.Count.EqualTo(2));
        var heal = effect.Targets!.Single(t => t.Id == a.Player.GameObjectId);
        Assert.That(Amount(heal.Effects!.Single(e => e.Type == 4)), Is.EqualTo(101));
        Assert.That(run.Drained, Is.EqualTo(101));
        Assert.That(a.Player.Health, Is.EqualTo(a.Player.MaxHealth));
        a.WaitFor(ActionButton.Light);
        var original = run.DamageTargets.Select(t => t.Health).ToArray();
        ((FakeBattleChara)a.Player.Proxy!).ActionEffectReceiptOverride = _ => 0;
        a.Press(ActionButton.Light);
        a.Until(() => run.State == LabState.Failed);
        Assert.That(run.DamageTargets.Select(t => t.Health), Is.EqualTo(original));
        Assert.That(run.ProjectHotbar, Is.False);
    }
}
