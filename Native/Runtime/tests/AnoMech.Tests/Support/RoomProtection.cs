using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

internal static class RoomProtection
{
    public static void RequestProtection(this TestClient peer, bool enabled = true) =>
        peer.Do(() => Assert.That(peer.Multiplayer.SetMyProtection(enabled), Is.True));

    public static bool ProtectionConfirmedBy(this TestClient peer, TestClient host) =>
        peer.Multiplayer.MySeatProtected && host.Multiplayer.Session.Protects(peer.Seat);

    // A synchronous fixture hit has no network round trip. Only suspend the target's
    // protection on the authority for that hit. Multi-frame changes use the room protocol.
    public static IDisposable ExposeToHit(this TestClient host, SimCharacter target)
    {
        Assert.That(host.Multiplayer.IsHost, Is.True);
        var session = host.Multiplayer.Session;
        var peer = target is ISimPartyMember member
            ? session.ClaimedBy.GetValueOrDefault(member.Role, session.HostId)
            : session.HostId;
        return new Exposure(session, peer);
    }

    private sealed class Exposure : IDisposable
    {
        private readonly MultiplayerSession session;
        private readonly Guid peer;
        private readonly bool wasProtected;

        public Exposure(MultiplayerSession session, Guid peer)
        {
            this.session = session;
            this.peer = peer;
            if (peer == session.HostId)
            {
                wasProtected = session.Invincible;
                session.Invincible = false;
            }
            else wasProtected = session.ProtectedPlayers.Remove(peer);
        }

        public void Dispose()
        {
            if (!wasProtected) return;
            if (peer == session.HostId) session.Invincible = true;
            else session.ProtectedPlayers.Add(peer);
        }
    }
}
