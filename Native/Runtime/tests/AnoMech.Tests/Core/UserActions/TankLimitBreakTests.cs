using AnoMech.Core.UserActions;

namespace AnoMech.Tests;

public class TankLimitBreakTests
{
    [TestCase(197u, 194, 10f)]
    [TestCase(198u, 195, 15f)]
    [TestCase(199u, 196, 8f)]
    [TestCase(4240u, 863, 8f)]
    [TestCase(4241u, 864, 8f)]
    [TestCase(17105u, 1931, 8f)]
    public void EveryTankActionGrantsTheSameStatusInClientAndPartyPaths(uint action, int status, float seconds)
    {
        Assert.That(TankLimitBreak.Actions[action], Is.EqualTo(new TankLimitBreak((ushort)status, seconds)));
        Assert.That(JobActions.Knows(action), Is.True);
    }

    [TestCase(0u)]
    [TestCase(200u)]
    [TestCase(203u)]
    [TestCase(206u)]
    [TestCase(16145u)]
    public void OtherActionsCannotGrantTankMitigation(uint action)
    {
        Assert.That(TankLimitBreak.Actions.ContainsKey(action), Is.False);
    }
}
