using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private readonly (PartyRole Seat, CombatRotationInput Clock)[] alternateInputs =
        Enum.GetValues<PartyRole>().Select(seat => (seat, new CombatRotationInput())).ToArray();
    private static readonly string[] DisengagedDragoonPriority = [.. CombatJobActionPolicy.Priority("DRG"), "PIERCING_TALON"];
    private static readonly string[] DragoonSurgePriority = ["LIFE_SURGE", .. CombatJobActionPolicy.Priority("DRG")];
    private float[] partyBurstWindows = [];
    internal Func<uint, double?>? ReadPlayerGcdRemaining { get; set; }

    internal static bool UsesAlternateRotation(SimCharacter actor) => actor.Proxy is { Exists: true, Level: 100 } proxy && actor is ISimPartyMember &&
        ((actor is SimPlayer or SimPartyNpc) && proxy.ClassJob is 20 or 21 or 33 or 37 or 40 ||
         proxy.ClassJob is 23 or 25 or 27 or 31 or 34 or 41 or 42 || actor is SimPartyNpc && proxy.ClassJob == 22);

    protected override bool AutomaticPartyInput(SimCharacter actor) => !encounter.LocalSeatOnly && actor is SimPartyNpc { AiEnabled: true } npc && npc.ManualActionUntil <= world.Events.Elapsed && !peerCasts.ContainsKey(actor) ||
        actor is SimPlayer && RequestPlayerInput != null && DebugBotControl.Enabled && world.Party.IsBotDriven(actor);

    private static bool LandsBeforeJointHide(EdenActor target, double elapsed, CombatJobModelAction action) =>
        FruJointSequence.JointTargetableFor(target, elapsed) is not { } left ||
        Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetDouble()) +
            CombatAutomaticInput.ModelBatchSeconds < left;

    private SimEnemy? AimJointAttack(SimCharacter actor, IReadOnlyList<SimEnemy> enemies, SimEnemy? preferred,
        CombatJobActionMetadata row, CombatJobModelAction action)
    {
        // A last direct hit such as Raiton can still be in flight when the Usurper
        // hides. Prefer the extra second on the Oracle if the same attack reaches it.
        if (enemies.Count == 2 && !LandsBeforeJointHide(EdenActor.JointUsurper, world.Events.Elapsed - entered, action))
            preferred = enemies.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.JointOracle) ?? preferred;
        return row.CastType is 3 or 4 or 8 or 12 or 13 && enemies.Count == 2 && Natives.Data.Action(row.ActionId) is { } shape
            ? CombatAttackTarget.AimAtBoth(actor, enemies, preferred, row, shape.XAxisModifier,
                enemy => encounter.CanApplyPartyDamage(world, actor, enemy, row.ActionId, world.DamageContext))
            : CombatAttackTarget.FirstReachable(actor, enemies, row.EffectiveRange, preferred);
    }

    // Mobile casting does not authorize a gap closer to replace a mechanic route.
    internal static bool HoldSummonerDash(SimCharacter actor, string key) =>
        key == "CRIMSON_CYCLONE" && (actor.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(actor));

    // Protect the narrow Pulsar / Memory's End overlap and the first joint Morn Afah.
    // Only look ahead in this seat's routed plan. Once due, PendingDebuff takes over.
    internal static float UntilAssignedAddle(EdenPhase? phase, PartyRole seat, float elapsedMs,
        IReadOnlyList<FruPartyProfile.Input> plan, int first)
    {
        if (phase is not (EdenPhase.Oracle or EdenPhase.Both)) return 0;
        for (int i = first; i < plan.Count && plan[i].TimeMs <= elapsedMs + 5000; i++)
        {
            var next = plan[i];
            if (next.Seat == seat && next.Action == 7560 && (phase == EdenPhase.Both || next.TimeMs > 140000))
                return Math.Max(0, next.TimeMs - elapsedMs);
        }
        return 0;
    }

    internal static bool CrowdsAddle(float untilMs, CombatJobModelAction attack) =>
        untilMs > 0 && !CombatJobActionPolicy.FitsBeforeAssignment(attack, untilMs / 1000d, false);

    private string[]? DragoonPriority(SimCharacter actor, SimEnemy target, CombatJobModelBridge model, float now)
    {
        var distance = FruDragoonPlayer.DistanceToHitbox(actor, target);
        bool returning = actor.MoveDestination is { } destination &&
            Vector3.Distance(destination, target.Position) <= target.HitboxRadius + actor.HitboxRadius + 3;
        if (distance > 3)
        {
            // Let a short return finish within one animation lock. A longer route
            // can spend a ranged GCD without replacing the walk or resetting the combo.
            if (FruDragoonPlayer.ReachableWeaponskill(distance, 75) != 90 ||
                returning && distance <= 3 + AiManager.RunSpeed * .7f) return null;
            return DisengagedDragoonPriority;
        }
        // The next weaponskill is Heavens' Thrust or Drakesbane on either branch.
        // Let the shared selector own charges, weave fit and the actual press.
        if (actor.MoveDestination.HasValue && !returning || actor.IsForcedMoving || model.Resource("LIFE_SURGE") > 0 ||
            model.Resource("DRG_HEAVENS_COMBO_TRACKER") is not (2 or 4) && model.Resource("DRG_CHAOS_COMBO_TRACKER") != 4)
            return null;
        var gcd = CombatJobActionPolicy.GcdRemaining(model);
        if (actor.PlannedDepartureAt is { } departure && departure <= now + gcd ||
            !DragoonWindow(target, actor).CanWeave(83, gcd)) return null;
        return DragoonSurgePriority;
    }

    private void TickAlternateRotation(float now, PartyRole seat, CombatRotationInput clock)
    {
        if (world.Party.Get(seat) is not { } actor || !UsesAlternateRotation(actor) || !AutomaticPartyInput(actor) ||
            !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy || world.Party.IsUsingLimitBreak(actor) ||
            actor is SimPartyNpc bot && casting.ContainsKey(bot)) return;
        if (!clock.DecisionDue(now)) return;
        if (actor.Proxy?.ClassJob == 27 && Model(actor) is { Faulted: false } summoner &&
            summoner.MissingPersistentPetSpell() is { } carbuncle)
        {
            if (actor is SimPlayer owner) RequestAutomaticCast(owner, owner, carbuncle.ActionId, carbuncle.CastSeconds, now);
            else if (actor is SimPartyNpc petOwner && Metadata(actor, carbuncle.ActionId) is { } row)
                SubmitNpc(petOwner, actor, summoner, row, carbuncle,
                    new((int)((now - entered) * 1000), seat, carbuncle.ActionId, -((int)seat + 1), 0), null, now);
            return;
        }
        if (preparing)
        {
            if (encounter is IFruCombatTimeline { CountdownRemaining: > 0 and <= 5 } countdown &&
                Model(actor) is { Faulted: false } prepModel)
            {
                if (actor is SimPlayer { Proxy.ClassJob: 34 } samurai &&
                    prepModel.JobRotationProfile == CombatJobActionPolicy.Samurai100 &&
                    CombatJobActionPolicy.PrepareTargetReturn(prepModel, countdown.CountdownRemaining.Value, action => action.ActionId != 7499) is { } prep &&
                    RequestPlayerInput!(prep.ActionId, samurai, samurai, prep.CastSeconds)) AcceptedPlayerRequests++;
                else if (actor.Proxy?.ClassJob == 31 && prepModel.JobRotationProfile == CombatJobActionPolicy.Machinist100 &&
                    prepModel.Resource("REASSEMBLED") == 0 &&
                    prepModel.Actions(2876).FirstOrDefault(a => a.Key == "REASSEMBLE" && a.Ready) is { } reassemble)
                {
                    if (actor is SimPlayer mchPlayer)
                    {
                        if (RequestPlayerInput!(reassemble.ActionId, mchPlayer, mchPlayer, reassemble.CastSeconds)) AcceptedPlayerRequests++;
                    }
                    else if (actor is SimPartyNpc mchNpc && Metadata(actor, reassemble.ActionId) is { } mchRow)
                        SubmitNpc(mchNpc, actor, prepModel, mchRow, reassemble, new((int)((now - entered) * 1000), seat, reassemble.ActionId, -((int)seat + 1), 0), null, now);
                }
            }
            return;
        }
        if (Model(actor) is not { Faulted: false } model) return;
        var enemies = encounter.DamageTargets;
        bool meleeRole = Rotation(seat).IsTank() || Rotation(seat) is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
        bool preferMelee = meleeRole || CombatJobActionPolicy.RequiresMeleeTarget(model);
        var target = phase == EdenPhase.Ice ? FruIceSequence.AttackTarget(seat, actor, enemies) :
            (preferMelee ? CombatAttackTarget.FirstReachable(actor, enemies, 3, enemies.MaxBy(enemy => enemy.Health)) : null) ??
            CombatAttackTarget.FirstReachable(actor, enemies, meleeRole ? 20 : 25, enemies.MaxBy(enemy => enemy.Health));
        bool bard = actor.Proxy!.ClassJob == 23;
        uint basicAttack = actor.Proxy.ClassJob switch { 20 => 36945, 21 => 31, 33 => 25871, 37 => 16137, 40 => 24312, 22 => 75, 23 => 16495, 25 => 3577, 27 => 3579, 31 => 7411, 34 => 36963, 35 => 37004, 41 => 34606, 42 => 34650, _ => 0 };
        CombatActorToken? original = null;
        if (target != null && CombatAttackTarget.Available(target) &&
            encounter.CanApplyPartyDamage(world, actor, target, basicAttack, world.DamageContext))
            transport.TryBind(target, out original);
        double? returnsIn = original == null && (meleeRole || model.JobRotationProfile == CombatJobActionPolicy.Machinist100) &&
            encounter is IFruCombatTimeline scenario ? scenario.TimeUntilOriginalsReturn ??
                (model.JobRotationProfile is (CombatJobActionPolicy.Samurai100 or CombatJobActionPolicy.Machinist100 or CombatJobActionPolicy.Viper100)
                    ? scenario.TimeUntilSingleOriginalReturn : null) : null;
        if (original == null && model.JobRotationProfile == CombatJobActionPolicy.BlackMage100 && encounter is IFruCombatTimeline eden)
            // The remaining free inputs precede the fusion stun. Pandora cannot be attacked during the stun.
            returnsIn = eden.JointVictoryBeforeStun ? FruJointSequence.FusionStunDuration :
                eden.TimeUntilOriginalsReturn ?? eden.TimeUntilSingleOriginalReturn;
        bool painter = model.JobRotationProfile == CombatJobActionPolicy.Pictomancer100;
        bool healing = model.JobRotationProfile is CombatJobActionPolicy.Astrologian100 or CombatJobActionPolicy.Sage100;
        if (!bard && !painter && !healing && original == null && returnsIn == null) return;
        if (CombatJobActionPolicy.InputRecoveryDue(model, now - lastModelUpdate.GetValueOrDefault(model, lastUpdate)))
            AdvanceModel(actor, model, now);
        var burst = CombatRaidBurstPlanner.WindowState(partyBurstWindows, now - entered);
        float liveBurstLeft = 0f;
        foreach (var status in actor.ActiveStatuses)
            if (status.IsActive && status.RemainingTime > 4f &&
                status.StatusId is 1822 or 2599 or 1297 or 141 or 2964 or 786 or 3685 or 2703 or 1185 or 1878)
                liveBurstLeft = Math.Max(liveBurstLeft, status.RemainingTime);
        if (target?.ActiveStatuses.FirstOrDefault(s => s.IsActive && s.StatusId is 1221 or 3849 && s.RemainingTime > 4f) is { } bossRaidDebuff)
            liveBurstLeft = Math.Max(liveBurstLeft, bossRaidDebuff.RemainingTime);
        if (liveBurstLeft > burst.Left) burst = (liveBurstLeft, 0f);
        // Joint enemies are fought to zero. The earlier Usurper and Oracle end at an HP check.
        var enrageReleaseIn = (encounter as IFruCombatTimeline)?.TimeUntilPandoraRelease;
        double? terminalEnrageIn = enrageReleaseIn ?? (target?.Casting.ActionId is 40128 or 40224 or 40259 or 40300 or 40245 or 40305
            ? target.Casting.Total * (1 - target.Casting.Progress) : null);
        bool samuraiModel = model.JobRotationProfile == CombatJobActionPolicy.Samurai100;
        double? lifetime = samuraiModel && phase is (EdenPhase.Both or EdenPhase.Pandora)
            ? enrageReleaseIn ?? target?.EstimatedTargetableSeconds(world.DamageContext, now) : null;
        if (model.JobRotationProfile == CombatJobActionPolicy.Viper100 && target?.Casting.ActionId is 40245 or 40305)
            lifetime = target.Casting.Total * (1 - target.Casting.Progress);
        if (model.JobRotationProfile == CombatJobActionPolicy.Viper100 && phase == EdenPhase.Pandora)
            lifetime = (encounter as IFruCombatTimeline)?.TimeUntilPandoraRelease ?? target?.EstimatedTargetableSeconds(world.DamageContext, now);
        bool raidBuffProvider = painter || model.JobRotationProfile is (CombatJobActionPolicy.Summoner100 or
            CombatJobActionPolicy.Monk100 or CombatJobActionPolicy.Astrologian100 or CombatJobActionPolicy.Dragoon100);
        if (raidBuffProvider) lifetime = encounter is IFruCombatTimeline { NeedsJointEnrageBurst: true } && target?.Casting.ActionId is 40245 or 40305
            ? target.Casting.Total * (1 - target.Casting.Progress) : enrageReleaseIn;
        if (model.JobRotationProfile == CombatJobActionPolicy.BlackMage100 && target != null)
            lifetime = target.Casting.ActionId == 40224 ? target.Casting.Total * (1 - target.Casting.Progress) :
                encounter.TargetableFor(target) ?? enrageReleaseIn;
        if (model.JobRotationProfile == CombatJobActionPolicy.Machinist100)
            lifetime = enrageReleaseIn ?? (target == null ? null : encounter.TargetableFor(target)) ??
                (phase == EdenPhase.Both ? target?.EstimatedTargetableSeconds(world.DamageContext, now) : null);
        // Arriving at the tower approach ends navigation, but the fire sword still forces movement.
        var blastburnIn = actor is SimPartyNpc && model.JobRotationProfile == CombatJobActionPolicy.BlackMage100
            ? (encounter as IFruCombatTimeline)?.TimeUntilTowerBlastburn : null;
        bool CastNeedsMovement(CombatJobModelAction candidate) => (healing || painter || samuraiModel || model.JobRotationProfile is CombatJobActionPolicy.BlackMage100 or CombatJobActionPolicy.Summoner100) &&
            (candidate.CastSeconds > 0 && !CanCastWhileSteering(actor) && (actor.IsForcedMoving || !actor.CastFitsBeforeDeparture(now, candidate.CastSeconds) ||
                blastburnIn is { } push && candidate.CastSeconds > push + Plugin.Config.CastInterruptThreshold ||
                actor.NeedsCastTravel && !CanPauseForCast(actor, now, candidate.CastSeconds)) ||
             candidate.ActionId == 34675 && (actor.IsForcedMoving || actor.MoveDestination is { } destination &&
                 !CombatJobActionPolicy.InsidePictomancerLandscape(destination, actor.Position)) ||
             candidate.ActionId is (CombatDsrLeyLinesRules.Action or CombatDsrLeyLinesRules.Retrace) && !actor.ReadyForLeyLines(now));
        var mobileCast = CanCastWhileSteering(actor);
        double? stationaryCastWindow = null;
        if (model.JobRotationProfile == CombatJobActionPolicy.BlackMage100 && !mobileCast)
        {
            if (actor.PlannedDepartureAt is { } departure)
                stationaryCastWindow = Math.Max(0, departure - now) + Plugin.Config.CastInterruptThreshold;
            if (blastburnIn is { } knockback)
                stationaryCastWindow = Math.Min(stationaryCastWindow ?? double.PositiveInfinity,
                    knockback + Plugin.Config.CastInterruptThreshold);
            if (actor.NeedsCastTravel || actor.IsForcedMoving)
                stationaryCastWindow = Math.Min(stationaryCastWindow ?? double.PositiveInfinity,
                    actor.CastMoveBudget(now) + Plugin.Config.CastInterruptThreshold);
        }
        var horizon = target != null ? encounter.TargetableFor(target) ?? lifetime ?? enrageReleaseIn : enrageReleaseIn ?? lifetime;
        if (target?.Casting.ActionId is 40128 or 40224 or 40245 or 40305)
            horizon = Math.Min(horizon ?? double.PositiveInfinity, target.Casting.Total * (1 - target.Casting.Progress));
        var policyLifetime = raidBuffProvider && phase == EdenPhase.Both && target?.Casting.ActionId is 40245 or 40305 &&
            encounter is IFruCombatTimeline { NeedsJointEnrageBurst: false } ? null : lifetime ?? horizon;
        var castBudget = mobileCast ? float.MaxValue : stationaryCastWindow is { } window
            ? (float)Math.Max(0, window - Plugin.Config.CastInterruptThreshold)
            : actor.IsForcedMoving || !samuraiModel && actor.NeedsCastTravel ? 0f : float.MaxValue;
        model.BossModWindow = new(
            DowntimeIn: horizon is { } d && double.IsFinite(d) ? (float)Math.Max(0, d) : float.MaxValue,
            MaxCastTime: castBudget,
            Phase: phase.ToString(),
            Now: now,
            PhaseElapsed: now - entered,
            RaidBuffsLeft: burst.Left,
            RaidBuffsIn: burst.UntilNext);
        bool HitsTwoOriginals(uint action)
        {
            if (target == null || enemies.Count < 2 || Metadata(actor, action) is not { } row || Natives.Data.Action(action) is not { EffectRange: > 0 } shape) return false;
            return enemies.Any(other => !ReferenceEquals(other, target) && CombatAttackTarget.Available(other) &&
                encounter.CanApplyPartyDamage(world, actor, other, action, world.DamageContext) &&
                PlayerTargeting.SecondaryHit((byte)shape.CastType, shape.EffectRange, shape.XAxisModifier, row.Range == 0,
                    actor.Position, actor.Rotation, target.Position, other.Position, other.HitboxRadius));
        }
        SimCharacter? healingTarget = null;
        CombatJobModelAction? Choose(Func<CombatJobModelAction, bool> held)
        {
            healingTarget = null;
            if (healing)
            {
                var injured = world.Party.ActiveMembers().Where(member => member.MaxHealth > 0 && member.Health > 0 &&
                    (ulong)member.Health * 4 < (ulong)member.MaxHealth * 3 && CombatAttackTarget.InRange(actor, member, 30))
                    .OrderBy(member => (double)member.Health / member.MaxHealth).ToArray();
                if (injured.Length > 0)
                {
                    // A spread can put every injured member outside a self-centred heal.
                    bool missesGroup = false;
                    bool Unusable(CombatJobModelAction candidate)
                    {
                        if (held(candidate) || CastNeedsMovement(candidate)) return true;
                        if (!candidate.AoeHeal || Metadata(actor, candidate.ActionId) is not { EffectRange: > 0 } area ||
                            injured.Any(member => CombatAttackTarget.InRange(actor, member, area.EffectRange))) return false;
                        missesGroup = true;
                        return true;
                    }
                    var heal = CombatJobActionPolicy.HealInjury(model, injured.Length, Unusable);
                    if (heal == null && missesGroup)
                        heal = CombatJobActionPolicy.HealInjury(model, 1, Unusable);
                    if (heal != null)
                    {
                        healingTarget = heal.AoeHeal ? actor : injured[0];
                        return heal;
                    }
                }
            }
            return healing && original == null ? null : ChooseAttack(held);
        }
        bool closingJoint = bard && phase == EdenPhase.Both && now - entered >= 140f;
        bool holdBard = closingJoint && ReserveForPandora || bard && phase == EdenPhase.Pandora &&
            liveBurstLeft <= 0 && !PandoraWeaveOpen(partyBurstWindows, now - entered);
        bool saveIre = model.JobRotationProfile == CombatJobActionPolicy.Viper100 &&
            encounter is IFruCombatTimeline { SaveForPandora: true };
        var nextIntermission = target != null && encounter.DamageTargets.Count == 1 ? encounter.NextIntermission(target) : null;
        float untilAddle = actor is SimPartyNpc && Rotation(seat) == PartyRole.CasterDps && phase is EdenPhase.Oracle or EdenPhase.Both
            ? UntilAssignedAddle(phase, seat, (now - entered) * 1000, CombatInputs(), cursor) : 0;
        var dragoonPriority = model.JobRotationProfile == CombatJobActionPolicy.Dragoon100 && target != null
            ? DragoonPriority(actor, target, model, now) : null;
        // On the P1 pull the first dive already overlaps the opening buffs.
        // The return after Diamond Dust can put the entire dive sequence ahead of them.
        bool alignDragoon = phase == EdenPhase.Usurper && model.JobRotationProfile == CombatJobActionPolicy.Dragoon100 &&
            FruDragoonPlayer.WaitForPartyBurst(burst, nextIntermission);
        // Life of the Dragon expires before the next boss. Once the rays end,
        // a stationary dragoon at the exposed Veil can spend the earned dive.
        bool HoldIceMovement(CombatJobModelAction candidate) => phase == EdenPhase.Ice &&
            (candidate.ActionId != 16480 || target?.BNpcBaseId != (uint)EdenActor.Veil || HoldDragoonDive("STARDIVER") ||
             !DragoonWindow(target, actor).CanWeave(16480, CombatJobActionPolicy.GcdRemaining(model)));
        CombatJobModelAction? ChooseAttack(Func<CombatJobModelAction, bool> held) => painter && original == null
            ? CombatJobActionPolicy.PreparePictomancerCanvas(model, candidate => held(candidate) || CastNeedsMovement(candidate))
            : returnsIn is { } remaining
            ? CombatJobActionPolicy.PrepareTargetReturn(model, remaining, a => saveIre && a.ActionId == 34647 || held(a))
            : bard
            ? CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, original, id => Metadata(actor, id),
                candidate => held(candidate) || holdBard && PandoraBardBurst(candidate.ActionId),
                spendBeforeDowntime: nextIntermission is { TargetableFor: > .8 and <= 3.2 },
                hitsTwoTargets: phase == EdenPhase.Both ? HitsTwoOriginals : null,
                partyBurst: closingJoint || phase == EdenPhase.Pandora ? null : burst, intermission: nextIntermission,
                spendBeforeEnrage: closingJoint && !holdBard || target?.Casting.ActionId is 40128 or 40224 or 40259 or 40300 or 40245 or 40305 or 40327 ||
                    encounter is IFruCombatTimeline { TimeUntilPandoraRelease: > 0 })
            : CombatJobActionPolicy.Select(model.Snapshot.GetProperty("job").GetString()!, model, original!, id => Metadata(actor, id),
                candidate => held(candidate) || CastNeedsMovement(candidate) ||
                    CrowdsAddle(untilAddle, candidate) ||
                    alignDragoon && candidate.ActionId is 85 or 3555 || HoldIceGeirskogul(phase, now - entered, candidate.ActionId) ||
                    saveIre && candidate.ActionId == 34647 || HoldSummonerDash(actor, candidate.Key) ||
                    target != null && CombatNavigationActions.BlocksTargetedGapCloser(candidate.ActionId, meleeRole,
                        actor.Position, actor.HitboxRadius, target.Position, target.HitboxRadius, actor.MoveDestination,
                        actor.IsForcedMoving || actor.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(actor) || HoldIceMovement(candidate),
                        actor.PlannedDepartureAt, now, holdRangedPosition: true) ||
                    model.JobRotationProfile == CombatJobActionPolicy.Dragoon100 &&
                    candidate.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER" &&
                    (actor.IsForcedMoving || actor.NeedsCastTravel ||
                     CombatNavigationActions.DragoonJumpCrossesDeparture(candidate.Key, actor.PlannedDepartureAt, now)) ||
                    model.JobRotationProfile == CombatRedMageActionPolicy.Level100 && candidate.ActionId == 7527 && target != null &&
                    (actor.MoveDestination is { } rdmDest && Vector3.Distance(rdmDest, target.Position) - actor.HitboxRadius - target.HitboxRadius > 2.92f ||
                     actor.PlannedDepartureAt is { } rdmDep && rdmDep - now < 4.4f) ||
                    model.JobRotationProfile is CombatJobActionPolicy.Dragoon100 or CombatJobActionPolicy.Summoner100 &&
                    Metadata(actor, candidate.ActionId) is { CanTargetHostile: true } attack && target != null &&
                    !CombatAttackTarget.InRange(actor, target, attack.EffectiveRange),
                priorityOverride: dragoonPriority,
                actionQueryProfile: model.JobRotationProfile == CombatJobActionPolicy.Machinist100 ? CombatJobModelBridge.RangedPriority100 : model.EnrageQueryProfile100, gcdAware: true, moving: actor.IsForcedMoving || !samuraiModel && !mobileCast && actor.NeedsCastTravel, targetLifetime: policyLifetime,
                secondTargetIn: (encounter as IFruCombatTimeline)?.TimeUntilSecondOriginal, partyBurst: burst, enrageReleaseIn: terminalEnrageIn,
                hitsTwoOriginals: phase == EdenPhase.Both ? HitsTwoOriginals : null, stationaryCastWindow: stationaryCastWindow);
        bool Submit(CombatJobModelAction action)
        {
            var row = Metadata(actor, action.ActionId);
            if (actor is SimPlayer fieldOwner && (model.JobRotationProfile == CombatJobActionPolicy.Pictomancer100 && action.ActionId == 34675 ||
                model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile100 && model.IsSelectedLeyLines(action, row)))
                return RequestPlayerField?.Invoke(action.ActionId, fieldOwner, fieldOwner.Proxy!.Position, action.CastSeconds) == true;
            bool placeField = action.ActionId == 34675 || model.IsSelectedLeyLines(action, row);
            var cardTarget = action.Key switch
            {
                "THE_BALANCE" => world.Party.Get(PartyRole.MeleeDpsA),
                "THE_SPEAR" => world.Party.Get(PartyRole.CasterDps),
                _ => null
            };
            var recipient = healingTarget ?? (cardTarget is { } ally && ally.IsAlive() ? ally : null) ?? (placeField ? actor : row?.CanTargetHostile == true ? (original != null ? (SimCharacter?)target : null) : row?.CanTargetSelf == true ? actor : null);
            if (phase == EdenPhase.Both && recipient is SimEnemy primary && row != null && action.DamagePotency > 0 && !action.OverTime.EnumerateArray().Any())
                recipient = AimJointAttack(actor, enemies, primary, row, action);
            if (row == null || recipient == null) return false;
            if (actor is SimPlayer player)
            {
                if (!RequestPlayerInput!(action.ActionId, player, recipient, action.CastSeconds)) return false;
                if (player.Proxy?.ClassJob is 25 or 27 or 33 or 34 or 40 or 42 && action.CastSeconds > 0 && player.NeedsCastTravel && !CanCastWhileSteering(player))
                    player.TryPauseNavigationForCast(now, action.CastSeconds);
                return true;
            }
            var input = new FruPartyProfile.Input((int)((now - entered) * 1000), seat, action.ActionId,
                recipient is SimEnemy enemy ? (int)enemy.BNpcBaseId : -((int)seat + 1), 0);
            Vector3? ground = placeField ? actor.ClientPosition : null;
            if (placeField && !ground.HasValue) return false;
            return actor is SimPartyNpc npc && SubmitNpc(npc, recipient, model, row, action, input, ground, now);
        }
        var weaveTime = original != null && actor is SimPlayer ? ReadPlayerGcdRemaining?.Invoke(basicAttack) : null;
        if (model.JobRotationProfile == CombatJobActionPolicy.Summoner100 &&
            !actor.HasStatus(2702) &&
            (actor.MaxHealth > 0 && (ulong)actor.Health + (ulong)actor.ConfirmedShieldHp < (ulong)actor.MaxHealth * 85UL / 100UL ||
             phase == EdenPhase.Usurper && now - entered is >= 47f and <= 57f) &&
            (original == null || CombatJobActionPolicy.WeaveFits(weaveTime ?? CombatJobActionPolicy.GcdRemaining(model), .7)) &&
            model.Actions(25799).FirstOrDefault(a => a.ActionId == 25799 && a.Ready) is { } aegis &&
            Submit(aegis))
        {
            if (actor is SimPlayer) AcceptedPlayerRequests++;
            return;
        }
        var seatMedicine = actor is SimPlayer ? PlayerGear?.MedicineItem ?? 0 : EquippedMedicine(actor);
        if (original != null && seatMedicine > 0 && !ReserveMedicineForIce &&
            (bard || model.JobRotationProfile is (CombatJobActionPolicy.Viper100 or CombatJobActionPolicy.Machinist100 or
                CombatJobActionPolicy.Samurai100 or CombatJobActionPolicy.Summoner100 or CombatJobActionPolicy.Monk100 or
                CombatJobActionPolicy.Dragoon100 or CombatJobActionPolicy.BlackMage100 or CombatJobActionPolicy.Pictomancer100)) &&
            CombatJobActionPolicy.WeaveFits(weaveTime ?? CombatJobActionPolicy.GcdRemaining(model), 1.1) &&
            model.SecondsToNextCharge("cd_TINCTURE") <= 0 && SeatBurstWindowOpen(seat, seatMedicine, 270, 30, 1.1) &&
            model.TryUseMedicine100(seatMedicine))
        {
            SeatBurstInputAccepted(seat, seatMedicine);
            AnoMech.Core.DiagnosticLog.Info($"[FruMedicine] {seat} item={seatMedicine} phase={phase} time={now - entered:F3}");
            return;
        }
        var recovery = original != null && weaveTime == null
            ? CombatJobActionPolicy.GcdRemaining(model) - (now - lastModelUpdate.GetValueOrDefault(model, lastUpdate)) : (double?)null;
        if (clock.TrySubmit(now, Choose, Submit, weaveTime, recovery, samuraiModel ? enrageReleaseIn : null) && actor is SimPlayer) AcceptedPlayerRequests++;
    }

    private void RequestAutomaticCast(SimPlayer player, SimCharacter target, uint action, float seconds, float now)
    {
        bool stationary = seconds > 0 && !CanCastWhileSteering(player);
        if (stationary && (player.IsForcedMoving || player.IsIntercepting || !player.CastFitsBeforeDeparture(now, seconds) ||
            player.NeedsCastTravel && !CanPauseForCast(player, now, seconds))) return;
        if (RequestPlayerInput!(action, player, target, seconds) && stationary && player.NeedsCastTravel)
            player.TryPauseNavigationForCast(now, seconds);
    }

    private void TryOpeningSpell(float now, PartyRole seat, SimCharacter actor)
    {
        if (encounter.CountdownTarget is not { } boss || actor.Proxy is not { Level: 100 } proxy ||
            !AutomaticPartyInput(actor) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy || actor.IsForcedMoving ||
            actor is SimPartyNpc busy && casting.ContainsKey(busy)) return;
        uint id = CombatJobActionPolicy.CountdownSpell(proxy.ClassJob, proxy.Level);
        if (id == 0 || Model(actor) is not { Faulted: false } model ||
            model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready) is not { } spell ||
            !encounter.CanPrecast(actor, boss, id, spell.CastSeconds)) return;
        if (Metadata(actor, id) is not { CanTargetHostile: true } row ||
            !CombatAttackTarget.InRange(actor, boss, row.EffectiveRange)) return;
        if (actor is SimPartyNpc npc)
            SubmitNpc(npc, boss, model, row, spell, new(0, seat, id, (int)boss.BNpcBaseId, 0), null, now);
        else if (actor is SimPlayer player) RequestAutomaticCast(player, boss, id, spell.CastSeconds, now);
    }
}
