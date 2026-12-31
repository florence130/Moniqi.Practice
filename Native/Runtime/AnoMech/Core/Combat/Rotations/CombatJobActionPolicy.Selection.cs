#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

public static partial class CombatJobActionPolicy
{
    private sealed partial class ActionSelection
    {
        private readonly RotationQuery query;
        private readonly RotationProfile profile;
        private readonly CombatJobModelBridge model;
        private readonly CombatActorToken target;
        private readonly Func<uint, CombatJobActionMetadata?> metadata;
        private readonly Func<CombatJobModelAction, bool>? held;
        private readonly CombatActorState? caster, enemy;
        private readonly bool inMelee;
        private readonly IReadOnlyList<CombatJobModelAction> all;
        private readonly CombatJobModelAction[] actions;
        private readonly Dictionary<string, int> ranks;
        private readonly Dictionary<string, bool>? admission;
        private readonly double targetWindow, gcdRemaining, activeDemiLeft;
        private readonly bool closingSamuraiWindow, expiringOgi, maintainHiganbana, preserveHiganbanaSen;
        private readonly bool finishIfrit, urgentRuinIv;
        private readonly bool spentFire, extendFire, instantIceEntry, blackMageTravel;

        private decimal SenCount => model.Resource("GETSU") + model.Resource("KA_SEN") + model.Resource("SETSU");

