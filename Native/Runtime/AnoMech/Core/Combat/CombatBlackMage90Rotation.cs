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

    public static CombatJobModelAction? Select(string profile, CombatJobModelBridge model,
        CombatActorToken target, Func<uint, CombatJobActionMetadata?> metadata,
        Func<CombatJobModelAction, bool>? held = null, string? actionQueryProfile = null, bool movementRequired = false, bool moving = false)
    {
        var state=model.Snapshot;
        if(profile!=Profile90||state.GetProperty("job").GetString()!="BLM"||state.GetProperty("level").GetInt32()!=90)
            throw new InvalidOperationException("This rotation requires its explicit level90 BLM contract.");
        if(model.DsrLeyLinesProfile==CombatDsrLeyLinesRules.Profile90)
        {
            if (model.BossModWindow is { Phase: "P6" or "P7", DowntimeIn: > 0 } &&
                model.Resource("ASTRAL_FIRE") == 1 && model.Resource("UMBRAL_HEART") == 3 && model.Resource("FIRESTARTER") > 0 &&
                CombatDragonsong90ActionPolicy.SourceCanAct(model) && CombatDragonsongP1Offense.GcdRemaining(model) <= .05 &&
                metadata(152) != null && model.ActionByKey("FIRE_III") is { Ready: true, ComboReady: true, CastSeconds: 0 } firestarter &&
                held?.Invoke(firestarter) != true) return firestarter;
            // The Dragonsong bot BLM replays the kills' cast order (CombatBlmLogScript); BossMod only fills in when an entry cannot proceed.
            if(model.BossModWindow is{Phase:{} scriptPhase}window&&
                CombatBlmLogScript.Select(model,scriptPhase,window.Now,true,moving,window.MaxCastTime,held,metadata,out var scripted)!=CombatBlmLogScript.Outcome.Unavailable)
                return scripted;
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
            if (model.BossModWindow?.Phase == "P3" && model.Resource("UMBRAL_ICE") == 3 &&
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
            var reserveMovementGcd = reserveWindow &&
                !moving && model.Resource("POLYGLOT") == 1 && model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0;
            if (reserveMovementGcd)
                held = a => a.Key == "XENOGLOSSY" || callerHeld?.Invoke(a) == true;
            var chosen = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90,model,target,metadata,_=>true,held,moving);
            if (reserveMovementGcd && (chosen == null || chosen.Key == "SCATHE"))
                chosen = CombatBossModBlm90.Select(CombatBossModBlm90.Profile90,model,target,metadata,_=>true,callerHeld,moving);
            held = callerHeld;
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
        if(ice==3&&hearts==3&&mana>=10000&&Resource("PARADOX")==0&&Resource("FIRESTARTER")>0&&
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
