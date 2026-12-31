using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using NUnit.Framework;

namespace AnoMech.Tests;

[TestFixture]
public class PracticeJobOverrideTests
{
    [Test]
    public void BlockedNativeContextWinsOverTargetAndDeliveryChecks()
    {
        var access = new PracticeJobOverride.BenchmarkAccess("restoring", 21, true);
        Assert.That(access.CheckTarget(1, out var reason), Is.False);
        Assert.That(reason, Is.EqualTo("restoring"));
        Assert.That(access.CheckTarget(-1, out reason), Is.False);
        Assert.That(reason, Is.EqualTo("restoring"));
    }

    [TestCase(80)]
    [TestCase(90)]
    public void OnlyImmutableSoloBenchmarksAreSharedAcrossCatalogueReads(int level)
    {
        foreach (var job in CombatJobCatalog.Jobs)
        {
            Assert.That(PracticeJobProfile.TryGet(job.JobId, level, out var first), Is.True, job.Key);
            Assert.That(PracticeJobProfile.TryGet(job.JobId, level, out var second), Is.True, job.Key);
            Assert.That(second, Is.SameAs(first));
            Assert.That(first!.Globals, Is.InstanceOf<System.Collections.Immutable.IImmutableDictionary<uint, int>>());
            Assert.That(first.Globals[68], Is.EqualTo(job.JobId));
            Assert.That(first.Globals[72], Is.EqualTo(level));
            Assert.That(PracticeJobProfile.IsReviewed(first with
            {
                MaxHealth = first.MaxHealth + 1
            }), Is.False);
            Assert.That(PracticeJobProfile.IsReviewed(first with
            {
                Globals = new System.Collections.Generic.Dictionary<uint, int>()
            }), Is.False);
            Assert.That(PracticeJobProfile.IsReviewed(first), Is.True);
        }
    }

    [TestCase(-1, true, false)]
    [TestCase(0, true, true)]
    [TestCase(20, true, true)]
    [TestCase(21, true, false)]
    [TestCase(1, false, false)]
    public void EveryBenchmarkTargetRequiresAnInRangeSlotAndNativeDelivery(int index, bool bound, bool allowed)
    {
        var access = new PracticeJobOverride.BenchmarkAccess(null, 21, bound);
        Assert.That(access.CheckTarget(index, out var reason), Is.EqualTo(allowed));
        Assert.That(reason, Is.Not.Empty);
        if (index is < 0 or >= 21)
            Assert.That(reason, Is.EqualTo(PracticeJobOverride.BenchmarkAccess.InvalidIndex));
        else if (!bound)
            Assert.That(reason, Does.Contain("delivery"));
    }

    [TestCase(36u, 90)]
    [TestCase(19u, 100)]
    public void InvalidBenchmarkIsRejectedBeforeReadingAnyNativeContext(uint job, int level)
    {
        var practice = new PracticeJobOverride(() => throw new AssertionException("Unexpected native check."));
        Assert.That(practice.CanApply(job, level, out var reason), Is.False);
        Assert.That(reason, Does.Contain("standard"));
    }

    [TestCase(19u, PlayerAttribute.Strength, PlayerAttribute.AttackPower)]
    [TestCase(30u, PlayerAttribute.Dexterity, PlayerAttribute.AttackPower)]
    [TestCase(41u, PlayerAttribute.Dexterity, PlayerAttribute.AttackPower)]
    [TestCase(31u, PlayerAttribute.Dexterity, PlayerAttribute.AttackPower)]
    [TestCase(25u, PlayerAttribute.Intelligence, PlayerAttribute.AttackMagicPotency)]
    [TestCase(42u, PlayerAttribute.Intelligence, PlayerAttribute.AttackMagicPotency)]
    [TestCase(33u, PlayerAttribute.Mind, PlayerAttribute.AttackMagicPotency)]
    public void StandardJobBenchmarkUsesItsOwnPrimaryAndDerivedAttackAttribute(uint job, PlayerAttribute primary, PlayerAttribute attack)
    {
        Assert.That(PracticeJobProfile.Supports(job, 90), Is.True);
        Assert.That(PracticeJobProfile.TryGet(job, 90, out var profile), Is.True);
        var values = PracticeJobOverride.BenchmarkAttributes(profile!);
        Assert.That(values[(uint)primary], Is.EqualTo(profile!.Profile.MainStat));
        Assert.That(values[(uint)attack], Is.EqualTo(profile.Profile.MainStat));
        foreach (var other in new[] { PlayerAttribute.Strength, PlayerAttribute.Dexterity, PlayerAttribute.Intelligence, PlayerAttribute.Mind }.Where(a => a != primary))
            Assert.That(values.ContainsKey((uint)other), Is.False);
        Assert.That(PracticeJobProfile.Supports(36, 90), Is.False);
        Assert.That(PracticeJobProfile.Supports(job, 100), Is.False);
    }

