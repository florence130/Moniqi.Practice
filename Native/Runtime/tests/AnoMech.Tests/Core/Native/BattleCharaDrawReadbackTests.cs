using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;

namespace AnoMech.Tests;

public sealed unsafe class BattleCharaDrawReadbackTests
{
    [TestCase(0x43, false)] [TestCase(0x4B, true)]
    public void RealNativeDrawAndActorTransformsRemainSeparateAndUnmodified(byte flags, bool visible)
    {
        BattleChara actor = default;
        DrawObject draw = default;
        var gameObject = (GameObject*)&actor;
        gameObject->Position = new(98, -0.0000038146973f, 100);
        gameObject->DrawOffset = new(0, 1.25f, 2);
        gameObject->Visibility = 0x81;
        draw.Position = new(0, 3.5f, 0);
        draw.Scale = new(1, 2, 3);
        draw.ObjectFlags = 0x12;
        draw.Flags = flags;
        draw.OutlineFlags = 3;
        actor.DrawObject = &draw;
        var text = BattleCharaProxy.DescribeDrawState(&actor);
        Assert.That(text, Does.Contain($"DrawObject={(visible ? "visible" : "hidden")}"));
        Assert.That(text, Does.Contain($"DrawFlags=0x{flags:X2} DrawLoadState=3"));
        Assert.That(text, Does.Contain("WorldPosition=(98,-3.8146973E-06,100) Visibility=0x81 DrawOffset=(0,1.25,2)"));
        Assert.That(text, Does.Contain("DrawPosition=(0,3.5,0) DrawObjectFlags=0x0000000000000012 IsTransformChanged=True DrawScale=(1,2,3)"));
        Assert.That(draw.Position.X, Is.Zero);
        Assert.That(draw.Position.Y, Is.EqualTo(3.5f));
        Assert.That(draw.Flags, Is.EqualTo(flags));
        Assert.That(draw.ObjectFlags, Is.EqualTo(0x12));
        Assert.That(gameObject->Position.X, Is.EqualTo(98));
        Assert.That(gameObject->DrawOffset.Y, Is.EqualTo(1.25f));
        Assert.That(gameObject->Visibility, Is.EqualTo(0x81));
    }

    [Test]
    public void MissingDrawObjectDoesNotBecomeAZeroPositionOrReadyState()
    {
        BattleChara actor = default;
        actor.Position = new(100, 0, 100);
        var text = BattleCharaProxy.DescribeDrawState(&actor);
        Assert.That(text, Does.Contain("DrawObject=null DrawFlags=unknown DrawLoadState=unknown"));
        Assert.That(text, Does.Contain("WorldPosition=(100,0,100)"));
        Assert.That(text, Does.Contain("DrawPosition=unknown DrawObjectFlags=unknown IsTransformChanged=unknown DrawScale=unknown"));
        Assert.That(actor.DrawObject == null, Is.True);
        Assert.That(BattleCharaProxy.DescribeDrawState(null), Is.EqualTo("no BattleChara"));
    }

    [Test]
    public void ModelSlotReadbackUsesTheSameActualDrawObjectPlacement()
    {
        BattleChara actor = default;
        CharacterBase model = default;
        actor.Position = new(98, 0, 100);
        model.Position = new(97, 0, 101);
        model.ObjectFlags = 0x10;
        model.Scale = new(1, 1, 1);
        actor.DrawObject = (DrawObject*)&model;
        var slots = BattleCharaProxy.DescribeModelSlots(&actor);
        Assert.That(slots, Does.Contain("WorldPosition=(98,0,100)"));
        Assert.That(slots, Does.Contain("DrawPosition=(97,0,101) DrawObjectFlags=0x0000000000000010 IsTransformChanged=False"));
        Assert.That(slots, Does.Contain("SlotCount=0"));
        Assert.That(model.Position.X, Is.EqualTo(97));
        Assert.That(model.ObjectFlags, Is.EqualTo(0x10));
        Assert.That(actor.Position.X, Is.EqualTo(98));
    }
}
