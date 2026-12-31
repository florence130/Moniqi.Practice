using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PracticeRepairTests
{
    [TestCase(ActionType.GeneralAction, 6u, true, true, true)]
    [TestCase(ActionType.GeneralAction, 6u, true, false, false)]
    [TestCase(ActionType.GeneralAction, 6u, false, true, false)]
    [TestCase(ActionType.GeneralAction, 7u, true, true, false)]
    [TestCase(ActionType.Action, 6u, true, true, false)]
    public void OnlyRejectRepairDuringAnOwnedPractice(ActionType type, uint id, bool contained, bool running, bool blocked)
        => Assert.That(LocalPlayerInputHooks.IsPracticeRepair(type, id, contained, running, inInstance: false), Is.EqualTo(blocked));

    [Test]
    public void RepairIsBlockedBeforePartySelectionAndBetweenPullsButReleasedOnExit()
    {
        static bool Blocked(bool contained, bool running, bool inInstance) =>
            LocalPlayerInputHooks.IsPracticeRepair(ActionType.GeneralAction, 6u, contained, running, inInstance);
        Assert.That(Blocked(true, false, true), Is.True, "Entrance before party selection");
        Assert.That(Blocked(true, true, true), Is.True, "Active pull");
        Assert.That(Blocked(true, false, true), Is.True, "Ended pull in the practice instance");
        Assert.That(Blocked(true, false, false), Is.False, "Map unloaded during exit");
        Assert.That(Blocked(false, true, true), Is.False, "Containment ended before stale session cleanup");
        Assert.That(Blocked(false, false, false), Is.False, "Inn");
        Assert.That(LocalPlayerInputHooks.IsPracticeRepair(ActionType.Action, 6u, true, false, true), Is.False);
    }
}
