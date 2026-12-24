#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatBard90SongPolicy
{
    public const string Profile90 = "cn-2026.10.06-dragonsong-brd90-songs-v2";

    internal static CombatJobModelAction? PrepareReturn(CombatJobModelBridge model, double remaining,
        Func<uint, CombatJobActionMetadata?> metadata)
    {
        // A song needs combat, but has no hostile target. Continue the cycle
        // through an actual disappearance without clipping a still active song.
        if (!double.IsFinite(remaining) || remaining < .8 || !model.SourceCanAct ||
            model.Resource("IN_COMBAT") <= 0 || model.Snapshot.GetProperty("level").GetInt32() != 90 ||
            !model.Snapshot.GetProperty("job").ValueEquals("BRD") ||
            model.Resource("ARMYS_PAEON") > 0) return null;
        return CombatBardSongPolicy.SelectDowntimeSong(model, metadata, null);
    }

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null)
    {
        if (profile != Profile90) throw new InvalidOperationException("Unknown level 90 BRD song policy.");
        var window = model.BossModWindow;
        return CombatBardSongPolicy.Select(CombatBardSongPolicy.Level90, model, target, metadata, held,
            useGcdWindows: window?.HasMovementPlan == true || CombatJobModelBridge.SelectedDsrPhase(window?.Phase),
            spendBeforeDowntime: window is { Phase: "P3" or "P6", DowntimeIn: > .8f and <= 3f } or
                { HasMovementPlan: true, DowntimeIn: > .8f and <= 3f },
            refreshMissingDots: window is { Phase: "P3" or "P6", DowntimeIn: > 15f } or
                { HasMovementPlan: true, DowntimeIn: > 15f });
    }
}

internal static class CombatBardSongPolicy
{
    internal const string Level90 = "cn-2026.10.06-brd-rotation90-v1";
    internal const string Level100 = "cn-2026.10.06-brd-rotation100-v1";
    // Keep the established priority order. Insert only the upgraded attacks and Dawntrail follow-ups.
    private static readonly string[] Priority100 = CombatJobActionPolicy.Priority("BRD").SelectMany(key => key switch
    {
        "BLOODLETTER" => new[] { "HEARTBREAK_SHOT", key },
        "BLAST_ARROW" => new[] { "RADIANT_ENCORE", "RESONANT_ARROW", key },
        _ => new[] { key }
    }).ToArray();
    private static readonly string[] Songs = ["WANDERERS_MINUET", "MAGES_BALLAD", "ARMYS_PAEON"];
    private static readonly uint[] SongButtons = [3559, 114, 116];

