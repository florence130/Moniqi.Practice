using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class PracticeDamageMeterTests
{
    [Test]
    public void PeerActUsesOnlyOrderedHostReceiptsEvenWhenLocalJobAlreadyHealed()
    {
        var host = new PracticeActJournal();
        var peer = new PracticeActJournal();
        host.Start(968, [21, 19, 24, 28], 0, SessionMode.Host);
        peer.Start(968, [21, 19, 24, 28], 3, SessionMode.Peer);
        peer.Heal(3, 28, 1, 802, 500, 1);
        host.Heal(3, 28, 1, 802, 212, 1.625f);
        host.Damage(8, 0, 0x4000BEEF, 7, 15000, 2);
        var batch = host.DrainRoom()!;
        Assert.That(host.DrainRoom(), Is.Null);
        Assert.That(batch.Hits[1].Target, Is.EqualTo(-1));
        var packet = new GamePacketsMessage([]) { Pull = Guid.NewGuid(), Practice = batch };
        var copy = (GamePacketsMessage)System.Text.Json.JsonSerializer.Deserialize<MpMessage>(
            System.Text.Json.JsonSerializer.Serialize<MpMessage>(packet))!;
        peer.ImportRoom(copy.Practice!);
        peer.ImportRoom(batch);
        var page = peer.Read(null, 0)!;
        Assert.That((page.self, page.count, page.healed, page.damage, page.lost), Is.EqualTo((3, 2, 212L, 15000L, 0)));
        Assert.That(page.hits[0].ms, Is.EqualTo(1625));
        Assert.That(peer.HasRoomHits, Is.False);
        peer.ImportRoom(new(2, [new(2500, 9, 1, 0, 7, 123)]));
        peer.ImportRoom(new(3, [new(3000, 0, 21, -1, 7, 100)]));
        var gap = peer.Read(page.pull, 2)!;
        Assert.That((gap.lost, gap.damage, gap.hits.Length), Is.EqualTo((1, 15100L, 1)));
        peer.Reset();
        Assert.That(peer.Read(page.pull, gap.count)?.ended, Is.True);
        Assert.That(peer.Read(null, 0), Is.Null);
    }

    [Test]
    public void ActPagesAreAnonymousOrderedAndCanFinishAPullAcrossRestart()
    {
        var meter = new PracticeDamageMeter();
        meter.Act.Start(968, [21, 19, 24, 28, 22, 34, 23, 25], 3);
        meter.BeginPhase("P1");
        meter.Add(3, 28, true, false, 500, 1, 25865, 0x4000BEEF);
        meter.Act.Heal(3, 28, 0, 802, 80, 1.624f);
        meter.Act.Heal(3, 28, 0, 802, 0, 2);
        meter.BeginPhase("P2");
        meter.Add(3, 28, true, true, 9000, 4, 123, 0x4000BEEF);
        for (int i = 0; i < 120; i++) meter.Add(4, 22, false, false, 4, 5 + i, 3, 0x4000ABCD);
        var page = meter.Act.Read(null, 0)!;
        Assert.That(page.hits, Has.Length.EqualTo(PracticeActPage.PageSize));
        Assert.That(page.hits.Take(4).Select(h => (h.seat, h.target, h.amount, h.ms)),
            Is.EqualTo(new[] { (3, -1, 500u, 1000), (3, 0, 80u, 1624), (8, -1, 9000u, 4000), (4, -2, 4u, 5000) }));
        Assert.That(page.damage, Is.EqualTo(meter.Capture(130).rows.Sum(r => r.damage)));
        Assert.That(page.healed, Is.EqualTo(80));
        page.hits[0].amount = 42;
        page.jobs[0] = 42;
        var replay = meter.Act.Read(page.pull, 0)!;
        Assert.That(replay.hits[0].amount, Is.EqualTo(500));
        Assert.That(replay.jobs[0], Is.EqualTo(21));
        meter.Finish();
        meter.Act.Heal(3, 28, 0, 802, 3000, 146);
        Assert.That(meter.Act.Read(null, 0), Is.Null, "Do not auto-import a completed fight on attachment.");
        meter.Reset();
        meter.Act.Start(1238, [21], 0);
        var end = meter.Act.Read(page.pull, page.hits.Length)!;
        Assert.That(end.ended, Is.True);
        Assert.That(end.healed, Is.EqualTo(80));
        Assert.That(end.first + end.hits.Length, Is.EqualTo(123));
        var fresh = meter.Act.Read(page.pull, end.count)!;
        Assert.That(fresh.pull, Is.Not.EqualTo(page.pull));
        Assert.That(fresh.count, Is.Zero);
        Assert.That(fresh.zone, Is.EqualTo(1238));
        Assert.That(PracticeActPage.TryRequest(PracticeActPage.Request(page.pull, 96), out var pull, out var next), Is.True);
        Assert.That((pull, next), Is.EqualTo((page.pull, 96)));
        Assert.That(PracticeActPage.TryRequest(PracticeActPage.Feature + ".bad.-1", out _, out _), Is.False);
    }

    [Test]
    public void ASlowActReaderSeesTheExactMissingPrefix()
    {
        var journal = new PracticeActJournal();
        journal.Start(968, [21], 0);
        for (int i = 0; i < PracticeActJournal.Capacity + 5; i++) journal.Damage(0, 21, 1, 0, (uint)(i + 1), i);
        var page = journal.Read(null, 0)!;
        Assert.That(page.first, Is.EqualTo(5));
        Assert.That(page.hits[0].amount, Is.EqualTo(6));
        var tail = journal.Read(page.pull, page.count - 2)!;
        Assert.That(tail.hits.Last().amount, Is.EqualTo(page.count));
    }

    [Test]
    public void MechanicChangesKeepPhaseTotalsAndLimitBreakIsSeparate()
    {
        var events = new SimEvents();
        events.SetDamageContext("first mechanic", "P6");
        events.Meter.Add(4, 34, true, false, 100, 9);
        events.SetDamageContext("second mechanic", "P6");
        events.Meter.Add(4, 34, true, false, 50, 11);
        events.Meter.Add(4, 34, true, true, 400, 12);
        var before = events.Meter.Capture(13);
        Assert.That(before.seconds, Is.EqualTo(4));
        Assert.That(before.rows.Select(r => (r.role, r.damage)), Is.EqualTo(new[] { (8,400L), (4,150L) }));
        before.rows[1].damage = 7;
        events.Meter.Finish();
        events.Meter.Add(4,34,true,false,500,20);
        var final = events.Meter.Capture(200);
        Assert.That(final.seconds, Is.EqualTo(3));
        Assert.That(final.rows[1].damage, Is.EqualTo(150));
        events.SetDamageContext("opening", "P7");
        Assert.That(events.Meter.Capture(100).rows[1].damage, Is.EqualTo(150));
        Assert.That(events.Meter.Capture(100).finished, Is.True);
    }

    [Test]
    public void ActKeepsThePullClockThroughDowntimeWithoutChangingMechanicTargeting()
    {
        var meter = new PracticeDamageMeter();
        meter.BeginPhase("P4");
        meter.Add(5,22,true,false,500,10);
        meter.Add(5,22,true,true,400,12);
        meter.BeginPhase("P5");
        Assert.That(meter.DamageForSeat(5), Is.Zero);
        meter.Add(5,22,true,false,100,82);
        Assert.That(meter.DamageForSeat(5), Is.EqualTo(100));
        var live = meter.Capture(90);
        Assert.That(live.phase, Is.EqualTo("P5"));
        Assert.That(live.seconds, Is.EqualTo(80));
        Assert.That(live.rows.Select(r => (r.role, r.damage)), Is.EqualTo(new[] { (5,600L), (8,400L) }));
        meter.Reset();
        Assert.That(meter.Capture(0).rows, Is.Empty);
        Assert.That(meter.DamageForSeat(5), Is.Zero);
    }

    [Test]
    public void RestartAndZeroDamageDoNotInheritThePreviousClock()
    {
        var meter = new PracticeDamageMeter();
        meter.Add(2,24,false,false,100,30);
        meter.Reset();
        meter.Add(2,24,false,false,0,1);
        Assert.That(meter.Capture(10).seconds, Is.Zero);
        meter.Add(2,24,false,false,25,11);
        Assert.That(meter.Capture(12).seconds, Is.EqualTo(1));
        Assert.That(meter.Capture(12).rows.Single().damage, Is.EqualTo(25));
    }
}
