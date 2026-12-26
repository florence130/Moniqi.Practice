using System.Net;
using AnoMech.Multiplayer;
using Starlit;
using Starlit.Hall;
using Starlit.Online;

namespace AnoMech.Tests;

public sealed class HallLanTests
{
    [Test]
    public void PracticeAndGameHallInvitationsCannotBeMixed()
    {
        var invite = new LanInvite(new(IPAddress.Parse("26.1.4.9"), 20184), new byte[16], new byte[32]);
        var text = invite.Encode(HallProtocol.InvitePrefix);
        Assert.That(text, Has.Length.EqualTo(HallProtocol.InviteLength));
        Assert.That(HallLanLink.ValidCode(text.ToLowerInvariant()), Is.True);
        Assert.That(LanInvite.TryParse(text, out _), Is.False);
        Assert.That(HallLanLink.ValidCode(invite.Encode()), Is.False);
        Assert.That(HallLanLink.ValidCode(text[..^1]), Is.False);
        Assert.That(HallLanLink.ValidCode("ABC234"), Is.False);
    }

    [Test]
    public async Task DirectDealResumesOneSeatWithoutRevealingAnotherHand()
    {
        var transport = HallLanLink.Create("127.0.0.1", "");
        using var host = new CardRoom(transport, "东", false);
        List<CardRoom> rooms = [host];
        async Task Await(Func<bool> condition)
        {
            var until = Environment.TickCount64 + 10000;
            do
            {
                foreach (var room in rooms) room.Pump(.01);
                if (condition()) return;
                await Task.Delay(5);
            } while (Environment.TickCount64 < until);
            Assert.Fail(string.Join(" | ", rooms.Select(r => r.Status + " " + r.Diagnostic)));
        }
        await Await(() => host.Connected);
        Assert.That(host.Code, Does.StartWith(HallProtocol.KeyPrefix));
        var firstLink = HallLanLink.Create("", host.Code);
        using var guest = new CardRoom(firstLink, "南", false);
        using var other = new CardRoom("", host.Code, "西", false);
        rooms.AddRange([guest, other]);
        await Await(() => rooms.All(r => r.View?.Players.All(p => p.Human) == true));
        Assert.That(rooms.Select(r => r.View!.MyChair), Is.EquivalentTo(new[] { 0, 1, 2 }));
        var look = PartyAppearanceTests.Look(31, 45);
        var guestSeat = guest.View!.MyChair;
        int onHost = 0, onOther = 0;
        host.Gesture += (seat, state) => { if (seat == guestSeat && state.Motion.Gesture == 8) ++onHost; };
        other.Gesture += (seat, state) => { if (seat == (guestSeat - other.View!.MyChair + 3) % 3 && state.Motion.Gesture == 8) ++onOther; };
        var avatar = new TableAvatar(look, false, 2, 3, .8f, new(0, 0, 5, 8), 1);
        Assert.That(guest.Submit(new("avatar", Avatar: avatar)), Is.True);
        Assert.That(guest.Submit(new("avatar", Avatar: avatar.Held() with { Sitting = true })), Is.True);
        await Await(() => rooms.All(r => r.View!.Players.Single(p => p.Name == "南").Avatar is { Sitting: true }));
        Assert.That((onHost, onOther), Is.EqualTo((1, 1)));
        foreach (var room in rooms) Assert.That(room.View!.Players.Single(p => p.Name == "南").Avatar!.Look, Is.EqualTo(look));
        foreach (var room in rooms) Assert.That(room.Submit(new("ready")), Is.True);
        await Await(() => host.CanStart);
        Assert.That(guest.Submit(new("start")), Is.False);
        Assert.That(host.Submit(new("start")), Is.True);
        await Await(() => rooms.All(r => r.View?.Game?.Step == Step.Bidding));
        var hands = rooms.Select(r => r.View!.Game!.Hand).ToArray();
        Assert.That((hands[0] & hands[1]) | (hands[1] & hands[2]) | (hands[0] & hands[2]), Is.Zero);
        Assert.That(guest.Code, Is.Empty);
        var revision = guest.View!.Game!.Revision;
        transport.Disconnect(firstLink.Id);
        await Await(() => firstLink.Generation == 2 && guest.Notice.Length > 0);
        Assert.That(guest.View.Game.Revision, Is.EqualTo(revision));
        Assert.That(guest.View.Game.Hand, Is.EqualTo(hands[1]));
        Assert.That(guest.View.MyChair, Is.EqualTo(guestSeat));
        Assert.That(guest.View.Players[0].Avatar, Is.EqualTo(avatar.Held() with { Sitting = true }));
        Assert.That((onHost, onOther), Is.EqualTo((1, 1)));
        var bidder = rooms.Single(r => r.View!.Game!.Turn == 0);
        Assert.That(bidder.Submit(new("bid", revision, 3)), Is.True);
        await Await(() => rooms.All(r => r.View!.Game!.Revision == revision + 1));
        Assert.That(rooms.All(r => r.View!.Game!.Bid == 3), Is.True);
        other.Dispose();
        await Await(() => host.View!.Players.Count(p => p.Human) == 2);
        host.Dispose();
        await Await(() => guest.Failure == "房主已解散牌桌。");
        guest.Dispose();
        await Task.WhenAll(rooms.Select(r => r.Ended)).WaitAsync(TimeSpan.FromSeconds(3));
    }
}
