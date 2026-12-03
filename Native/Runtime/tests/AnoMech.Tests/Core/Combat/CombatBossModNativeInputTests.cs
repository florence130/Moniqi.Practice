using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class CombatBossModNativeInputTests
{
    [Test]
    public void BossModBattleWeaveDoesNotRequireOrFabricateAnEarlierDamageAcknowledgement()
    {
        var driver = new CombatAutomaticInput();
        ushort used = 10, handled = 10;
        (bool, ushort, ushort)? Submit() { var before = used; used++; return (true, before, used); }
        driver.Tick(0, CombatBossModBlm90.NativeInputReady(CombatBossModBlm90.NativeInputProfile90, false, false, 0, false, false), Submit);
        driver.Tick(.3f, CombatBossModBlm90.NativeInputReady(CombatBossModBlm90.NativeInputProfile90, false, false, .3f, false, false), Submit);
        Assert.That(driver.Accepted, Is.EqualTo(1));
        Assert.That(PracticeJobOverride.PendingInputRejection(false, false, 0, false, false, used, handled), Is.Not.Null);
        driver.Tick(.8f, CombatBossModBlm90.NativeInputReady(CombatBossModBlm90.NativeInputProfile90, false, false, 0, false, false), Submit);
        Assert.That(driver.Accepted, Is.EqualTo(2));
        Assert.That(used, Is.EqualTo(12)); Assert.That(handled, Is.EqualTo(10));
        Assert.That(driver.Failure, Is.Null);
        Assert.That(PracticeJobOverride.PendingInputRejection(false, false, 0, false, false, used, handled), Is.Not.Null,
            "The job-change/restoration gate remains strict.");
    }

    [Test]
    public void BossModBattleNativeCastQueueAndTargetingStillBlockSubmission()
    {
        var driver = new CombatAutomaticInput();
        (bool, ushort, ushort)? Unexpected() => throw new AssertionException("A native owner was bypassed.");
        var time = 0f;
        foreach(var (cast, queue, animation, managed, area) in new[] {
            (true, false, 0f, false, false), (false, true, 0f, false, false),
            (false, false, 0f, true, false), (false, false, 0f, false, true),
            (false, false, float.NaN, false, false) })
            driver.Tick(time++, CombatBossModBlm90.NativeInputReady(CombatBossModBlm90.NativeInputProfile90, cast, queue, animation, managed, area), Unexpected);
        Assert.That(driver.Accepted, Is.Zero); Assert.That(driver.Failure, Is.Null);
    }
}