        // This object lives for one query. Neither readiness nor admission can leak into the next frame.
        internal ActionSelection(in RotationQuery query, CombatJobModelBridge model, CombatActorToken target,
            Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool>? held,
            IReadOnlyList<string>? priorityOverride, Func<uint, bool>? hitsTwoOriginals)
        {
            this.query = query;
            this.model = model;
            this.target = target;
            this.metadata = metadata;
            this.held = held;
            profile = new RotationProfile(query, model, hitsTwoOriginals);
            caster = profile.CheckReach ? model.BossModActor(model.SourceActor) : null;
            enemy = profile.CheckReach ? model.BossModActor(target) : null;
            var samuraiMeleeRange = profile.Samurai ? metadata(7477)?.EffectiveRange ?? 3 : 3;
            inMelee = (profile.Samurai || profile.ViperReach || profile.MaintainReaperMark) && caster != null && enemy != null &&
                Vector3.Distance(caster.Position, enemy.Position) <=
                    samuraiMeleeRange + caster.HitboxRadius + enemy.HitboxRadius;

            var order = BuildPriority(priorityOverride);
            all = model.RotationActions(query.ActionQueryProfile, order);
            ranks = BuildRanks(order);
            admission = query.ShortCircuitAdmission ? new Dictionary<string, bool>(StringComparer.Ordinal) : null;
            var candidates = all.Where(a => a.Ready && ComboAvailable(a, profile.Meikyo) &&
                a.Kind != "limitbreak" && ranks.ContainsKey(a.Key));
            actions = (query.ShortCircuitAdmission ? candidates : candidates.Where(Admitted)).ToArray();

            targetWindow = Math.Min(query.TargetLifetime ?? double.PositiveInfinity, model.BossModWindow?.DowntimeIn ?? float.MaxValue);
            closingSamuraiWindow = profile.Samurai90 && model.BossModWindow is { HasMovementPlan: true } &&
                targetWindow is > 0 and <= 10;
            expiringOgi = profile.Samurai90 && model.BossModWindow is { HasMovementPlan: true } &&
                ResourceRemaining(model, "OGI_READY") is > 0 and < 6;
            // During Meikyo, establish both personal buffs and spend the three distinct Sen
            // on Tendo before diverting the opening Meikyo stacks to a one-Sen DoT.
            var buildTendo = profile.Samurai100 && profile.Meikyo && model.Resource("TENDO") > 0;
            // At 90 a short refresh costs a Sen and can displace the last Midare
            // and its return. Allow the cast, application and seven full DoT ticks.
            var minimumBana = profile.Samurai90 && model.BossModWindow is { HasMovementPlan: true } ? 23 : 15;
            maintainHiganbana = profile.Samurai && !buildTendo && model.Resource("FUGETSU") > 0 && targetWindow >= minimumBana;
            preserveHiganbanaSen = maintainHiganbana &&
                actions.Any(a => a.Key == "HIGANBANA" && Admitted(a) && !model.EffectActive(a, target) &&
                    (!profile.Samurai90 || model.BossModWindow is not { HasMovementPlan: true } window || window.CastFits(a.CastSeconds)));
            // Another primal clears Ifrit's Favor and Crimson Strike Ready. Finish the melee pair
            // when the caster is already in range and the mechanic does not require travel.
            finishIfrit = (profile.Summoner90 || profile.Summoner100) && !query.Moving &&
                (model.Resource("IFRITS_FAVOR") > 0 || model.Resource("CRIMSON_STRIKE_READY") > 0) &&
                model.BossModActor(model.SourceActor) is { } summoner && model.BossModActor(target) is { } boss &&
                metadata(25885) is { } strike && Vector3.Distance(summoner.Position, boss.Position) <=
                    summoner.HitboxRadius + boss.HitboxRadius + strike.EffectiveRange &&
                actions.Any(a => a.Key is ("CRIMSON_CYCLONE" or "CRIMSON_STRIKE") && Admitted(a));
            gcdRemaining = query.GcdAware ? GcdRemaining(model) : 0;
            activeDemiLeft = (profile.Summoner90 || profile.Summoner100) && model.Resource("ACTIVE_DEMI") > 0
                ? ResourceRemaining(model, "ACTIVE_DEMI") : 0;
            var furtherRuinLeft = profile.Summoner100 && model.Resource("FURTHER_RUIN") > 0
                ? ResourceRemaining(model, "FURTHER_RUIN") : 0;
            urgentRuinIv = profile.Summoner100 && activeDemiLeft <= 0 && furtherRuinLeft > 0 &&
                (furtherRuinLeft <= 15 || model.SecondsToNextCharge("cd_ENERGY_DRAIN") <= 5 ||
                 query.EnrageReleaseIn is > 0 and <= 6 || query.TargetLifetime is > 0 and <= 6 ||
                 query.PartyBurst is { Left: > 0 } && model.Resource("FIRE_ATTUNEMENT") == 0 &&
                     model.Resource("EARTH_ATTUNEMENT") == 0 && model.Resource("WIND_ATTUNEMENT") == 0 &&
                     model.Resource("CRIMSON_STRIKE_READY") == 0 && model.Resource("IFRITS_FAVOR") == 0);
            // After the last fire spender, an instant Blizzard III in Umbral Ice avoids the opposing-element penalty.
            spentFire = (profile.BlackMage100 || profile.BlackMage80) && !profile.CleaveFire && model.Resource("ASTRAL_FIRE") == 3 &&
                model.Resource("MANA") < 800 && model.Resource("ASTRAL_SOUL") < 6;
            var manaFontIn = spentFire ? model.SecondsToNextCharge("cd_MANAFONT") : double.PositiveInfinity;
            // A paid instant can bridge the short gap to Manafont without starting an ice phase.
            extendFire = spentFire && (query.TargetLifetime == null || query.TargetLifetime > manaFontIn + 2.5) &&
                (manaFontIn == 0 && actions.Any(a => a.Key == "MANAFONT" && Admitted(a)) ||
                 actions.FirstOrDefault(a => a.Key == "XENOGLOSSY" && Admitted(a)) is { } instant &&
                 manaFontIn <= gcdRemaining + (double)model.Resource("POLYGLOT") * instant.RecastSeconds - DefaultAbilityLock);
            instantIceEntry = spentFire && !extendFire && manaFontIn > gcdRemaining &&
                (query.TargetLifetime == null || query.TargetLifetime > gcdRemaining + 3) &&
                (query.EnrageReleaseIn == null || query.EnrageReleaseIn > gcdRemaining + 3);
            // The next hardcast starts only after recast. Prepare the instant during the preceding weave.
            blackMageTravel = query.Moving;
            if (profile.BlackMage100 && query.StationaryCastWindow is { } available)
            {
                string spell = model.Resource("ASTRAL_SOUL") == 6 ? "FLARE_STAR" : spentFire ? "BLIZZARD_III" :
                    model.Resource("ASTRAL_FIRE") > 0 ? "FIRE_IV" : model.Resource("UMBRAL_ICE") > 0 && model.Resource("UMBRAL_HEART") < 3 ? "BLIZZARD_IV" : "FIRE_III";
                blackMageTravel |= all.FirstOrDefault(a => a.Key == spell) is { CastSeconds: > 0 } next &&
                    available < gcdRemaining + next.CastSeconds;
            }
        }

