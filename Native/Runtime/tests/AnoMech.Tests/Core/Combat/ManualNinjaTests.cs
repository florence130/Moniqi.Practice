using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class ManualNinjaTests
{
    private static Status NativeStatus(StatusSlot slot) => new()
    {
        StatusId = slot.StatusId, Param = slot.Param, RemainingTime = slot.RemainingTime,
        SourceObject = new() { ObjectId = slot.SourceEntityId }
    };

    [Test, Combinatorial]
    public void EachTenChiJinRouteStartsWithThreeShurikens([Values(90, 100)] int level,
        [Values("123", "132", "213", "231", "312", "321")] string order)
    {
        using var p = new ManualJobPractice(level, 30);
        p.Use(7403, 7403, true, 0, checkEffect: false);
        // Inspect the very first visible frame, before any sign, including the animation lock.
        var elapsed = 0d;
        while (elapsed < 1 && !p.Fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId == 1186))
        {
            p.Wait(.05);
            elapsed += .05;
        }
        p.Status(1186, 0);
        p.Wait(1.05 - elapsed);
        p.Effect(1, 7403);
        p.Status(1186, 0);
        Assert.That(p.Model.Resource("TENRI_JINDO_READY"), Is.EqualTo(level == 100 ? 1 : 0));
        uint[] buttons = [2259, 2261, 2263];
        var tracker = 0;
        for (var step = 0; step < 3; step++)
        {
            var sign = order[step] - '1';
            for (var i = 0; i < 3; ++i)
            {
                var expected = (uint)(18873 + step * 3 + i);
                var selected = p.Model.SelectManualAction(buttons[i], allowQueue: false);
                if (order[..step].Contains((char)('1' + i))) Assert.That(selected, Is.Null);
                else Assert.That(selected?.ActionId, Is.EqualTo(expected), $"Step {step} sign {i + 1}");
            }
            var action = (uint)(18873 + step * 3 + sign);
            var issued = order[0] == '2' ? buttons[sign] : action;
            // Hyoton can land (1.16s) after the next sign is already available (1s).
            p.Use(issued, action, action == 18880, step == 2 ? 1.65 : 1.1, checkEffect: false);
            tracker |= (sign + 1) << (2 * step);
            p.Status(1186, step == 2 ? null : tracker);
            Assert.That(p.Model.SelectManualAction(action), Is.Null, "A used replacement cannot fire twice.");
            p.Status(496, null);
        }
        for (var i = 0; i < 3; i++) p.Effect((ushort)(2 + i), (uint)(18873 + 3 * i + order[i] - '1'));
        Assert.That(p.Model.Resource("MUDRA_TRACKER"), Is.Zero);
        Assert.That(p.Model.Resource("TEN_CHI_JIN"), Is.Zero);
        Assert.That(p.Runtime.Results.Count(r => r.ActionId is >= 18873 and <= 18881 && r.AppliedDelta > 0),
            Is.GreaterThanOrEqualTo(order.EndsWith('2') ? 2 : 3));
        if (order.EndsWith('2')) Assert.That(p.Model.Resource("DOTON"), Is.Positive);
    }

    [TestCase(90), TestCase(100)]
    public void InterruptedSequenceExpiresBeforeNextOrdinaryMudra(int level)
    {
        using var p = new ManualJobPractice(level, 30);
        p.Use(7403, 7403, true, 1.05);
        p.Use(18873, 18873, false, 1.1);
        p.Use(18877, 18877, false, 4.3);
        p.Status(1186, null);
        Assert.That(p.Model.Resource("TEN_CHI_JIN"), Is.Zero);
        Assert.That(p.Model.Resource("MUDRA_TRACKER"), Is.Zero);
        p.Use(2259, 2259, true, .65);
        p.Status(496, 1);
    }

    [TestCase(90, 39728u, 10604), TestCase(100, 49235u, 10710)]
    public void QuickMedicineReleasesOnceAndOnlyBoostsHitsInsideTheGrant(int level, uint item, int parameter)
    {
        using var p = new ManualJobPractice(level, 30);
        decimal Strike()
        {
            p.Use(2240, 2240, false, 2.6);
            return p.Runtime.Results.Last(r => r.ActionId == 2240 && r.AppliedDelta > 0).CalculationSteps!["medicineMainStatBonus"];
        }
        int Doses() => p.Fake.BattleCharas.ActionEffects.Count(e => e.Source == p.Player.EntityId && e.Effect.ActionId == 846);
        Assert.That(Strike(), Is.Zero);
        Assert.That(p.Runtime.QuickMedicineItem, Is.EqualTo(item));
        p.Runtime.ObserveAccepted(new(PlayerActionStep.Resolved, ActionType.Item, 1, p.Player.GameObjectId.Id, SourceSequence: 70));
        Assert.That(Doses(), Is.Zero);
        Assert.That(p.Runtime.QuickMedicineCooldown, Is.Zero);
        Assert.That(p.Runtime.TryUseQuickMedicine(out var reason), Is.True, reason);
        var action = p.Fake.BattleCharas.ActionEffects.Single(e => e.Source == p.Player.EntityId && e.Effect.ActionId == 846).Effect;
        Assert.That(action.SpellId, Is.EqualTo(846));
        Assert.That(action.AnimationTarget, Is.EqualTo(p.Player.GameObjectId));
        Assert.That(action.Targets!.Single().Effects, Is.Null.Or.Empty, "Presentation cannot add a combo or a second effect.");
        Assert.That(action.SourceSequence, Is.Zero);
        Assert.That(p.Runtime.QuickMedicineCooldown, Is.EqualTo(270).Within(.05));
        p.Wait(.5);
        p.Status(49, null);
        p.Wait(.35);
        p.Status(49, parameter);
        Assert.That(p.Model.Resource("TINCTURE"), Is.EqualTo(1));
        var slot = p.Fake.BattleCharas.Player.Statuses.Values.Single(s => s.StatusId == 49);
        Assert.That(slot.RemainingTime, Is.InRange(29f, 30.1f));
        Assert.That(slot.Param, Is.EqualTo(parameter));
        Assert.That(CombatAttributeReader.DecodeConsumable(49, slot.Param), Is.EqualTo(new CombatConsumableSelection(item, true)));
        var guard = new PracticeJobOverride(() => true);
        bool Matches(StatusSlot value) => guard.ValidatePracticeConsumables(p.Player, p.Player.EntityId, [NativeStatus(value)], .05f) == null;
        Assert.That(Matches(slot), Is.True);
        Assert.That(Matches(slot with { Param = 1 }), Is.False);
        Assert.That(Matches(slot with { SourceEntityId = p.Dummy.EntityId }), Is.False);
        Assert.That(Matches(slot with { StatusId = 48 }), Is.False);
        Assert.That(Matches(slot with { RemainingTime = float.NaN }), Is.False);
        Assert.That(Matches(slot with { RemainingTime = 0 }), Is.False);
        Assert.That(Matches(slot with { RemainingTime = 31 }), Is.False);
        Assert.That(p.Runtime.TryUseQuickMedicine(out _), Is.False);
        p.Runtime.ObserveAccepted(new(PlayerActionStep.Resolved, ActionType.Item, item, p.Player.GameObjectId.Id, SourceSequence: 71));
        Assert.That(Doses(), Is.EqualTo(1));
        Assert.That(Strike(), Is.Positive);
        p.Wait(27.5);
        p.Status(49, null);
        Assert.That(Matches(slot), Is.False);
        Assert.That(p.Fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId == 49), Is.False);
        Assert.That(p.Runtime.QuickMedicineCooldown, Is.InRange(238d, 240d));
        Assert.That(Strike(), Is.Zero);
        Assert.That(Doses(), Is.EqualTo(1));
        p.Player.AddStatus(49, 30f, parameter, true, p.Player.GameObjectId);
        Assert.That(Matches(slot), Is.False, "An unowned status with the same id and parameter must not pass.");
    }

    [Test]
    public void DsrMedicineRequiresAnUnbrokenOwnedCountdownEvenWhenTheSimulationClockIsPaused()
    {
        using var p = new ManualJobPractice(90, 30);
        Assert.That(p.Runtime.TryUseQuickMedicine(out var reason), Is.True, reason);
        p.Wait(.85);
        var slot = p.Fake.BattleCharas.Player.Statuses.Values.Single(s => s.StatusId == 49);
        var guard = new PracticeJobOverride(() => true);
        Status At(float seconds) => NativeStatus(slot with { RemainingTime = seconds });
        string? Check(params Status[] rows) => guard.ValidatePracticeConsumables(p.Player, p.Player.EntityId, rows, .02f);
        Assert.That(Check(At(0)), Is.Not.Null, "A new permanent status is not a countdown.");
        Assert.That(Check(At(29)), Is.Null);
        Assert.That(Check(At(0)), Is.Not.Null, "A sudden jump to zero must still trip.");
        Assert.That(Check(At(.01f)), Is.Null);
        Assert.That(Check(At(-1)), Is.Not.Null, "A large negative jump must still trip.");
        Assert.That(Check(At(.01f)), Is.Null);
        Assert.That(Check(default, At(0)), Is.Not.Null, "A different slot cannot borrow the countdown.");
        Assert.That(Check(At(.01f)), Is.Null);
        Assert.That(Check(), Is.Null);
        Assert.That(Check(At(0)), Is.Not.Null, "An empty list retires the observation.");
        Assert.That(Check(At(.01f)), Is.Null);
        Assert.That(Check(At(0), At(0)), Does.Contain("duplicate"));
        Assert.That(Check(At(.01f), NativeStatus(slot with { StatusId = 48 })), Does.Contain("food"));
        Assert.That(Check(At(.01f)), Is.Null);
        Assert.That(Check(At(0)), Is.Null);
        Assert.That(Check(At(-.02f)), Is.Null);
        Assert.That(Check(NativeStatus(slot with { RemainingTime = 0, SourceEntityId = p.Dummy.EntityId })), Is.Not.Null);
        Assert.That(Check(At(.01f)), Is.Null);
        p.Player.AddStatus(49, 30f, slot.Param, true, p.Player.GameObjectId);
        Assert.That(Check(At(0)), Is.Not.Null, "An unowned reapplication cannot inherit the earlier grant.");
    }

    [TestCase(90), TestCase(100)]
    public void BunshinShowsOnlyTheBuffAndConsumesOneStackPerStrike(int level)
    {
        using var p = new ManualJobPractice(level, 30);
        for (var i = 0; i < 10; ++i) p.Use(2240, 2240, false, 2.6);
        p.Use(16493, 16493, true, 1);
        p.Status(1954, 5);
        Assert.That(p.Player.FindStatus(2723, p.Player.GameObjectId), Is.Not.Null);
        Assert.That(CombatJobModelBridge.RoomGroundRule("NIN", 16493, (byte)level), Is.Null);
        for (var i = 1; i <= 5; ++i)
        {
            var fields = new List<RoomGroundView>();
            p.Model.CollectRoomFields(fields);
            Assert.That(fields, Is.Empty);
            p.Use(2240, 2240, false, 2.6);
            p.Status(1954, i == 5 ? null : 5 - i);
            Assert.That(p.Model.SettledPetHits, Is.EqualTo(i));
        }
    }
}
