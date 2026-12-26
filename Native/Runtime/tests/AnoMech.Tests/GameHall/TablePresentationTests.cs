using System.Numerics;
using NAudio.Wave;
using Starlit;
using Starlit.Stage;
using Starlit.World;

namespace AnoMech.Tests;

public sealed class TablePresentationTests
{
    private static TableSession Seat(bool online = false)
    {
        var table = new TableSession(_ => 0, 0);
        table.Input(new(Op.Enter));
        table.Arrived(showRoom: true);
        if (online) table.TakeNetworkSeat(false);
        else table.Input(new(Op.Deal));
        return table;
    }

    [Test]
    public void SelectionIsThrottledAndARejectedPlayOrPassIsSilent()
    {
        var table = Seat();
        var events = new TableFeedback();
        Assert.That(events.Observe(table).Deal, Is.True);
        table.Input(new(Op.Bid, 3));
        Assert.That(events.Observe(table).Reveal, Is.True);
        table.Input(new(Op.Play));
        Assert.That(events.Observe(table), Is.EqualTo(default(TableChange)));
        table.Input(new(Op.Card, 0));
        Assert.That(events.Observe(table).Cue, Is.EqualTo(TableCue.Pick));
        table.DragTo(1);
        Assert.That(events.Observe(table).Cue, Is.EqualTo(TableCue.None));
        table.Tick(.06);
        table.Input(new(Op.Clear));
        Assert.That(events.Observe(table).Cue, Is.EqualTo(TableCue.Unpick));
        table.Input(new(Op.Pass));
        Assert.That(events.Observe(table).Cue, Is.EqualTo(TableCue.None));
        table.Input(new(Op.Card, 0));
        table.DragTo(1);
        Assert.That(table.Selected, Is.EqualTo(Cards.Jokers));
        table.Input(new(Op.Play));
        Assert.That(events.Observe(table), Is.EqualTo(new TableChange(PlayedBy: 0, Cue: TableCue.Bomb)));
        Assert.That(events.Observe(table), Is.EqualTo(default(TableChange)));
        table.Input(new(Op.Speed));
        table.Tick(.25);
        table.Tick(.2);
        Assert.That(table.Round!.Action(1).Note, Is.EqualTo("不出"));
        Assert.That(events.Observe(table), Is.EqualTo(default(TableChange)));
    }

    [Test]
    public void FaceInkAndBackStayRigidWhileCardsFlyFromTheRack()
    {
        var table = Seat();
        var events = new TableFeedback();
        var deal = events.Observe(table);
        var frame = CardRoomDesign.Build(table);
        var hand = frame.Cards.First(c => c.Row == Row.Hand);
        var motion = CardMotion.Plan(hand, deal, []);
        Assert.That(motion.Current.Center.Z, Is.LessThan(0));
        motion.Tick(.12f);
        Assert.That(motion.Current.Center.Y, Is.GreaterThan(hand.Face.Center.Y));
        foreach (var part in frame.Models.GetRange(hand.First, hand.Count))
        {
            var pose = motion.Apply(part.Pose);
            var local = Vector3.Transform(pose.Position - motion.Current.Center, Quaternion.Conjugate(motion.Current.Rotation));
            var expected = Vector3.Transform(part.Pose.Position - hand.Face.Center, Quaternion.Conjugate(hand.Face.Rotation));
            Assert.That(Vector3.Distance(local, expected), Is.LessThan(.00001f));
        }
        motion.Tick(.6f);
        Assert.That(motion.Current, Is.EqualTo(hand.Face));
        table.Input(new(Op.Bid, 3));
        var reveal = events.Observe(table);
        var kitty = CardRoomDesign.Build(table).Cards.First(c => c.Row == Row.Kitty);
        var flip = CardMotion.Plan(kitty, reveal, []);
        Assert.That(Vector3.Dot(flip.Current.Normal, kitty.Face.Normal), Is.LessThan(-.99f));
        table.Input(new(Op.Card, 0));
        events.Observe(table);
        var raised = CardRoomDesign.Build(table).Cards.First(c => c.Row == Row.Hand);
        var held = CardMotion.Plan(raised, default, []);
        table.Input(new(Op.Play));
        var play = events.Observe(table);
        var shown = CardRoomDesign.Build(table).Cards.Single(c => c.Row == Row.Play);
        var flight = CardMotion.Plan(shown, play, new() { [raised.Key] = held });
        Assert.That(flight.Current.Center, Is.EqualTo(raised.Face.Center));
        flight.Tick(.11f);
        Assert.That(flight.Current.Center.Y, Is.GreaterThan(raised.Face.Center.Y));
        Assert.That(CardMotion.Plan(shown, default, new() { [shown.Key] = flight }), Is.SameAs(flight));
        flight.Tick(.2f);
        Assert.That(flight.Current, Is.EqualTo(shown.Face));
    }