        private bool Admitted(CombatJobModelAction action)
        {
            if (admission?.TryGetValue(action.Key, out var cached) == true) return cached;
            var data = metadata(action.ActionId);
            var allowed = data != null && held?.Invoke(action) != true;
            if (allowed && profile.CheckReach && caster != null && enemy != null)
                allowed = CombatAttackTarget.CanSubmit(action, data, caster.Position, caster.HitboxRadius,
                    enemy.Position, enemy.HitboxRadius, (profile.RedMageDive || profile.Samurai100) && query.Moving);
            if (admission != null) admission[action.Key] = allowed;
            return allowed;
        }

        private bool Accepted(CombatJobModelAction action) =>
            (!query.ShortCircuitAdmission || Admitted(action)) && OutputFits(action, model) && Viable(action) &&
            !ReserveForBurst(action, model.BossModWindow, gcdRemaining);

        private CombatJobModelAction? ChooseWithoutCadence()
        {
            // Eager queries filter first. Lazy admission must visit candidates in priority order and stop on success.
            var candidates = query.ShortCircuitAdmission ? actions : actions.Where(Viable);
            var ranked = candidates.OrderByDescending(a => a.Kind == "ability")
                .ThenByDescending(RaidBuffPriority)
                .ThenByDescending(ViperPriority)
                .ThenByDescending(ViperHaste)
                .ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                .ThenBy(a => ranks[a.Key]);
            return query.ShortCircuitAdmission ? ranked.FirstOrDefault(a => Admitted(a) && Viable(a)) : ranked.FirstOrDefault();
        }

        internal CombatJobModelAction? Choose()
        {
            if (!query.GcdAware) return ChooseWithoutCadence();
            if (profile.Samurai && gcdRemaining <= GcdReadyEpsilon && !profile.Meikyo &&
                model.Resource("FUGETSU") == 0 && model.Resource("FUKA") == 0 &&
                SenCount == 0 &&
                actions.FirstOrDefault(a => a.Key == "MEIKYO_SHISUI" && Accepted(a)) is { } preparation)
                return preparation;
            if (profile.Samurai100 && query.EnrageReleaseIn is > 0 and <= 2 * DefaultAbilityLock + .58 &&
                actions.FirstOrDefault(a => FinalShoha(a, query.EnrageReleaseIn) && Accepted(a)) is { } lastShoha) return lastShoha;
            // The return after Ogi is instant. A small clip here still leaves time for
            // its 0.49 s application, whereas waiting until after it can lose Senei.
            if (closingSamuraiWindow && gcdRemaining is >= .4 and < DefaultAbilityLock + WeaveSafety &&
                targetWindow > DefaultAbilityLock + .49 + WeaveSafety &&
                targetWindow <= gcdRemaining + DefaultAbilityLock + .67 + .5 &&
                model.Resource("KAESHI_OGI_READY") > 0 && model.Resource("KENKI") >= 25 &&
                actions.FirstOrDefault(a => a.Key == "HISSATSU_SENEI" && Accepted(a)) is { } lastSenei)
                return lastSenei;

            if (gcdRemaining <= GcdReadyEpsilon)
            {
                if (ChooseReadyGcd() is { } gcd) return gcd;
                if (TryChooseSamuraiFiller(out var filler)) return filler;
            }
            if (WeaveFits(gcdRemaining, DefaultAbilityLock) && ChooseWeave() is { } ability) return ability;

            // If a source has no ready GCD (for example a resource preparation state) retain the
            // original priority fallback.  Normal combat never reaches this path with a ready GCD.
            return gcdRemaining <= GcdReadyEpsilon
                ? actions.OrderByDescending(a => a.Kind == "ability")
                    .ThenByDescending(a => a.Availability.GetProperty("highlight").GetBoolean())
                    .ThenBy(a => ranks[a.Key]).FirstOrDefault(Accepted)
                : null;
        }
    }
}
