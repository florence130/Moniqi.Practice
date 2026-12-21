using AnoMech.Core.Native.Implementations;
using Dalamud.Game.ClientState.Conditions;

namespace AnoMech.Tests;

public sealed class ZoneEntryConditionTests
{
    [Test]
    public void DisconnectExplainsTheSafetyStopAndKeepsTheDiagnosticPath()
    {
        var message = ZoneControl.SafetyStopMessage("logout", "fatal.txt", 90002);
        Assert.That(message, Does.Contain("连接已中断（90002）").And.Contain("重新登录").And.Contain("关闭游戏").And.Contain("fatal.txt"));
    }

    [TestCase(null)]
    [TestCase(0)]
    [TestCase(90001)]
    public void OtherStopsKeepTheSpecificReasonWithoutDiagnosingANetworkFailure(int? code)
    {
        var message = ZoneControl.SafetyStopMessage("test reason", null, code);
        Assert.That(message, Does.Contain("test reason").And.Contain("dalamud.log").And.Not.Contain("90002"));
    }

    [TestCase(ConditionFlag.Casting)]
    [TestCase(ConditionFlag.Casting87)]
    [TestCase(ConditionFlag.Occupied)]
    [TestCase(ConditionFlag.InDutyQueue)]
    public void ReportsTheActiveConditionAlongsideNormalConditions(ConditionFlag blocking)
    {
        Assert.That(ZoneControl.FirstEntryBlockingCondition(flag => flag == ConditionFlag.NormalConditions || flag == blocking),
            Is.EqualTo(blocking));
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public unsafe void VerifiedInnReturnReleasesOnlyCastingBitsRaisedDuringPractice(bool first, bool second)
    {
        var flags = new FFXIVClientStructs.FFXIV.Client.Game.Conditions { Casting = first, Casting87 = second, Occupied = true };
        var inn = new ZoneControl.InnCastConditions(17, false, false);
        Assert.That(inn.Release(17, false, false, &flags), Is.True);
        Assert.That((flags.Casting, flags.Casting87, flags.Occupied), Is.EqualTo((false, false, true)));
        Assert.That(inn.Release(17, false, false, &flags), Is.False);
    }

    [TestCase(18u, false, false)]
    [TestCase(17u, true, false)]
    [TestCase(17u, false, true)]
    public unsafe void DifferentActorOrUnfinishedCastKeepsItsConditions(uint actor, bool actorCast, bool managerCast)
    {
        var flags = new FFXIVClientStructs.FFXIV.Client.Game.Conditions { Casting = true, Casting87 = true };
        var inn = new ZoneControl.InnCastConditions(17, false, false);
        Assert.That(inn.Release(actor, actorCast, managerCast, &flags), Is.False);
        Assert.That(flags.Casting && flags.Casting87, Is.True);
    }

    [Test]
    public unsafe void EntryBaselineAndOtherConditionsArePreserved()
    {
        var flags = new FFXIVClientStructs.FFXIV.Client.Game.Conditions { Casting = true, Casting87 = true, Occupied = true };
        var inn = new ZoneControl.InnCastConditions(17, true, false);
        Assert.That(inn.Release(17, false, false, &flags), Is.True);
        Assert.That((flags.Casting, flags.Casting87, flags.Occupied), Is.EqualTo((true, false, true)));
    }

    [TestCase(123u, .1f, 2f, true)]
    [TestCase(123u, 2f, 2f, false)]
    [TestCase(0u, 0f, 0f, false)]
    [TestCase(123u, float.NaN, 2f, true)]
    public void ActionManagerMustHaveFinishedItsCast(uint action, float elapsed, float total, bool active)
        => Assert.That(ZoneControl.ManagerCastInProgress(action, elapsed, total), Is.EqualTo(active));

    [Test]
    public void NormalConditionsAllowEntryAndMultipleFlagsFollowExistingGateOrder()
    {
        Assert.That(ZoneControl.FirstEntryBlockingCondition(flag => flag == ConditionFlag.NormalConditions), Is.Null);
        Assert.That(ZoneControl.FirstEntryBlockingCondition(flag => flag is ConditionFlag.Casting or ConditionFlag.Occupied),
            Is.EqualTo(ConditionFlag.Casting));
    }
}
