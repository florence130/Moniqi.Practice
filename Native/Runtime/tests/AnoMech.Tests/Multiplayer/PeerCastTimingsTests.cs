using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Multiplayer;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed class PeerCastTimingsTests
{
    private static readonly CastPacket Packet = new(0x4000FE19, 31532, ActionType.Action,
        1.2f, .5f, false, 0, 0, 0, 0, 0, 0);

    [TestCase(0f, 1.2f, .5f, true)]
    [TestCase(.07f, 1.13f, .43f, true)]
    [TestCase(.75f, .45f, 0f, true)]
    [TestCase(.07f, 1.2f, .5f, false)]
    [TestCase(.07f, 1.13f, .5f, false)]
    [TestCase(.07f, 1.12f, .43f, false)]
    [TestCase(1.2f, 0f, 0f, false)]
    public void PresentationPreservesBothDeadlines(float wait, float duration, float omen, bool valid)
    {
        var clock = new PeerCastTimings();
        var row = new Dictionary<string, string>();
        var cast = new ActorCastData(Packet.ActionId, ActionType.Action, duration, omen, false, 0, Vector3.Zero);
        clock.Received(new GamePacketsMessage([Packet]), 0);
        clock.Submitted("actor 0x4000FE19", cast, row, wait);
        if (valid) Assert.That(clock.For(row), Is.EqualTo("cast=1.20s interruptible=0 omen=0.5"));
        else Assert.That(clock.For(row), Does.StartWith("invalid cast"));
    }
}
