using System.Numerics;
using AnoMech.Cn;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using NUnit.Framework;

namespace AnoMech.Tests;

public class UnavailablePracticeZoneTests
{
    [Test]
    public void UnsupportedImageKeepsTheZoneServiceUsableThroughLeaveAndReentry()
    {
        // A different image stays outside the legacy adapter even after the packaged reference changes.
        var release = CnClientRelease.Current;
        var reference = release.KeepaliveReference.ExecutableSha256;
        var otherImage = (reference[0] == '0' ? '1' : '0') + reference[1..];
        var reason = release.LegacyZoneUnavailableReason(otherImage);
        Assert.That(reason, Is.Not.Null.And.Not.Empty);
        bool inInn = true;
        using IZoneControl zone = new UnavailablePracticeZone(reason!, () => inInn);
        Assert.That(zone.IsInInn(), Is.True);
        Assert.That(zone.StartBlockedReason(out var settling), Is.EqualTo(reason));
        Assert.That(settling, Is.Null);
        Assert.That(zone.Enter(1238, Vector3.Zero), Is.False);
        Assert.That(zone.IsReady(1238), Is.False);
        zone.TickGuard();
        zone.Revert();
        inInn = false;
        Assert.That(zone.IsInInn(), Is.False);
        Assert.That(zone.Enter(968, Vector3.Zero), Is.False);
        Assert.That(zone.IsActive, Is.False);
    }
}
