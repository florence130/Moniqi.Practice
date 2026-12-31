#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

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
        if (profile != Profile90 || !state.GetProperty("job").ValueEquals("NIN")
            || state.GetProperty("level").GetInt32() != 90)
            throw new InvalidOperationException("This rotation requires its explicit level90 NIN contract.");
        var selection = new Selection(model, metadata, held);
        return selection.Choose(target);
    }

    // This cursor lives for one decision. Predictions never change the priority
    // order, and a remainder lookup cannot replay a rejected first button.
    private struct Selection
    {
        private static readonly string[] Opener = ["BUNSHIN", "TEN"];
        private readonly CombatJobModelBridge model;
        private readonly Func<uint, CombatJobActionMetadata?> metadata;
        private readonly Func<CombatJobModelAction, bool>? held;
        private readonly bool protectGcd;
        private readonly double gcdLeft;
        private readonly string[]? advice;
        private readonly bool local;
        private bool queried;
        private bool wantSuiton;
        private bool signsActive;
        private IReadOnlyList<CombatJobModelAction>? opening;
        private IReadOnlyList<CombatJobModelAction>? actions;

        internal Selection(CombatJobModelBridge model, Func<uint, CombatJobActionMetadata?> metadata,
            Func<CombatJobModelAction, bool>? held)
        {
            this.model = model;
            this.metadata = metadata;
            this.held = held;
            local = model.SeatCandidates == null;
            advice = model.SeatCandidates?.Invoke(model.Snapshot);
            protectGcd = model.BossModWindow?.Plan.FinalUptime == true;
            gcdLeft = CombatJobActionPolicy.GcdRemaining(model);
        }

        private readonly decimal Resource(string key) => model.Resource(key);
        private readonly double Remaining(string key) =>
            CombatJobActionPolicy.ResourceRemaining(model, key, double.PositiveInfinity);

        private static CombatJobModelAction? Find(IReadOnlyList<CombatJobModelAction> rows, string key)
        {
            for (var i = 0; i < rows.Count; ++i)
                if (rows[i].Key == key) return rows[i];
            return null;
        }

        private CombatJobModelAction? Lookup(string key)
        {
            if (!queried)
            {
                queried = true;
                // Check Bunshin first even if a seat suggests only the first sign.
                if (key == "BUNSHIN" && wantSuiton && (local || advice?.Contains("TEN") == true))
                    opening = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, Opener);
                else if ((local && signsActive || advice?.Contains(key) == true) && model.ActionByKey(key) is { } exact)
                    return exact;
            }
            if (opening != null && Find(opening, key) is { } row) return row;
            opening = null;
            return Find(actions ??= model.Actions(), key);
        }

        private CombatJobModelAction? Ready(string key)
        {
            if (key.Length == 0 || Lookup(key) is not { Ready: true, ComboReady: true } action) return null;
            if (protectGcd && action.Kind == "ability" && gcdLeft < .75) return null;
            return metadata(action.ActionId) != null && held?.Invoke(action) != true ? action : null;
        }

        private CombatJobModelAction? First(params ReadOnlySpan<string> keys)
        {
            foreach (var key in keys)
                if (Ready(key) is { } action) return action;
            return null;
        }

        internal CombatJobModelAction? Choose(CombatActorToken target)
        {
            var tracker = (int)Resource("MUDRA_TRACKER");
            var kassatsu = Resource("KASSATSU") > 0;
            var shadow = Resource("SHADOW_WALKER") > 0;
            var trickIn = model.Cooldowns.Find("cd_TRICK_ATTACK")?.NextStack ?? double.PositiveInfinity;
            wantSuiton = !shadow && !kassatsu && trickIn <= 20;
            var tenChiJin = Resource("TEN_CHI_JIN") > 0;
            var bunny = Resource("BUNNY") > 0;
            signsActive = tenChiJin || tracker > 0 || bunny || Resource("MUDRA") > 0;
            if (tenChiJin)
                return Ready(tracker switch
                {
                    0 => "FUMA_SHURIKEN_TEN", 1 => "RAITON_CHI", 12 => "SUITON_JIN", _ => ""
                });
            if (signsActive) return ContinueSigns(tracker, kassatsu, bunny);
            return OutsideSigns(kassatsu, shadow, trickIn, model.HostileEffectRemaining("TRICK_ATTACK", target) > 0);
        }

        private CombatJobModelAction? ContinueSigns(int tracker, bool kassatsu, bool bunny)
        {
            if (bunny) return Ready("RABBIT_MEDIUM");
            var continuation = tracker switch
            {
                1 => Ready(kassatsu ? "JIN" : "CHI"),
                2 => Ready(wantSuiton ? "TEN" : "JIN"),
                3 => Ready("TEN"),
                12 => Ready(wantSuiton ? "JIN" : "RAITON"),
                21 => Ready(wantSuiton ? "JIN" : "KATON"),
                13 or 23 when kassatsu => Ready("HYOSHO_RANRYU"),
                32 => Ready("RAITON"),
                123 or 213 => Ready("SUITON"),
                _ => First("HYOSHO_RANRYU", "RAITON", "SUITON", "FUMA_SHURIKEN", "HYOTON", "KATON", "HUTON", "DOTON", "RABBIT_MEDIUM")
            };
            if (continuation != null || model.BossModWindow is not ({ Plan.RepeatedMovement: true } or { HasMovementPlan: true }) ||
                Remaining("MUDRA") > 4)
                return continuation;
            // A single sign already prepares Fuma. Release that original ninjutsu if
            // the intended second sign remains unavailable well past its 0.5 s recast.
            return tracker is 1 or 2 or 3 ? Ready("FUMA_SHURIKEN") : null;
        }

        private CombatJobModelAction? OutsideSigns(bool kassatsu, bool shadow, double trickIn, bool trick)
        {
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
            if (raiju > 0 && Ready("FLEETING_RAIJU") is { } fleeting) return fleeting;
            if ((trick || model.Cooldowns.Find("cd_MUDRA")?.Charges >= 2) && !kassatsu && Ready("TEN") is { } raiton) return raiton;
            if ((trick || kazematoi == 0 || Remaining("PHANTOM_KAMAITACHI_READY") <= 5)
                && Ready("PHANTOM_KAMAITACHI") is { } phantom) return phantom;
            return First(ComboFinisher(kazematoi) == 3563 ? "ARMOR_CRUSH" : "AEOLIAN_EDGE", "GUST_SLASH", "SPINNING_EDGE");
        }
    }
}
