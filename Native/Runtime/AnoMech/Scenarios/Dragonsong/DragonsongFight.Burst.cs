using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

// The party's burst windows. Codex's rotation (CombatJobActionPolicy) presses a burst action the
// moment it is ready; retail parties line their two-minute raid buffs up together and push them to
// the moments the boss is up. A bot holds a burst action until the next logged window when that
// window is near, and presses it freely in a window or when none is near.
public sealed partial class DragonsongFight
{
    // Fallback values preserve the old behavior if a future plan has no recognized team-buff
    // anchors. Normal P2-P7 execution uses PlannedBurstWindows below, which reads the same
    // PartyPlanSeats table that owns the actual planned cooldown slots.
    private static readonly Dictionary<string, float[]> FallbackBurstWindows = new()
    {
        ["P2"] = [2.4f, 154.0f],
        ["P3"] = [86.4f],
        ["P4.5"] = [20.8f],
        ["P5"] = [59.7f],
        ["P6"] = [4.5f, 129.7f],
        ["P7"] = [31.2f, 152.6f],
    };

    // These are the team-buff anchors in the current WAR/PLD/WHM/SCH/DRG/DRG/BRD/BLM plan.
    // The plan is generated from the retained FFLogs slots, so deriving the windows from it keeps
    // the hold/reserve clock synchronized with the actions that are actually scheduled. Personal
    // cooldowns such as Inner Release and Presence of Mind are intentionally not anchors: they
    // follow the nearest team window instead of creating a second raid-buff window.
    private static readonly HashSet<uint> RaidBuffAnchorActions = [118u, 25785u, 7436u, 3557u];

    // The imported seat plan is immutable. Keep its grouped anchors out of the per-seat decision loop.
    private static class ReferenceBurstPlan
    {
        internal static readonly Dictionary<string, float[]> Windows = PartyPlanSeats.Values
            .SelectMany(seat => seat.Slots).Select(slot => slot.Phase).Distinct()
            .ToDictionary(phase => phase, BuildBurstWindows);
    }

    private static float[] PlannedBurstWindows(string phase) => ReferenceBurstPlan.Windows.GetValueOrDefault(phase, []);

    private static float[] BuildBurstWindows(string phase)
    {
        var anchors = PartyPlanSeats.Values.SelectMany(seat => seat.Slots)
            .Where(slot => slot.Phase == phase && RaidBuffAnchorActions.Contains(slot.Action))
            .Select(slot => slot.At).Order().ToArray();
        if (anchors.Length == 0) return [];
        var groups = new List<List<float>>();
        foreach (var at in anchors)
        {
            if (groups.Count == 0 || at - groups[^1][^1] > 20f) groups.Add([]);
            groups[^1].Add(at);
        }
        return groups.Select(group => group[0]).ToArray();
    }

    private static float[] BurstWindowsFor(string phase)
        => PlannedBurstWindows(phase) is { Length: > 0 } planned ? planned : FallbackBurstWindows.GetValueOrDefault(phase, []);

    // A window stays open this long after it starts: the logged groups spread over up to 15s
    // (P6 TH9p Chain Stratagem 8.2, Battle Litany ... Embolden 12.0 ... Dokumori 13.7).
    private const float WindowOpen = 15f;

    // Current and next raid-buff burst windows on the phase log clock.  The rotation uses
    // this to reserve high-potency weaves for an imminent opening and to rank ready damage
    // inside an active window; it never moves a cooldown by itself or creates an unscheduled burst.
    internal (float Left, float UntilNext) BurstWindowState(SimWorld world)
    {
        if (LogTime(world) is not { } now || (phase == "P7" ? finalRaidWindows ?? BurstWindowsFor(phase) : BurstWindowsFor(phase)) is not { Length: > 0 } windows)
            return (0f, float.MaxValue);
        if (phase == "P2" && UltimateEndSupportPlanned && ThordanBurnRemaining(world) is > 0)
        {
            const float burstAt = 166f;
            return (now >= burstAt ? Math.Max(0, burstAt + 20f - now) : 0,
                now < burstAt ? burstAt - now : float.MaxValue);
        }
        var left = 0f;
        var next = float.MaxValue;
        foreach (var at in windows)
        {
            if (now >= at - 1f && now <= at + WindowOpen) left = Math.Max(left, at + WindowOpen - now);
            if (at > now) next = Math.Min(next, at - now);
        }
        return (left, next);
    }

