using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class NpcComboRotationTests
{
    [TestCase(19u, new uint[] { 9, 15, 3539, 9 }, new int[] { 200, 300, 400, 200 })]
    [TestCase(21u, new uint[] { 31, 37, 42, 31 }, new int[] { 200, 300, 440, 200 })]
    [TestCase(22u, new uint[] { 75, 78, 25771, 3554, 36952, 16479, 78 }, new int[] { 230, 280, 400, 300, 400, 280, 280 })]
    public void SuccessfulDirectBranchUsesReviewedLevel90ActionsAndRealSelectedPredecessor(uint job, uint[] ids, int[] potency)
    {
        var state = new NpcComboRotation();
        for (var i = 0; i < ids.Length; i++)
        {
            var plan = state.Preview(job, 90, i * 2.5);
            Assert.That(plan.Supported, Is.True, plan.Reason);
            Assert.That(plan.Action.ActionId, Is.EqualTo(ids[i]));
            Assert.That(plan.Action.Potency, Is.EqualTo(potency[i]));
            var opener = ids[i] is 9 or 31 or 75 or 16479;
            Assert.That(plan.ActiveComboActionId, Is.EqualTo(opener ? 0u : ids[i - 1]));
            Assert.That(NpcComboRotation.TryGetSpec(plan, out var spec), Is.True);
            Assert.That(spec!.ComboActionId, Is.EqualTo(plan.ActiveComboActionId));
            Assert.That(spec.Effects.Single().RequiredComboActionId, Is.EqualTo(opener ? (uint?)null : ids[i - 1]));
            Assert.That(spec.Effects.Single().TryResolvePotency(new Dictionary<uint, int>(), out var p, out _), Is.True);
            Assert.That(p, Is.EqualTo(potency[i]));
            Assert.That(spec.FullActionModelled, Is.False);
            Assert.That(state.Commit(plan, plan.PreparedAt), Is.True);
        }
    }

    [Test]
    public void PreviewOrCancellationDoesNotAdvanceOrConsumeDraconianFire()
    {
        var state = new NpcComboRotation();
        for (var i = 0; i < 5; i++)
        {
            var p = state.Preview(22, 90, i * 2.5);
            Assert.That(state.Commit(p, p.PreparedAt), Is.True);
        }
        var revision = state.Revision;
        var first = state.Preview(22, 90, 12.5);
        var canceled = state.Preview(22, 90, 13);
        Assert.That(first.Action.ActionId, Is.EqualTo(16479));
        Assert.That(canceled.Action.ActionId, Is.EqualTo(16479));
        Assert.That(state.Revision, Is.EqualTo(revision));
        Assert.That(state.Commit(canceled, 13), Is.True);
        Assert.That(state.DraconianFireExpiresAt, Is.Zero);
        Assert.That(state.Commit(first, 14), Is.False);
    }

    [Test]
    public void ComboExpirationUsesSuccessfulApplicationRatherThanRepeatedPreviews()
    {
        var state = new NpcComboRotation();
        var opener = state.Preview(21, 90, 0);
        Assert.That(state.Commit(opener, 2), Is.True);
        Assert.That(state.ComboExpiresAt, Is.EqualTo(32));
        Assert.That(state.Preview(21, 90, 31.99).Action.ActionId, Is.EqualTo(37));
        Assert.That(state.Preview(21, 90, 32).Action.ActionId, Is.EqualTo(31));
        Assert.That(state.Revision, Is.EqualTo(1));
    }

    [Test]
    public void SelectedContinuationIsFrozenBeforeEmissionRatherThanCanceledDuringProjectileTravel()
    {
        var state = new NpcComboRotation();
        Assert.That(state.Commit(state.Preview(19, 90, 0), 0), Is.True);
        var release = state.Preview(19, 90, 29.9);
        Assert.That(release.Action.ActionId, Is.EqualTo(15));
        Assert.That(state.Commit(release, 31), Is.True);
        Assert.That(state.Preview(19, 90, 32).Action.ActionId, Is.EqualTo(3539));
        Assert.That(state.ComboExpiresAt, Is.EqualTo(61));
    }

    [Test]
    public void DraconianFireExpiresAtThirtySecondsWithoutConsumingCanceledStarter()
    {
        var state = new NpcComboRotation();
        for (var i = 0; i < 5; i++) Assert.That(state.Commit(state.Preview(22, 90, i * 2.5), i * 2.5), Is.True);
        Assert.That(state.DraconianFireExpiresAt, Is.EqualTo(40));
        Assert.That(state.Preview(22, 90, 39.99).Action.ActionId, Is.EqualTo(16479));
        var expired = state.Preview(22, 90, 40);
        Assert.That(expired.Action.ActionId, Is.EqualTo(75));
        Assert.That(expired.ActiveComboActionId, Is.Zero);
    }

    [Test]
    public void SnapPunchGetsItsFlankPotencyAfterTheRealFormSequence()
    {
        Assert.That(NpcCombatPresets.TryGet(20, out var monk), Is.True);
        var state = new NpcOrdinaryState();
        Assert.That(state.Commit(state.Prepare(monk!, elapsedSeconds: 0)), Is.True);
        Assert.That(state.Commit(state.Prepare(monk!, elapsedSeconds: 2)), Is.True);
        var snap = state.Prepare(monk!, elapsedSeconds: 4);
        Assert.That(snap.ActionId, Is.EqualTo(56));
        Assert.That(NpcOrdinaryState.TryGetFallbackSpec(snap, out var spec, out var reason), Is.True, reason);
        Assert.That(spec!.Effects.Single().PotencyExpression, Is.EqualTo("330"));
    }

    [Test]
    public void FangAndClawGetsItsFlankPotencyWithoutAPose()
    {
        var state = new NpcComboRotation();
        for (var i = 0; i < 3; i++) Assert.That(state.Commit(state.Preview(22, 90, i * 2.5), i * 2.5), Is.True);
        var fang = state.Preview(22, 90, 7.5);
        Assert.That(fang.Supported, Is.True);
        Assert.That(fang.Action.Potency, Is.EqualTo(300));
        Assert.That(state.Revision, Is.EqualTo(3));
    }

    [Test]
    public void DuplicateForeignAndResetStalePlansCannotCommit()
    {
        var state = new NpcComboRotation(); var other = new NpcComboRotation();
        var plan = state.Preview(21, 90, 0);
        Assert.That(other.Commit(plan, 0), Is.False);
        Assert.That(state.Commit(plan, 0), Is.True);
        Assert.That(state.Commit(plan, 0), Is.False);
        var old = state.Preview(21, 90, 2.5);
        state.Reset();
        Assert.That(state.Commit(old, 2.5), Is.False);
        Assert.That(state.Preview(19, 90, 0).Action.ActionId, Is.EqualTo(9));
    }

    [Test]
    public void JobLevelAndClockMustBeValidAndInvalidCommitDoesNotMutate()
    {
        var state = new NpcComboRotation();
        Assert.That(state.Preview(23, 90, 0).Supported, Is.False);
        Assert.That(state.Preview(21, 94, 0).Supported, Is.False);
        Assert.That(state.Preview(21, 90, double.NaN).Supported, Is.False);
        Assert.That(state.Preview(21, 90, -1).Supported, Is.False);
        var plan = state.Preview(21, 90, 2);
        Assert.That(state.Commit(plan, 1), Is.False);
        Assert.That(state.Commit(plan, double.PositiveInfinity), Is.False);
        Assert.That(state.Revision, Is.Zero);
        Assert.That(state.Commit(plan, 2), Is.True);
        Assert.That(state.Preview(21, 90, 1).Supported, Is.False);
        Assert.That(state.Preview(19, 90, 3).Supported, Is.False);
    }

    [Test]
    public void MissingCompanionEffectsAreExplicitAndNoBuffOrDotBranchIsSelected()
    {
        var state = new NpcComboRotation();
        Assert.That(state.Commit(state.Preview(21, 90, 0), 0), Is.True);
        var maim = state.Preview(21, 90, 2.5);
        Assert.That(maim.UnimplementedCompanionEffects.Single(), Does.Contain("+10"));
        Assert.That(state.Commit(maim, 2.5), Is.True);
        var path = state.Preview(21, 90, 5);
        Assert.That(path.UnimplementedCompanionEffects.Single(), Does.Contain("250"));
        Assert.That(path.Action.ActionId, Is.EqualTo(42));
        state.Reset();
        Assert.That(state.Commit(state.Preview(19, 90, 0), 0), Is.True);
        var riot = state.Preview(19, 90, 2.5);
        Assert.That(riot.UnimplementedCompanionEffects.Single(), Does.Contain("does not specify"));
    }

    [Test]
    public void EmbeddedDescriptionsExactlyMatchPinnedInstalledCnRowsIncludingHiddenAndUpgradedActions()
    {
        DirectoryInfo? folder = new(TestContext.CurrentContext.TestDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, NpcComboRotation.Evidence))) folder = folder.Parent;
        Assert.That(folder, Is.Not.Null, "Pinned CN action evidence must be available.");
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder!.FullName, NpcComboRotation.Evidence)));
        Assert.That(document.RootElement.GetProperty("GameVersion").GetString(), Is.EqualTo(NpcComboRotation.GameVersion));
        var rows = document.RootElement.GetProperty("Rows").EnumerateArray().ToDictionary(row => row.GetProperty("Id").GetUInt32());
        foreach (var job in new uint[] { 19, 21, 22 })
        {
            var state = new NpcComboRotation();
            for (var i = 0; i < 7; i++)
            {
                var plan = state.Preview(job, 90, i * 2.5);
                Assert.That(NpcComboRotation.TryGetSpec(plan, out var spec), Is.True);
                var row = rows[plan.Action.ActionId];
                Assert.That(spec!.Effects.Single().Source.RawExpression, Is.EqualTo(row.GetProperty("DescriptionMacro").GetString()));
                Assert.That(plan.Action.BaseRecastMilliseconds, Is.EqualTo(row.GetProperty("Fields").GetProperty("Recast100ms").GetInt32() * 100));
                Assert.That(plan.Action.CooldownGroup, Is.EqualTo(row.GetProperty("Fields").GetProperty("CooldownGroup").GetInt32()));
                Assert.That(state.Commit(plan, plan.PreparedAt), Is.True);
            }
        }
        Assert.That(rows[16479].GetProperty("Fields").GetProperty("IsPlayerAction").GetBoolean(), Is.False);
        Assert.That(rows[3554].GetProperty("Fields").GetProperty("ActionCombo").GetInt32(), Is.EqualTo(84));
    }

    [Test]
    public void ReferenceComboWindowIsExplicitlyConfigurableWithoutChangingDraconianFireDuration()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new NpcComboRotation(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NpcComboRotation(double.NaN));
        var state = new NpcComboRotation(10);
        Assert.That(state.Commit(state.Preview(21, 90, 0), 0), Is.True);
        Assert.That(state.Preview(21, 90, 10).Action.ActionId, Is.EqualTo(31));
    }
}
