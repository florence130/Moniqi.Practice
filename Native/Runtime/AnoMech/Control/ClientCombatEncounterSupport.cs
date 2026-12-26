using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private readonly Dictionary<(SimCharacter Source, uint Action), (CombatJobModelBridge Model, string Sequence, float At)> releasedHeals = [];
    private readonly Dictionary<(SimCharacter Source, SimCharacter Patient), float> scholarRecoveryAt = [];

    private void ObserveReleasedHeal(SimCharacter source, uint action, CombatJobModelBridge model, string sequence)
    {
        if (source.Proxy is not { ClassJob: 24 or 28 or 33 or 40 } actor ||
            action is not (133 or 140) && !PartyRecovery.Direct(actor.ClassJob).Contains(action) &&
            !PartyRecovery.Area(actor.ClassJob, model.BaseNumericProfile.Level).Contains(action)) return;
        releasedHeals[(source, action)] = (model, sequence, game.World.Events.Elapsed);
    }

    private bool HasReleasedHeal(SimCharacter recipient, uint? action = null, bool directOnly = false)
    {
        if (releasedHeals.Count == 0 || transport == null || !transport.TryBind(recipient, out var target)) return false;
        foreach (var (key, release) in releasedHeals)
        {
            // One short overlap between release and application. Never credit predicted HP or shields.
            if ((action == null || key.Action == action) && game.World.Events.Elapsed - release.At is >= 0 and < 1.25f && key.Source.IsAlive() &&
                (!directOnly || key.Action == 140 || key.Source.Proxy is { } caster && PartyRecovery.Direct(caster.ClassJob).Contains(key.Action)) &&
                release.Model.AwaitingFriendlyApplication(release.Sequence, target!)) return true;
        }
        return false;
    }

    private bool HoldEncounterLustrate(SimCharacter source, CombatJobModelBridge model, float deadline) =>
        deadline > 1.5f && ReserveEncounterFlow(source, model);

    private bool HoldScholarFlow(SimCharacter source, CombatJobModelBridge model, CombatJobModelAction action)
    {
        // Spend Dissipation's stacks before refilling. The normal reserve still applies
        // once the refill is on cooldown, including during the rest of Dissipation.
        if (action.Key == "AETHERFLOW") return model.Resource("DISSIPATION") > 0 && model.Resource("AETHERFLOW") > 0;
        return action.Key == "ENERGY_DRAIN" && ReserveEncounterFlow(source, model) &&
            !(model.Resource("DISSIPATION") > 0 && model.SecondsToNextCharge("cd_AETHERFLOW") <= 0);
    }

    private CombatJobModelAction? HealerThinAir(CombatJobModelBridge model)
    {
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        if (LocalEncounter90?.Sync.IsLevel90() != true && fight is not { SourceOwnsActions: true, Phase: not "P1" }) return null;
        return CombatWhiteMageActionPolicy.ThinAir90(model, fight?.HasFinalRaidPlan90 == true);
    }

    // Without an enemy there is no damage weave. Spend a charge only after the
    // ordinary recovery options failed and even the cheapest cure is unaffordable.
    private CombatJobModelAction? RecoveryThinAir(SimCharacter healer, CombatJobModelBridge model,
        SimCharacter patient, Func<uint, CombatJobActionMetadata?> metadata) =>
        healer.Proxy?.ClassJob == 24 && model.Resource("MANA") < 400 &&
        patient.IsAlive() && patient.Health < patient.MaxHealth &&
        metadata(120) is { } cure && PartyRecovery.Reaches(healer, patient, cure)
            ? HealerThinAir(model) : null;

    private bool HoldLastGroupLily(SimCharacter source, CombatJobModelBridge model, float deadline) =>
        deadline > 3 && LocalEncounter90 is { } encounter &&
        encounter.DeferAreaRecovery(source, 16534, deadline) && model.Resource("LILLIES") == 1;

    private static bool CanSpendBloodLilyBeforeRoutineHeal(SimCharacter healer, CombatJobModelBridge model,
        SimCharacter recipient, SimEnemy? hostile) =>
        healer.Proxy?.ClassJob == 24 && hostile is { Targetable: true } &&
        recipient.Health + (long)recipient.ConfirmedShieldHp >= recipient.MaxHealth * .6m &&
        model.Resource("BLOOD_LILY") == 3 && model.Actions(16535).Any(a => a.Ready);

    private bool HasDirectHealPlanned(SimCharacter source, SimCharacter recipient) =>
        modelPlans.Values.Any(plan => plan.Source != source && plan.Healing && plan.Target == recipient &&
            activeModelPlans.Contains(plan.Source) && plan.Source.IsAlive() &&
            PartyRecovery.Direct(plan.Source.ClassJob).Contains(plan.Action.ActionId));

    private bool HasPendingHeal(SimCharacter source, SimCharacter recipient)
    {
        if (HasReleasedHeal(recipient) || HasDirectHealPlanned(source, recipient)) return true;
        foreach (var other in game.World.Party.ActiveMembers())
        {
            if (other == source || other.Proxy is not { Exists: true, IsCasting: true } proxy ||
                other.Casting.ActionId != proxy.CastActionId) continue;
            if (other.Casting.TargetId == recipient.GameObjectId &&
                PartyRecovery.Direct(proxy.ClassJob).Contains(proxy.CastActionId)) return true;
            if (recipient is SimEnemy || recipient.MoveDestination != null || proxy.CastActionId is not (124 or 133 or 186 or 3600 or 24286)) continue;
            var action = other is SimPartyNpc npc ? NpcModelActionMetadata(npc, proxy.CastActionId)
                : ModelActionMetadata(proxy.CastActionId);
            if (action is { EffectRange: > 0 } area &&
                Vector3.Distance(other.Position, recipient.Position) <= area.EffectRange) return true;
        }
        return false;
    }

    private bool RoutineHealCovered(SimCharacter healer, SimCharacter patient, ICombatEncounter90 encounter)
    {
        if (DirectHealArriving(patient, encounter)) return true;
        var effective = patient.Health + (long)patient.ConfirmedShieldHp;
        if (effective <= .45m * patient.MaxHealth) return false;
        if (HasPendingHeal(healer, patient)) return true;
        if (effective < .55m * patient.MaxHealth || encounter.AssignedHit(patient) is { In: <= 5 } ||
            encounter.PreferredTarget(healer) == null) return false;
        var now = game.World.Events.Elapsed;
        return encounterFairies.Values.Any(fairy => fairy.ExpectedStackHealth(patient, now + 1.1f) >= .70m * patient.MaxHealth) ||
            patient.ActiveStatusSnapshot.Any(s => s.StatusId is 150 or 158 && s.RemainingTime > 3);
    }

    private bool DirectHealArriving(SimCharacter patient, ICombatEncounter90 encounter) =>
        HasReleasedHeal(patient, 140) ||
        encounter.AssignedHit(patient) is not { In: <= 3 } && HasReleasedHeal(patient, directOnly: true);

    // Give a reachable co-healer one GCD for a stable injury. Repeated polls must never
    // extend this grace period. Forecasts and instant heals bypass it entirely.
    private bool DeferScholarSpell(SimCharacter source, SimCharacter patient, uint action)
    {
        if (action is not (185 or 190) || LocalEncounter90 is not { } encounter ||
            patient.Health + (long)patient.ConfirmedShieldHp <= .45m * patient.MaxHealth ||
            encounter.AssignedHit(patient) is { In: <= 5 } || encounter.PreferredTarget(source) == null ||
            !game.World.Party.ActiveMembers().Any(m => m != source && m.Proxy?.ClassJob is 24 or 33 or 40 &&
                game.World.Party.IsBotDriven(m) && !m.ActionsLocked && CombatAttackTarget.InRange(m, patient, 30))) return false;
        var now = game.World.Events.Elapsed;
        return scholarRecoveryAt.TryAdd((source, patient), now) || now - scholarRecoveryAt[(source, patient)] < 2.5f;
    }

    private bool UsefulPlannedGroupSpell(SimCharacter actor, CombatJobModelAction action, CombatJobActionMetadata row)
    {
        if (action.ActionId is not (124 or 133 or 186)) return true;
        var world = game.World;
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(world);
        if (action.ActionId == 124 && fight?.NeedsBrightwingRecovery(world, actor, row.EffectRange) == true) return true;
        var encounter = LocalEncounter90;
        var regen = action.ActionId == 133 && (fight?.ObservesRaidwide(world, 8) == true ||
            encounter != null && world.Children.OfType<SimEnemy>().Any(boss =>
                boss.IsAlive() && boss.Proxy is { Exists: true, IsCasting: true } cast &&
                boss.EntityId == cast.EntityId && boss.Casting.ActionId == cast.CastActionId &&
                cast.TotalCastTime - cast.CurrentCastTime is > 0 and <= 8 && encounter.ForecastRaidwide(cast.CastActionId) != 0));
        return PartyRecovery.GroupSpellUseful(world, actor, action.ActionId, row.EffectRange, action.CastSeconds,
            fight?.GroupBarrierPlanned(world) ?? true, regen, m => HasPendingHeal(actor, m));
    }

    private IEnumerable<(CombatJobModelAction Action, Vector3? Ground, SimCharacter Recipient)> EncounterSupportActions(
        SimCharacter actor, CombatJobModelBridge model, Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (LocalEncounter90 is not { } encounter || !game.World.Party.IsBotDriven(actor) ||
            !actor.IsAlive() || actor.ActionsLocked || model.Faulted || !model.SourceCanAct || model.AwaitingInputResponse ||
            actor.Proxy is not { Exists: true } native) yield break;
        if (native.ClassJob == 28 && scholarRecoveryAt.Count != 0)
            foreach (var patient in game.World.Party.AllMembers())
                if (!patient.IsAlive() || patient.Health + (long)patient.ConfirmedShieldHp >= .70m * patient.MaxHealth)
                    scholarRecoveryAt.Remove((actor, patient));
        foreach (var request in encounter.SupportFor(actor))
        {
            var id = request.Action;
            if (id == 3587 && (model.Resource("AETHERFLOW") != 0 ||
                !model.Summons.Any(p => p.PetRow == 6 && p.State == "ready") ||
                game.World.Party.ActiveMembers().Any(PartyRecovery.Critical))) continue;
            if (id is 16543 or 16545 && !model.Summons.Any(p => p.PetRow == 6 && p.State == "ready") ||
                id == 16546 && (!model.Summons.Any(p => p.PetRow == 15 && p.State == "ready") ||
                    game.World.Party.ActiveMembers().Count(p => p.FindStatus(1917, actor.GameObjectId) == null) < 3)) continue;
            if (metadata(id) is not { } row ||
                model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.ComboReady) is not { } action ||
                !model.HasReadyCommandPet(action))
                continue;
            if (request.BarrierFor is { } check && transport is { Ready: true } owner &&
                PartyRecovery.CoveredWithoutMitigation(game.World, owner, check.Hit, check.ImpactIn)) continue;
            if (encounter.Sync.IsLevel90() && !UsefulPlannedGroupSpell(actor, action, row)) continue;
            if (request.WeaveOnly && (action.Kind != "ability" ||
                !CombatJobActionPolicy.FitsBeforeAssignment(action, CombatJobActionPolicy.GcdRemaining(model), false))) continue;
            if (action.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(actor) &&
                (actor.NeedsCastTravel || actor.IsForcedMoving || actor is SimPlayer { IsMoving: true } ||
                 !actor.CastFitsBeforeDeparture(game.World.Events.Elapsed, action.CastSeconds) ||
                 encounter.NextImmediateMoveIn(actor) < action.CastSeconds)) continue;
            Vector3? ground = null;
            var recipient = request.Recipient ?? actor;
            if (id == 7432 && recipient.HasStatusFromAnySource(CombatDsrHealerSupportRules.BenisonStatus)) continue;
            if (request.Ground is { } local)
            {
                if (recipient != actor) continue;
                var point = game.World.Coordinates.ToGlobal(local);
                if (row.CastType != 7 || CombatJobCatalog.Find(native.ClassJob) is not { } job ||
                    CombatGroundEffectRules.Embedded.Placement(job.Key, id, model.BaseNumericProfile.Level) is not { } placement ||
                    placement.PlacementKey != action.Key ||
                    !CombatPlannedNativeInput.GroundInRange(native.Position, point, placement.PlacementRange)) continue;
                ground = point;
            }
            else if (recipient == actor ? !row.CanTargetSelf :
                !recipient.IsAlive() || !game.World.Party.ActiveMembers().Contains(recipient) ||
                !PartyRecovery.Reaches(actor, recipient, row)) continue;
            yield return (action, ground, recipient);
        }
    }

    private bool TryPrepareEncounterSupport(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        foreach (var (action, ground, recipient) in EncounterSupportActions(source, model, id => NpcModelActionMetadata(source, id)))
        {
            if (!BuildModelPlan(source, recipient, model, action, true, out var plan, groundPosition: ground)) continue;
            var context = game.World.DamageContext;
            var encounter = LocalEncounter90;
            modelPlans[plan!] = modelPlans[plan!] with
            {
                ConfirmAtRelease = action.ActionId is 3587 or 16543 or 16545 or 16546,
                Valid = () => ReferenceEquals(LocalEncounter90, encounter) && game.World.DamageContext == context &&
                    source.IsAlive() && game.World.Party.IsBotDriven(source) && recipient.IsAlive() &&
                    (source == recipient || game.World.Party.ActiveMembers().Contains(recipient))
            };
            support = ModelSupport(plan!);
            return true;
        }
        return source.ClassJob is 24 or 28 or 33 or 40 && game.World.Numbers?.ConfirmsIncomingDamage == true &&
            game.World.Party.ActiveMembers().Any(m => m.Health > 0 && m.Health < m.MaxHealth) &&
            TryPreparePartyRecovery(source, model, null, out support);
    }

    private (bool Accepted, ushort Before, ushort After)? SubmitPlayerEncounterSupport(
        SimPlayer player, CombatJobModelBridge model)
    {
        if (!PlayerAiEnabled || !ReferenceEquals(game.Player, player)) return null;
        foreach (var (action, ground, recipient) in EncounterSupportActions(player, model, ModelActionMetadata))
        {
            var id = action.ActionId;
            if (!playerSourceActions.TryGetValue(id, out var key) || key != action.Key) continue;
            if (ground is not { } point)
            {
                if (SubmitPlayerPartyAbility(id, player, recipient) is { } submitted) return submitted;
                continue;
            }
            if (ModelAiInput) return SubmitModelAiAction(id, player, action.CastSeconds, point);
            if (Plugin.ObjectTable.LocalPlayer is not { } actor || actor.EntityId != player.EntityId ||
                actor.GameObjectId != player.GameObjectId.Id || Natives.Data.Action(id) is not { TargetArea: true }) continue;
            return SubmitPlayerFieldInput(id, point);
        }
        return SubmitPlayerRecovery(player, model, beforeRaise: false);
    }

    private (bool Accepted, ushort Before, ushort After)? SubmitPlayerRecovery(
        SimPlayer player, CombatJobModelBridge model, bool beforeRaise)
    {
        if (!PlayerAiEnabled || !ReferenceEquals(game.Player, player)) return null;
        var encounter = LocalEncounter90;
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        if (playerModelJob is not (24 or 28 or 33 or 40) ||
            encounter == null && (!PlayerPlanReady || fight is not { SourceOwnsActions: true, OpeningPrecast: false, P2Preparing: false }) ||
            transport == null || !game.World.Party.IsBotDriven(player) ||
            game.World.Numbers?.ConfirmsIncomingDamage != true && !(RoomCombatPeer && PeerCombatModelOwned()) ||
            !model.SourceCanAct || model.AwaitingInputResponse) return null;
        var world = game.World;
        var rescue = fight?.ActiveRescue?.ForecastRescue();
        if (rescue is { } forecast)
            foreach (var heal in RescueActions(player, model, forecast, ModelActionMetadata))
                if (playerSourceActions.TryGetValue(heal.ActionId, out var key) && key == heal.Key &&
                    SubmitPlayerPartyAbility(heal.ActionId, player, forecast.Ally) is { } applied) return applied;
        var patients = encounter != null ? PartyRecovery.Forecast(world, transport, encounter.ForecastRaidwide, encounter) :
            PartyRecovery.Forecast(world, transport, Scenarios.Dragonsong.DragonsongFight.ForecastRaidwide);
        var reason = RecoveryReason.IncomingHit;
        if (patients.Length == 0)
        {
            reason = RecoveryReason.Injury;
            var finish = fight?.TwinBurnHealingCanWait(world) == true || fight?.ActiveRescue?.ObservesFinalPierce == true;
            var threshold = PartyRecovery.Threshold(PartyRecovery.Priority, finish || fight?.Phase == "P1" ? .30m : .70m);
            var wounded = world.Party.ActiveMembers()
                .Where(p => p.Health > 0 && (beforeRaise ? PartyRecovery.Critical(p) :
                        p.Health + (long)p.ConfirmedShieldHp < threshold * p.MaxHealth) &&
                    encounter?.RecoveryCanWait(p) != true && !CanSpendBloodLilyBeforeRoutineHeal(player, model, p, encounter?.PreferredTarget(player)) &&
                    (encounter != null ? !RoutineHealCovered(player, p, encounter) :
                        p.Health + (long)p.ConfirmedShieldHp <= .45m * p.MaxHealth || !HasPendingHeal(player, p)));
            if (!beforeRaise && !finish && rescue is { UnderFire: true, Ally: var ally } &&
                ally.Health < .90m * ally.MaxHealth && !HasPendingHeal(player, ally)) wounded = wounded.Append(ally);
            patients = wounded
                .OrderBy(p => encounter != null && PartyRecovery.Critical(p) && HasDirectHealPlanned(player, p)
                    ? .30m : (p.Health + (decimal)p.ConfirmedShieldHp) / p.MaxHealth)
                .Select(p => new PartyRecovery.Risk(p, float.PositiveInfinity, 0)).ToArray();
        }
        foreach (var (action, patient) in RecoveryActions(player, model, patients, reason, rescue?.ReserveBenediction == true, ModelActionMetadata))
            if (playerSourceActions.TryGetValue(action.ActionId, out var key) && key == action.Key &&
                SubmitPlayerPartyAbility(action.ActionId, player, patient) is { } recovery) return recovery;
        if (patients.Length > 0 && RecoveryThinAir(player, model, patients[0].Target, ModelActionMetadata) is { } free &&
            playerSourceActions.TryGetValue(free.ActionId, out var freeKey) && freeKey == free.Key)
            return SubmitPlayerPartyAbility(free.ActionId, player, player);
        return null;
    }
}
