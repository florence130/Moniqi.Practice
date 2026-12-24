#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public static class CombatNinja90Rotation
{
    internal const string Level100 = "cn-2026.10.06-nin-rotation100-v1";
    // Retain a scheduled burst input across occupied mudra and weave slots. Execution still
    // requires its own cooldown, and Phantom Kamaitachi requires the Bunshin proc.
    internal static int BurstRetryMs(uint action) => action switch
    {
        3566 => 8500,
        25774 => 14000,
        _ => 0
    };

    // Both spenders cost 50. One reachable Spinning Edge before Bunshin earns five Ninki.
    internal static bool CanPayForBunshinAfterSpender(decimal ninki, bool spinningEdgeBeforeBunshin) =>
        ninki >= 100 || ninki >= 95 && spinningEdgeBeforeBunshin;

    internal static bool SpendRaiju(CombatJobModelBridge model) => model.Resource("RAIJU_READY") > 0;

    internal static CombatJobModelAction? EarnedRaiju(CombatJobModelBridge model, uint planned)
    {
        if (model.JobRotationProfile != Level100 || planned is not (2240 or 2242 or 2255 or 3563) ||
            !SpendRaiju(model) || model.Resource("MUDRA") > 0 || model.Resource("TEN_CHI_JIN") > 0) return null;
        return model.Actions(25778).FirstOrDefault(action => action.Ready && action.ActionId == 25778);
    }

    internal static uint ComboFinisher(decimal kazematoi) => kazematoi > 0 ? 2255u : 3563u;

    public const string Profile90 = "cn-2026.10.06-dragonsong-nin90-v1";

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null)
    {
        var state = model.Snapshot;
        if (profile != Profile90 || state.GetProperty("job").GetString() != "NIN"
            || state.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("This rotation requires its explicit level90 NIN contract.");
        var advice = model.SeatCandidates?.Invoke(state);
        IReadOnlyList<CombatJobModelAction>? actions = advice is { Length: > 0 } ? null : model.Actions();
        var gcd = state.GetProperty("cooldowns").EnumerateArray().FirstOrDefault(c => c.GetProperty("key").GetString() == "cd_GCD");
        var gcdLeft = gcd.ValueKind == JsonValueKind.Object && gcd.GetProperty("stacks").GetInt32() == 0
            ? gcd.GetProperty("nextStack").GetDouble() : 0;
        var protectGcd = model.BossModWindow?.Phase == "P7";
        decimal Resource(string key) => model.Resource(key);
        double Remaining(string key) => state.GetProperty("resources").EnumerateArray()
            .Where(r => r.GetProperty("key").GetString() == key && r.GetProperty("value").GetDecimal() > 0)
            .Select(r => r.GetProperty("remaining").ValueKind == JsonValueKind.Number
                ? r.GetProperty("remaining").GetDouble() : double.PositiveInfinity).DefaultIfEmpty(0).Max();
        JsonElement Cooldown(string key) => state.GetProperty("cooldowns").EnumerateArray()
            .FirstOrDefault(c => c.GetProperty("key").GetString() == key);
        double Until(string key) => Cooldown(key) is { ValueKind: JsonValueKind.Object } cd
            ? cd.GetProperty("nextStack").GetDouble() : double.PositiveInfinity;
        int Stacks(string key) => Cooldown(key) is { ValueKind: JsonValueKind.Object } cd
            ? cd.GetProperty("stacks").GetInt32() : 0;

        var tracker = (int)Resource("MUDRA_TRACKER");
        var kassatsu = Resource("KASSATSU") > 0;
        var shadow = Resource("SHADOW_WALKER") > 0;
        var trickIn = Until("cd_TRICK_ATTACK");
        var trick = model.HostileEffectRemaining("TRICK_ATTACK", target) > 0;
        var wantSuiton = !shadow && !kassatsu && trickIn <= 20;

        IReadOnlyList<CombatJobModelAction>? opening = null;
        CombatJobModelAction? Lookup(string key)
        {
            // Advice predicts the first lookup only. Even if the owner omits Bunshin,
            // check it before Ten. Any other key resumes the full policy in place.
            if (actions == null && advice != null)
            {
                var suggested = advice;
                advice = null;
                if (key == "BUNSHIN" && wantSuiton && suggested.Contains("TEN"))
                    opening = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, ["BUNSHIN", "TEN"]);
                else if (suggested.Contains(key) && model.ActionByKey(key) is { } exact)
                    return exact;
            }
            if (opening?.FirstOrDefault(a => a.Key == key) is { } row) return row;
            opening = null;
            actions ??= model.Actions();
            return actions.FirstOrDefault(a => a.Key == key);
        }

        CombatJobModelAction? Ready(string key) => Lookup(key) is { Ready: true, ComboReady: true } a
            && (!protectGcd || a.Kind != "ability" || gcdLeft >= .75) && metadata(a.ActionId) != null && held?.Invoke(a) != true ? a : null;
        CombatJobModelAction? First(params string[] keys) => keys.Select(Ready).FirstOrDefault(a => a != null);

        if (Resource("TEN_CHI_JIN") > 0)
            return Ready(tracker switch
            {
                0 => "FUMA_SHURIKEN_TEN", 1 => "RAITON_CHI", 12 => "SUITON_JIN", _ => ""
            });
        if (Resource("MUDRA") > 0 || tracker > 0 || Resource("BUNNY") > 0)
        {
            if (Resource("BUNNY") > 0) return Ready("RABBIT_MEDIUM");
            var continuation = tracker switch
            {
                1 => Ready(kassatsu ? "JIN" : "CHI"),
                2 => Ready(kassatsu ? "JIN" : wantSuiton ? "TEN" : "JIN"),
                3 => Ready("TEN"),
                12 => Ready(wantSuiton ? "JIN" : "RAITON"),
                21 => Ready(wantSuiton ? "JIN" : "KATON"),
                13 or 23 when kassatsu => Ready("HYOSHO_RANRYU"),
                32 => Ready("RAITON"),
                123 or 213 => Ready("SUITON"),
                _ => First("HYOSHO_RANRYU", "RAITON", "SUITON", "FUMA_SHURIKEN", "HYOTON", "KATON", "HUTON", "DOTON", "RABBIT_MEDIUM")
            };
            if (continuation != null || model.BossModWindow is not ({ Phase: "P3" } or { HasMovementPlan: true }) ||
                Remaining("MUDRA") > 4)
                return continuation;
            // A single sign already prepares Fuma. Release that original ninjutsu if
            // the intended second sign remains unavailable well past its 0.5 s recast.
            return tracker is 1 or 2 or 3 ? Ready("FUMA_SHURIKEN") : null;
        }

        var ninki = Resource("NINKI");
        var kazematoi = Resource("KAZEMATOI");
        var combo = Resource("NIN_COMBO_TRACKER");
        var raiju = Resource("RAIJU_READY");
        if (!protectGcd && shadow && kazematoi > 0 && Ready("TRICK_ATTACK") is { } originalAttack) return originalAttack;
        if ((protectGcd || combo == 2 || trick) && Ready("DOKUMORI") is { } dokumori)
        {
            if (ninki > 60 && First("BUNSHIN", "BHAVACAKRA") is { } spend) return spend;
            return dokumori;
        }
        if (shadow && (protectGcd || kazematoi > 0) && Ready("TRICK_ATTACK") is { } attack) return attack;
        if (Ready("BUNSHIN") is { } bunshin) return bunshin;
        if ((protectGcd ? trick || shadow && trickIn <= 8 : shadow && trickIn <= 12) && Ready("KASSATSU") is { } prepare) return prepare;
        if (protectGcd && shadow && trickIn > 40 && Ready("MEISUI") is { } recovered)
        {
            if (ninki > 50 && Ready("BHAVACAKRA") is { } spend) return spend;
            return recovered;
        }
        if (trick)
        {
            if (kassatsu && Ready("TEN") is { } hyosho) return hyosho;
            if (Ready("DREAM_WITHIN_A_DREAM") is { } dream) return dream;
            if (!kassatsu && (protectGcd || raiju > 0) && Ready("TEN_CHI_JIN") is { } tcj) return tcj;
            if (shadow && trickIn > 40 && Ready("MEISUI") is { } meisui)
            {
                if (ninki > 50 && Ready("BHAVACAKRA") is { } spend) return spend;
                return meisui;
            }
            if (Ready("BHAVACAKRA") is { } bhava) return bhava;
        }
        if (ninki >= 80 && Ready("BHAVACAKRA") is { } overflow) return overflow;
        if (wantSuiton && Ready("TEN") is { } suiton) return suiton;
        if (kassatsu && (!shadow || Remaining("KASSATSU") <= (protectGcd ? 6 : 3)) && Ready("TEN") is { } expiry) return expiry;
        if (SpendRaiju(model) && Ready("FLEETING_RAIJU") is { } fleeting) return fleeting;
        if ((trick || Stacks("cd_MUDRA") >= 2) && !kassatsu && Ready("TEN") is { } raiton) return raiton;
        if ((trick || kazematoi == 0 || Remaining("PHANTOM_KAMAITACHI_READY") <= 5)
            && Ready("PHANTOM_KAMAITACHI") is { } phantom) return phantom;
        return First(ComboFinisher(kazematoi) == 3563 ? "ARMOR_CRUSH" : "AEOLIAN_EDGE", "GUST_SLASH", "SPINNING_EDGE");
    }
}
