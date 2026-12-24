#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatBlackMage90Rotation
{
    public const string Profile90 = "cn-2026.10.06-dragonsong-blm90-v3";

    // Exactly the keys consulted below. This is deliberately separate from the
    // generic BLM priority list, which does not contain Manafont.
    private static readonly uint[] NidhoggMovementSpells = [25797, 16507, 152, 153];
    private static readonly string[] QueryKeys =
    [
        "MANAFONT", "LEY_LINES", "TRIPLECAST", "AMPLIFIER", "XENOGLOSSY",
        "THUNDER_III", "PARADOX", "DESPAIR", "FIRE_IV", "FIRE",
        "BLIZZARD_III", "BLIZZARD_IV", "FIRE_III", "TRANSPOSE", "SWIFTCAST",
    ];

    // Original BLM application delays, measured from spell confirmation.
    // A spell which confirms before target loss can still miss its target.
    private static CombatJobModelAction? LastSpell(CombatJobModelBridge model, CombatBossModWindow window,
        Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool>? held, bool moving)
    {
        if (!model.SourceCanAct || CombatDragonsongP1Offense.GcdRemaining(model) > .05) return null;
        CombatJobModelAction? Fits(string key, double delay)
        {
            if (model.ActionByKey(key) is not { Ready: true, ComboReady: true } spell ||
                window.DowntimeIn > spell.RecastSeconds + .556 || spell.CastSeconds + delay >= window.DowntimeIn ||
                spell.CastSeconds > 0 && (moving || spell.CastSeconds - .5f > window.MaxCastTime) ||
                metadata(spell.ActionId) == null || held?.Invoke(spell) == true) return null;
            return spell;
        }
        var savePolyglot = !moving && window.RaidBuffsIn < float.MaxValue &&
            window.SecondTargetIn is > 0 and <= 9 && model.Resource("POLYGLOT") == 1;
        return (savePolyglot ? null : Fits("XENOGLOSSY", .63)) ??
            (model.Resource("ASTRAL_FIRE") == 3 ? Fits("DESPAIR", .556) : null) ??
            Fits("PARADOX", .624) ?? (model.Resource("FIRESTARTER") > 0 ? Fits("FIRE_III", 1.292) : null);
    }

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null, string? actionQueryProfile = null, bool movementRequired = false, bool moving = false)
    {
        var state=model.Snapshot;
        if(profile!=Profile90||state.GetProperty("job").GetString()!="BLM"||state.GetProperty("level").GetInt32()!=90)
            throw new InvalidOperationException("This rotation requires its explicit level90 BLM contract.");
        if(model.DsrLeyLinesProfile==CombatDsrLeyLinesRules.Profile90)
        {
            var plannedEncounter = model.BossModWindow?.HasMovementPlan == true;
            if (model.BossModWindow is { HasMovementPlan: true, DowntimeIn: > .556f and <= 3.1f } ending &&
                LastSpell(model, ending, metadata, held, moving) is { } last) return last;
            // Fire IV applies 1.159 s after the cast. When only one order lets
            // both spells land, keep the instant Xenoglossy for the last GCD.
            if (!moving && model.BossModWindow is { HasMovementPlan: true, DowntimeIn: > 3 and < 6, SecondTargetIn: not 0 } closing &&
                model.Resource("ASTRAL_FIRE") == 3 && model.Resource("POLYGLOT") == 1 &&
                model.SourceCanAct && CombatDragonsongP1Offense.GcdRemaining(model) <= .05 &&
                model.ActionByKey("FIRE_IV") is { Ready: true, ComboReady: true, CastSeconds: > 0 } fireIV &&
                model.ActionByKey("XENOGLOSSY") is { Ready: true, ComboReady: true } xeno &&
                closing.CastFits(fireIV.CastSeconds) && fireIV.CastSeconds + 1.159 < closing.DowntimeIn &&
                Math.Max(fireIV.RecastSeconds, fireIV.CastSeconds) + .63 + CombatAutomaticInput.ModelBatchSeconds < closing.DowntimeIn &&
                xeno.RecastSeconds + fireIV.CastSeconds + 1.159 >= closing.DowntimeIn &&
                metadata(fireIV.ActionId) != null && metadata(xeno.ActionId) != null &&
                held?.Invoke(fireIV) != true && held?.Invoke(xeno) != true) return fireIV;
            if (model.BossModWindow is { HasMovementPlan: true } burn &&
                (burn.SecondTargetIn == 0 || burn.DowntimeIn is > .63f and <= 15f &&
                    (moving || burn.SecondTargetIn is not (> 0 and <= 20) || model.Resource("POLYGLOT") > 1)) &&
                model.Resource("POLYGLOT") > 0 && model.SourceCanAct &&
                CombatDragonsongP1Offense.GcdRemaining(model) <= .05 && metadata(16507) != null &&
                model.ActionByKey("XENOGLOSSY") is { Ready: true, ComboReady: true } polyglotSpell &&
                held?.Invoke(polyglotSpell) != true) return polyglotSpell;
            if ((model.BossModWindow is { Phase: "P6" or "P7", DowntimeIn: > 0 } || plannedEncounter) &&
                model.Resource("ASTRAL_FIRE") == 1 && model.Resource("UMBRAL_HEART") == 3 && model.Resource("FIRESTARTER") > 0 &&
                CombatDragonsong90ActionPolicy.SourceCanAct(model) && CombatDragonsongP1Offense.GcdRemaining(model) <= .05 &&
                metadata(152) != null && model.ActionByKey("FIRE_III") is { Ready: true, ComboReady: true, CastSeconds: 0 } firestarter &&
                held?.Invoke(firestarter) != true) return firestarter;
            if (model.BossModWindow is { Phase: "P3", MaxCastTime: >= 0 and < 4 } dive &&
                CombatDragonsong90ActionPolicy.SourceCanAct(model) && CombatDragonsongP1Offense.GcdRemaining(model) <= .05 &&
                model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0 &&
                model.Actions(3577).First(a => a.Key == "FIRE_IV").CastSeconds - .5f > dive.MaxCastTime)
            {
                // Use the proc on this GCD. Merely observing its gauge suppressed instant
                // preparation even when the selected action was a long Fire IV.
                foreach (var id in NidhoggMovementSpells)
                    if (model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.ComboReady && a.CastSeconds == 0 &&
                        metadata(id) != null && held?.Invoke(a) != true &&
                        (id != 153 || model.HostileEffectRemaining("THUNDER_III", target) < 3)) is { } instant)
                        return instant;
            }
            // Crossing from three Umbral Ice stacks with three hearts grants a new Paradox.
            // Spend the existing ice proc before the next fire transition can overwrite it.
            if ((model.BossModWindow?.Phase == "P3" || plannedEncounter) && model.Resource("UMBRAL_ICE") == 3 &&
                model.Resource("UMBRAL_HEART") == 3 && model.Resource("PARADOX") > 0 &&
                CombatDragonsong90ActionPolicy.SourceCanAct(model) && metadata(25797) != null &&
                model.Actions(25797).FirstOrDefault(a => a.Key == "PARADOX" && a.CastSeconds == 0) is { } paradox &&
                held?.Invoke(paradox) != true)
            {
                if (paradox.Ready) return paradox;
                var previousHold = held;
                held = a => a.Key is "TRANSPOSE" or "FIRE_III" || previousHold?.Invoke(a) == true;
            }
            // Spend the last Triplecast on the third jump, tower and wheels when it can
            // cover consecutive moving GCDs. Actual travel and imminent casts keep priority.
            if (!moving && model.BossModWindow is { Phase: "P3", PhaseElapsed: >= 25f and < 46.87f, MaxCastTime: > 3, RaidBuffsLeft: <= 0 } &&
                model.Snapshot.GetProperty("cooldowns").EnumerateArray().Any(row => row.GetProperty("key").GetString() == "cd_TRIPLECAST" &&
                    row.GetProperty("stacks").GetInt32() == 1 && row.GetProperty("nextStack").GetDouble() > 5))
            {
                var originalHold = held;
                held = a => a.Key == "TRIPLECAST" || originalHold?.Invoke(a) == true;
            }
            var callerHeld = held;
            // In the two continuous runs the last Polyglot went into a stationary GCD before
            // the third dive, followed by five Scathes while the instant-cast cooldowns recovered.
            var reserveWindow = model.BossModWindow is { Phase: "P3", PhaseElapsed: >= 36.9f and < 51.31f, MaxCastTime: > 3, RaidBuffsLeft: <= 0 } or
                { Phase: "P7", MaxCastTime: > 3 and < 20, RaidBuffsLeft: <= 0 };
            var saveForTwoTargets = model.BossModWindow is { HasMovementPlan: true, SecondTargetIn: > 0 and <= 20 };
            var reserveMovementGcd = !moving && model.Resource("POLYGLOT") == 1 && (saveForTwoTargets ||
                reserveWindow && model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0);
            if (reserveMovementGcd)
                held = a => a.Key == "XENOGLOSSY" || callerHeld?.Invoke(a) == true;
            var chosen = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90,model,target,metadata,_=>true,held,moving);
            if (reserveMovementGcd && (chosen == null || chosen.Key == "SCATHE"))
                chosen = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90,model,target,metadata,_=>true,callerHeld,moving);
            held = callerHeld;
            // Keep one charge for movement until a hard cast would miss the end
            // of the window. The last instant can still land after a full recast.
            if (plannedEncounter && chosen == null && CombatDragonsong90ActionPolicy.SourceCanAct(model) &&
                model.Resource("ASTRAL_FIRE") == 3 && model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0 &&
                CombatDragonsongP1Offense.GcdRemaining(model) is >= .85 and var weave &&
                model.BossModWindow!.DowntimeIn > weave + .7 &&
                model.Actions(3577).Any(a => a.Key == "FIRE_IV" && a.CastSeconds > 0 && a.ManaCost <= model.Resource("MANA")) &&
                (state.GetProperty("cooldowns").EnumerateArray().Any(c => c.GetProperty("key").ValueEquals("cd_TRIPLECAST") &&
                    c.GetProperty("stacks").GetInt32() == c.GetProperty("maxStacks").GetInt32()) ||
                 model.Actions(3577).Any(a => a.Key == "FIRE_IV" && a.CastSeconds > 0 &&
                    model.BossModWindow.DowntimeIn - weave > a.RecastSeconds + 1.16 &&
                    model.BossModWindow.DowntimeIn - weave <= a.RecastSeconds + a.CastSeconds + 1.16)) &&
                metadata(7421) != null && model.ActionByKey("TRIPLECAST") is { Ready: true, ComboReady: true } triple &&
                held?.Invoke(triple) != true)
                return triple;
            // The upstream weave-only policy cannot start Triplecast when movement has
            // already left a ready GCD idle. Prepare the original instant-cast action
            // rather than waiting for the entire move with a usable charge in reserve.
            if (model.BossModWindow is { } movementWindow &&
                (moving && CombatJobModelBridge.SelectedDsrPhase(movementWindow.Phase) ||
                 movementWindow.Phase is "P3" or "P7" && movementWindow.MaxCastTime < float.MaxValue) &&
                CombatDragonsong90ActionPolicy.SourceCanAct(model) &&
                model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0)
            {
                var remainingGcd = CombatDragonsongP1Offense.GcdRemaining(model);
                var hardcast = model.Actions(3577).First(a => a.Key == "FIRE_IV").CastSeconds;
                var cannotFinishNext = moving || movementWindow.MaxCastTime < remainingGcd + Math.Max(0, hardcast - .5);
                var hasInstant = model.Resource("POLYGLOT") > 0 || model.Resource("PARADOX") > 0 ||
                    model.Resource("FIRESTARTER") > 0 || model.Resource("THUNDERHEAD") > 0;
                if (movementWindow.Phase == "P3" && cannotFinishNext && !moving && remainingGcd >= .85 &&
                    movementWindow.MaxCastTime < 4 && model.Resource("POLYGLOT") == 0 && model.Resource("PARADOX") == 0 &&
                    model.Resource("FIRESTARTER") == 0 && model.HostileEffectRemaining("THUNDER_III", target) >= 3)
                    hasInstant = false;
                if (cannotFinishNext && !hasInstant && (remainingGcd >= .85 || remainingGcd <= .05 && (chosen == null || chosen.Key == "SCATHE")))
                    foreach (var key in new[] { "TRIPLECAST", "SWIFTCAST" })
                        if (model.Actions(key == "TRIPLECAST" ? 7421u : 7561u).FirstOrDefault(a => a.Key == key && a.Ready && a.ComboReady &&
                                metadata(a.ActionId) != null && held?.Invoke(a) != true) is { } preparation)
                            return preparation;
            }
            return chosen;
        }
        var actions=actionQueryProfile==null?model.Actions():model.ActionsForPriority(actionQueryProfile,QueryKeys);
        CombatJobModelAction? Ready(string key)=>actions.FirstOrDefault(a=>a.Key==key&&a.Ready&&a.ComboReady
            &&metadata(a.ActionId)!=null&&held?.Invoke(a)!=true);
        decimal Resource(string key)=>model.Resource(key);
        var fire=Resource("ASTRAL_FIRE");var ice=Resource("UMBRAL_ICE");
        var mana=Resource("MANA");var hearts=Resource("UMBRAL_HEART");
        var polyglot=Resource("POLYGLOT");
        var polyglotCap=state.GetProperty("resources").EnumerateArray()
            .Where(r=>r.GetProperty("key").GetString()=="POLYGLOT").Select(r=>r.GetProperty("max").GetDecimal()).Single();

        CombatJobModelAction? Gcd()
        {
            if(polyglot>=polyglotCap&&Ready("XENOGLOSSY") is{} capped)return capped;
            if(Ready("THUNDER_III") is{} thunder&&model.HostileEffectRemaining("THUNDER_III",target)<3)return thunder;
            if(fire>0)
            {
                if(fire<3&&Ready("FIRE_III") is{} reentry)return reentry;
                if(hearts==0&&mana>=1600&&Ready("PARADOX") is{} paradox)return paradox;
                if(mana<2400&&Ready("DESPAIR") is{} despair)return despair;
                if(Ready("FIRE_IV") is{} fireIv)return fireIv;
                if(Ready("FIRE") is{} fireFallback)return fireFallback;
                if(Ready("XENOGLOSSY") is{} xeno)return xeno;
                return Ready("BLIZZARD_III");
            }
            if(ice>0)
            {
                if(hearts<3&&Ready("BLIZZARD_IV") is{} blizzardIv)return blizzardIv;
                if(Ready("PARADOX") is{} paradox)return paradox;
                if(mana>=10000&&Ready("FIRE_III") is{} fireIii)return fireIii;
                return Ready("XENOGLOSSY");
            }
            return Ready("BLIZZARD_III");
        }
        var gcd = Gcd();
        var remaining = CombatDragonsongP1Offense.GcdRemaining(model);
        if(CombatJobActionPolicy.CanTransposeForFirestarter(model)&&
            remaining>=.75&&Ready("TRANSPOSE") is{} transpose)return transpose;
        if(fire>0&&mana<800&&Ready("MANAFONT") is{} manafont &&
            (remaining>=.75 || remaining<=.00001 && gcd?.Key=="BLIZZARD_III"))return manafont;
        if(gcd!=null)return gcd;
        if(movementRequired&&Resource("TRIPLECAST")==0&&Resource("SWIFTCAST")==0&&
            (remaining>=.75||remaining<=.00001))
        {
            if(Ready("TRIPLECAST") is{} triple)return triple;
            if(Ready("SWIFTCAST") is{} swift)return swift;
        }
        // A hardcast can finish after the recast. Buff preparation must wait for an actual instant-GCD weave.
        if(remaining<.75)return null;
        if(fire+ice>0&&Resource("LEY_LINES")==0&&Ready("LEY_LINES") is{} leyLines)return leyLines;
        return polyglot<polyglotCap?Ready("AMPLIFIER"):null;
    }
}
