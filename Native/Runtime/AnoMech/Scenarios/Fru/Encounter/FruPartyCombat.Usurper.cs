using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private SimEnemy? usurperOriginal;

    private bool ReserveMedicineForIce => phase == EdenPhase.Usurper && FreshUsurperPractice;

    internal static SimCharacter? HammerPatient(SimParty party, uint action, int plannedMs)
    {
        if ((action, plannedMs) is not ((137, 134536) or (37015, 138419))) return null;
        var unchained = party.FilledSlots().Where(slot => slot.member.IsAlive() &&
            !slot.member.HasStatus(FruConstants.StatusId.ChainsOfEverlastingLight) &&
            !slot.member.HasStatus(FruConstants.StatusId.CurseOfEverlastingLight))
            .OrderBy(slot => slot.role).ToArray();
        if (unchained.Length != 2) return null;
        return unchained[action == 137 ? 1 : 0].member;
    }

    // The original temporarily leaves DamageTargets during mechanics. Read its live HP
    // even then, and release on the encounter's phase change before the next party tick.
    internal bool HoldUsurperBurst
    {
        get
        {
            if (encounter.CombatPhase != EdenPhase.Usurper || encounter.PartyPreparation) return false;
            usurperOriginal ??= encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Usurper);
            return usurperOriginal != null && FruEncounterRules.MeetsAbsoluteZeroCheck(usurperOriginal.Health);
        }
    }

    // Keep the P2 support plan, including hostile debuffs, tank LB and healing resources.
    // Do not infer this from the target sign: several raid buffs also target self.
    internal static bool UsurperSupport(uint action) => action is
        3 or 7531 or 7533 or 7535 or 7537 or 7541 or 7542 or 7549 or 7560 or 7561 or 7562 or 4241 or
        22 or 28 or 3540 or 3638 or 7382 or 7385 or 7393 or 16471 or 25754 or 36920 or
        125 or 137 or 3569 or 3570 or 3571 or 7430 or 7432 or 7433 or 16531 or 16534 or 16536 or 25862 or 28509 or 37010 or 37011 or
        166 or 173 or 185 or 188 or 189 or 3583 or 3585 or 3587 or 7434 or 16537 or 16538 or 16542 or 16543 or 16545 or 16546 or
        25867 or 25868 or 37013 or 37014 or 37015 or 37016 or
        2241 or 2262 or 24402 or 24404 or 16006 or 16010 or 16012 or 16014 or 16015 or 25789 or 7405 or 16889 or
        7514 or 7523 or 25857;

    internal bool KeepUsurperAssignment(FruPartyProfile.Input input)
    {
        if (input.MedicineItem != 0) return false;
        if (UsurperSupport(input.Action)) return true;
        // Complete a dance or mudra already paid for. Never start a fresh sequence.
        if (input.Action is not (>= 15999 and <= 16002 or 16192 or 16196) && !IsNinjutsuInput(input.Action)) return false;
        if (world.Party.Get(input.Seat) is not { } actor || !models.TryGetValue(actor, out var model) || model.Faulted) return false;
        return input.Action switch
        {
            >= 15999 and <= 16002 or 16192 or 16196 => model.Resource("STANDARD_STEP") > 0 || model.Resource("TECHNICAL_STEP") > 0,
            7403 => false,
            _ => IsNinjutsuInput(input.Action) && (model.Resource("MUDRA") > 0 || model.Resource("TEN_CHI_JIN") > 0)
        };
    }

    // Check the actual replacement, so a basic button transformed into a spender
    // cannot bypass the hold. Job policy still owns readiness, combos and targeting.
    internal static bool UsurperBasic(CombatJobModelAction action) => action.Kind is "weaponskill" or "spell" &&
        (action.ResolvedKey ?? action.Key) is
        "FAST_BLADE" or "RIOT_BLADE" or "ROYAL_AUTHORITY" or "HARD_SLASH" or "SYPHON_STRIKE" or "SOULEATER" or
        "HEAVY_SWING" or "MAIM" or "STORMS_PATH" or "STORMS_EYE" or "KEEN_EDGE" or "BRUTAL_SHELL" or "SOLID_BARREL" or
        "GLARE_III" or "BROIL_IV" or "RUIN_II" or "FALL_MALEFIC" or "DOSIS_III" or
        "SPINNING_EDGE" or "GUST_SLASH" or "AEOLIAN_EDGE" or "ARMOR_CRUSH" or "SLICE" or "WAXING_SLICE" or "INFERNAL_SLICE" or
        "DRAGON_KICK" or "LEAPING_OPO" or "TWIN_SNAKES" or "RISING_RAPTOR" or "DEMOLISH" or "POUNCING_COEURL" or
        "TRUE_THRUST" or "RAIDEN_THRUST" or "LANCE_BARRAGE" or "SPIRAL_BLOW" or "CHAOTIC_SPRING" or "HEAVENS_THRUST" or
        "WHEELING_THRUST" or "FANG_AND_CLAW" or "DRAKESBANE" or "PIERCING_TALON" or
        "GYOFU" or "JINPU" or "SHIFU" or "KASHA" or "GEKKO" or "YUKIKAZE" or "ENPI" or
        "STEEL_FANGS" or "REAVING_FANGS" or "HUNTERS_STING" or "SWIFTSKINS_STING" or
        "FLANKSTING_STRIKE" or "FLANKSBANE_FANG" or "HINDSTING_STRIKE" or "HINDSBANE_FANG" or
        "CASCADE" or "FOUNTAIN" or "REVERSE_CASCADE" or "FOUNTAINFALL" or "BURST_SHOT" or "REFULGENT_ARROW" or
        "HEATED_SPLIT_SHOT" or "HEATED_SLUG_SHOT" or "HEATED_CLEAN_SHOT" or
        "JOLT_III" or "VERSTONE" or "VERFIRE" or "VERTHUNDER_III" or "VERAERO_III" or
        "BLIZZARD_III" or "BLIZZARD_IV" or "FIRE_III" or "FIRE_IV" or "PARADOX" or
        "RUIN_III" or "UMBRAL_IMPULSE" or "ASTRAL_IMPULSE" or "FOUNTAIN_OF_FIRE" or
        "FIRE_IN_RED" or "AERO_IN_GREEN" or "WATER_IN_BLUE" or "BLIZZARD_IN_CYAN" or "STONE_IN_YELLOW" or "THUNDER_IN_MAGENTA";

    private void FillUsurperBasics(SimEnemy? enemy, IReadOnlyList<FruPartyProfile.Input> inputs, HashSet<PartyRole> used,
        float elapsedMs, float now)
    {
        CombatActorToken? original = null;
        if (enemy != null && enemy.BNpcBaseId == (uint)EdenActor.Usurper) transport.TryBind(enemy, out original);
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            if (used.Contains(seat) || !AutomaticPartyInput(actor) || actor is SimPlayer { Proxy.ClassJob: 22 } ||
                !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy || world.Party.IsUsingLimitBreak(actor) ||
                actor is SimPartyNpc npc && casting.ContainsKey(npc) || actor.Proxy is not { Level: 100 } proxy ||
                due.Any(i => i.Seat == seat) || Model(actor) is not { Faulted: false } model) continue;
            // The hit that crosses 20% can arrive just after Enshroud starts.
            // Its earned weaves can still fit while the weaponskill clock is running.
            bool reaping = proxy.ClassJob == 39 && model.Resource("ENSHROUDED") > 0;
            if (proxy.ClassJob is not (27 or 33 or 40) && (original == null ||
                !reaping && CombatJobActionPolicy.GcdRemaining(model) > now - lastModelUpdate.GetValueOrDefault(model, lastUpdate))) continue;
            AdvanceModel(actor, model, now);
            if (model.Faulted || !model.SourceCanAct) continue;
            bool CannotCast(CombatJobModelAction action) => action.CastSeconds > 0 && !CanCastWhileSteering(actor) &&
                (actor.IsForcedMoving || actor.IsIntercepting || !actor.CastFitsBeforeDeparture(now, action.CastSeconds) ||
                 actor.NeedsCastTravel && !CanPauseForCast(actor, now, action.CastSeconds));

            SimCharacter target = actor;
            CombatJobModelAction? choice = null;
            if (proxy.ClassJob is 33 or 40)
            {
                var injured = world.Party.ActiveMembers().Where(m => m.Health > 0 && (ulong)m.Health * 4 < (ulong)m.MaxHealth * 3 &&
                    CombatAttackTarget.InRange(actor, m, 30)).OrderBy(m => (double)m.Health / m.MaxHealth).ToArray();
                if (injured.Length > 0)
                {
                    bool BlockHeal(CombatJobModelAction a) => CannotCast(a) || a.AoeHeal && Metadata(actor, a.ActionId) is { EffectRange: > 0 } area &&
                        !injured.Any(m => CombatAttackTarget.InRange(actor, m, area.EffectRange));
                    choice = CombatJobActionPolicy.HealInjury(model, injured.Length, BlockHeal) ??
                        (injured.Length > 1 ? CombatJobActionPolicy.HealInjury(model, 1, BlockHeal) : null);
                    if (choice is { AoeHeal: false }) target = injured[0];
                }
            }
            else if (proxy.ClassJob == 27)
            {
                choice = model.MissingPersistentPetSpell();
                if (choice == null && !actor.HasStatus(2702) && ((ulong)actor.Health + actor.ConfirmedShieldHp < (ulong)actor.MaxHealth * 85 / 100 ||
                    now - entered is >= 47f and <= 57f))
                    choice = model.Actions(25799).FirstOrDefault(a => a.ActionId == 25799 && a.Ready);
            }
            else if (reaping && enemy != null && CombatReaperActionPolicy.ActiveShroudAction(model) is > 0 and var earned)
            {
                // Finish only the cycle already paid for. The normal assignment
                // check below still reserves the weave for Feint.
                choice = model.Actions(earned).FirstOrDefault(a => a.ActionId == earned && a.Ready);
                if (choice == null || Metadata(actor, earned) is not { CanTargetHostile: true } row ||
                    !CombatAttackTarget.InRange(actor, enemy, row.EffectiveRange) ||
                    !encounter.CanApplyPartyDamage(world, actor, enemy, earned, world.DamageContext)) continue;
                target = enemy;
            }
            if (choice == null)
            {
                if (enemy == null || original == null || CombatJobActionPolicy.GcdRemaining(model) > 0 ||
                    proxy.ClassJob == 30 && (model.Resource("MUDRA") > 0 || model.Resource("TEN_CHI_JIN") > 0) ||
                    proxy.ClassJob == 38 && (model.Resource("STANDARD_STEP") > 0 || model.Resource("TECHNICAL_STEP") > 0)) continue;
                target = enemy;
                bool BlockAttack(CombatJobModelAction a) => !UsurperBasic(a) || CannotCast(a) ||
                    Metadata(actor, a.ActionId) is not { CanTargetHostile: true } row || !CombatAttackTarget.InRange(actor, enemy, row.EffectiveRange);
                var profile = proxy.ClassJob switch
                {
                    23 => CombatJobModelBridge.BardPriority100,
                    31 => CombatJobModelBridge.RangedPriority100,
                    _ => model.EnrageQueryProfile100
                };
                model.BossModWindow = new(Phase: phase.ToString(), Now: now, PhaseElapsed: now - entered);
                choice = CombatJobActionPolicy.Select(CombatJobCatalog.Find(proxy.ClassJob)!.Key, model, original,
                    id => Metadata(actor, id), held: BlockAttack, actionQueryProfile: profile, gcdAware: true,
                    moving: actor.IsForcedMoving || actor.NeedsCastTravel && !CanCastWhileSteering(actor));
                if (choice == null && proxy.ClassJob is 22 or 28 or 34)
                {
                    uint fallback = proxy.ClassJob switch { 22 => 90, 28 => 17870, _ => 36963 };
                    choice = model.Actions(fallback).FirstOrDefault(a => a.Ready && a.ComboReady && !BlockAttack(a));
                }
                if (choice == null || BlockAttack(choice) || !encounter.CanApplyPartyDamage(world, actor, enemy, choice.ActionId, world.DamageContext) ||
                    proxy.ClassJob is 24 or 28 or 33 or 40 && !HealerAttackFunded(seat, model, choice, now)) continue;
            }
            if (CannotCast(choice) || Metadata(actor, choice.ActionId) is not { } metadata ||
                UpcomingInputs(inputs, seat, elapsedMs, 6000).Any(next => KeepUsurperAssignment(next) &&
                    !CombatJobActionPolicy.FitsBeforeAssignment(choice, (next.TimeMs - elapsedMs) / 1000d,
                        next.Action == 4241 || Natives.Data.Action(next.Action)?.ActionCategory is 2 or 3))) continue;
            // Bypass recorded attack substitutions (Saber Dance, Enshroud, sword combo, etc.).
            var input = new FruPartyProfile.Input((int)elapsedMs, seat, choice.ActionId,
                target is SimEnemy boss ? (int)boss.BNpcBaseId : -(int)((ISimPartyMember)target).Role - 1, 0);
            if (actor is SimPlayer player)
            {
                if (RequestPlayerInput?.Invoke(choice.ActionId, player, target, choice.CastSeconds) != true) continue;
                if (choice.CastSeconds > 0 && player.NeedsCastTravel && !CanCastWhileSteering(player))
                    player.TryPauseNavigationForCast(now, choice.CastSeconds);
                AcceptedPlayerRequests++;
            }
            else if (actor is not SimPartyNpc bot || !SubmitNpc(bot, target, model, metadata, choice, input, null, now)) continue;
            ObserveRecordedInput?.Invoke(input, model, true);
        }
    }
}
