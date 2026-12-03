#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatBard90SongPolicy
{
    public const string Profile90 = "cn-2026.10.06-dragonsong-brd90-songs-v2";
    private static readonly string[] Songs = ["WANDERERS_MINUET", "MAGES_BALLAD", "ARMYS_PAEON"];

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null)
    {
        var state = model.Snapshot;
        if (profile != Profile90 || state.GetProperty("job").GetString() != "BRD"
            || state.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("This song policy requires its explicit level90 BRD contract.");
        var active = Songs.FirstOrDefault(key => model.Resource(key) > 0);
        var minuetRemaining = active == "WANDERERS_MINUET"
            ? state.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == active)
                .GetProperty("remaining").GetDouble() : 0;
        var finalPitch = model.BossModWindow is { Phase: "P3" or "P6", DowntimeIn: > .8f and <= 3f };
        var holdPitch = model.Resource("PITCH_PERFECT") < 3 && minuetRemaining > 3 && !finalPitch;
        var caustic = model.HostileEffectRemaining("CAUSTIC_BITE", target);
        var storm = model.HostileEffectRemaining("STORMBITE", target);
        if (caustic > 0 && storm > 0 && model.Actions(3560).FirstOrDefault(a => a.Key == "IRON_JAWS" &&
                a.Ready && a.ComboReady && metadata(a.ActionId) != null && held?.Invoke(a) != true) is { } jaws &&
            Math.Min(caustic, storm) <= jaws.RecastSeconds + .67)
            return jaws;
        var selected = CombatJobActionPolicy.Select("BRD", model, target, metadata, action =>
        {
            if (held?.Invoke(action) == true) return true;
            var key = action.ResolvedKey ?? action.Key;
            if (key == "PITCH_PERFECT" && holdPitch) return true;
            return active != null && Songs.Contains(key)
                && !(active == "ARMYS_PAEON" && key == "WANDERERS_MINUET");
        }, shortCircuitAdmission: true, actionQueryProfile: CombatJobModelBridge.PriorityQuery90, gcdAware: CombatJobModelBridge.SelectedDsrPhase(model.BossModWindow?.Phase));
        // Replace a filler GCD only. Songs, weaves, Blast Arrow and other burst spenders keep their turns.
        if (selected?.Key is "BURST_SHOT" or "REFULGENT_ARROW" or "CAUSTIC_BITE" or "STORMBITE" &&
            model.BossModWindow is { Phase: "P3" or "P6", DowntimeIn: > 15f } && (storm <= 0 || caustic <= 0))
        {
            var missing = storm <= 0 ? 7407u : 7406u;
            if (model.Actions(missing).FirstOrDefault(a => a.ActionId == missing && a.Ready && a.ComboReady &&
                metadata(missing) != null && held?.Invoke(a) != true) is { } bite) return bite;
        }
        return selected;
    }
}
