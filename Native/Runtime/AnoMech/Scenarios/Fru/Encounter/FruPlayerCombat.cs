using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private sealed record PlayerInput(PlayerAction Action, SimPlayer Source, SimCharacter Target, string Key, DamageEventContext Context);
    private readonly Dictionary<ushort, PlayerInput> pendingPlayer = [];
    private readonly HashSet<ushort> observedPlayer = [];
    private readonly (PartyRole Seat, CombatRotationInput Clock)[] alternateInputs =
        Enum.GetValues<PartyRole>().Select(seat => (seat, new CombatRotationInput())).ToArray();
    private float[] partyBurstWindows = [];
    internal Func<uint, double?>? ReadPlayerGcdRemaining { get; set; }

    internal static bool UsesAlternateRotation(SimCharacter actor) => actor.Proxy is { Exists: true, Level: 100 } proxy && actor is ISimPartyMember member &&
        (actor is SimPlayer && (member.Role.IsTank() && proxy.ClassJob is 21 or 37 ||
            member.Role == PartyRole.RegenHealer && proxy.ClassJob == 33 || member.Role == PartyRole.ShieldHealer && proxy.ClassJob == 40 ||
            member.Role is (PartyRole.MeleeDpsA or PartyRole.MeleeDpsB) && proxy.ClassJob == 20) ||
         member.Role == PartyRole.PhysRangedDps && proxy.ClassJob is 23 or 31 ||
         member.Role is (PartyRole.MeleeDpsA or PartyRole.MeleeDpsB) && (proxy.ClassJob is 34 or 41 || actor is SimPartyNpc && proxy.ClassJob == 22) ||
         member.Role == PartyRole.CasterDps && proxy.ClassJob is 25 or 27 or 42);

    private bool AutomaticPartyInput(SimCharacter actor) => actor is SimPartyNpc { AiEnabled: true } ||
        actor is SimPlayer && RequestPlayerInput != null && DebugBotControl.Enabled && world.Party.IsBotDriven(actor);

    private SimEnemy? AimJointAttack(SimCharacter actor, IReadOnlyList<SimEnemy> enemies, SimEnemy? preferred, CombatJobActionMetadata row) =>
        row.CastType is 3 or 4 or 8 or 12 or 13 && enemies.Count == 2 && Natives.Data.Action(row.ActionId) is { } shape
            ? CombatAttackTarget.AimAtBoth(actor, enemies, preferred, row, shape.XAxisModifier,
                enemy => encounter.CanApplyPartyDamage(world, actor, enemy, row.ActionId, world.DamageContext))
            : CombatAttackTarget.FirstReachable(actor, enemies, row.EffectiveRange, preferred);

    internal Func<uint, ulong, ushort, bool>? OwnsSteeredRequest { get; set; }

    private bool CanCastWhileSteering(SimCharacter actor) => CombatCastMovement.CanWalkDuringCast(actor) ||
        actor is SimPlayer && CombatCastMovement.IsMobileCaster(actor) && OwnsSteeredRequest != null && AutomaticPartyInput(actor);

    internal bool PermitsSteeredCast(uint action, ulong target, ushort sequence) =>
        !disposed && current() && sequence != 0 && pendingPlayer.TryGetValue(sequence, out var input) &&
        input.Action.Step == PlayerActionStep.CastStarted && input.Action.ActionId == action && input.Action.TargetId == target &&
        (input.Target is SimEnemy || ReferenceEquals(input.Target, input.Source)) && !input.Source.Dead &&
        input.Context == world.DamageContext && input.Source.IsAlive() &&
        CanCastWhileSteering(input.Source) && OwnsSteeredRequest?.Invoke(action, target, sequence) == true;

    // Mobile casting does not authorize a gap closer to replace a mechanic route.
    internal static bool HoldSummonerDash(SimCharacter actor, string key) =>
        key == "CRIMSON_CYCLONE" && (actor.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(actor));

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
            if (actor is SimPlayer { Proxy.ClassJob: 34 } samurai && encounter is FruEncounterScenario { CountdownRemaining: > 0 and <= 5 } countdown &&
                Model(samurai) is { JobRotationProfile: CombatJobActionPolicy.Samurai100 } opener &&
                CombatJobActionPolicy.PrepareTargetReturn(opener, countdown.CountdownRemaining.Value, action => action.ActionId != 7499) is { } prep &&
                RequestPlayerInput!(prep.ActionId, samurai, samurai, prep.CastSeconds)) AcceptedPlayerRequests++;
            return;
        }
        if (Model(actor) is not { Faulted: false } model) return;
        var enemies = encounter.DamageTargets;
        bool meleeRole = seat.IsTank() || seat is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
        bool preferMelee = meleeRole || CombatJobActionPolicy.RequiresMeleeTarget(model);
        var target = phase == EdenPhase.Ice ? FruIceSequence.LightForSeat(seat, enemies) ??
            enemies.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Veil) :
            (preferMelee ? CombatAttackTarget.FirstReachable(actor, enemies, 3, enemies.MaxBy(enemy => enemy.Health)) : null) ??
            CombatAttackTarget.FirstReachable(actor, enemies, meleeRole ? 20 : 25, enemies.MaxBy(enemy => enemy.Health));
        bool bard = actor.Proxy!.ClassJob == 23;
        uint basicAttack = actor.Proxy.ClassJob switch { 20 => 36945, 21 => 31, 33 => 25871, 37 => 16137, 40 => 24312, 22 => 75, 23 => 16495, 25 => 3577, 27 => 3579, 31 => 7411, 34 => 36963, 35 => 37004, 41 => 34606, 42 => 34650, _ => 0 };
        CombatActorToken? original = null;
        if (target != null && CombatAttackTarget.Available(target) &&
            encounter.CanApplyPartyDamage(world, actor, target, basicAttack, world.DamageContext))
            transport.TryBind(target, out original);
        double? returnsIn = original == null && (meleeRole || model.JobRotationProfile == CombatJobActionPolicy.Machinist100) &&
            encounter is FruEncounterScenario scenario ? scenario.TimeUntilOriginalsReturn ?? (model.JobRotationProfile == CombatJobActionPolicy.Samurai100 ? scenario.TimeUntilSingleOriginalReturn : null) : null;
        if (original == null && model.JobRotationProfile == CombatJobActionPolicy.BlackMage100 && encounter is FruEncounterScenario eden)
            // The remaining free inputs precede the fusion stun. Pandora cannot be attacked during the stun.
            returnsIn = eden.JointVictoryBeforeStun ? FruJointSequence.FusionStunDuration :
                eden.TimeUntilOriginalsReturn ?? eden.TimeUntilSingleOriginalReturn;
        bool painter = model.JobRotationProfile == CombatJobActionPolicy.Pictomancer100;
        bool healing = model.JobRotationProfile is CombatJobActionPolicy.Astrologian100 or CombatJobActionPolicy.Sage100;
        if (!bard && !painter && !healing && original == null && returnsIn == null) return;
        if (CombatJobActionPolicy.GcdRecoveredSinceUpdate(model, now - lastModelUpdate.GetValueOrDefault(model, lastUpdate)))
            AdvanceModel(actor, model, now);
        var burst = CombatRaidBurstPlanner.WindowState(partyBurstWindows, now - entered);
        float liveBurstLeft = 0f;
        if (world.Party.Get(PartyRole.PhysRangedDps) is { } rangedAnchor &&
            actor.FindStatus(1822, rangedAnchor.GameObjectId) is { RemainingTime: > 4f } techFinish)
            liveBurstLeft = Math.Max(liveBurstLeft, techFinish.RemainingTime);
        if (world.Party.Get(PartyRole.MeleeDpsB) is { } meleeBAnchor &&
            actor.FindStatus(2599, meleeBAnchor.GameObjectId) is { RemainingTime: > 4f } arcaneCircle)
            liveBurstLeft = Math.Max(liveBurstLeft, arcaneCircle.RemainingTime);
        if (target?.ActiveStatuses.FirstOrDefault(s => s.IsActive && s.StatusId is 1221 or 3849 && s.RemainingTime > 4f) is { } bossRaidDebuff)
            liveBurstLeft = Math.Max(liveBurstLeft, bossRaidDebuff.RemainingTime);
        if (liveBurstLeft > burst.Left) burst = (liveBurstLeft, 0f);
        // Joint enemies are fought to zero. The earlier Usurper and Oracle end at an HP check.
        var enrageReleaseIn = (encounter as FruEncounterScenario)?.TimeUntilPandoraRelease;
        bool samuraiModel = model.JobRotationProfile == CombatJobActionPolicy.Samurai100;
        double? lifetime = samuraiModel && phase is (EdenPhase.Both or EdenPhase.Pandora)
            ? enrageReleaseIn ?? target?.EstimatedTargetableSeconds(world.DamageContext, now) : null;
        if (model.JobRotationProfile == CombatJobActionPolicy.Viper100 && target?.Casting.ActionId is 40245 or 40305)
            lifetime = target.Casting.Total * (1 - target.Casting.Progress);
        if (model.JobRotationProfile == CombatJobActionPolicy.Viper100 && phase == EdenPhase.Pandora)
            lifetime = (encounter as FruEncounterScenario)?.TimeUntilPandoraRelease ?? target?.EstimatedTargetableSeconds(world.DamageContext, now);
        bool raidBuffProvider = painter || model.JobRotationProfile is (CombatJobActionPolicy.Summoner100 or
            CombatJobActionPolicy.Monk100 or CombatJobActionPolicy.Astrologian100 or CombatJobActionPolicy.Dragoon100);
        if (raidBuffProvider) lifetime = encounter is FruEncounterScenario { NeedsJointEnrageBurst: true } && target?.Casting.ActionId is 40245 or 40305
            ? target.Casting.Total * (1 - target.Casting.Progress) : enrageReleaseIn;
        if (model.JobRotationProfile == CombatJobActionPolicy.BlackMage100 && target != null)
            lifetime = target.Casting.ActionId == 40224 ? target.Casting.Total * (1 - target.Casting.Progress) :
                encounter.TargetableFor(target) ?? enrageReleaseIn;
        if (model.JobRotationProfile == CombatJobActionPolicy.Machinist100)
            lifetime = enrageReleaseIn ?? (target == null ? null : encounter.TargetableFor(target)) ??
                (phase == EdenPhase.Both ? target?.EstimatedTargetableSeconds(world.DamageContext, now) : null);
        bool CastNeedsMovement(CombatJobModelAction candidate) => (healing || painter || samuraiModel || model.JobRotationProfile is CombatJobActionPolicy.BlackMage100 or CombatJobActionPolicy.Summoner100) &&
            (candidate.CastSeconds > 0 && !CanCastWhileSteering(actor) && (actor.IsForcedMoving || !actor.CastFitsBeforeDeparture(now, candidate.CastSeconds) ||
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
            if (actor.NeedsCastTravel || actor.IsForcedMoving)
                stationaryCastWindow = Math.Min(stationaryCastWindow ?? double.PositiveInfinity,
                    actor.CastMoveBudget(now) + Plugin.Config.CastInterruptThreshold);
        }
        var horizon = target != null ? encounter.TargetableFor(target) ?? lifetime ?? enrageReleaseIn : enrageReleaseIn ?? lifetime;
        if (target?.Casting.ActionId is 40128 or 40224 or 40245 or 40305)
            horizon = Math.Min(horizon ?? double.PositiveInfinity, target.Casting.Total * (1 - target.Casting.Progress));
        var policyLifetime = raidBuffProvider && phase == EdenPhase.Both && target?.Casting.ActionId is 40245 or 40305 &&
            encounter is FruEncounterScenario { NeedsJointEnrageBurst: false } ? null : lifetime ?? horizon;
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
        CombatJobModelAction? ChooseAttack(Func<CombatJobModelAction, bool> held) => painter && original == null
            ? CombatJobActionPolicy.PreparePictomancerCanvas(model, candidate => held(candidate) || CastNeedsMovement(candidate))
            : returnsIn is { } remaining
            ? CombatJobActionPolicy.PrepareTargetReturn(model, remaining, held)
            : bard
            ? CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, original, id => Metadata(actor, id), held,
                hitsTwoTargets: phase == EdenPhase.Both ? HitsTwoOriginals : null,
                partyBurst: burst, intermission: target != null && encounter.DamageTargets.Count == 1 ? encounter.NextIntermission(target) : null,
                spendBeforeEnrage: target?.Casting.ActionId is 40128 or 40224 or 40259 or 40300 or 40245 or 40305 or 40327 ||
                    encounter is FruEncounterScenario { TimeUntilPandoraRelease: > 0 })
            : CombatJobActionPolicy.Select(model.Snapshot.GetProperty("job").GetString()!, model, original!, id => Metadata(actor, id),
                candidate => held(candidate) || CastNeedsMovement(candidate) ||
                    HoldSummonerDash(actor, candidate.Key) ||
                    target != null && CombatNavigationActions.BlocksTargetedGapCloser(candidate.ActionId, meleeRole,
                        actor.Position, actor.HitboxRadius, target.Position, target.HitboxRadius, actor.MoveDestination,
                        actor.IsForcedMoving || actor.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(actor) || phase == EdenPhase.Ice,
                        actor.PlannedDepartureAt, now) ||
                    model.JobRotationProfile == CombatJobActionPolicy.Dragoon100 &&
                    (candidate.ActionId == 90 || candidate.Key == "PIERCING_TALON" ||
                     candidate.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER" &&
                     (actor.IsForcedMoving || actor.NeedsCastTravel ||
                      CombatNavigationActions.DragoonJumpCrossesDeparture(candidate.Key, actor.PlannedDepartureAt, now))) ||
                    model.JobRotationProfile == CombatRedMageActionPolicy.Level100 && candidate.ActionId == 7527 && target != null &&
                    (actor.MoveDestination is { } rdmDest && Vector3.Distance(rdmDest, target.Position) - actor.HitboxRadius - target.HitboxRadius > 2.92f ||
                     actor.PlannedDepartureAt is { } rdmDep && rdmDep - now < 4.4f) ||
                    model.JobRotationProfile is CombatJobActionPolicy.Dragoon100 or CombatJobActionPolicy.Summoner100 &&
                    Metadata(actor, candidate.ActionId) is { CanTargetHostile: true } attack && target != null &&
                    !CombatAttackTarget.InRange(actor, target, attack.EffectiveRange),
                actionQueryProfile: model.JobRotationProfile == CombatJobActionPolicy.Machinist100 ? CombatJobModelBridge.EdenRangedPriority100 : model.EdenEnrageQueryProfile, gcdAware: true, moving: actor.IsForcedMoving || !samuraiModel && !mobileCast && actor.NeedsCastTravel, targetLifetime: policyLifetime,
                secondTargetIn: (encounter as FruEncounterScenario)?.TimeUntilSecondOriginal, partyBurst: burst, enrageReleaseIn: enrageReleaseIn,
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
                recipient = AimJointAttack(actor, enemies, primary, row);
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
        var seatMedicine = actor is SimPlayer ? PlayerGear?.MedicineItem ?? 0 : EquippedMedicine(actor);
        if (original != null && seatMedicine > 0 &&
            model.JobRotationProfile is (CombatJobActionPolicy.Viper100 or CombatJobActionPolicy.Machinist100 or
                CombatJobActionPolicy.Samurai100 or CombatJobActionPolicy.Summoner100 or CombatJobActionPolicy.Monk100) &&
            CombatJobActionPolicy.WeaveFits(weaveTime ?? CombatJobActionPolicy.GcdRemaining(model), 1.1) &&
            model.SecondsToNextCharge("cd_TINCTURE") <= 0 && SeatBurstWindowOpen(seat, seatMedicine, 270, 30, 1.1) &&
            model.TryUseEdenMedicine(seatMedicine))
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

    private static uint MudraButton(uint action) => action switch
    {
        18805 => 2259, 18806 => 2261, 18807 => 2263, _ => action
    };

    internal bool OwnsPlayerJobState => !disposed && current() && world.Party.Player is { } player &&
        !OwnsKitWeapon(player) && Model(player) is { Faulted: false };

    internal bool OwnsPlayerAction(PlayerAction action) => !disposed && current() && action.ActionType == ActionType.Action &&
        action.SourceSequence != 0 && world.Party.Player is { } player && Model(player) is { Faulted: false } model &&
        model.Actions(player.Proxy?.ClassJob == 30 ? MudraButton(action.ActionId) : action.ActionId).Any(a => a.Kind != "limitbreak");

    internal void AcceptPlayer(PlayerAction action)
    {
        if (!OwnsPlayerAction(action) || !observedPlayer.Add(action.SourceSequence) || world.Party.Player is not { } player ||
            !player.IsAlive() || player.ActionsLocked || Model(player) is not { } model) return;
        var button = player.Proxy?.ClassJob == 30 ? MudraButton(action.ActionId) : action.ActionId;
        if (button != action.ActionId && (model.Resource("TEN_CHI_JIN") != 0 ||
            model.Resource("MUDRA") == 0 && model.Resource("KASSATSU") == 0)) return;
        if (Metadata(player, button) is not { } row) return;
        AdvanceModel(player, model, world.Events.Elapsed);
        if (model.Faulted) return;
        var skill = model.Actions(button).FirstOrDefault(a => a.Ready);
        if (skill == null || !CombatCastMovement.HasRequiredBar(action, skill.CastSeconds))
        {
            Core.DiagnosticLog.Info($"[PartyCast] {player.Role} input={action.SourceSequence} action={button} rejected={(skill == null ? "job-not-ready" : "missing-cast-bar")} step={action.Step}");
            return;
        }
        var target = world.Party.AllMembers().Concat(encounter.DamageTargets).FirstOrDefault(a => a.GameObjectId.Id == action.TargetId);
        if (target == null && encounter.CountdownTarget is { } opener && action.TargetId == opener.GameObjectId.Id &&
            action.Step == PlayerActionStep.CastStarted && encounter.CanPrecast(player, opener, action.ActionId, skill.CastSeconds)) target = opener;
        if (target == null && action.TargetId is 0 or 0xe0000000 && (row.CanTargetSelf ||
            action.GroundPosition is { } point && (row.CastType == 7 && CombatGroundEffectRules.Embedded.Placement(
                model.Snapshot.GetProperty("job").GetString()!, action.ActionId, 100) != null ||
                (model.JobRotationProfile == CombatJobActionPolicy.Pictomancer100 && action.ActionId == 34675 ||
                 model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile100 && model.IsSelectedLeyLines(skill, row)) &&
                CombatPlannedNativeInput.GroundInRange(player.Proxy!.Position, point, row.Range)))) target = player;
        if (target == null || target.IsAlive() == skill.Resurrection) return;
        var key = $"fru-player:{action.SourceSequence}";
        try
        {
            if (Press(player, target, model, row, skill, key, action.SourceSequence, action.GroundPosition,
                button != action.ActionId ? action.ActionId : null))
                pendingPlayer.Add(action.SourceSequence, new(action, player, target, key, world.DamageContext));
        }
        catch (InvalidOperationException error) { Report(player, action.ActionId, error.Message); }
    }

    private bool Press(SimCharacter actor, SimCharacter target, CombatJobModelBridge model, CombatJobActionMetadata row,
        CombatJobModelAction skill, string key, ushort nativeSequence = 0, Vector3? ground = null, uint? acceptedMudraId = null)
    {
        if (!transport.TryBind(target, out var chosen) || chosen == null) return false;
        bool finishWithoutTarget = false;
        if (ReferenceEquals(target, actor) && row.CanTargetSelf && row.Range == 0 && row.EffectRange > 0 &&
            (skill.DamagePotency > 0 || skill.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean())))
        {
            var centre = actor.Position;
            var victims = encounter.DamageTargets.Where(enemy => encounter.CanApplyPartyDamage(world, actor, enemy, skill.ActionId, world.DamageContext) &&
                Vector3.Distance(centre, enemy.Position) <= row.EffectRange + enemy.HitboxRadius)
                .OrderBy(enemy => Vector3.DistanceSquared(centre, enemy.Position)).ToArray();
            if (victims.Length == 0)
            {
                if (actor.Proxy?.ClassJob != 38 || skill.ActionId is not (16192 or 16196)) return false;
                finishWithoutTarget = true;
            }
            else
            {
                if (!transport.TryBind(victims[0], out chosen) || chosen == null) return false;
                target = victims[0];
            }
        }
        bool precast = false;
        var hostile = target is SimEnemy;
        if (target is SimEnemy enemy)
        {
            precast = encounter.CanPrecast(actor, enemy, skill.ActionId, skill.CastSeconds);
            if (!precast && !encounter.CanApplyPartyDamage(world, actor, enemy, skill.ActionId, world.DamageContext)) return false;
        }
        var party = world.Party.AllMembers().Where(a => a.Proxy is { Exists: true }).ToArray();
        CombatActorToken[] Tokens(IEnumerable<SimCharacter> actors) => actors.Select(member =>
            transport.TryBind(member, out var token) ? token : null).OfType<CombatActorToken>().ToArray();
        model.SetFriendlyParty(Tokens(party));
        CombatActorToken[] targets = [chosen];
        CombatActorToken[] friends = hostile ? Tokens(party.Where(a => a.IsAlive())) : targets;
        // A fairy command targets the owner. Its helper snapshots the living party
        // in range of the actual pet when it resolves, independently of the command's range.
        if (skill.PetCommandEffectActionId != 0 && !hostile)
            friends = Tokens(party.Where(a => a.IsAlive()));
        else if (!ground.HasValue && skill.AoeHeal && !hostile && row.EffectRange > 0)
        {
            var centre = row.Range == 0 ? actor : target;
            friends = Tokens(party.Where(a => a.IsAlive() && Vector3.Distance(a.Position, centre.Position) <= row.EffectRange + a.HitboxRadius));
            if (skill.PetCommandEffectActionId == 0 && !skill.MultiCenterHealing && !skill.DynamicAuraHealing && !skill.LayeredBarrier) targets = friends;
        }
        // Phantom Kamaitachi targets one enemy with 25774. Its shadow's 25775 supplies the splash.
        var shape = hostile ? Natives.Data.Action(skill.ActionId == 25774 ? 25775u : skill.ActionId) : null;
        var castType = skill.ActionId == 25774 && shape != null ? (byte)shape.CastType : row.CastType;
        var radius = skill.ActionId == 25774 && shape != null ? shape.EffectRange : row.EffectRange;
        if (shape != null && radius > 0 && castType is 2 or 3 or 4 or 5 or 7 or 8 or 12 or 13)
        {
            targets = Tokens(new[] { target }.Concat(encounter.DamageTargets.Where(e => !ReferenceEquals(e, target) &&
                encounter.CanApplyPartyDamage(world, actor, e, skill.ActionId, world.DamageContext) &&
                PlayerTargeting.SecondaryHit(castType, radius, shape.XAxisModifier, row.Range == 0,
                    actor.Position, actor.Rotation, target.Position, e.Position, e.HitboxRadius))));
        }
        if (hostile && !precast)
        {
            var reachable = model.ReachableHostileTargets(chosen, targets, row, out var reason);
            if (reachable.Count == 0)
            {
                Report(actor, skill.ActionId, reason);
                return false;
            }
            if (reachable.Count < targets.Length) targets = reachable.ToArray();
        }
        if (targets.Length == 0) return false;
        inputWindows[key] = world.DamageContext;
        bool pressed = model.Press(skill.Key, key, targets, healing: !hostile, deferNative: true,
            friendlyTargets: friends, nativeSequence: nativeSequence, groundPosition: ground, acceptedMudraId: acceptedMudraId,
            edenSwordId: skill.ActionId is >= 45960 and <= 45962 ? skill.ActionId : null, edenEmptyDance: finishWithoutTarget);
        if (pressed && precast) countdownCasts.Add(key);
        return pressed;
    }

    internal PlayerActionResponseDisposition ReleasePlayer(PlayerAction action)
    {
        if (!pendingPlayer.Remove(action.SourceSequence, out var input)) return PlayerActionResponseDisposition.Uncertain;
        var model = models[input.Source];
        if (!disposed && current() && !model.Faulted && input.Source.IsAlive() && ReferenceEquals(world.Party.Player, input.Source) &&
            action.Step == PlayerActionStep.Resolved && input.Action.ActionId == action.ActionId && input.Action.TargetId == action.TargetId &&
            input.Context == world.DamageContext && (input.Target is not SimEnemy enemy ||
            encounter.CanApplyPartyDamage(world, input.Source, enemy, action.ActionId, input.Context)))
            return Release(input.Source, input.Target, model, input.Key, action.ActionId) ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain;
        Withdraw(model, input.Key);
        return PlayerActionResponseDisposition.Uncertain;
    }

    internal void InterruptPlayer(PlayerAction action)
    {
        if (pendingPlayer.TryGetValue(action.SourceSequence, out var input) && input.Action.ActionId == action.ActionId &&
            input.Action.TargetId == action.TargetId && pendingPlayer.Remove(action.SourceSequence) && !models[input.Source].Faulted)
        {
            Core.DiagnosticLog.Info($"[PartyCast] {input.Source.Role} input={action.SourceSequence} action={action.ActionId} interrupted");
            Withdraw(models[input.Source], input.Key);
        }
    }
    private void CancelPlayerCast()
    {
        foreach (var input in pendingPlayer.Values.ToArray()) InterruptPlayer(input.Action);
    }
}
