namespace Starlit;

internal enum TableCue { None, Pick, Unpick, Play, Bomb, Win, Loss }
internal enum TableTrack : ushort { None, Match = 253, Win = 258, Loss = 260 }
internal readonly record struct TableChange(bool Deal = false, bool Reveal = false, int? PlayedBy = null,
    TableCue Cue = TableCue.None, TableTrack Result = TableTrack.None);

// Compare values, not Round references. Local turns mutate a round in place, while
// the LAN table replaces it with a viewer-relative snapshot on each revision.
internal sealed class TableFeedback
{
    private int revision, number;
    private ulong hand, lead, selected;
    private Step step;
    private bool away;
    private double nextTick;

    internal TableChange Observe(TableSession table)
    {
        if (table.Folded || table.Round is not { } round || table.Place != Place.Seated)
        {
            away = table.Folded;
            revision = 0;
            nextTick = 0;
            return default;
        }
        var cards = round.Hand(Round.Me);
        bool changed = revision != round.Revision;
        bool deal = !away && round.Step == Step.Bidding &&
            (revision == 0 || number != table.Number || step != Step.Bidding || hand != cards);
        bool ongoing = revision > 0 && number == table.Number && changed;
        bool reveal = ongoing && step == Step.Bidding && round.Step == Step.Playing;
        // After a lost connection a newer snapshot can still show an old lead.
        int? playedBy = ongoing && round.Revision == revision + 1 && !round.Lead.Empty &&
            round.Lead.Bits != lead ? round.LeadSeat : null;
        var result = ongoing && step != Step.Finished && round.Step == Step.Finished
            ? round.Won(Round.Me) ? TableTrack.Win : TableTrack.Loss : TableTrack.None;
        var cue = TableCue.None;
        if (playedBy.HasValue) cue = round.Lead.Explosive ? TableCue.Bomb : TableCue.Play;
        else if (!changed && table.MyPlay && selected != table.Selected && table.Time >= nextTick)
        {
            cue = (table.Selected & ~selected) != 0 ? TableCue.Pick : TableCue.Unpick;
            nextTick = table.Time + .055;
        }
        if (changed) nextTick = 0;
        (revision, number, hand, lead, selected, step, away) =
            (round.Revision, table.Number, cards, round.Lead.Bits, table.Selected, round.Step, false);
        return new(deal, reveal, playedBy, cue, result);
    }
}

internal sealed class TableSoundTiming
{
    private TableTrack pending, current;
    private double due;
    internal void Clear() => pending = current = TableTrack.None;

    internal void Observe(TableChange change, double now)
    {
        if (change.Result == TableTrack.None) return;
        pending = change.Result;
        due = now + .32; // Even a two-row winning play has landed before the result.
    }

    internal TableTrack Advance(TableSession table, out TableTrack result)
    {
        result = TableTrack.None;
        if (table.Folded || table.Place is not (Place.Ready or Place.Seated))
            Clear();
        else if (table.Round?.Step != Step.Finished)
        {
            pending = TableTrack.None;
            current = TableTrack.Match;
        }
        else if (pending != TableTrack.None && table.Time >= due)
        {
            result = current = pending;
            pending = TableTrack.None;
        }
        return current;
    }
}
