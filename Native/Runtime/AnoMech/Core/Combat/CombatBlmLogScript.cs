#nullable enable
using System;
using System.Linq;
using System.Runtime.CompilerServices;

namespace AnoMech.Core.Combat;

// The bot Black Mage replays the kills' cast order per phase (BlmLogScriptData, from the tVrc Black Mage, whose raid-buff timeline our
// party follows) instead of letting BossMod's rotation choose: the kills' BLM runs short Transpose - Paradox - Transpose - Fire III cycles
// with Xenoglossy and Triplecast between (P2: 8 Transposes, 7 Paradox, 4 Fire III and Despair, 56 GCDs) where BossMod ran two long
// Fire IV blocks (2 Fire III, 2-3 Paradox, 2 Despair; ~172k of the lost damage in P2, game run 2026-11-15). The user's directive: follow
// the logs' timeline, no improvising. Order-based, not time-based: each entry is taken when it is castable; BossMod only fills in when
// an entry cannot proceed.
internal static class CombatBlmLogScript
{
    internal enum Outcome { Unavailable, Wait, Action }

    internal static readonly bool Enabled = false;

    // An entry the model cannot cast for this long hands the decision to BossMod; for this long it is skipped.
    internal const float FallbackAfter = 1.5f, SkipAfter = 6f;
    // The shortest GCD remainder an ability's animation lock fits into.
    internal const double WeaveNeeds = .75;
    private const uint UmbralSoul = 16506;

    private sealed class Cursor
    {
        public string? Phase;
        public int Index;
        public float StuckSince = -1;
        public int PendingIndex = -1;
        public float PendingAt;
    }
    private static readonly ConditionalWeakTable<CombatJobModelBridge, Cursor> cursors = new();

    // `hostile`: a targetable boss exists (false in downtime, where only the instants that need no target are taken).
    internal static Outcome Select(CombatJobModelBridge model, string phase, float now, bool hostile, bool moving, float maxCastTime,
        Func<CombatJobModelAction, bool>? held, Func<uint, CombatJobActionMetadata?> metadata, out CombatJobModelAction? action)
    {
        action = null;
        // OFF: replayed in game (2026-11-15 03:00-03:31, builds CC9A24FB..42C0BE50) the script matched the kills through the opener, the
        // downtime (Transpose, Umbral Soul x4) and the return (Thunder III, Ley Lines, Paradox, Transpose, Fire III at 68), then cast Fire III
        // four times in a row (72, 77, 81, 87): the hard 3.5 s casts were cancelled by the scripted moves of that stretch, Astral Fire never
        // held and the Fire IV entries could not be taken. Thordan ended 480k-691k, no better than BossMod (380-484k). Needs cast-cancel
        // handling (instant-cast substitutions while a move is due) before it can replace BossMod.
        if (!Enabled) return Outcome.Unavailable;
        if (!BlmLogScriptData.Phases.TryGetValue(phase, out var script) || script.Length == 0) return Outcome.Unavailable;
        var c = cursors.GetValue(model, _ => new());
        if (c.Phase != phase) { c.Phase = phase; c.Index = 0; c.StuckSince = -1; c.PendingIndex = -1; }
        var actions = model.Actions();
        var gcd = CombatDragonsongP1Offense.GcdRemaining(model);

        // The entry chosen on an earlier call counts as done once it has started: a GCD once the GCD is rolling, an ability after a moment.
        if (c.PendingIndex == c.Index && c.Index < script.Length)
        {
            var pending = actions.Where(a => a.ActionId == script[c.Index].Action).OrderByDescending(a => a.Ready).FirstOrDefault();
            var started = pending != null && (pending.Kind == "ability" ? now - c.PendingAt >= .35f : gcd > .05 && now - c.PendingAt >= .05f);
            if (started) { c.Index++; c.StuckSince = -1; c.PendingIndex = -1; }
            else if (now - c.PendingAt > 1.2f) c.PendingIndex = -1;
        }

        for (var guard = 0; guard < 4 && c.Index < script.Length; guard++)
        {
            var entry = script[c.Index];
            var row = actions.Where(a => a.ActionId == entry.Action).OrderByDescending(a => a.Ready).FirstOrDefault();
            // An unknown action, or an Umbral Soul with the boss up (its slot was the reference's downtime), is not ours to cast: move on.
            if (row == null || entry.Action == UmbralSoul && hostile) { c.Index++; c.StuckSince = -1; c.PendingIndex = -1; continue; }
            var ability = row.Kind == "ability";
            // With the boss away, a GCD that needs a target (a Paradox, Swiftcast-Despair or Fire IV the reference cast before leaving) can
            // no longer be cast: skip it at once so the cursor reaches the Transpose and Umbral Soul entries. Waiting 6 s on each left the
            // BLM with no Umbral Soul in P2's 32-64 s downtime, no MP for Fire III after it, and 7 Fire IV against the kills' 23.
            // Only the stretch that ends in an Umbral Soul (the reference's downtime) is skipped; the entries after the last Umbral Soul
            // belong to the return (Thunder III, Paradox, Fire III, the Fire IVs) and wait for the boss: skipping them drained the script
            // (15 Fire IV in P2 against the kills' 23, six Transposes in one downtime).
            if (!hostile && !ability && entry.Action != UmbralSoul)
            {
                if (script.Skip(c.Index + 1).Take(8).Any(e => e.Action == UmbralSoul)) { c.Index++; c.StuckSince = -1; c.PendingIndex = -1; continue; }
                return Outcome.Wait;
            }
            var takeable = row.Ready && held?.Invoke(row) != true && metadata(row.ActionId) != null &&
                (ability ? gcd <= .02 || gcd >= WeaveNeeds
                    : gcd <= .02 && (hostile || entry.Action == UmbralSoul) && (row.CastSeconds == 0 || !moving && row.CastSeconds <= maxCastTime + .001f));
            if (takeable)
            {
                c.PendingIndex = c.Index; c.PendingAt = now; c.StuckSince = -1;
                action = row; return Outcome.Action;
            }
            if (c.StuckSince < 0) c.StuckSince = now;
            var stuck = now - c.StuckSince;
            if (stuck >= SkipAfter) { c.Index++; c.StuckSince = -1; c.PendingIndex = -1; continue; }
            // Waiting for its GCD or a weave window is normal; only a long wait lets BossMod act, and only with a target.
            return stuck >= FallbackAfter && hostile ? Outcome.Unavailable : Outcome.Wait;
        }
        return c.Index >= script.Length ? Outcome.Unavailable : Outcome.Wait;
    }

    internal static void Reset(CombatJobModelBridge model) => cursors.Remove(model);
}