    // Each job's burst in Codex's action keys: its raid buff and the personal burst the logs show
    // pressed with it. Two-minute ones (Living Shadow, Ikishoten, Raging Strikes, Devilment,
    // Manafication) are only pressed in the windows; one-minute ones (Lance Charge, Riddle of Fire,
    // No Mercy, Delirium, Inner Release) in the windows and again a minute after. Ley Lines, used
    // every ~60s in the logs on its two charges, is left free.
    private static readonly Dictionary<string, string[]> Burst = new()
    {
        ["PLD"] = ["FIGHT_OR_FLIGHT"],
        ["WAR"] = ["INNER_RELEASE"],
        ["DRK"] = ["DELIRIUM", "LIVING_SHADOW"],
        ["GNB"] = ["NO_MERCY"],
        ["SCH"] = ["CHAIN_STRATAGEM"],
        ["AST"] = ["DIVINATION"],
        ["MNK"] = ["BROTHERHOOD", "RIDDLE_OF_FIRE"],
        ["DRG"] = ["BATTLE_LITANY", "LANCE_CHARGE"],
        ["NIN"] = ["MUG", "DOKUMORI"],
        ["SAM"] = ["IKISHOTEN"],
        ["RPR"] = ["ARCANE_CIRCLE"],
        ["VPR"] = ["SERPENTS_IRE"],
        ["BRD"] = ["BATTLE_VOICE", "RADIANT_FINALE", "RAGING_STRIKES"],
        ["MCH"] = ["WILDFIRE", "BARREL_STABILIZER"],
        ["DNC"] = ["TECHNICAL_STEP", "DEVILMENT"],
        ["SMN"] = ["SEARING_LIGHT"],
        ["RDM"] = ["EMBOLDEN", "MANAFICATION"],
        ["PCT"] = ["STARRY_MUSE"],
    };

    // World time at the phase's log time 0, once the block has said where it sits (Clock).
    private float? logZero;
    private float? scheduledLogZero, logClockRequestedAt, logClockAppliedAt;
    private bool UsesScheduledP6Clock => phase == "P6" && SourceOwnsActions && SourceOwnsP6Healing;
    private bool UsesScheduledP1Clock => phase == "P1" && SourceOwnsActions && SourceOwnsP1Support;
    internal object LogClockSnapshot => new
    {
        RequestedAt = logClockRequestedAt, CallbackAt = logClockAppliedAt,
        RequestedZero = scheduledLogZero, CallbackZero = logZero, UsesScheduledP6Clock, UsesScheduledP1Clock,
    };

    // The phase log time now, or null before the block set its clock.
    public float? LogTime(SimWorld world) => (UsesScheduledP6Clock || UsesScheduledP1Clock ? scheduledLogZero ?? logZero : logZero) is { } zero ? world.Events.Elapsed - zero : null;

    // A block's place on its phase's log clock: block time t is log time t + `offset` (the offset
    // its DragonsongChoreography.Play takes).
    public static void Clock(SimWorld world, float offset)
    {
        // Mechanic events are scheduled against this invocation time, not the later display frame
        // that executes Add(0). Retain the historical callback anchor for all unselected paths.
        var requestedAt = world.Events.Elapsed;
        world.Events.Add(0f, () =>
        {
            if (Of(world) is not { } fight) return;
            fight.logClockRequestedAt = requestedAt;
            fight.logClockAppliedAt = world.Events.Elapsed;
            fight.scheduledLogZero = requestedAt - offset;
            fight.logZero = world.Events.Elapsed - offset;
            // Wall-clock anchor for checking a run against the party plan (Tools/dsr-timeline/plan-audit.js).
            Core.DiagnosticLog.Info($"[PartyPlanClock] phase={fight.Phase} log={fight.LogTime(world) ?? offset:F2}");
        });
    }

    // Whether `bot` holds the action keyed `key` (recast `recast` seconds) now: a burst action
    // outside a window, with the next window this phase nearer than half its recast. A bot pressing
    // it now would have it on cooldown through that window; past half its recast, using it now
    // gets one more use in before then.
    public bool Holds(SimWorld world, SimPartyNpc bot, string key, float recast)
    {
        if (LogTime(world) is not { } now || CombatJobCatalog.Find(bot.ClassJob) is not { } job ||
            !Burst.TryGetValue(job.Key, out var keys) || !keys.Contains(key) || FallbackBurstWindows.GetValueOrDefault(phase, []) is not { Length: > 0 } windows) return false;
        if (windows.Any(w => now >= w - 1f && now <= w + WindowOpen)) return false;
        return windows.Where(w => w > now).Select(w => w - now).DefaultIfEmpty(float.MaxValue).Min() <= recast / 2f;
    }
}