    private static bool HoldSong(string? active, string next) => active != null && Songs.Contains(next) &&
        !(active == "ARMYS_PAEON" && next == "WANDERERS_MINUET");

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken? target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null, bool useGcdWindows = true,
        bool spendBeforeDowntime = false, bool refreshMissingDots = true, bool spendBeforeEnrage = false,
        (float Left, float UntilNext)? partyBurst = null, (double TargetableFor, double HiddenFor)? intermission = null,
        Func<uint, bool>? hitsTwoTargets = null)
    {
        var state = model.Snapshot;
        bool level100 = profile == Level100 && model.BardProfile == Level100;
        bool level90 = profile == Level90 && state.GetProperty("level").GetInt32() == 90;
        if (state.GetProperty("job").GetString() != "BRD" || !(level90 || level100))
            throw new InvalidOperationException("The BRD song policy requires a matching job and level profile.");
        if (level100)
        {
            if (!model.SourceCanAct || model.BossModActor(model.SourceActor) is not { Alive: true } caster) return null;
            if (target == null || model.BossModActor(target) is not { Alive: true, Targetable: true, Hostile: true } enemy ||
                enemy.Health <= enemy.HealthFloor)
                return model.Resource("IN_COMBAT") > 0 ? SelectDowntimeSong(model, metadata, held) : null;
            var reserved = held;
            held = action => reserved?.Invoke(action) == true || !CombatAttackTarget.CanSubmit(action,
                metadata(action.ActionId), caster.Position, caster.HitboxRadius, enemy.Position, enemy.HitboxRadius, false);
        }
        if (target == null) return null;
        var active = Songs.FirstOrDefault(key => model.Resource(key) > 0);
        var minuetRemaining = active == "WANDERERS_MINUET"
            ? state.GetProperty("resources").EnumerateArray().Single(r => r.GetProperty("key").GetString() == active)
                .GetProperty("remaining").GetDouble() : 0;
        var holdPitch = model.Resource("PITCH_PERFECT") < 3 && minuetRemaining > 3 && !spendBeforeDowntime;
        var caustic = model.HostileEffectRemaining("CAUSTIC_BITE", target);
        var storm = model.HostileEffectRemaining("STORMBITE", target);
        if (caustic > 0 && storm > 0 && (!level100 || Math.Min(caustic, storm) <= 4) && model.Actions(3560).FirstOrDefault(a => a.Key == "IRON_JAWS" &&
                a.Ready && a.ComboReady && metadata(a.ActionId) != null && held?.Invoke(a) != true) is { } jaws &&
            Math.Min(caustic, storm) <= jaws.RecastSeconds + .67)
            return jaws;
        var selected = CombatJobActionPolicy.Select("BRD", model, target, metadata, action =>
        {
            if (held?.Invoke(action) == true) return true;
            var key = action.ResolvedKey ?? action.Key;
            if (level100 && partyBurst is { } window && key is ("BATTLE_VOICE" or "RAGING_STRIKES" or "RADIANT_FINALE" or "BARRAGE") &&
                CombatRaidBurstPlanner.ReserveForWindow(window, action.RecastSeconds)) return true;
            if (key is ("RADIANT_FINALE" or "RAGING_STRIKES") && !spendBeforeEnrage && !spendBeforeDowntime &&
                model.Resource("BATTLE_VOICE") == 0)
            {
                var voice = model.SecondsToNextCharge("cd_BATTLE_VOICE");
                if (level90 && key == "RADIANT_FINALE" && voice is > 0 and <= 20 &&
                    model.BossModWindow is { HasMovementPlan: true, TargetWillChange: true, DowntimeIn: var left } &&
                    left > voice && model.Resource("ARMYS_PAEON") > 0) return true;
                // Finale recovers ten seconds earlier than Voice. A continuous
                // damage window can use both buffs on the same burst again.
                if ((level100 || level90 && model.BossModWindow is { HasMovementPlan: true } planned &&
                    planned.DowntimeIn >= voice + 20) && HoldForBattleVoice(key, voice)) return true;
            }
            // Blast Arrow Ready lasts ten seconds. If the target will disappear before the next
            // weaponskill and stay away past expiry, keep Soul Voice for the returning target.
            if (level100 && key == "APEX_ARROW" && (model.Resource("SOUL_VOICE") < 80 || intermission is { } gap &&
                gap.TargetableFor < action.RecastSeconds && gap.TargetableFor + gap.HiddenFor >= 10)) return true;
            if (level90 && key == "APEX_ARROW" && model.BossModWindow is
                { HasMovementPlan: true, DowntimeIn: > 0 and var remaining, UntargetableDuration: >= 10 } &&
                remaining < action.RecastSeconds + .65 && model.Resource("SOUL_VOICE") >= 80) return true;
            if (level90 && key == "APEX_ARROW" &&
                model.BossModWindow is { HasMovementPlan: true, SecondTargetIn: > 0 and <= 18 and var opens, DowntimeIn: var until } &&
                until > opens + action.RecastSeconds + 1.1 && model.Resource("SOUL_VOICE") >= 80) return true;
            // Bloodletter and Rain of Death spend the same charges. Keep
            // room for a Ballad proc and let the live area check choose the shot.
            if (level90 && key == "BLOODLETTER" &&
                model.BossModWindow is { HasMovementPlan: true, SecondTargetIn: > 0 and <= 6 and var second,
                    DowntimeIn: var horizon } && horizon > second + 2.5)
            {
                var pool = state.GetProperty("cooldowns").EnumerateArray()
                    .FirstOrDefault(c => c.GetProperty("key").ValueEquals("cd_HEARTBREAK_SHOT"));
                if (pool.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    pool.GetProperty("stacks").GetInt32() < pool.GetProperty("maxStacks").GetInt32() - 1)
                    return true;
            }
            if (key == "PITCH_PERFECT" && holdPitch) return true;
            return HoldSong(active, key);
        }, shortCircuitAdmission: true, actionQueryProfile: level100 ? CombatJobModelBridge.BardPriority100 : CombatJobModelBridge.PriorityQuery90,
            gcdAware: useGcdWindows, bardRecoveryWeave: useGcdWindows, priorityOverride: level100 ? Priority100 : null);
        // Replace a filler GCD only. Songs, weaves, Blast Arrow and other burst spenders keep their turns.
        if (selected?.Key is "BURST_SHOT" or "REFULGENT_ARROW" or "CAUSTIC_BITE" or "STORMBITE" &&
            refreshMissingDots && (storm <= 0 || caustic <= 0))
        {
            var missing = storm <= 0 ? 7407u : 7406u;
            if (model.Actions(missing).FirstOrDefault(a => a.ActionId == missing && a.Ready && a.ComboReady &&
                metadata(missing) != null && held?.Invoke(a) != true) is { } bite) return bite;
        }
        if (level100 && selected != null && hitsTwoTargets != null)
        {
            var area = (selected.ResolvedKey ?? selected.Key) switch
            {
                "BURST_SHOT" => 25783u,
                "REFULGENT_ARROW" when model.Resource("BARRAGE") == 0 => 16494u,
                "HEARTBREAK_SHOT" => 117u,
                _ => 0u
            };
            if (area != 0 && hitsTwoTargets(area) && model.Actions(area).FirstOrDefault(a => a.ActionId == area && a.Ready && a.ComboReady &&
                held?.Invoke(a) != true) is { } cleave) return cleave;
        }
        return selected;
    }

    internal static bool HoldForBattleVoice(string key, double secondsToVoice)
    {
        // A free Battle Voice can go in the following weave. Only wait when its cooldown is still ticking.
        if (secondsToVoice <= 0 || !double.IsFinite(secondsToVoice)) return false;
        return key switch
        {
            "RADIANT_FINALE" => secondsToVoice <= 15,
            "RAGING_STRIKES" => secondsToVoice <= 10,
            _ => false
        };
    }

    internal static CombatJobModelAction? SelectDowntimeSong(CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool>? held)
    {
        // Songs target the bard and keep their normal recasts during encounter downtime.
        var current = Songs.FirstOrDefault(key => model.Resource(key) > 0);
        for (int i = 0; i < Songs.Length; i++)
        {
            if (HoldSong(current, Songs[i])) continue;
            var id = SongButtons[i];
            if (metadata(id) is { CanTargetSelf: true, CanTargetHostile: false } &&
                model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.Key == Songs[i] && held?.Invoke(a) != true) is { } song)
                return song;
        }
        return null;
    }
}