    [Test]
    public void ThreeViewersHearOnlyConfirmedMovesAndTheirOwnTeamResult()
    {
        var game = new Round(_ => 0, 0);
        var tables = Enumerable.Range(0, 3).Select(_ => Seat(true)).ToArray();
        var events = tables.Select(_ => new TableFeedback()).ToArray();
        var sounds = tables.Select(_ => new TableSoundTiming()).ToArray();
        int[] totals = new int[3];
        void Sync(int played = -1)
        {
            if (game.Step == Step.Finished)
                for (int s = 0; s < 3; s++) totals[s] = game.Score(s);
            for (int s = 0; s < 3; s++)
            {
                var table = tables[s];
                var snapshot = SeatSnapshot.For(game, 1, totals, s);
                table.NetworkState(Round.Names, "", snapshot);
                var change = events[s].Observe(table);
                sounds[s].Observe(change, table.Time);
                Assert.That(change.PlayedBy, Is.EqualTo(played < 0 ? (int?)null : (played - s + 3) % 3));
                if (played >= 0)
                {
                    Assert.That(change.Cue, Is.EqualTo(game.Lead.Explosive ? TableCue.Bomb : TableCue.Play));
                    if (played != s)
                    {
                        var card = CardRoomDesign.Build(table).Cards.First(c => c.Row == Row.Play);
                        var flight = CardMotion.Plan(card, change, []);
                        Assert.That(Math.Sign(flight.Current.Center.X), Is.EqualTo(change.PlayedBy == Round.Left ? -1 : 1));
                    }
                }
                Assert.That(sounds[s].Advance(table, out _), Is.EqualTo(TableTrack.Match));
                table.NetworkState(Round.Names, "", snapshot);
                Assert.That(events[s].Observe(table), Is.EqualTo(default(TableChange)));
            }
        }
        Sync();
        game.Call(0, 3);
        Sync();
        for (int i = 0; i < 160 && game.Step != Step.Finished; i++)
        {
            int seat = game.Turn;
            Assert.That(game.Act(), Is.True);
            Sync(game.Action(seat).Play.Empty ? -1 : seat);
        }
        Assert.That(game.Step, Is.EqualTo(Step.Finished));
        for (int s = 0; s < 3; ++s)
        {
            var table = tables[s];
            var result = game.Won(s) ? TableTrack.Win : TableTrack.Loss;
            table.Tick(.2);
            Assert.That(sounds[s].Advance(table, out _), Is.EqualTo(TableTrack.Match));
            table.Tick(.15);
            Assert.That(sounds[s].Advance(table, out var once), Is.EqualTo(result));
            Assert.That(once, Is.EqualTo(result));
            sounds[s].Advance(table, out var again);
            Assert.That(again, Is.EqualTo(TableTrack.None));
            table.Input(new(Op.Fold));
            events[s].Observe(table);
            Assert.That(sounds[s].Advance(table, out _), Is.EqualTo(TableTrack.None));
            table.Reopen();
            Assert.That(events[s].Observe(table), Is.EqualTo(default(TableChange)));
        }
        game.Next();
        tables[0].NetworkState(Round.Names, "", SeatSnapshot.For(game, 2, totals, 0));
        Assert.That(events[0].Observe(tables[0]).Deal, Is.True);
        Assert.That(sounds[0].Advance(tables[0], out _), Is.EqualTo(TableTrack.Match));
    }

    [TestCase(true, 12)]
    [TestCase(false, 4)]
    public void LocalMusicLoopsButTheResultPlaysOnce(bool loop, int expected)
    {
        using var input = new RawSourceWaveStream(new MemoryStream([1, 2, 3, 4]), new WaveFormat(44100, 16, 1));
        var source = new LocalTableWave.Source(input, loop);
        var buffer = new byte[16];
        Assert.That(source.Read(buffer, 2, 12), Is.EqualTo(expected));
        Assert.That(buffer[2..(2 + expected)], Is.EqualTo(Enumerable.Range(0, expected).Select(i => (byte)(1 + i % 4))));
        Assert.That(buffer[14], Is.Zero);
    }

    [Test]
    public void CatchUpSkipsAnOldThrowAndAFarmerWinsWithTheirPartner()
    {
        var table = Seat(true);
        var events = new TableFeedback();
        var game = new Round(_ => 0, 0);
        TableChange Sync()
        {
            int[] totals = [game.Score(0), game.Score(1), game.Score(2)];
            table.NetworkState(Round.Names, "", SeatSnapshot.For(game, 1, totals, 2));
            return events.Observe(table);
        }
        game.Call(0, 3);
        Sync();
        Assert.That(game.Play(0, 1), Is.True);
        Assert.That(game.Play(1, 1UL << 4), Is.True);
        Assert.That(Sync(), Is.EqualTo(default(TableChange)));
        TableChange last = default;
        while (game.Step == Step.Playing)
        {
            Assert.That(game.Pass(2) && game.Pass(0), Is.True);
            Sync();
            Assert.That(game.Play(1, Cards.Low(game.Hand(1))), Is.True);
            last = Sync();
        }
        Assert.That(table.Round!.Winner, Is.Not.Zero);
        Assert.That(last.Result, Is.EqualTo(TableTrack.Win));
        var timing = new TableSoundTiming();
        timing.Observe(last, table.Time);
        table.Input(new(Op.Fold));
        timing.Advance(table, out _);
        table.Reopen();
        table.Tick(.25);
        table.Tick(.25);
        Assert.That(timing.Advance(table, out var cue), Is.EqualTo(TableTrack.None));
        Assert.That(cue, Is.EqualTo(TableTrack.None));
    }

    [Test]
    public void PickingUsesTheFlyingCardAndDragKeepsItsOriginalSilhouette()
    {
        var table = Seat();
        table.Input(new(Op.Bid, 3));
        var frame = CardRoomDesign.Build(table);
        var first = frame.Targets.First(t => t.Command.Op == Op.Card);
        Face moved = first.Area with { Center = new Vector3(-2, 1.2f, .6f) };
        static bool Project(Vector3 p, out Vector2 point)
        {
            point = new(p.X * 500, -p.Y * 500);
            return true;
        }
        Project(moved.Center, out var cursor);
        var sweep = new HandSweep();
        Assert.That(Picking.Pick(frame, Project, cursor, sweep, t => t.Card == first.Card ? moved : t.Area),
            Is.EqualTo(first.Command));
        Assert.That(Picking.Pick(frame, Project, cursor).Op, Is.EqualTo(Op.None));
        Assert.That(sweep.IndexAt(cursor), Is.EqualTo(first.Command.Value));
    }
}
