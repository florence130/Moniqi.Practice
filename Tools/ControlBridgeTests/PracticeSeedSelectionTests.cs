using Moniqi.Desktop;
using NUnit.Framework;

public sealed class PracticeSeedSelectionTests
{
    [Test]
    public void EditedAndRolledSeedsSurviveAnOlderLiveSnapshot()
    {
        var selection = new PracticeSeedSelection();
        Assert.That(selection.Resolve(123, false, "2026"), Is.EqualTo((false, 123)));
        selection.Edit(true);
        Assert.That(selection.Resolve(123, false, "456"), Is.EqualTo((true, 456)));
        Assert.That(selection.Resolve(123, false, ""), Is.EqualTo((true, 0)));
        selection.Edit(false);
        Assert.That(selection.Resolve(123, true, "789"), Is.EqualTo((true, 789)));
        Assert.That(selection.Resolve(789, true, "789"), Is.EqualTo((false, 789)));
        Assert.That(selection.Resolve(0, true, "456"), Is.EqualTo((true, 456)));
    }

    [Test]
    public void RerollWaitsForItsOwnSeedAndRespectsNewEditsAndRandomMode()
    {
        var selection = new PracticeSeedSelection();
        selection.Submitted("a", 234, true);
        Assert.That(selection.Observe("completed", 123), Is.Null);
        Assert.That(selection.Waiting, Is.True);
        Assert.That(selection.Observe("completed", 234), Is.EqualTo(234));
        Assert.That(selection.Waiting, Is.False);
        selection.Submitted("b", 345, false);
        Assert.That(selection.Observe("completed", 345), Is.Null);
        Assert.That(selection.Resolve(345, false, "234"), Is.EqualTo((false, 345)));
        selection.Submitted("c", 456, true);
        selection.Edit(true);
        Assert.That(selection.Waiting, Is.False);
        Assert.That(selection.Observe("completed", 456), Is.Null);
        Assert.That(selection.Resolve(456, true, "567"), Is.EqualTo((true, 567)));
        selection.Submitted("d", 678, true);
        Assert.That(selection.Observe("failed", 456), Is.Null);
        Assert.That(selection.Waiting, Is.False);
        selection.Submitted("e", 789, true);
        selection.CancelRequest();
        Assert.That(selection.Waiting, Is.False);
        Assert.That(selection.Observe("completed", 789), Is.Null);
        selection.Submitted("f", 890, true);
        Assert.That(selection.Observe("completed", 789, 30), Is.Null);
        Assert.That(selection.Waiting, Is.True);
        Assert.That(selection.Observe("completed", 901, 31), Is.Null);
        Assert.That(selection.Waiting, Is.False);
    }
}
