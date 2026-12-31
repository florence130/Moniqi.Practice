using AnoMech.Core.Game.Party;

namespace AnoMech.Tests;

public sealed class RoomProtectionTests
{
    [Test]
    public void EachGuestOwnsItsProtectionAndTheHostKeepsUnclaimedSeats()
    {
        using var scope = new TestClient.RoomScope();
        var owner = new PlayerSeat(PartyRole.MainTank);
        PlayerSeat[] guests = [new(PartyRole.OffTank), new(PartyRole.ShieldHealer)];
        var room = new MultiplayerRun(2026, owner, guests, TestRelay.Perfect, TestRelay.Perfect);
        var host = room.Host;
        var guest = room.Peers[0];
        var observer = room.Peers[1];
        host.Game.GodMode = true;
        room.Lobby(owner, guests);

        void CheckSeats(bool hostEnabled, bool guestEnabled, bool observerEnabled)
        {
            room.RunUntil(() => room.Peers.Prepend(host).All(client =>
            {
                var session = client.Multiplayer.Session;
                return session.Protects(host.Seat) == hostEnabled && session.Protects(PartyRole.RegenHealer) == hostEnabled &&
                    session.Protects(guest.Seat) == guestEnabled && session.Protects(observer.Seat) == observerEnabled;
            }), 2, "all clients agree on protection for claimed and unclaimed seats");
        }

        CheckSeats(true, false, false);
        guest.RequestProtection();
        CheckSeats(true, true, false);
        host.RequestProtection(false);
        CheckSeats(false, true, false);
        observer.RequestProtection();
        CheckSeats(false, true, true);
        guest.RequestProtection(false);
        CheckSeats(false, false, true);
        host.RequestProtection();
        CheckSeats(true, false, true);
    }
}