    [TestCase(true, false, 0f, false, false, 1, 1)]
    [TestCase(false, true, 0f, false, false, 1, 1)]
    [TestCase(false, false, .01f, false, false, 1, 1)]
    [TestCase(false, false, float.NaN, false, false, 1, 1)]
    [TestCase(false, false, float.PositiveInfinity, false, false, 1, 1)]
    [TestCase(false, false, 0f, true, false, 1, 1)]
    [TestCase(false, false, 0f, false, true, 1, 1)]
    [TestCase(false, false, 0f, false, false, 2, 1)]
    public void NativePendingInputCannotBeTruncated(bool casting, bool queued, float lockTime, bool timed, bool ground, int used, int handled)
        => Assert.That(PracticeJobOverride.PendingInputRejection(casting, queued, lockTime, timed, ground, (ushort)used, (ushort)handled), Is.Not.Null);

    [Test]
    public void CompletedResponseWithNoActiveNativeInputPermitsPreflight()
        => Assert.That(PracticeJobOverride.PendingInputRejection(false, false, 0, false, false, 65535, 65535), Is.Null);

    [TestCase(24u)]
    [TestCase(28u)]
    public void ExplicitBenchmarkUpdatesOnlyReviewedCastingAndVitalsAttributes(uint job)
    {
        Assert.That(PracticeJobProfile.TryGet(job, 90, out var profile), Is.True);
        var attributes = PracticeJobOverride.BenchmarkAttributes(profile!);
        Assert.That(attributes.Count, Is.EqualTo(9));
        Assert.That(attributes[(uint)PlayerAttribute.Mind], Is.EqualTo(profile!.Profile.MainStat));
        Assert.That(attributes[(uint)PlayerAttribute.AttackMagicPotency], Is.EqualTo(profile.Profile.MainStat));
        Assert.That(attributes[(uint)PlayerAttribute.HealingMagicPotency], Is.EqualTo(profile.Profile.MainStat));
        Assert.That(attributes[(uint)PlayerAttribute.SpellSpeed], Is.EqualTo(profile.SpellSpeed));
        Assert.That(attributes[(uint)PlayerAttribute.Piety], Is.EqualTo(profile.Piety));
        Assert.That(attributes.ContainsKey((uint)PlayerAttribute.CriticalHit), Is.False);
        Assert.That(attributes.ContainsKey((uint)PlayerAttribute.DirectHitRate), Is.False);
        Assert.That(attributes.ContainsKey((uint)PlayerAttribute.Defense), Is.False);
        Assert.That(attributes.ContainsKey((uint)PlayerAttribute.MagicDefense), Is.False);
    }

    [TestCase(5f, true, 8f)]
    [TestCase(7f, false, 0f)]
    [TestCase(70f, false, 0f)]
    public void RestoreAdvancesOriginalCooldownInsteadOfRetainingPracticeCooldown(float passed, bool active, float elapsed)
    {
        var original = new RecastDetail { IsActive = true, Elapsed = 3, Total = 10 };
        var restored = PracticeJobOverride.RestoredRecast(original, passed);
        Assert.That(restored.IsActive, Is.EqualTo(active));
        Assert.That(restored.Elapsed, Is.EqualTo(elapsed));
        Assert.That(restored.Total, Is.EqualTo(10));
        Assert.That(original.Elapsed, Is.EqualTo(3));
    }
}
