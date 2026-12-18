using System;
using System.Linq;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class RoomLobbyViewTests
{
    [Test]
    public void SameAliasDoesNotMergeMembersOrTransferHostSeatOrAi()
    {
        var host = Guid.NewGuid();
        var self = Guid.NewGuid();
        var guest = Guid.NewGuid();
        var session = new MultiplayerSession { HostId = host };
        session.Names[host] = session.Names[self] = "同名";
        session.Names[guest] = "候补";
        session.ClaimedBy[PartyRole.MainTank] = host;
        session.ClaimedBy[PartyRole.CasterDps] = self;
        session.Jobs[host] = 19;
        session.Jobs[self] = 42;
        session.DebugBots.Add(self);

        var roster = GameRuntimeControlAdapter.CaptureRoomRoster(session, self, id => id == host);
        Assert.That(roster, Has.Length.EqualTo(3));
        var owner = roster.Single(m => m.host);
        var me = roster.Single(m => m.self);
        var waiting = roster.Single(m => m.seat == -1);
        Assert.That((owner.alias, owner.self, owner.seat, owner.job, owner.ai, owner.disconnected),
            Is.EqualTo(("同名", false, 0, 19, false, true)));
        Assert.That((me.alias, me.host, me.seat, me.job, me.ai, me.disconnected),
            Is.EqualTo(("同名", false, 7, 42, true, false)));
        Assert.That((waiting.alias, waiting.job, waiting.ai, waiting.disconnected), Is.EqualTo(("候补", 0, false, false)));

        session.Names[self] = "新名字";
        session.ClaimedBy.Remove(PartyRole.CasterDps);
        var next = GameRuntimeControlAdapter.CaptureRoomRoster(session, self, _ => false).Single(m => m.self);
        Assert.That((next.alias, next.seat, next.ai), Is.EqualTo(("新名字", -1, true)));
        Assert.That((me.alias, me.seat), Is.EqualTo(("同名", 7)));
    }

    [Test]
    public void ControlViewCarriesOnlyRoomNamesAndCopiesRosterByValue()
    {
        var host = Guid.NewGuid();
        var guest = Guid.NewGuid();
        var session = new MultiplayerSession { HostId = host };
        session.Names[host] = "  房主甲  ";
        session.Names[guest] = guest.ToString("N");
        var room = new RoomSnapshot
        {
            lobbyLocked = true,
            roster = GameRuntimeControlAdapter.CaptureRoomRoster(session, host, _ => false)
        };
        var options = new JsonSerializerOptions { IncludeFields = true };
        var json = JsonSerializer.Serialize(room, options);
        foreach (var id in new[] { host, guest })
        {
            Assert.That(json, Does.Not.Contain(id.ToString("D")));
            Assert.That(json, Does.Not.Contain(id.ToString("N")));
        }
        var received = JsonSerializer.Deserialize<RoomSnapshot>(json, options)!;
        var copy = received.Copy();
        Assert.That(copy.lobbyLocked, Is.True);
        Assert.That(copy.roster, Is.Not.SameAs(received.roster));
        Assert.That(copy.roster.Single(m => !m.self).alias, Is.EqualTo("冒险者"));
        var owner = copy.roster.Single(m => m.self && m.host);
        Assert.That(owner.alias, Is.EqualTo("房主甲"));
        owner.alias = "已修改";
        Assert.That(received.roster.Single(m => m.self).alias, Is.EqualTo("房主甲"));
    }
}
