using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace AnoMech.Tests;

public sealed unsafe class BattleCharaModelReadinessTests
{
    [TestCase(0x43, 3, 0x40, true)]
    [TestCase(0x4B, 3, 0x40, true)]
    [TestCase(0x43, 0, 0x40, false)]
    [TestCase(0x4B, 1, 0x40, false)]
    [TestCase(0x4B, 2, 0x40, false)]
    [TestCase(0x4B, 4, 0x40, false)]
    [TestCase(0x4B, 15, 0x40, false)]
    [TestCase(0x4B, 3, 0, false)]
    [TestCase(0x43, 3, 0xFB, true)]
    public void RealTypedModelReadinessRequiresStreamingAndNativePermissionInsteadOfCulling(
        byte drawFlags, byte loadState, byte targetableFlags, bool expected)
    {
        BattleChara actor = default;
        DrawObject draw = default;
        actor.TargetableStatus = (ObjectTargetableFlags)targetableFlags;
        actor.DrawObject = &draw;
        draw.Flags = drawFlags;
        draw.OutlineFlags = (byte)(0xA0 | loadState);
        Assert.That(BattleCharaProxy.ReadModelReady(&actor), Is.EqualTo(expected));
        Assert.That(draw.Flags, Is.EqualTo(drawFlags));
        Assert.That(draw.OutlineFlags, Is.EqualTo(0xA0 | loadState));
        Assert.That((byte)actor.TargetableStatus, Is.EqualTo(targetableFlags));
        Assert.That(actor.DrawObject == &draw, Is.True);
    }

    [Test]
    public void MissingActorOrModelCannotReportReady()
    {
        BattleChara actor = default;
        actor.TargetableStatus = ObjectTargetableFlags.ReadyToDraw;
        Assert.That(BattleCharaProxy.ReadModelReady(null), Is.False);
        Assert.That(BattleCharaProxy.ReadModelReady(&actor), Is.False);
        Assert.That(actor.DrawObject == null, Is.True);
    }
}
