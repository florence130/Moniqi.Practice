#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Control;
public sealed partial class ClientCombatRuntime
{
    // Offline DSR trace evidence: this records only source-owned model actions that reached
    // CompleteInput. It is intentionally separate from native/player telemetry and is not a
    // retail percentile claim.
    public sealed record RotationTraceEvent(float At, string Phase, uint Actor, uint Job, string Key,
        uint ActionId, string Kind, bool Gcd, bool Healing);
    private readonly List<RotationTraceEvent> rotationTrace = [];
    public IReadOnlyList<RotationTraceEvent> RotationTrace => rotationTrace;

    public bool OwnsRequiredActions=>true;
    private EmbeddedJobEngine? liveJobEngine;
    private CombatJobNativeData? liveJobData;
    private CombatJobNativeData? level100JobData;
    private CombatJobNativeData PlayerActionData
    {
        get
        {
            var data = liveJobData ??= CombatJobNativeData.LoadEmbedded();
            return transport?.UsesLevel100Rules == true
                ? level100JobData ??= transport.JobSync.Rules(data) : data;
        }
    }
    private readonly Dictionary<SimPartyNpc,CombatJobModelBridge> liveJobModels=[];
    private sealed record ModelPlan(SimPartyNpc Source,SimCharacter Target,CombatJobModelBridge Model,CombatJobModelAction Action,string Sequence,bool Healing,IReadOnlyList<CombatActorToken> Targets,IReadOnlyList<CombatActorToken> Friends,bool ConfirmAtRelease=false,Vector3? GroundPosition=null,Func<bool>? Valid=null,Action<bool>? OnResolved=null,Action? ConfirmGroupHeal=null,CombatJobActionMetadata? HostileInput=null,ManualCombatInput? Manual=null);
    private readonly Dictionary<DsrNpcCastPlan,ModelPlan> modelPlans=new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SimPartyNpc> activeModelPlans=[];
    private double previousModelTime;
    private object JobModelSnapshot=>new {Revision=CombatJobModelBridge.Revision,Actors=liveJobModels.Select(pair=>new{pair.Key.EntityId,pair.Key.ClassJob,WeaponContext=CaptureNpcWeaponContext(pair.Key),pair.Value.AppliedEvents,pair.Value.DeferredAutoAttacks,pair.Value.CancelledTargets,pair.Value.LateCancellationConfirmations,pair.Value.AppliedBarriers,pair.Value.RejectedBarriers,pair.Value.BarrierReason,pair.Value.LayeredBarrierReason,pair.Value.ConfirmedShieldBreaks,pair.Value.ShieldResourceCallbacks,pair.Value.ShieldFeedbackReason,pair.Value.Faulted,pair.Value.Failure,pair.Value.DeniedDamageTargets,pair.Value.UnresolvedDamageTargets,pair.Value.DamageAdmissionReason,pair.Value.FriendlyLinks,pair.Value.FriendlyLinkReason,pair.Value.HealingPayloadReason,pair.Value.DispelReason,pair.Value.AppliedDispels,pair.Value.VitalReason,pair.Value.AppliedVitalTransitions,pair.Value.DeathProtectionReason,pair.Value.AppliedDeathRecoveries,pair.Value.ResurrectionReason,pair.Value.AppliedResurrections,pair.Value.SourceDeathStateReason,pair.Value.CompositeHealingReason,pair.Value.AppliedHitRecoveries,pair.Value.HitRecoveryReason,pair.Value.AppliedDependentRecoveries,pair.Value.DependentRecoveryReason,pair.Value.LinkedRecoveryReason,pair.Value.AppliedLinkedRecoveries,pair.Value.AuraHealingReason,pair.Value.ActiveAuras,pair.Value.WeaponHitRecoveryReason,pair.Value.AppliedWeaponHitRecoveries,pair.Value.Summons,pair.Value.SummonReason,pair.Value.PetCommandReason,pair.Value.PendingSummonEvents,pair.Value.TankStatusProfile,pair.Value.DsrHealerSupportProfile,pair.Value.DsrHealerSupportReason,pair.Value.DsrTemperanceSnapshot,State=pair.Value.Snapshot}).ToArray(),Player=playerModel==null?null:new{playerModelJob,InputClock=playerModelClock,Inputs=playerSourceInputs.TakeLast(32).Select(pair=>new{SourceSequence=pair.Key,pair.Value.Action,pair.Value.Target,pair.Value.Sequence,RecipientEntityId=pair.Value.Recipient.EntityId}).ToArray(),playerModel.Faulted,playerModel.Failure,playerModel.DeniedDamageTargets,playerModel.UnresolvedDamageTargets,playerModel.DamageAdmissionReason,playerModel.FriendlyLinks,playerModel.FriendlyLinkReason,playerModel.HealingPayloadReason,playerModel.DispelReason,playerModel.AppliedDispels,playerModel.VitalReason,playerModel.AppliedVitalTransitions,playerModel.DeathProtectionReason,playerModel.AppliedDeathRecoveries,playerModel.ResurrectionReason,playerModel.AppliedResurrections,playerModel.SourceDeathStateReason,playerModel.CompositeHealingReason,playerModel.AppliedHitRecoveries,playerModel.HitRecoveryReason,playerModel.AppliedDependentRecoveries,playerModel.DependentRecoveryReason,playerModel.LinkedRecoveryReason,playerModel.AppliedLinkedRecoveries,playerModel.AuraHealingReason,playerModel.ActiveAuras,playerModel.WeaponHitRecoveryReason,playerModel.AppliedWeaponHitRecoveries,playerModel.Summons,playerModel.SummonReason,playerModel.PetCommandReason,playerModel.PendingSummonEvents,playerModel.TankStatusProfile,playerModel.DsrHealerSupportProfile,playerModel.DsrHealerSupportReason,playerModel.DsrTemperanceSnapshot,playerModel.AppliedBarriers,playerModel.RejectedBarriers,playerModel.BarrierReason,playerModel.LayeredBarrierReason,playerModel.ConfirmedShieldBreaks,playerModel.ShieldResourceCallbacks,playerModel.ShieldFeedbackReason,InputFailure=playerModelFailure,InputFailureContext=playerInputFailureContext,GaugeFailure=playerGaugeFailure,RecastFailure=playerRecastFailure,RecastStatus=playerRecastStatus,State=playerModel.Snapshot,Confirmations=playerSourceConfirmations.ToArray()},P1Preparation=P1PreparationSnapshot,FixedDragoon=FixedDragoonPlanSnapshot,P1Support=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.P1SupportSnapshot,PlayerP1Support=PlayerP1SupportSnapshot,P6Support=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.P6SupportSnapshot,P6Clock=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.LogClockSnapshot,PlayerPlannedSupport=PlayerPlannedSupportSnapshot,PartyEffects=new{Failure=partyBuffFailure,Reason=transport?.PartyEffectReason,RetainedWindows=partyBuffs?.RetainedWindows,Revision=partyBuffs?.Revision},PartyResources=new{Failure=partyResourceFailure,Observed=partyResourceObserved,RetainedWindows=partyResources.RetainedWindows,Pending=partyResources.Pending},PendingSummonRetirements=transport?.PendingSummonRetirements,ShieldFeedback=ShieldFeedbackSnapshot,Scope="21 source job sessions and shared native execution; complete mechanism coverage is recorded separately."};
    internal bool UsesNumericalDsrSupport90(int level,bool numerical)
        => numerical && level == 90 && (LocalEncounter90 != null || SelectedTrainingRun || RoomCombatPeer ||
            DragonsongFight && game.Opening != null || AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) != null);
    internal bool UsesSynchronizedEncounter(int level, bool numerical)
        => numerical && level is 80 or 90 && LocalEncounter90 != null;
    internal string? DsrTankStatusProfileFor(string job,int level,bool numerical)
        =>UsesNumericalDsrSupport90(level,numerical)&&CombatDsrTankStatusRules.Supports(job,level)
            ?CombatDsrTankStatusRules.Profile90:null;
    internal string? DsrHealerSupportProfileFor(string job,int level,bool numerical)
        =>UsesNumericalDsrSupport90(level,numerical)&&CombatDsrHealerSupportRules.Supports(job,level)
            ?CombatDsrHealerSupportRules.Profile90:null;
    private readonly record struct DsrDefenseProfiles(string? Knockback, string? EnemyMitigation,
        string? PartyDefense, string? TankStatus, string? HealerSupport);

    private DsrDefenseProfiles DefenseProfilesFor(string job, int level, bool numerical)
    {
        if (level != 90 || !SelectedTrainingRun && LocalEncounter90 == null && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) == null) return default;
        return new(
            CombatRoleResistance.For(job, level) != null ? CombatRoleResistance.Profile90 : null,
            CombatEnemyAreaMitigation.Supports(job, level) ? CombatEnemyAreaMitigation.Profile90 : null,
            CombatEncounterPartyDefense.ProfileFor(CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId, level),
            DsrTankStatusProfileFor(job, level, numerical),
            DsrHealerSupportProfileFor(job, level, numerical));
    }

    private CombatJobActionMetadata? ModelActionMetadata(uint actionId)
    {
        var observed = PlayerActionData.Action(actionId);
        if ((SelectedTrainingRun || LocalEncounter90 != null || PlayerDragonsong && game.Opening != null) &&
            observed != null && game.Player?.Proxy is { } actor)
            return PlayerTargeting.WithWeaponRange(observed, actor.ClassJob, transport?.JobSync ?? CombatJobSync.Standalone);
        if (observed == null) return null;
        if (Plugin.DataManager?.GetExcelSheet<Lumina.Excel.Sheets.Action>() is not { } actionSheet || !actionSheet.TryGetRow(actionId, out var row))
        {
            if (!RoomCombatPeer) return null;
            var fallbackRange = observed.Range < 0 ? CombatAutoAttackProfiles.Find(playerModelJob)?.Range ?? 3f : observed.Range;
            var fallbackType = observed.AttackType != 0 ? observed.AttackType :
                (byte)(CombatJobCatalog.Find(playerModelJob)?.Role is "healer" or "caster" ? 5 : 1);
            return observed with { Range = fallbackRange, AttackType = fallbackType };
        }
        var range = Range(actionId, row.Range);
        if (range == null && row.Range == -1 && playerModel?.Snapshot.GetProperty("level").GetInt32() == 90 &&
            (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true } || RoomCombatPeer))
            range = CombatAutoAttackProfiles.Find(playerModelJob)?.Range;
        return range is { } distance ? observed with { Range = distance, AttackType = DeliveryAttackType(row.AttackType.RowId, false) } : null;
    }

    internal static IReadOnlyList<CombatActorToken> ManualDamageTargets(SimWorld world, OwnedWorldCombatTransport transport,
        CombatJobModelBridge model, SimCharacter caster, SimCharacter requested, CombatJobActionMetadata row, PlayerTargeting.Area area)
    {
        return ManualCombatInput.AreaTargets(transport, model, caster, requested, row, area, ManualEnemies(world, caster, area.Active));
    }

    private IReadOnlyList<CombatActorToken> ModelParty()
    {
        var members=new List<CombatActorToken>();foreach(var member in game.World.Party.AllMembers())if(!member.Dead&&transport!.TryBind(member,out var token))members.Add(token!);return members;
    }
    private CombatJobModelBridge? Model(SimPartyNpc source,NpcCombatPreset preset, bool prepareNpc = false)
    {
        if (RoomCombatHost && Plugin.Multiplayer?.RemoteCombatSeat(source) == true) return null;
        var identity=CombatJobCatalog.Find(source.ClassJob);if(identity==null||source.Proxy==null||!transport!.TryBind(source,out var token))return null;
        if(liveJobModels.TryGetValue(source,out var retained))return prepareNpc ? null : retained;
        if (LocalEncounter90 != null && (EquipmentFor(source.ClassJob) is not { } selectedGear ||
            !prepareNpc && source.MaxHealth != selectedGear.Practice.MaxHealth)) return null;
        if(CurrentNpcPartyPreset(preset) is not { } composed)return null;
        preset=composed;
        liveJobEngine ??= Plugin.PracticeEngines?.Take() ?? new();
        liveJobData ??= CombatJobNativeData.LoadEmbedded();
        var modelEngine = liveJobEngine;
        var id = "npc-" + token!.InstanceId.ToString("N");
        var actor = "npc:" + source.Role;
        var dispatch = Plugin.Multiplayer?.SeatDispatch(modelEngine, source, id) ?? modelEngine.Dispatch;
        CombatJobModelBridge model;
        if (UsesNumericalDsrSupport90(preset.Profile.Level, directHitsEnabled) ||
            UsesSynchronizedEncounter(preset.Profile.Level, directHitsEnabled))
        {
            var targetProfile = EncounterTargetProfileFor(preset.Profile.Level, directHitsEnabled);
            if (!prepareNpc && transport.TakePreparedNpc(source, token, targetProfile) is { } prepared)
                model = prepared;
            else
            {
                var synced = EquipmentFor(source.ClassJob) is { } gear
                    ? gear.Sync.IsLevel80()
                        ? CombatSyncedJob.Equipped80(gear, preset.Action.Formula, player: false)
                        : CombatSyncedJob.Equipped90(gear, preset.Action.Formula, player: false)
                    : LocalEncounter90?.Sync.IsLevel80() == true
                        ? CombatSyncedJob.Preset80(identity, CurrentPartyJobs(), player: Plugin.Multiplayer?.IsPlayerRoomSeat(source) == true)
                        : CombatSyncedJob.Preset90(preset, CurrentPartyJobs(), player: Plugin.Multiplayer?.IsPlayerRoomSeat(source) == true);
                model = synced.Create(dispatch, transport, action => NpcModelActionMetadata(source, action), Retain, id, token,
                    liveJobData, false, channel => CombatStream(actor, channel), () => modelEngine.SessionRevision(id),
                    targetProfile, targetProfile == null ? null : game.World.Events.Elapsed, prepareNpc: prepareNpc);
                if (prepareNpc) return model;
            }
        }
        else
        {
            if (prepareNpc) return null;
            var defense = DefenseProfilesFor(identity.Key, preset.Profile.Level, false);
            var hits = StandaloneHits(preset.Profile, new(preset.CriticalHit, preset.DirectHit, preset.Profile.Determination,
                preset.SkillSpeed, preset.SpellSpeed), actor);
            model = new(dispatch, transport, action => NpcModelActionMetadata(source, action), Retain, id, identity.Key, token,
                preset.Profile, preset.Action.Formula, new { skillSpeed = preset.SkillSpeed, spellSpeed = preset.SpellSpeed,
                    determination = preset.Profile.Determination, criticalHit = preset.CriticalHit, directHit = preset.DirectHit },
                liveJobData, autoAttack: CombatAutoAttackProfiles.Find(source.ClassJob), hitSettlement: hits,
                enemyAreaMitigationProfile: defense.EnemyMitigation, roleResistanceProfile: defense.Knockback,
                sourceRevision: () => modelEngine.SessionRevision(id), encounterPartyDefenseProfile: defense.PartyDefense,
                dsrLeyLinesProfile: DsrLeyLinesProfileFor(identity.Key, preset.Profile.Level, directHitsEnabled));
        }
        Plugin.Multiplayer?.BindSeatChoices(source, model);
        liveJobModels.Add(source,model);
        try
        {
            if(model.EncounterTargetProfile!=null)incomingModelWorldTimes[model]=game.World.Events.Elapsed;
            model.SetFriendlyParty(ModelParty());SubscribePartyResourceModel(model);return model;
        }
        catch
        {
            incomingModelWorldTimes.Remove(model);
            liveJobModels.Remove(source);
            model.Dispose();
            throw;
        }
    }
    internal bool BuildModelPlan(SimPartyNpc source,SimCharacter target,CombatJobModelBridge model,CombatJobModelAction action,bool healing,out DsrNpcCastPlan? plan,Vector3? groundPosition=null,bool reservedP1Support=false,bool observedGroupRecovery=false,bool rescueDeficit=false)
    {
        plan = null;
        if (activeModelPlans.Contains(source)) return false;
        if (healing && source.ClassJob == 28 && (LocalEncounter90 != null || DragonsongFight) &&
            !model.HasReadyCommandPet(action)) return false;
        if (!rescueDeficit && healing && NpcHealingPolicy.BasicCure(action.ActionId) && (DragonsongFight || LocalEncounter90 != null) &&
            !NpcHealingPolicy.NeedsCure(target.Health, target.MaxHealth, modelPlans.Values.Any(other =>
                other.Target == target && other.Source != source && activeModelPlans.Contains(other.Source) &&
                other.Source.IsAlive() && NpcHealingPolicy.BasicCure(other.Action.ActionId)))) return false;
        var metadata = source.ClassJob == 35 && action.ActionId is >= 45960 and <= 45962
            ? model.NativeMetadata(action.ActionId) : NpcModelActionMetadata(source, action.ActionId);
        if (metadata == null) return false;
        if (action.ActionId is 189 or 190 && source.ClassJob == 28 && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            CanDeferP6OpeningTankHeal(target, model, action.ActionId)) return false;
        if (action.ActionId == 3552 && !reservedP1Support && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true }) return false;
        if (action.ActionId is 16534 or 16531 && source.ClassJob == 24 && model.Resource("LILLIES") == 1 &&
            model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } wroth &&
            wroth.LogTime(game.World) is { } now && now >= Scenarios.Dragonsong.P6Dragons.DragonsongP6State.AkhMornAt[0] - 20f &&
            now < Scenarios.Dragonsong.P6Dragons.DragonsongP6State.AkhMornAt[0] &&
            (action.ActionId == 16531 ? target.Health > .45m * target.MaxHealth :
                game.World.Party.ActiveMembers().All(m => m.Health > .35m * m.MaxHealth) &&
                game.World.Party.ActiveMembers().Count(m => m.Health <= .65m * m.MaxHealth) < 2)) return false;
        Action? confirmGroupHeal = null;
        if (action.ActionId is 124 or 133 or 186 or 16534 && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { } fight && fight.UsesGroupHealSlots(source.ClassJob, action.ActionId))
        {
            var slot = fight is { Phase: "P2", SourceOwnsP1Support: true } && action.ActionId is 133 or 186 &&
                fight.LogTime(game.World) is >= 27f and < 64f
                ? fight.StrengthGroupHealSlot(game.World, source, source.ClassJob, action.ActionId, action.CastSeconds, metadata.EffectRange)
                : fight.NextGroupHealSlot(game.World, source, action.ActionId, action.CastSeconds, metadata.EffectRange);
            if (slot is { } at)
            {
                if (!observedGroupRecovery && fight.SourceOwnsP1Support &&
                    (!PartyRecovery.Fits(action, source, game.World.Events.Elapsed, float.PositiveInfinity) ||
                     !UsefulPlannedGroupSpell(source, action, metadata))) return false;
                if (fight.SourceOwnsP1Support && fight.Phase == "P2" && action.ActionId == 186 && at == 150.482f &&
                    !fight.UltimateEndSupportPlanned) return false;
                var castPhase = fight.Phase;
                confirmGroupHeal = () => fight.ConfirmGroupHealSlot(source, castPhase, action.ActionId, at);
            }
            else if (!observedGroupRecovery && action.ActionId != 16534) return false;
        }
        if(model.IsSelectedLeyLines(action,metadata))
        {
            if (source.Proxy is not { Exists: true } leyOwner) return false;
            target=source;healing=true;groundPosition??=leyOwner.Position;
        }
        var starInput = PlayerTargeting.IsStarInput(action);
        var dualRadius = PlayerTargeting.DualEffectHealRadius(action, metadata);
        if ((starInput || dualRadius > 0) && !UsesNumericalDsrSupport90(model.Snapshot.GetProperty("level").GetInt32(), directHitsEnabled))
        {
            starInput = false;
            dualRadius = 0;
        }
        if (starInput)
        {
            if (!PlayerTargeting.TryResolveStarGround(source, action, ref groundPosition)) return false;
            target = source;
            healing = true;
        }
        if (dualRadius > 0 && metadata.IsSelfCenteredCircle) target = source;
        var geometry=SelectModelCastGeometry(source,target,action,metadata,healing);target=geometry.Target;
        if (target != source && LocalEncounter90?.HoldsFacing(source,
            (float)action.CastSeconds + Core.EnemyActions.CastSpec.ActionEffectOffset) == true) return false;
        if(!transport!.TryBind(target,out var to)||!transport.TryBind(source,out var from))return false;
        var party=ModelParty();if(party.Count==0)return false;model.SetFriendlyParty(party);
        var offensive=action.DamagePotency>0||action.OverTime.EnumerateArray().Any(e=>!e.GetProperty("healing").GetBoolean())||
            metadata.CanTargetHostile&&!metadata.CanTargetSelf&&!metadata.CanTargetParty&&!metadata.CanTargetAlly;
        var friendly=action.AoeHeal?party:healing?new[]{to!}:new[]{from!};var selected=geometry.SelfCentered?new[]{from!}:healing?friendly:offensive?new[]{to!}:new[]{from!};
        CombatJobActionMetadata? hostileInput = null;
        if (starInput)
        {
            selected = [from!];
            friendly = party;
        }
        else if (dualRadius > 0)
        {
            friendly = PlayerTargeting.DualEffectFriends(transport, party, from!, dualRadius);
            if (friendly.Count == 0) return false;
            selected = ManualAreaTokens(game.World, transport, model, source, target, metadata, PlayerTargeting.EffectArea(metadata));
            healing = selected.Count == 0;
            if (healing)
            {
                if (!metadata.IsSelfCenteredCircle) return false;
                selected = [from!];
            }
        }
        else if (!healing && offensive && LocalEncounter90 != null)
        {
            selected = ManualAreaTokens(game.World, transport, model, source, target, metadata, PlayerTargeting.EffectArea(metadata));
            if (selected.Count == 0) return false;
        }
        else if(!healing && offensive && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
            { SourceOwnsActions: true, SourceOwnsP1Support: true } areaFight &&
            (areaFight.Phase == "P1" || DsrSelfCenteredCircle(areaFight, metadata) && model.Snapshot.GetProperty("level").GetInt32() == 90 || areaFight.MeteorStrategy != null && model.Snapshot.GetProperty("level").GetInt32() == 90 ||
             areaFight.Phase == "P6" && P6AreaShape(metadata) && UsesP6Area(areaFight, model.Snapshot.GetProperty("level").GetInt32())))
        {
            if (areaFight.Phase == "P1" && model.Snapshot.GetProperty("level").GetInt32() == 90 &&
                target is SimEnemy && metadata is { CanTargetHostile: true, CanTargetSelf: false, CastType: 1 or 2 }) hostileInput = metadata;
            selected=EncounterAreaTokens(source,target,metadata, liveHostileCircle: hostileInput != null);
            if(selected.Count==0)return false;
        }
        var range=offensive?metadata.EffectiveRange:metadata.Range;
        plan=new(action.CastSeconds,action.Kind=="ability"?.65f:action.RecastSeconds,action.ManaCost,range,action.ActionId,SourceOwnedMana:true,SourceOwnedCadence:true,
            SourceOwnedAbility:action.Kind=="ability"&&action.CastSeconds==0&&action.CooldownKey!="cd_GCD"&&action.SecondaryCooldownKey!="cd_GCD",
            SourceOwnedP1DragoonPlan:IsFixedDragoonPlanAction(model,action),
            SourceOwnedDsrTiming90:model.Snapshot.GetProperty("level").GetInt32()==90 &&
                AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is {SourceOwnsActions:true} timingFight &&
                CombatJobModelBridge.SelectedDsrPhase(timingFight.Phase))
        {
            PreparedTarget = target,
            SourceOwnedInstantWeaponskill = action.Kind == "weaponskill" && action.CastSeconds == 0 &&
                (action.CooldownKey == "cd_GCD" || action.SecondaryCooldownKey == "cd_GCD"),
            EncounterSync = LocalEncounter90?.Sync ?? CombatJobSync.Standalone
        };
        if(modelPlans.Count>=128)foreach(var old in modelPlans.Keys.Where(p=>!activeModelPlans.Contains(modelPlans[p].Source)).ToArray())modelPlans.Remove(old);
        modelPlans.Add(plan,new(source,target,model,action,Guid.NewGuid().ToString("N"),healing||!offensive,selected,friendly,
            ConfirmAtRelease:action.Key=="CLOSED_POSITION",GroundPosition:groundPosition,ConfirmGroupHeal:confirmGroupHeal,HostileInput:hostileInput));return BindFixedDragoonNpcPlan(source,model,action,plan);
    }
    private DsrNpcSupportPlan ModelSupport(DsrNpcCastPlan plan)=>new(modelPlans[plan].Target,plan);
    private double ModelWorldTime(CombatJobModelBridge model)=>incomingModelWorldTimes.TryGetValue(model,out var at)?at:previousModelTime;
    // Predicted from the last advance: the shared advance runs every 0.1s or more (about 9/s in the game).
    public double? GcdRemaining(SimPartyNpc source)
        =>liveJobModels.TryGetValue(source,out var model)&&!model.Faulted
            ?Math.Max(0,CombatDragonsongP1Offense.GcdRemaining(model)-(game.World.Events.Elapsed-ModelWorldTime(model))):null;
    public bool CanQueryOrdinaryActions(SimPartyNpc source)
    {
        if (!liveJobModels.TryGetValue(source, out var model) || model.Faulted || IsP1Preparing ||
            model.Snapshot.GetProperty("level").GetInt32() != 90 ||
            CombatDragonsong90ActionPolicy.SourceCanAct(model)) return true;
        return CombatJobActionPolicy.InputRecoveryDue(model, game.World.Events.Elapsed - ModelWorldTime(model));
    }
    public double? NextAbilityReady(SimPartyNpc source)
    {
        if(!liveJobModels.TryGetValue(source,out var model)||model.Faulted)return null;
        var lag=game.World.Events.Elapsed-ModelWorldTime(model);
        var cooldowns=model.Snapshot.GetProperty("cooldowns").EnumerateArray()
            .ToDictionary(c=>c.GetProperty("key").GetString()!,c=>c);
        // Sprint is an original shared ability of every selected level 90 job. While it has a
        // charge the catalogue cannot establish a positive lower bound for all ability cooldowns.
        if (model.Snapshot.GetProperty("level").GetInt32() == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true, SourceOwnsP1Support: true })
        {
            bool Charged(string key) => cooldowns.TryGetValue(key, out var cd) && cd.GetProperty("stacks").GetInt32() > 0;
            if (Charged("cd_SPRINT") || (CombatJobCatalog.Find(source.ClassJob)?.Role switch
            {
                "melee" or "ranged" => Charged("cd_SECOND_WIND"),
                "caster" => Charged("cd_ADDLE"),
                "tank" => Charged("cd_REPRISAL"),
                _ => false,
            })) return null;
        }
        double? next=null;
        foreach(var action in model.Actions())
        {
            if(action.Kind!="ability")continue;
            if(action.Ready){next=0;break;}
            // Not ready without a cooldown running (animation lock, pending application, a resource or status
            // condition): its readiness is unknown, so the caller must keep polling.
            if(action.CooldownKey==null||!cooldowns.TryGetValue(action.CooldownKey,out var cd)||cd.GetProperty("stacks").GetInt32()>0)
            {next=null;break;}
            var left=Math.Max(0,cd.GetProperty("nextStack").GetDouble()-lag);
            if(next==null||left<next)next=left;
        }
        return next;
    }
    // Idle-report diagnostic: non-zero resources and the ready actions (BLM stalled 47 s in P4, game run 2026-11-14 18:57).
    public string? DescribeModel(SimPartyNpc source)
    {
        if(!liveJobModels.TryGetValue(source,out var model)||model.Faulted)return null;
        var resources=model.Snapshot.GetProperty("resources").EnumerateArray()
            .Where(r=>r.GetProperty("value").GetDecimal()!=0).Select(r=>$"{r.GetProperty("key").GetString()}={r.GetProperty("value").GetDecimal():0.#}");
        var ready=model.Actions().Where(a=>a.Ready&&a.ComboReady).Select(a=>a.Key);
        return $"gcd={CombatDragonsongP1Offense.GcdRemaining(model):F2} [{string.Join(" ",resources)}] ready=[{string.Join(" ",ready)}]";
    }
    public bool RequiresMeleeTarget(SimPartyNpc source)
        => liveJobModels.TryGetValue(source, out var model) && !model.Faulted && CombatJobActionPolicy.RequiresMeleeTarget(model);
    // A seat can change control without changing models. The peer supplies only the selected
    // entity. The existing model checks weapon delay, range, target lifetime and damage.
    private void AdvanceNpcClock(SimPartyNpc actor, CombatJobModelBridge model, double elapsed)
    {
        if (Plugin.Multiplayer is not { } room || !room.IsManualRoomSeat(actor))
        {
            if (LocalEncounter90 is { Sync: CombatJobSync.Level80Item475V1 or CombatJobSync.Level90Item635V1 } encounter &&
                model.AutoApplicationProfile != null && actor.ManualActionUntil <= game.World.Events.Elapsed &&
                !assistedCasts.ContainsKey(actor))
            {
                var selected = actor.AiEnabled && actor.IsAlive() && !actor.ResurrectionActionLocked &&
                    !IsP1Preparing && !encounter.CombatComplete ? encounter.PreferredTarget(actor) : null;
                var available = selected != null && CombatAttackTarget.Available(selected) && transport != null &&
                    transport.TryBind(selected, out var bound) ? bound : null;
                model.SetAutoTarget(available);
                model.Advance(elapsed, available != null, delegatedAutoInput: true);
                return;
            }
            model.Advance(elapsed, !actor.ResurrectionActionLocked && !game.World.Party.AutoStop.Holding(game.World) &&
                !AnoMech.Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World));
            return;
        }
        uint id = room.ManualRoomAutoTarget(actor);
        var enemy = id == 0 || assistedCasts.ContainsKey(actor) ? null : game.World.Children.OfType<SimEnemy>()
            .FirstOrDefault(e => e.EntityId == id && e.IsActive && e.Targetable && !e.Dead && e.SpawnConfig.IsHostile);
        var target = enemy != null && transport != null && transport.TryBind(enemy, out var token) ? token : null;
        model.SetAutoTarget(target);
        model.Advance(elapsed, target != null, remotePlayerAutoInput: true,
            partyEngaged: actor.IsAlive() && DragonsongPartyEngaged);
    }

    // The bots saw their GCD come back only at the next shared advance, then waited for the next 0.1s poll: every GCD
    // started 0.1-0.25s late (BLM Fire IV every 2.58s on a 2.38s GCD, game run 2026-11-14 17:21). A bot about to decide
    // whose GCD has come back since its model's last advance is caught up to now first, as encounter feedback does.
    private void CatchUpNpcModel(SimPartyNpc actor,CombatJobModelBridge model)
    {
        if(!DragonsongFight && LocalEncounter90 == null)return;
        var now=game.World.Events.Elapsed;var at=ModelWorldTime(model);
        if(!CombatJobActionPolicy.InputRecoveryDue(model, now-at))return;
        incomingModelWorldTimes[model]=now;
        AdvanceNpcClock(actor, model, now - at);
        SynchronizeNpcModelMana(actor,model);
    }
    private bool HoldingP3JumpFacing(SimCharacter member, float castSeconds = 0) =>
        (game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun run ? run.Current : game.ActiveScenario)
            is Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario phase && phase.HoldingJumpFacing(member, castSeconds);

    internal bool TryPrepareModel(SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,out DsrNpcCastPlan? plan)
    {
        plan=null;if(source.ResurrectionActionLocked || source.ManualActionUntil > game.World.Events.Elapsed || activeModelPlans.Contains(source)||source.Proxy is not{MaxMana:10000}||HoldingP3JumpFacing(source))return false;
        var model=Model(source,preset);if(model==null||model.Faulted||!transport!.TryBind(target,out var token))return false;
        CatchUpNpcModel(source,model);if(model.Faulted)return false;
        if (LocalEncounter90?.AssignedAbility(source, target) is { } assigned &&
            TryPrepareRequiredModel(source, preset, new(assigned, target, "Encounter role action"), out plan))
            return true;
        if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { OpeningPrecast: true } opening)
            return opening.SelectOpeningSpell(game.World, source, model) is { } spell && BuildModelPlan(source, target, model, spell, false, out plan);
        var p1Weave=(UsesP1Offense(preset)||FixedDragoonPlan(source,model)!=null)&&CombatDragonsongP1Offense.UsesOriginalWeavePolicy(model.Snapshot.GetProperty("job").GetString()!);
        var action=!p1Weave&&NeedsLucidDreaming(source,preset,model)?model.Actions(7562).FirstOrDefault(a=>a.Key=="LUCID_DREAMING"&&a.Ready):null;
        var fight=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        action??=SelectNpcOffense(source,preset,model,token!,true);
        if (source.ClassJob is 23 or 28 && UsesP6Area(fight, preset.Profile.Level) ||
            source.ClassJob is 19 or 23 or 25 or 28 or 34 && LocalEncounter90 != null)
            action = P6TwoTargetAction(source, target, model, action, id => NpcModelActionMetadata(source, id),
                a => fight != null && (fight.PartyPlanHolds(game.World, source, source.ClassJob, a, model) ??
                    fight.Holds(game.World, source, a.Key, a.RecastSeconds)));
        if (LocalEncounter90 != null)
            action = EncounterAreaGcd(source, target, model, action, id => NpcModelActionMetadata(source, id),
                a => !CombatDragonsongP1Offense.CanSubmit(a, NpcModelActionMetadata(source, a.ActionId),
                    source.Position, source.HitboxRadius, target.Position, target.HitboxRadius,
                    source.NeedsCastTravel && !CombatCastMovement.CanWalkDuringCast(source)));
        if(p1Weave&&!UsesP1ReferenceHealer(source,model))action=SelectP1Utility(source,target,preset,model,action)??action;
        if (source.ClassJob is 24 or 28 &&
            SecondHealerDot(source, target, model, action, id => NpcModelActionMetadata(source, id)) is { } dot)
            (action, target) = dot;
        if (action is { DamagePotency: > 0 } && LocalEncounter90 is { } current)
            target = AimEncounterArea(current, source, target, NpcModelActionMetadata(source, action.ActionId));
        if (action == null || !BuildModelPlan(source,target,model,action,false,out plan)) return false;
        if (action.CastSeconds > 0 && !CombatCastMovement.CanWalkDuringCast(source) &&
            source.MoveDestination != null && source.CastMoveDeadline != null &&
            !source.TryPauseNavigationForCast(game.World.Events.Elapsed, action.CastSeconds))
        { modelPlans.Remove(plan!); plan = null; return false; }
        return true;
    }
    private string? requiredRefusal;
    public string? RequiredRefusal=>requiredRefusal;
    private bool RequiredRefused(string why){requiredRefusal=why;return false;}
    public bool TryPrepareRequiredAction(AnoMech.Core.SimObjects.SimWorld world,SimPartyNpc source,NpcCombatPreset preset,DsrNpcActionIntent intent,out DsrNpcCastPlan? plan)
    {
        plan=null;
        if(!ReferenceEquals(world,game.World)||!EnsureOwner())return RequiredRefused("no source owner");requiredRefusal=null;return TryPrepareRequiredModel(source,preset,intent,out plan);
    }
    private CombatJobModelAction? SelectP1Utility(SimPartyNpc source,SimEnemy target,NpcCombatPreset preset,
        CombatJobModelBridge model,CombatJobModelAction? offense)
    {
        if(!transport!.TryBind(target,out _))return null;
        var moving=!CombatCastMovement.CanWalkDuringCast(source)&&source.MoveDestination is{} destination&&Vector3.DistanceSquared(source.Position,destination)>.01f;
        bool Geometry(CombatJobModelAction a)=>CombatDragonsongP1Offense.CanSubmit(a,NpcModelActionMetadata(source,a.ActionId),
            source.Position,source.HitboxRadius,target.Position,target.HitboxRadius,moving);
        return CombatDragonsongP1Offense.SelectUtility(model,offense,id=>NpcModelActionMetadata(source,id),
            Geometry,Geometry,NeedsLucidDreaming(source,preset,model));
    }
    private bool UsesNinja90Rotation(SimPartyNpc source,NpcCombatPreset preset)
        => source.ClassJob==30&&preset.Profile.Level==90&&AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null;
    private bool NeedsLucidDreaming(SimPartyNpc source,NpcCombatPreset preset,CombatJobModelBridge model)
        =>model.Resource("MANA")<6000&&!(source.ClassJob==25&&preset.Profile.Level==90&&
            (LocalEncounter90 != null || AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null));
    private CombatJobModelAction? SelectNpcOffense(SimPartyNpc source,NpcCombatPreset preset,CombatJobModelBridge model,CombatActorToken target,bool respectLegacyHold)
    {
        var fight=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        if (liveJobModels.Count == 7) fight?.InitializeFinalRaidPlan(game.World, playerModel is { Faulted: false } ? liveJobModels.Values.Append(playerModel) : liveJobModels.Values);
        var ninja=UsesNinja90Rotation(source,preset);
        // P2-P7: the party's fixed cooldown plan decides its owned actions outright (DragonsongFight.PartyPlan).
        Func<CombatJobModelAction,bool>? held=fight==null?null:a=>a.CastSeconds > 0 && HoldingP3JumpFacing(source, (float)a.CastSeconds) ||
            a.Key == "ENERGY_DRAIN" && ReserveSecondGigaflareFlow(source, model, damage: true) ? true :
            fight.PartyPlanHolds(game.World,source,source.ClassJob,a,model) is{} planned?planned:
            (ninja||respectLegacyHold)&&(fight.Holds(game.World,source,a.ResolvedKey??a.Key,a.RecastSeconds)||fight.Holds(game.World,source,a.Key,a.RecastSeconds))||
            a.Key=="ENERGY_DRAIN"&&HoldsFinalSoilStack(source,model)||fight.HoldsP1Axis(game.World,source,model,a);
        if (source.ClassJob == 28 && LocalEncounter90 != null)
            held = action => HoldScholarFlow(source, model, action);
        var p1PositionClock = P1PositionClock(preset.Profile.Level);
        if (HoldsP1Displacement(true, p1PositionClock))
        {
            var previousHeld = held;
            held = action => HoldsP1Displacement(action.ActionId, p1PositionClock) || previousHeld?.Invoke(action) == true;
        }
        if (source.ClassJob == 24 && UsesP6HealerSupport(source, preset) && P6GcdRemaining(model) < .75)
        {
            var previousHeld = held;
            held = action => action.ActionId == 3571 || previousHeld?.Invoke(action) == true;
        }
        if (preset.Profile.Level == 90 && fight is { Phase: "P1.5", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            game.ActiveScenario is AnoMech.Scenarios.Dragonsong.DragonsongRun { PreparingThordan: true })
        {
            var previousHeld = held;
            held = a => SavesGaugeForThordan(a.Key) || previousHeld?.Invoke(a) == true;
        }
        // Seconds until the party AI starts this bot's next scripted move; a cast that would not finish before it is
        // cancelled by the move and its hit lost (BLM P7: 41 Fire IV casts, 31 hits, game run 2026-11-14 23:48).
        var departureIn=source.PlannedDepartureAt is{} departureAt?Math.Max(0f,departureAt-game.World.Events.Elapsed):float.MaxValue;
        if (LocalEncounter90 is { } planned && source.ClassJob is 24 or 25 or 28 or 34 or 35)
            departureIn = Math.Min(departureIn, planned.NextImmediateMoveIn(source));
        if(preset.Profile.Level==90 && fight!=null) departureIn=Math.Min(departureIn,fight.FinalCasterMovementIn(source));
        if (preset.Profile.Level == 90 && fight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            source.ClassJob is 25 or 28)
        {
            var clock = fight.LogTime(game.World);
            var thirdRayStart = Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.GeirskogulAimAt(2);
            var holdingThroughRay = source.ClassJob == 25 && clock >= thirdRayStart &&
                clock <= thirdRayStart + Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.GeirskogulCast &&
                (game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun diveRun ? diveRun.Current : game.ActiveScenario)
                    is Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceScenario phase && phase.HoldingThroughThirdRay(source);
            var nextMove = Scenarios.Dragonsong.DragonsongFight.NidhoggCasterMovementIn(clock, holdingThroughRay);
            // A distant change for another dive assignment must not replace a full Broil
            // with Ruin II. The final wheel, outgoing rays and first lance overlap here.
            if (source.ClassJob == 25 && nextMove <= 4f || source.ClassJob == 28 && clock is >= 53f and < 85f)
                departureIn = Math.Min(departureIn, nextMove);
        }
        var mobileCast = CombatCastMovement.CanWalkDuringCast(source);
        if (mobileCast && source.ClassJob is 24 or 28 or 33 or 40) departureIn = float.MaxValue;
        if (source.ClassJob == 35)
        {
            var rdmLeaving = departureIn < 4.4f || source.MoveDestination is { } rdmDest &&
                transport!.TryRead(target, out var bossActor, out _) && bossActor != null &&
                Vector3.Distance(game.World.Coordinates.ToGlobal(rdmDest), bossActor.Position) >
                2.92f + source.HitboxRadius + bossActor.HitboxRadius;
            if (rdmLeaving)
            {
                var previousHeld = held;
                held = a => a.ActionId == 7527 || previousHeld?.Invoke(a) == true;
            }
        }
        var moving = !mobileCast && source.MoveDestination != null;
        var slideBudget = !mobileCast && preset.Profile.Level == 90 && (LocalEncounter90 != null || fight is { SourceOwnsActions: true }) && source.CastMoveDeadline.HasValue
            ? source.CastMoveBudget(game.World.Events.Elapsed) : 0;
        if (moving && slideBudget >= 1.1f)
        {
            var previousHeld = held;
            var slide = LocalEncounter90 != null ? Plugin.Config.CastInterruptThreshold : CombatCastMovement.MaximumSlideSeconds;
            held = a => a.CastSeconds > 0 && a.CastSeconds - slide + .1f > slideBudget || previousHeld?.Invoke(a) == true;
            moving = false;
        }
        // The BossMod BLM's cast budget. Giving it a window with no budget replaced its "no cast while moving" default
        // (MaxCastTime = moving ? 0 : unlimited) by unlimited: the BLM hard-cast through scripted moves.
        if (LocalEncounter90 is { } encounter)
        {
            model.BossModWindow = EncounterWindow(encounter, source, model, target,
                mobileCast ? float.MaxValue : moving ? 0 : source.MoveDestination != null ? slideBudget : departureIn, moving);
            if (encounter.NextBurstIn.HasValue)
            {
                var previousHeld = held;
                held = action => CombatRaidBurstPlanner.ReserveForReturn(action, model) ||
                    previousHeld?.Invoke(action) == true;
            }
        }
        else if(fight != null && preset.Profile.Level == 90)
        {
            var burst = fight.BurstWindowState(game.World);
            model.BossModWindow=new(DowntimeIn:fight.OutputDowntimeIn(game.World,source),
                MaxCastTime:mobileCast?float.MaxValue:moving?0f:source.MoveDestination!=null?slideBudget:departureIn==float.MaxValue?float.MaxValue:Math.Max(0f,departureIn-.2f),
                Phase:fight.Phase,Now:game.World.Events.Elapsed,PhaseElapsed:fight.LogTime(game.World),
                RaidBuffsLeft:ActiveRaidBuffsLeft(model,target),RaidBuffsIn:burst.UntilNext,
                UntargetableDuration:source.ClassJob == 21 ? fight.ThordanUntargetableDuration(game.World) : 0);
        }
        if (preset.Profile.Level == 90 && fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            ((fight.Phase == "P5" && fight.LogTime(game.World) is >= 0 and < 92f) ||
             (fight.Phase == "P2" && fight.LogTime(game.World) is >= 0 and < 100.3f)) &&
            source.ClassJob is 24 or 28 && !moving &&
            fight.PartyPlanDowntimeIn(game.World) is > 0 and <= 6f and var untilDeparture &&
            model.Actions(source.ClassJob == 28 ? 25865u : 25859u).Any(a => a.Ready &&
                a.CastSeconds + .8f <= untilDeparture && a.CastSeconds - .5f <= departureIn && held?.Invoke(a) != true))
        {
            var previousHeld = held;
            held = a => a.Key is "BIOLYSIS" or "DIA" || previousHeld?.Invoke(a) == true;
        }
        var pierce = fight is { SourceOwnsActions: true } && source.ClassJob is 24 or 28
            ? fight.ActiveRescue?.PierceTimeRemaining(target.EntityId) : null;
        var burnRemaining = LocalEncounter90 != null ? model.BossModWindow?.DowntimeIn : pierce ??
            fight?.MeteorStrategy?.TimeToDetonation(game.World) ?? fight?.ThordanBurnRemaining(game.World) ?? fight?.NidhoggBurnRemaining(game.World) ??
            (fight is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP1Support: true } ? fight.Progression?.TwinEnrageRemaining() : null);
        var dragonBurn = pierce.HasValue || fight is { Phase: "P3" or "P6", SourceOwnsActions: true, SourceOwnsP1Support: true };
        if (preset.Profile.Level == 90 && source.ClassJob == 24 && (LocalEncounter90 != null || dragonBurn ||
            fight is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true, MeteorStrategy: not null }) &&
            burnRemaining is > 0 and <= 4f and var finishingSeconds)
        {
            var previousHeld = held;
            held = action => previousHeld?.Invoke(action) == true || action.ActionId switch
            {
                25859 or 16532 => action.CastSeconds + 1.29f >= finishingSeconds,
                16535 => .58f >= finishingSeconds,
                _ => false,
            };
            foreach (var id in WhiteMageMeteorFinishers)
                if (model.Actions(id).FirstOrDefault(a => a.Ready && a.ComboReady && !held(a) &&
                    (a.CastSeconds == 0 || !moving && a.CastSeconds - .5f <= departureIn)) is { } finisher) return finisher;
        }
        if (burnRemaining is <= 15f && preset.Profile.Level == 90 &&
            (!pierce.HasValue || !moving && departureIn >= 1.5f))
        {
            var previousHeld = held;
            held = a => ShortLivedDot(a, moving) || previousHeld?.Invoke(a) == true;
            if (source.ClassJob == 25 && LocalEncounter90 == null &&
                model.Actions(16507).FirstOrDefault(a => a.Key == "XENOGLOSSY" && a.Ready) is { } xeno && !held(xeno)) return xeno;
        }
        if ((LocalEncounter90 != null || dragonBurn || fight is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true }) && preset.Profile.Level == 90 &&
            source.ClassJob == 28 && burnRemaining is > 0 and <= 4f and var lastSeconds)
        {
            // These are the original source application delays. A completed cast can still miss detonation.
            var previousHeld = held;
            held = action => action.Key switch
            {
                "BROIL_IV" when action.CastSeconds + .8f >= lastSeconds => true,
                "RUIN_II" when .94f >= lastSeconds => true,
                "ENERGY_DRAIN" when 1.07f >= lastSeconds => true,
                _ => previousHeld?.Invoke(action) == true,
            };
            foreach (var spellId in ScholarFinishingSpells)
                if (model.Actions(spellId).FirstOrDefault(a => a.Ready && a.ComboReady && !held(a) &&
                    (a.CastSeconds == 0 || !moving && a.CastSeconds - .5f <= departureIn)) is { } finisher) return finisher;
        }
        if (TryUseEncounterMedicine(model, source.ClassJob) || TryUseDsrBurstMedicine(model, source.ClassJob)) return null;
        if (LocalEncounter90?.Sync.IsLevel80() == true)
            return SelectP1NpcOffense(source, model, target, held, p1: false);
        if(TrySelectFixedDragoonNpc(source,preset,model,target,held,out var fixedDragoon))return fixedDragoon;
        if(UsesP1Offense(preset))return SelectP1NpcOffense(source,model,target,held);
        if(UsesEncounterWeave(model) || UsesDragonsongWeave(source,preset,model))return SelectP1NpcOffense(source,model,target,held,p1:false);
        return (fight!=null || LocalEncounter90 != null)&&preset.Profile.Level==90
            ?CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90,model,target,id=>NpcModelActionMetadata(source,id),held,
                movementRequired:!mobileCast&&(moving||departureIn<2f),moving:moving)
            :CombatJobActionPolicy.Select(CombatJobCatalog.Find(source.ClassJob)!.Key,model,target,id=>NpcModelActionMetadata(source,id),held);
    }
    internal static bool SavesGaugeForThordan(string key) => key is "AFFLATUS_MISERY" or "APEX_ARROW" or
        "HISSATSU_SHINTEN" or "SHOHA";

    private bool ReserveSecondGigaflareFlow(SimPartyNpc source, CombatJobModelBridge model, bool damage = false)
    {
        if (source.ClassJob != 28 || model.Snapshot.GetProperty("level").GetInt32() != 90 ||
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { } fight ||
            fight.UntilSecondGigaflare(game.World) is not (> 0f and <= 20f and var lead)) return false;
        var flow = model.Resource("AETHERFLOW");
        // Budget Soil, Indomitability between the final two meteors and, if the
        // next Aetherflow is late, the last tower's Soil. A free Recitation
        // still permits Indomitability without spending a stack.
        var refill = Scenarios.Dragonsong.DragonsongFight.SecondsToSourceCooldown(model, "cd_AETHERFLOW");
        if (flow == 0 || refill <= Math.Max(0f, lead - 4.5f)) return false;
        var soil = Scenarios.Dragonsong.DragonsongFight.SecondsToSourceCooldown(model, "cd_SACRED_SOIL") < lead;
        var lastTower = fight.ReserveLastTowerFlow(game.World, refill);
        var group = damage || model.Resource("RECITATION") == 0;
        return flow <= (soil ? 1 : 0) + (lastTower ? 1 : 0) + (group ? 1 : 0);
    }

    private static int P7ReservedSoilStacks(AnoMech.Scenarios.Dragonsong.DragonsongFight fight, SimWorld world, CombatJobModelBridge model)
    {
        if (!fight.SoilReserved(world)) return 0;
        if (fight.LogTime(world) is not { } t) return 1;
        var afCd = AnoMech.Scenarios.Dragonsong.DragonsongFight.SecondsToSourceCooldown(model, "cd_AETHERFLOW");
        var soilCd = AnoMech.Scenarios.Dragonsong.DragonsongFight.SecondsToSourceCooldown(model, "cd_SACRED_SOIL");
        if (t < 31.5f)
        {
            if (t < 25f || soilCd < 5f)
                return afCd > Math.Max(0f, 55.5f - t) ? 2 : (afCd > Math.Max(0f, 28.0f - t) ? 1 : 0);
            return afCd > Math.Max(0f, 55.5f - t) ? 1 : 0;
        }
        if (t < 59.5f)
        {
            if (t < 54f || soilCd < 5f)
                return afCd > Math.Max(0f, 106.5f - t) ? 2 : (afCd > Math.Max(0f, 55.5f - t) ? 1 : 0);
            return afCd > Math.Max(0f, 106.5f - t) ? 1 : 0;
        }
        var lastTower = fight.ReserveLastTowerFlow(world, afCd);
        if (t < 110.5f)
        {
            if (t < 104f || soilCd < 5f)
                return afCd > Math.Max(0f, 133.5f - t) ? 2 : (afCd > Math.Max(0f, 106.5f - t) ? 1 : 0);
            return lastTower ? 2 : (afCd > Math.Max(0f, 133.5f - t) ? 1 : 0);
        }
        if (t < 140.0f)
        {
            if (t < 133.5f || soilCd < 5f)
                return lastTower ? 2 : (afCd > Math.Max(0f, 133.5f - t) ? 1 : 0);
            return lastTower ? 1 : 0;
        }
        return lastTower && (t < 184f || soilCd < 5f) ? 1 : 0;
    }

    private bool HoldsFinalSoilStack(SimPartyNpc source,CombatJobModelBridge model)
    {
        if (ReserveEncounterFlow(source, model)) return true;
        if(source.ClassJob!=28||model.Resource("AETHERFLOW")<=0)return false;
        var fight=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        // TH9 P2 spends the last stack on the swapped tank at 80.217; the next Energy Drain
        // must yield until the existing HeelSwap plan has had its original input window.
        if (model.Snapshot.GetProperty("level").GetInt32() == 90 && fight is { Phase: "P2", SourceOwnsActions: true } &&
            fight.LogTime(game.World) is >= 58.175f and < 82.7f && model.Resource("AETHERFLOW") == 1 &&
            game.World.Party.Get((game.ActiveScenario is AnoMech.Scenarios.Dragonsong.DragonsongRun run ? run.Current : game.ActiveScenario)
                is AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario opening
                ? opening.MightTank : Core.Game.Party.PartyRole.OffTank) is { } tank &&
            tank.FindStatus(1220,source.GameObjectId) == null)
            return true;
        if (fight is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            model.Snapshot.GetProperty("level").GetInt32() == 90 && fight.SoilReserved(game.World))
            return model.Resource("AETHERFLOW") <= fight.EyeReservedAetherflow(game.World, model);
        var reserved=model.Snapshot.GetProperty("level").GetInt32()==90&&fight is{Phase:"P6",SourceOwnsP6Healing:true}
            ?fight.P6ReservedAetherflow(game.World,source,model):model.Snapshot.GetProperty("level").GetInt32()==90&&fight is{Phase:"P1",SourceOwnsP1Support:true}
                ?fight.P1ReservedAetherflow(game.World,source,model):model.Snapshot.GetProperty("level").GetInt32()==90&&
                    fight is{Phase:"P7",SourceOwnsActions:true,HasFinalRaidPlan90:true}?P7ReservedSoilStacks(fight,game.World,model):
                    fight?.SoilReserved(game.World)==true?1:0;
        // A late refill must cover the first 4+4 recovery as well as Wroth Soil and Indom.
        if (reserved == 2 && fight is { Phase: "P6", SourceOwnsP6Healing: true } &&
            fight.LogTime(game.World) is >= 0 and <= Scenarios.Dragonsong.P6Dragons.DragonsongP6State.AkhAfah1At) return true;
        return reserved>0?model.Resource("AETHERFLOW")<=reserved:model.Resource("AETHERFLOW")==1&&
            fight?.ObservesRaidwide(game.World,float.PositiveInfinity,AnoMech.Scenarios.Dragonsong.DragonsongFight.Move.HealerField)==true;
    }
    private bool TryPrepareRequiredModel(SimPartyNpc source,NpcCombatPreset preset,DsrNpcActionIntent intent,out DsrNpcCastPlan? plan)
    {
        plan=null;
        if (source.ResurrectionActionLocked) return RequiredRefused("resurrection protection");
        if(source.ClassJob!=preset.JobId||activeModelPlans.Contains(source)||
            Model(source,preset) is not{Faulted:false} model)return RequiredRefused("model busy or faulted");
        var selected90=preset.Profile.Level==90&&AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null;
        if(selected90&&!CombatDragonsong90ActionPolicy.SourceCanAct(model))return RequiredRefused("source cannot act now");
        var mitigation=intent.Kind==DsrNpcActionKind.UniversalMitigation;
        var healing=mitigation;
        Vector3? groundPosition=null;
        CombatJobModelAction? selected;
        if(mitigation)
        {
            if(intent.Target!=source||CombatJobCatalog.Find(source.ClassJob) is not{Role:"tank"})return RequiredRefused("mitigation target");
            liveJobData??=CombatJobNativeData.LoadEmbedded();
            selected=CombatJobActionPolicy.SelectUniversalMitigation(CombatJobCatalog.Find(source.ClassJob)!.Key,model,liveJobData,id=>NpcModelActionMetadata(source,id));
        }
        else
        {
            if(!intent.Target.IsActive||intent.Target.Dead||NpcModelActionMetadata(source,intent.ActionId) is not{} metadata)return RequiredRefused("target gone or no metadata");
            if(intent.Target is SimEnemy enemy)
            {
                if(!metadata.CanTargetHostile||!enemy.Targetable||!enemy.SpawnConfig.IsHostile)return RequiredRefused("hostile target not targetable");
            }
            else
            {
                if(!game.World.Party.AllMembers().Contains(intent.Target))return RequiredRefused("target not in party");
                var ground=CombatGroundEffectRules.Embedded.Placement(CombatJobCatalog.Find(source.ClassJob)!.Key,intent.ActionId,preset.Profile.Level);
                if (ground != null && metadata.CastType == 7)
                {
                    groundPosition = intent.Target.Proxy?.Position;
                    if ((source.ClassJob, intent.ActionId) is (24, 25862 or 3569) or (28, 188) && preset.Profile.Level == 90 &&
                        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } &&
                        source.Proxy is { } healer)
                    {
                        var center = game.World.Coordinates.ToGlobal(Vector3.Zero);
                        if (Vector3.Distance(healer.Position, center) > ground.PlacementRange) return RequiredRefused("field center out of range");
                        groundPosition = center;
                    }
                    if ((source.ClassJob, intent.ActionId) is (28, 188) or (24, 3569) && preset.Profile.Level == 90 &&
                        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } mirage &&
                        mirage.LogTime(game.World) is >= 45f and < 58f)
                    {
                        var blueEye = game.World.Coordinates.ToGlobal(Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesScenario.BlueEye);
                        if (source.Proxy == null || Vector3.Distance(source.Proxy.Position, blueEye) > ground.PlacementRange)
                            return RequiredRefused("blue eye outside field range");
                        groundPosition = blueEye;
                    }
                    if (source.ClassJob == 28 && intent.ActionId == 188 && preset.Profile.Level == 90 &&
                        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } fieldFight &&
                        fieldFight.LogTime(game.World) is >= 53f and < 59f && source.Proxy is { } scholar &&
                        game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is { } tank && tank.IsAlive())
                    {
                        var stack = new Vector3(0, 0, 4);
                        var middle = Vector3.Lerp(tank.Position, stack, .5f);
                        var global = game.World.Coordinates.ToGlobal(middle);
                        if (Vector3.Distance(middle, stack) + 2f <= ground.HealingRadius &&
                            Vector3.Distance(scholar.Position, global) <= ground.PlacementRange) groundPosition = global;
                    }
                }
                else if(intent.Target==source?!metadata.CanTargetSelf:!metadata.CanTargetParty)return RequiredRefused("target kind not allowed");
                if(ground!=null&&groundPosition==null)return RequiredRefused("no ground spot");
                healing=true;
            }
            // Avoid stacking Divine Benison (1218) onto an existing 1218, Shake It Off (1457), or Seraphic Veil (1917) multi-barrier combination.
            if (intent.ActionId == 7432 && (intent.Target.HasStatus(1218) || intent.Target.HasStatus(1457) || intent.Target.HasStatus(1917)))
                return RequiredRefused("benison waiting for existing barrier");
            selected=(selected90?model.Actions(intent.ActionId):model.Actions())
                .FirstOrDefault(a=>a.ActionId==intent.ActionId&&a.Ready&&a.ComboReady);
        }
        if(selected==null||selected.CastSeconds!=0||!BuildModelPlan(source,intent.Target,model,selected,healing,out plan,groundPosition))return RequiredRefused(selected==null?"not ready":selected.CastSeconds!=0?"has a cast time":"plan build failed");
        // A required instant action is only a scheduler reservation until its still-needed release.
        // No source resource/CD mutation exists to roll back when another actor resolves the mechanic.
        modelPlans[plan!]=modelPlans[plan!] with {ConfirmAtRelease=true};return true;
    }
    private static readonly uint[] WhiteMageMeteorFinishers = [16535, 25859, 16532];
    private static readonly uint[] ScholarFinishingSpells = [25865, 17870];
    private static readonly uint[] WhiteMageGroupHeals = [133, 124], ScholarGroupHeals = [186];
    internal static bool NidhoggOpeningRecoveryCanWait(float? clock, decimal healthFraction, bool raidwideSoon)
        => !raidwideSoon && healthFraction >= .50m &&
            clock >= Scenarios.Dragonsong.DragonsongAutoAttack.Times.P3Nidhogg[2] + 1f &&
            clock < Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.JumpAt[0] - 5f;

    internal static bool NidhoggScholarRecoveryCanWait(float? clock, decimal healthFraction, bool tank)
    {
        if (clock == null) return false;
        var chorus = Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.FinalChorusAt +
            Scenarios.Dragonsong.DragonsongActions.FinalChorusAoe.Timing.DamageDelay;
        var towers = Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt;
        // Non-tanks have no assigned follow-up after Chorus. The four counted towers occur between tank autos.
        return !tank && clock >= chorus && clock < 10f && healthFraction >= .5m ||
            clock >= towers - 6f && clock < towers && healthFraction >= .75m;
    }

    internal static bool NidhoggRecoveryAfterTethersCanWait(float? clock, decimal healthFraction, bool exposed, bool raidwideSoon)
        => !exposed && !raidwideSoon && healthFraction > .30m &&
            clock > Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.SoulTetherAt + 1.5f &&
            clock < Scenarios.Dragonsong.DragonsongAutoAttack.Times.P3Nidhogg[^1];

    internal static bool NidhoggRecoveryHasAnotherGcd(float clock, bool tank)
    {
        // After the last wheel, the next assigned party hit is the four counted towers.
        // Reserve a full GCD plus application time. Both tank autos still have to be covered.
        var dive = Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.WheelAt[1][1];
        var towers = Scenarios.Dragonsong.P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt;
        return clock > dive + 1 && clock + 3.5f < towers && (!tank ||
            !Scenarios.Dragonsong.DragonsongAutoAttack.Times.P3Nidhogg.Any(at => at >= clock - .5f && at <= clock + 3.5f));
    }

    internal static bool NidhoggCoveredDiveHeal(bool immediateHit, decimal healthFraction, bool otherDirectCast)
        => otherDirectCast && !immediateHit && healthFraction >= .80m;

    private SimCharacter? SelectDancePartner(SimCharacter dancer, CombatJobActionMetadata? metadata)
    {
        if (metadata == null) return null;
        return game.World.Party.AllMembers().Where(member =>
                (dancer is not SimPartyNpc || game.World.Party.DancePartnerSeat == -1 || member == game.World.Party.ChosenDancePartner()) &&
                member != dancer && !member.Dead && member.Proxy is { Exists: true } &&
                Vector3.Distance(dancer.Position, member.Position) <= metadata.EffectiveRange + dancer.HitboxRadius + member.HitboxRadius)
            .OrderBy(member => CombatJobCatalog.Find(member.Proxy!.ClassJob)?.Role is "melee" or "ranged" or "caster" ? 0 : 1)
            .FirstOrDefault();
    }

    internal static SimCharacter? SelectAstrologianCardTarget(uint card, SimCharacter source,
        IEnumerable<SimCharacter> party, CombatJobActionMetadata? metadata)
    {
        if (card is not (37023 or 37026) || metadata is not { HasTargetPermissions: true, CanTargetParty: true } ||
            !source.IsAlive()) return null;
        int Rank(SimCharacter member) => CombatJobCatalog.Find(member.Proxy!.ClassJob)?.Role switch
        {
            "melee" when card == 37023 => 0,
            "ranged" or "caster" when card == 37026 => 0,
            "tank" when card == 37023 => 1,
            "healer" when card == 37026 => 1,
            _ => 2
        };
        return party.Where(member => member.IsAlive() && member.IsActive && member.Proxy is { Exists: true } &&
                (source != member || metadata.CanTargetSelf) && Vector3.Distance(source.Position, member.Position) <=
                metadata.EffectiveRange + source.HitboxRadius + member.HitboxRadius)
            .OrderBy(Rank).FirstOrDefault();
    }

    private (CombatJobModelAction Action, SimCharacter Target)? AstrologianEyeHeal(SimCharacter source,
        CombatJobModelBridge model, Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { UsesNidhoggHealerPair: true } fight ||
            model.Snapshot.GetProperty("level").GetInt32() != 90) return null;
        var group = AstrologianEyeRecovery(source, model, metadata);
        if (group?.ActionId == 16553) return (group, source);
        if (fight.GroupHealApproaching(game.World, source, 3614) && CanWeaveP1Support(P6GcdRemaining(model)) &&
            metadata(3614) is { CanTargetParty: true } row && fight.EyeDignityTarget(game.World, source, row.EffectiveRange) is { } patient &&
            model.Actions(3614).FirstOrDefault(a => a.ActionId == 3614 && a.Ready) is { } dignity) return (dignity, patient);
        return group == null ? null : (group, source);
    }

    private CombatJobModelAction? AstrologianEyeRecovery(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata)
    {
        if (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { UsesNidhoggHealerPair: true } fight ||
            model.Snapshot.GetProperty("level").GetInt32() != 90) return null;
        // The Eye shares damage only among non-jumpers. Reuse the same HP, barrier, movement
        // and radius checks as the other healers before spending a damage GCD.
        foreach (var id in AstrologianEyeActions)
        {
            if (!fight.GroupHealApproaching(game.World, source, id) ||
                id == 16553 && !CanWeaveP1Support(P6GcdRemaining(model)) ||
                metadata(id) is not { CanTargetSelf: true, EffectRange: > 0 } row) continue;
            var action = model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.AoeHeal &&
                (a.CastSeconds == 0 || source is not SimPlayer { IsMoving: true }));
            if (action != null && fight.NextGroupHealSlot(game.World, source, id, action.CastSeconds, row.EffectRange) != null)
                return action;
        }
        return null;
    }

    private static readonly uint[] AstrologianEyeActions = [16553, 3600];

    private bool TrySelectAstrologianCard(SimCharacter source, CombatJobModelBridge model,
        Func<uint, CombatJobActionMetadata?> metadata, out CombatJobModelAction? card, out SimCharacter? recipient)
    {
        card = null;
        recipient = null;
        if (model.Snapshot.GetProperty("level").GetInt32() != 90 || model.Resource("ARCANA_1") == 0 ||
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is not { SourceOwnsActions: true, SourceOwnsP1Support: true } fight ||
            !CanWeaveP1Support(P6GcdRemaining(model)) || Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World) ||
            Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, source) is not { Targetable: true } ||
            fight.ObservesRaidwide(game.World, 2.5f) || game.World.Party.ActiveMembers().Any(member =>
                !member.IsAlive() || member.Health < .45m * member.MaxHealth)) return false;
        uint id = model.Resource("NEXT_DRAW") == 0 ? 37023u : 37026u;
        card = model.Actions(id).FirstOrDefault(action => action.ActionId == id && action.Ready);
        if (card == null) return false;
        recipient = SelectAstrologianCardTarget(id, source, game.World.Party.ActiveMembers(), metadata(id));
        return recipient != null;
    }

    private bool TryPrepareModelSupport(SimPartyNpc source,NpcCombatPreset preset,out DsrNpcSupportPlan? support)
    {
        support=null;if(source.ResurrectionActionLocked || CombatJobCatalog.Find(source.ClassJob)==null||source.ManualActionUntil > game.World.Events.Elapsed || activeModelPlans.Contains(source)||source.Proxy is not{MaxMana:10000}||HoldingP3JumpFacing(source))return false;
        var model=Model(source,preset);if(model==null||model.Faulted)return false;
        if(!IsP1Preparing){CatchUpNpcModel(source,model);if(model.Faulted)return false;}
        if(preset.Profile.Level==90&&(LocalEncounter90 != null || AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null)&&
            !CombatDragonsong90ActionPolicy.SourceCanAct(model))return false;
        if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.OpeningPrecast == true) return false;
        if(IsP1Preparing)return TryPrepareP1Preparation(source,model,out support);
        if (preset.Profile.Level == 90 && LocalEncounter90 != null &&
            TryPrepareEncounterSupport(source, model, out support)) return true;
        if (TryPrepareBurstMedicine(source, model)) return false;
        if (preset.Profile.Level == 90 && CombatHealerJobs.Find(source.ClassJob) != null &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true } recoveryFight &&
            TryPreparePartyRecovery(source, model, recoveryFight, out support)) return true;
        if (PrepareEncounterPet(source, model) is { } petSpell &&
            BuildModelPlan(source, source, model, petSpell, true, out var petCast))
        {
            support = ModelSupport(petCast!);
            return true;
        }
        if (PrepareEncounterReturn(source, model) is { } preparationAction &&
            BuildModelPlan(source, source, model, preparationAction, true, out var preparationCast))
        {
            support = ModelSupport(preparationCast!);
            return true;
        }
        if (preset.Profile.Level == 90 && source.ClassJob is 25 or 42 &&
            (LocalEncounter90 is { } encounter ? encounter.PreferredTarget(source) : Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World)) == null)
        {
            if (source.ClassJob == 25 && (LocalEncounter90 != null || model.DsrLeyLinesProfile != CombatDsrLeyLinesRules.Profile90))
            {
                uint downtimeId = model.Resource("ASTRAL_FIRE") > 0 ? 149u :
                    model.Resource("UMBRAL_ICE") > 0 && CombatJobActionPolicy.GcdRemaining(model) <= .05 &&
                    (model.Resource("UMBRAL_ICE") < 3 || model.Resource("UMBRAL_HEART") < 3 ||
                     model.Resource("MANA") < 10000 || CombatJobActionPolicy.ResourceRemaining(model, "ENOCHIAN") is > 0 and < 9)
                        ? 16506u : 0u;
                if (downtimeId != 0 && model.Actions(downtimeId).FirstOrDefault(a => a.ActionId == downtimeId && a.Ready) is { } blmIdle &&
                    BuildModelPlan(source, source, model, blmIdle, true, out var blmCast))
                {
                    support = ModelSupport(blmCast!);
                    return true;
                }
            }
            else if ((CombatCastMovement.CanWalkDuringCast(source) || source.MoveDestination == null) &&
                CombatJobActionPolicy.PreparePictomancerCanvas(model, _ => false) is { } motif &&
                BuildModelPlan(source, source, model, motif, true, out var motifCast))
            {
                support = ModelSupport(motifCast!);
                return true;
            }
        }
        if (source.ClassJob == 28 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true,
                Progression: { IsCurrent: true, Defeated: true } defeated } &&
            TryPrepareCriticalDeployment(source, model, Scenarios.Dragonsong.DragonsongRun.PhaseTwoInterlude -
                (game.World.Events.Elapsed - defeated.DefeatedAt), out support)) return support != null;
        if (source.ClassJob is 24 or 28 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true } raidFight)
        {
            const float eyeExcogAt = Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState.ColorsAt + Scenarios.Dragonsong.DragonsongFight.EyeTankHealDelay;
            if (source.ClassJob == 28 && raidFight is { Phase: "P4", SourceOwnsP1Support: true } && raidFight.SoilReserved(game.World) &&
                raidFight.LogTime(game.World) is { } eyeTime && eyeTime >= eyeExcogAt - 4.5f && eyeTime < eyeExcogAt - .4f &&
                (P6GcdRemaining(model) >= .7 || eyeTime >= eyeExcogAt - 1.5f) && model.Resource("RECITATION") == 0 &&
                Scenarios.Dragonsong.DragonsongFight.SecondsToSourceCooldown(model, "cd_EXCOGITATION") <= eyeExcogAt - eyeTime &&
                game.World.Party.Get(Core.Game.Party.PartyRole.OffTank) is SimPartyNpc eyeTank && eyeTank.IsAlive() &&
                eyeTank.FindStatus(1220, source.GameObjectId) == null && model.Actions(16542).FirstOrDefault(a => OriginalP1ReferenceAction(a, false)) is { } recitation &&
                BuildModelPlan(source, source, model, recitation, true, out var prime))
            {
                support = ModelSupport(prime!);
                return true;
            }
            // rtKv3Z9FkG87AWDH/3: Recitation, Adloquium and Deployment preceded the second set.
            if (source.ClassJob == 28 && raidFight.UntilSecondGigaflare(game.World) is > 4f and <= 11f and var lead &&
                game.World.Party.ActiveMembers().All(m => m.IsAlive() && m.Health > m.MaxHealth * .65) &&
                TryPrepareCriticalDeployment(source, model, lead - 4f, out support)) return support != null;
            // Sanctity splits the party into two distant groups. Recover each healer's
            // reachable group after Sacred Sever and before the storm, comets and towers.
            if (raidFight is { Phase: "P2", SourceOwnsP1Support: true } &&
                raidFight.LogTime(game.World) is >= 112f and <= 147.8f)
            {
                var wounded = game.World.Party.ActiveMembers().Where(m => m.IsAlive() && m.MaxHealth > 0 &&
                    m.Health + (long)m.ConfirmedShieldHp < .84m * m.MaxHealth)
                    .OrderBy(m => (m.Health + (decimal)m.ConfirmedShieldHp) / m.MaxHealth).ToArray();
                if (wounded.Length >= 2 && TryPrepareRaidwideRecovery(source, model, wounded, out support, splitParty: true)) return true;
            }
            if (raidFight is { Phase: "P7", HasFinalRaidPlan90: true, TrinityTankImpactAt: { } impact } &&
                impact - game.World.Events.Elapsed is > 0 and <= 6.0f and var untilTrinity &&
                TryPrepareTrinityTankRecovery(source, model, untilTrinity, out support)) return true;
            if (raidFight.AkhMornRecoveryRemaining(game.World) is { } remaining &&
                TryPrepareAkhMornTankRecovery(source, model, remaining, out support)) return true;
            var rage = Scenarios.Dragonsong.DragonsongConstants.ActionId.SteepInRage;
            var eyesCasting = raidFight is { Phase: "P4", SourceOwnsP1Support: true } && raidFight.ObservesRaidwide(game.World, 8f, actionId: rage)
                ? game.World.Children.OfType<SimEnemy>().Count(eye => eye.IsAlive() && eye.Proxy is { Exists: true, IsCasting: true } proxy &&
                    proxy.CastActionId == rage && eye.Casting.ActionId == rage) : 0;
            var flare = raidFight is { Phase: "P7", HasFinalRaidPlan90: true } &&
                Scenarios.Dragonsong.DragonsongConstants.ActionId.GigaflaresEdgeAoe.Any(id => raidFight.ObservesRaidwide(game.World, 10f, actionId: id));
            if (eyesCasting > 0 || flare)
            {
                var rageHit = Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P4", rage)!.Value;
                var secondFlare = Scenarios.Dragonsong.DragonsongConstants.ActionId.GigaflaresEdgeAoe[1];
                var pendingFlare = flare ? Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P7", secondFlare) : null;
                // After the first meteor several seats can be just over 75%
                // while only one is below. A single-target cast then occupies
                // both healers through the second impact and the next move.
                var twoFlaresLeft = flare && raidFight.ObservesRaidwide(game.World, 4f, actionId: secondFlare) &&
                    raidFight.ObservesRaidwide(game.World, 8.1f, actionId: Scenarios.Dragonsong.DragonsongConstants.ActionId.GigaflaresEdgeAoe[2]);
                var thirdHit = twoFlaresLeft ? Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P7",
                    Scenarios.Dragonsong.DragonsongConstants.ActionId.GigaflaresEdgeAoe[2]) : null;
                decimal Margin(SimCharacter member)
                {
                    var hp = member.Health + (decimal)member.ConfirmedShieldHp;
                    if (thirdHit is { } last && pendingFlare is { } second)
                        return hp - Math.Min(member.MaxHealth, (last.LostFor(member) + second.LostFor(member)) *
                            (decimal)(game.World.Numbers?.HpScale(member) ?? 1f));
                    if (pendingFlare is { } hit && raidFight.PendingHits(member, game.World.Events.Elapsed).Any(p => p.Action == secondFlare)) hp -= hit.LostFor(member);
                    return hp - (flare ? .75m * member.MaxHealth : eyesCasting * (decimal)rageHit.LostFor(member) * (1m + (decimal)Core.EnemyActions.IncomingDamage.Variance));
                }
                var patients = game.World.Party.ActiveMembers().Where(member => member.IsAlive() && member.MaxHealth > 0 && Margin(member) < 0)
                    .OrderBy(member => Margin(member) / member.MaxHealth).ToArray();
                if (flare && patients.Length >= 2 && source.ClassJob == 28 && model.Resource("RECITATION") == 0 &&
                    CanWeaveP1Support(P6GcdRemaining(model)) &&
                    Scenarios.Dragonsong.DragonsongFight.SecondsToSourceCooldown(model, "cd_INDOMITABILITY") <= 2f &&
                    model.Actions(16542).FirstOrDefault(a => OriginalP1ReferenceAction(a, false)) is { } flareRecitation &&
                    BuildModelPlan(source, source, model, flareRecitation, true, out var flarePrime))
                {
                    support = ModelSupport(flarePrime!);
                    return true;
                }
                if (flare && patients.Length > 0 && source.ClassJob == 24)
                {
                    var lastFlare = Scenarios.Dragonsong.DragonsongConstants.ActionId.GigaflaresEdgeAoe[2];
                    var lastCaster = game.World.Children.OfType<SimEnemy>().FirstOrDefault(caster => caster.IsAlive() &&
                        caster.Casting.ActionId == lastFlare && caster.Proxy is { Exists: true, IsCasting: true } native &&
                        native.EntityId == caster.EntityId && native.CastActionId == lastFlare &&
                        native.TotalCastTime - native.CurrentCastTime is > 0 and <= 2.5f);
                    if (lastCaster?.Proxy is { } lastFlareCast &&
                        Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P7", lastFlare) is { } finalHit)
                    {
                        var impactIn = lastFlareCast.TotalCastTime - lastFlareCast.CurrentCastTime +
                            Scenarios.Dragonsong.DragonsongActions.GigaflaresEdgeAoe.Timing.DamageDelay;
                        var endangered = patients.Where(m => m.Health + (long)m.ConfirmedShieldHp <= finalHit.LostFor(m))
                            .OrderBy(m => (m.Health + (decimal)m.ConfirmedShieldHp - finalHit.LostFor(m)) / m.MaxHealth).ToArray();
                        if (endangered.Length > 0 && TryPrepareRaidwideRecovery(source, model, endangered, out support,
                            splitParty: true, timeToImpact: impactIn, coverFirst: true)) return true;
                        if (endangered.Length > 0 && TryPrepareEmergencyBenediction(source, model, endangered[0], impactIn, out support)) return true;
                    }
                }
                if (TryPrepareRaidwideRecovery(source, model, patients, out support, splitParty: flare)) return true;
            }
        }
        if (source.ClassJob is 24 or 28 && UsesP6SupportPlan(preset) &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { } twinFight &&
            twinFight.P6InterludeRecovery(game.World) is { } interlude)
        {
            if (TryPrepareP6InterludeRecovery(source, model, interlude, out support)) return true;
            // Keep ordinary healing and resource recovery available between the
            // early hits. Only the final mitigation plan reserves the whole window.
            if (twinFight.AlternativeEndRecovery != null) return false;
        }
        if (source.ClassJob is 24 or 28 && UsesP6SupportPlan(preset) &&
            (TryPreparePostPlumeTankRecovery(source, model, out support) || TryPrepareSharedOrbRecovery(source, model, out support) ||
             TryPrepareAfahRecovery(source, model, out support) || TryPrepareTouchdownRecovery(source, model, out support) ||
             TryPrepareBreathAndDiveRecovery(source, model, out support))) return true;
        if(preset.Profile.Level==90&&AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)!=null&&
            !game.World.Party.AllMembers().Any(member=>!member.Dead&&member.MaxHealth>0&&member.Health/(decimal)member.MaxHealth<=.3m)&&
            !(AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.RescueRecipient is {IsCurrent:true} rescue&&
                rescue.Actor.MaxHealth>0&&rescue.Actor.Health/(decimal)rescue.Actor.MaxHealth<=.3m)&&
            model.MissingPersistentPetSpell() is { } summon&&
            BuildModelPlan(source,source,model,summon,true,out var summonCast))
        {support=ModelSupport(summonCast!);return true;}
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } cometFight &&
            cometFight.LogTime(game.World) is >= 121f and < 144f)
        {
            var marked = game.World.Party.ActiveMembers().Where(member => member.IsAlive() && member.MaxHealth > 0 &&
                member.FindStatus(AnoMech.Scenarios.Dragonsong.DragonsongConstants.StatusId.Prey) is { Hidden: false } &&
                member.Health + (long)member.ConfirmedShieldHp < .65m * member.MaxHealth)
                .OrderBy(member => (member.Health + (long)member.ConfirmedShieldHp) / (decimal)member.MaxHealth);
            foreach (var runner in marked)
                if (TryPrepareDirectHealerRecovery(source, model, runner, out support)) return true;
        }
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } diveFight &&
            diveFight.LogTime(game.World) is >= 27f and < 33f && CanWeaveP1Support(P6GcdRemaining(model)) &&
            CombatGroundEffectRules.Embedded.Placement("WHM", 25862, 90) is { } bellRule &&
            source.Proxy is { Exists: true } bellCaster && NpcModelActionMetadata(source, 25862) is { CastType: 7 } &&
            Vector3.Distance(bellCaster.Position, game.World.Coordinates.ToGlobal(Vector3.Zero)) <= bellRule.PlacementRange &&
            model.Actions(25862).FirstOrDefault(a => a.Key == bellRule.PlacementKey && OriginalP1ReferenceAction(a, false)) is { } bell &&
            BuildModelPlan(source, source, model, bell, true, out var bellCast, groundPosition: game.World.Coordinates.ToGlobal(Vector3.Zero)))
        {
            support = ModelSupport(bellCast!);
            return true;
        }
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } fieldFight &&
            fieldFight.LogTime(game.World) is >= 1.5f and < 8f or >= 78f and < 99f && CanWeaveP1Support(P6GcdRemaining(model)) &&
            game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is { Proxy: { Exists: true } tankProxy } tank && tank.IsAlive() &&
            source.Proxy is { Exists: true } caster && CombatGroundEffectRules.Embedded.Placement("WHM", 3569, 90) is { } rule &&
            Vector3.Distance(caster.Position, tankProxy.Position) <= rule.PlacementRange && NpcModelActionMetadata(source, 3569) is { CastType: 7 } &&
            model.Actions(3569).FirstOrDefault(a => a.Key == rule.PlacementKey && OriginalP1ReferenceAction(a, false)) is { } asylum &&
            BuildModelPlan(source, source, model, asylum, true, out var asylumCast, groundPosition: tankProxy.Position))
        {
            support = ModelSupport(asylumCast!);
            return true;
        }
        if (source.ClassJob is 24 or 28 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } eyes &&
            eyes.LogTime(game.World) is { } eyeClock && TryPrepareMirageRecovery(source, model, eyeClock, out support)) return true;
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } nidhogg &&
            nidhogg.LogTime(game.World) is >= 84.1f and < 98f &&
            game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is { MaxHealth: > 0 } tetherTank && tetherTank.IsAlive() &&
            tetherTank.Health + (long)tetherTank.ConfirmedShieldHp < tetherTank.MaxHealth * .55 &&
            TryPrepareDirectHealerRecovery(source, model, tetherTank, out support)) return true;
        if (source.ClassJob == 28 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } mightOpener &&
            mightOpener.LogTime(game.World) is >= 1.2f and < 11.5f && CanWeaveP1Support(P6GcdRemaining(model)) &&
            game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is { } mainTank && mainTank.IsAlive() &&
            mainTank.FindStatus(1220, source.GameObjectId) == null && model.Resource("EXCOGITATION") == 0 &&
            model.Snapshot.GetProperty("cooldowns").EnumerateArray().Any(row => row.GetProperty("key").GetString() == "cd_EXCOGITATION" && row.GetProperty("stacks").GetInt32() > 0))
        {
            var recitation = model.Resource("RECITATION") > 0;
            var prime = !recitation && model.Actions(16542).Any(a => OriginalP1ReferenceAction(a, false));
            var id = prime ? 16542u : 7434u;
            if ((prime || recitation || model.Resource("AETHERFLOW") > 1) &&
                model.Actions(id).FirstOrDefault(a => OriginalP1ReferenceAction(a, false)) is { } ability &&
                BuildModelPlan(source, prime ? source : mainTank, model, ability, true, out var heal))
            {
                support = ModelSupport(heal!);
                return true;
            }
        }
        var p1Healing=UsesP1SupportPlan(preset);
        var p6Healing=UsesP6HealerSupport(source,preset);
        var p6Recovery=p6Healing&&(game.World.Party.AllMembers().Any(m=>!m.Dead&&m.MaxHealth>0&&m.Health/(decimal)m.MaxHealth<.7m)||
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.TryObserveP6AkhMorn(game.World,float.PositiveInfinity,out _,out _)==true);
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsP1Support: true } openingFight &&
            openingFight.LogTime(game.World) is >= 12f and < 20f and var openingTime &&
            game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is { MaxHealth: > 0 } openingTank &&
            openingTank.IsAlive())
        {
            if (openingTank.Health + (long)openingTank.ConfirmedShieldHp < openingTank.MaxHealth * .52 &&
                model.Actions(140).FirstOrDefault(a => a.Ready && a.AbsoluteHealing) is { } benediction &&
                BuildModelPlan(source, openingTank, model, benediction, true, out var tankRecovery))
            { support = ModelSupport(tankRecovery!); return true; }
            if (openingTank.Health + (long)openingTank.ConfirmedShieldHp < openingTank.MaxHealth * .75 &&
                TryPrepareDirectHealerRecovery(source, model, openingTank, out support)) return true;
            // Time an outstanding deficit between Mights. Basic cures still require missing HP.
            if (openingTime < 15.8f && source.MoveDestination == null &&
                NpcModelActionMetadata(source, 135) is { CanTargetParty: true } cureRow &&
                Vector3.Distance(source.Position, openingTank.Position) <= cureRow.EffectiveRange + source.HitboxRadius + openingTank.HitboxRadius &&
                model.Actions(135).FirstOrDefault(a => a.Ready && a.CastSeconds > 0 &&
                    openingTime + a.CastSeconds + .98f is >= 16.05f and < 17.4f) is { } cure &&
                BuildModelPlan(source, openingTank, model, cure, true, out var precastCure))
            { support = ModelSupport(precastCure!); return true; }
        }
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsP1Support: true } swapFight &&
            swapFight.LogTime(game.World) is >= 76f and <= 86f &&
            (game.ActiveScenario is AnoMech.Scenarios.Dragonsong.DragonsongRun duty ? duty.Current : game.ActiveScenario)
                is AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard.DragonsongP2StrengthOfTheWardScenario thordan &&
            game.World.Party.Get(thordan.MightTank) is { MaxHealth: > 0 } mightTank && mightTank.IsAlive() &&
            mightTank.Health + (long)mightTank.ConfirmedShieldHp < mightTank.MaxHealth * .75 &&
            TryPrepareDirectHealerRecovery(source, model, mightTank, out support)) return true;
        // The same WAR takes all three Mights, 1.65s apart. Recheck HP before each cure.
        if (source.ClassJob is 24 or 28 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true,
                HeelMightHolder: Core.Game.Party.PartyRole.MainTank } heel && heel.LogTime(game.World) is >= 155f and < 162f and var heelClock &&
            game.World.Party.Get(Core.Game.Party.PartyRole.MainTank) is SimPartyNpc { ClassJob: 21 } war && war.IsAlive())
        {
            if (war.Health + (long)war.ConfirmedShieldHp < war.MaxHealth * .80 &&
                TryPrepareDirectHealerRecovery(source, model, war, out support, 162f - heelClock)) return true;
            if (source.ClassJob == 24 && source.MoveDestination == null &&
                model.Actions(135).FirstOrDefault(a => a.Ready && a.CastSeconds > 0 &&
                    heelClock + a.CastSeconds + .98f is >= 158.6f and < 161.7f) is { } cure &&
                BuildModelPlan(source, war, model, cure, true, out var castOnWar))
            { support = ModelSupport(castOnWar!); return true; }
        }
        if (UsesP1ReferenceHealer(source, model) &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.LogTime(game.World) is (>= 4f and < 18f) or (>= 29f and < 38f) or (>= 69f and < 125f) &&
            TryRecoverP1KnightTank(source, model, out support)) return true;
        if(UsesP1SupportPlan(preset)&&TryPrepareP1Support(source,model,out support))return true;
        if (UsesP1ReferenceHealer(source, model))
        {
            if (source.ClassJob is 24 or 28 && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.LogTime(game.World) is { } clock &&
                P1RecoveryBeforeImpact(source, model, id => NpcModelActionMetadata(source, id), clock, source.MoveDestination != null) is { } heal &&
                BuildModelPlan(source, source, model, heal, true, out var healingCast))
            { support = ModelSupport(healingCast!); return true; }
            return false;
        }
        if(UsesP6SupportPlan(preset)&&TryPrepareP6HealerSupport(source,model,out support))return true;
        if (preset.Profile.Level == 90 && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { } groupFight &&
            (source.ClassJob == 24 || source.ClassJob == 28) && groupFight.Phase != "P1" && groupFight.SourceOwnsActions)
        {
            // The reference Scholar refills during meteors without a hostile target and uses Swiftcast
            // on the final Succor while running from the tower. Use the original source actions.
            if (source.ClassJob == 28 && groupFight.Phase == "P2" && groupFight.LogTime(game.World) is { } p2Time)
            {
                uint setup = p2Time is >= 135.8f and < 156.174f && model.Resource("AETHERFLOW") == 0 ? 166u :
                    groupFight.UltimateEndSupportPlanned && p2Time is >= 149.6f and <= 150.3f ? 7561u : 0u;
                if (setup != 0 && model.Actions(setup).FirstOrDefault(a => a.Ready) is { } available &&
                    BuildModelPlan(source, source, model, available, true, out var preparation))
                { support = ModelSupport(preparation!); return true; }
            }
            if (source.ClassJob == 24 && groupFight.UltimateEndSupportPlanned && groupFight.LogTime(game.World) is >= 158f and < 164f &&
                AnoMech.Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P2", 25534) is { } ultimate &&
                game.World.Party.ActiveMembers().Any(member => member.IsAlive() && member.Health + (long)member.ConfirmedShieldHp <=
                    ultimate.LostFor(member) * (1 + Core.EnemyActions.IncomingDamage.Variance)) &&
                model.Actions(16534).FirstOrDefault(a => a.Ready) is { } rapture &&
                BuildModelPlan(source, source, model, rapture, true, out var partyHeal))
            { support = ModelSupport(partyHeal!); return true; }
            uint[] groupHeals = source.ClassJob == 28 ? ScholarGroupHeals : groupFight.UsesNidhoggHealerPair ? [16534, 124] : WhiteMageGroupHeals;
            foreach (var id in groupHeals)
            {
                if (!groupFight.GroupHealApproaching(game.World, source, id)) continue;
                if (model.Actions(id).FirstOrDefault(a => a.Ready) is { } heal &&
                    BuildModelPlan(source, source, model, heal, true, out var groupHealCast))
                { support = ModelSupport(groupHealCast!); return true; }
            }
        }
        // Between the Doom cleanse and meteor detonation the party takes no further scripted hit.
        // Keep scheduled healing above this point, then fit discretionary SCH support between damage GCDs.
        if (source.ClassJob == 28 && preset.Profile.Level == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
                { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true, MeteorStrategy: not null } meteorFight &&
            !CanWeaveP1Support(P6GcdRemaining(model)) && !meteorFight.ObservesRaidwide(game.World, 8f) &&
            game.World.Party.ActiveMembers().All(member => member.IsAlive() && member.MaxHealth > 0 && member.Health > .3m * member.MaxHealth) &&
            AnoMech.Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, source) is
                { BNpcBaseId: AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.MeteorCircle } meteor &&
            NpcModelActionMetadata(source, 25865) is { } broil && Vector3.Distance(source.Position, meteor.Position) <=
                broil.EffectiveRange + source.HitboxRadius + meteor.HitboxRadius)
            return false;
        if(model.HasAutomaticFriendlyLinkInputs&&model.FriendlyLinks.Count==0&&SelectAutomaticFriendlyLinkAction(model.Actions()) is{} link&&
            NpcModelActionMetadata(source,link.ActionId) is{} linkMetadata&&SelectFriendlyLinkSupportRecipient(source,game.World.Party.AllMembers(),linkMetadata) is{} linkedRecipient&&
            BuildModelPlan(source,linkedRecipient,model,link,true,out var linkCast))
        {support=ModelSupport(linkCast!);return true;}
        if (source.ClassJob == 33 && AstrologianEyeHeal(source, model, id => NpcModelActionMetadata(source, id)) is { } eyeHeal &&
            BuildModelPlan(source, eyeHeal.Target, model, eyeHeal.Action, true, out var eyeCast))
        {
            support = ModelSupport(eyeCast!);
            return true;
        }
        if (source.ClassJob == 33 && TrySelectAstrologianCard(source, model, id => NpcModelActionMetadata(source, id),
                out var card, out var cardTarget) && BuildModelPlan(source, cardTarget!, model, card!, true, out var play))
        {
            support = ModelSupport(play!);
            return true;
        }
        if(source.ClassJob==38&&model.DancePartner==null)
        {
            var closed=model.Actions(16006).FirstOrDefault(a=>a.Key=="CLOSED_POSITION"&&a.Ready);
            var partner = SelectDancePartner(source, NpcModelActionMetadata(source, 16006));
            if(closed!=null&&partner!=null&&BuildModelPlan(source,partner,model,closed,true,out var partnerCast))
            {support=ModelSupport(partnerCast!);return true;}
        }
        if (source.ClassJob == 28 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } petFight &&
            petFight.LogTime(game.World) is { } petClock && CanWeaveP1Support(P6GcdRemaining(model)) &&
            TryPrepareNidhoggFairy(source, model, petClock, out support)) return true;
        var chainFight = source.ClassJob == 28 && preset.Profile.Level == 90
            ? Scenarios.Dragonsong.DragonsongFight.Of(game.World) : null;
        var p5Scholar = chainFight is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true };
        if (chainFight != null && (p5Scholar || chainFight.FinalChainOpening(game.World)) &&
            TryPrepareKingChain(source, model, chainFight, out support)) return true;
        var ceaseFire = Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World);
        if (ceaseFire && source.ClassJob == 25 && preset.Profile.Level == 90 &&
            model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P5", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            (model.Resource("MANA") < 10000 || model.Resource("UMBRAL_HEART") < 3))
        {
            // Thordan is still targetable after surrender. Use only self actions through the real input clock.
            uint recovery = model.Resource("ASTRAL_FIRE") > 0 ? 149u : 16506u;
            if (model.Actions(recovery).FirstOrDefault(a => a.Ready && a.Key is "TRANSPOSE" or "UMBRAL_SOUL") is { } refill &&
                BuildModelPlan(source, source, model, refill, true, out var refillCast))
            {
                support = ModelSupport(refillCast!);
                return true;
            }
        }
        var hostile=ceaseFire?null: LocalEncounter90 is { } localEncounter ? localEncounter.PreferredTarget(source) :
            game.World.Children.OfType<SimEnemy>().FirstOrDefault(e=>e.IsActive&&!e.Dead&&e.Targetable&&e.SpawnConfig.IsHostile);
        if (hostile != null && source.ClassJob == 25 && model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } ampFight &&
            ampFight.LogTime(game.World) is > 98.5f and < 114f && ampFight.NidhoggBurnRemaining(game.World) is > 4f &&
            model.Resource("POLYGLOT") == 0 && CanWeaveP1Support(P6GcdRemaining(model)) &&
            model.Actions(25796).FirstOrDefault(a => a.Key == "AMPLIFIER" && OriginalP1ReferenceAction(a, false)) is { } amplifier &&
            BuildModelPlan(source, source, model, amplifier, true, out var ampCast))
        {
            support = ModelSupport(ampCast!);
            return true;
        }
        var casterFight = source.ClassJob == 25 && preset.Profile.Level == 90 ? Scenarios.Dragonsong.DragonsongFight.Of(game.World) : null;
        if (hostile == null && casterFight is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } &&
            game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun && TwinBlackMageLandingMedicineWindow(casterFight.LogTime(game.World)) &&
            model.Resource("TINCTURE") == 0 && model.TryUseDsrMedicine()) return false;
        if (hostile != null && casterFight is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile90 &&
            ((casterFight.Phase == "P6" && casterFight.Progression?.TwinEnrageRemaining() > 10f && source.MoveDestination == null &&
              casterFight.LogTime(game.World) > Scenarios.Dragonsong.P6Dragons.DragonsongP6State.PassAt[3] + 2.1f &&
              Vector3.Distance(source.Position, new Vector3(MathF.CopySign(7f, source.Position.X), 0, 8f)) < .6f) ||
             (casterFight.Phase == "P3" &&
              casterFight.LogTime(game.World) is { } fieldClock && (fieldClock is >= 2.5f and < 5f ||
                fieldClock is >= 86.5f and < 101f && source.MoveDestination == null &&
                Vector3.Distance(source.Position, Scenarios.Dragonsong.DragonsongConstants.Bearing(0, 4)) <= CombatDsrLeyLinesRules.Radius))) &&
            source.ReadyForLeyLines(game.World.Events.Elapsed) && P6GcdRemaining(model) >= .75 &&
            model.Resource("LEY_LINES") == 0 &&
            model.Actions(CombatDsrLeyLinesRules.Action).FirstOrDefault(a => a.Key == "LEY_LINES" && a.Ready && a.ComboReady) is { } leyLines &&
            BuildModelPlan(source, source, model, leyLines, true, out var field))
        {
            support = ModelSupport(field!);
            return true;
        }
        if (source.ClassJob == 23 && preset.Profile.Level == 90 &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } songFight &&
            songFight.LogTime(game.World) is { } songClock)
        {
            var songId = songClock switch { >= 43.484f and < 63.6f when hostile == null => 114u, >= 85.37f and < 100.3f => 116u, _ => 0u };
            if (songId != 0 && (hostile == null || CombatDragonsongP1Offense.OriginalAbilityFits("BRD", "ARMYS_PAEON", P6GcdRemaining(model))) &&
                model.Actions(songId).FirstOrDefault(a => a.Ready && a.ComboReady) is { } nextSong &&
                model.Resource(nextSong.Key) == 0 && BuildModelPlan(source, source, model, nextSong, true, out var nextVerse))
            {
                support = ModelSupport(nextVerse!);
                return true;
            }
        }
        // A song can survive the P1.5 transition. The P2 opener reserves Minuet even when
        // the carried Ballad has time left. Preserve the first GCD and the original song recast.
        if (source.ClassJob == 23 && preset.Profile.Level == 90 && hostile != null &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } bardFight &&
            bardFight.LogTime(game.World) is >= 0 and < 32.1f && bardFight.PartyPlanHolds(game.World, source, 23, 3559) == false &&
            model.Resource("MAGES_BALLAD") > 0 && CombatDragonsongP1Offense.OriginalAbilityFits("BRD", "WANDERERS_MINUET", P6GcdRemaining(model)) &&
            model.Actions(3559).FirstOrDefault(a => a.Key == "WANDERERS_MINUET" && a.Ready) is { } minuet &&
            BuildModelPlan(source, source, model, minuet, true, out var song))
        {
            support = ModelSupport(song!);
            return true;
        }
        if (source.ClassJob == 24 && hostile != null && HealerThinAir(model) is { } thinAir &&
            BuildModelPlan(source, source, model, thinAir, true, out var freeSpell))
        { support = ModelSupport(freeSpell!); return true; }
        if(!p6Recovery&&hostile!=null&&transport!.TryBind(hostile,out var opponent))
        {
            var p1Weave=(UsesP1Offense(preset)||FixedDragoonPlan(source,model)!=null)&&CombatDragonsongP1Offense.UsesOriginalWeavePolicy(model.Snapshot.GetProperty("job").GetString()!);
            var selfAction=!p1Weave&&NeedsLucidDreaming(source,preset,model)?model.Actions(7562).FirstOrDefault(a=>a.Key=="LUCID_DREAMING"&&a.Ready):null;
            selfAction??=SelectNpcOffense(source,preset,model,opponent!,false);
            if(p1Weave&&!UsesP1ReferenceHealer(source,model))selfAction=SelectP1Utility(source,hostile,preset,model,selfAction)??selfAction;
            if (selfAction != null && !(p5Scholar && selfAction.ActionId == 7436) && selfAction.DamagePotency == 0 &&
                selfAction.OverTime.GetArrayLength() == 0 && selfAction.HealingPotency == 0)
            {
                // A zero-potency weave can still be an enemy debuff. Bind it to the same legal
                // damage target as an offensive GCD so its native status belongs to that enemy.
                var hostileOnly = preset.Profile.Level == 90 &&
                    (LocalEncounter90 != null || Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true, SourceOwnsP1Support: true }) &&
                    NpcModelActionMetadata(source, selfAction.ActionId) is { HasTargetPermissions: true, CanTargetHostile: true,
                        CanTargetSelf: false, CanTargetParty: false, CanTargetAlly: false };
                SimCharacter? recipientOfWeave = !hostileOnly ? source : LocalEncounter90 != null ? hostile :
                    Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, source, CombatJobActionPolicy.RequiresMeleeTarget(model));
                if (recipientOfWeave != null && BuildModelPlan(source, recipientOfWeave, model, selfAction, !hostileOnly, out var weave))
                { support = ModelSupport(weave!); return true; }
            }
        }
        // BLM with no targetable boss: BossMod's own downtime branch (Transpose out of Astral Fire, then Umbral Soul to
        // refill Umbral Ice, hearts and MP). Nothing asked the BLM for an action without a hostile, so it used Umbral Soul
        // 0 times and Transpose once in P2 against the kills' 10.5 and 8 (game run 2026-11-14 19:24).
        else if(!p6Recovery&&!ceaseFire&&
            model.DsrLeyLinesProfile==CombatDsrLeyLinesRules.Profile90&&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is{SourceOwnsActions:true} downFight)
        {
            // Triplecast can be woven without a hostile just before the two P2 returns. This
            // leaves the first targetable GCD available even while the caster is still travelling.
            if (downFight is { Phase: "P2", SourceOwnsP1Support: true } && downFight.LogTime(game.World) is { } clock &&
                (clock is >= 60.5f and < 64.1f or >= 148.64f and < 152.3f) &&
                model.Resource("TRIPLECAST") == 0 && model.Resource("SWIFTCAST") == 0 &&
                model.Actions(7421).FirstOrDefault(a => a.Key == "TRIPLECAST" && a.Ready) is { } triple &&
                BuildModelPlan(source, source, model, triple, true, out var prep))
            {
                support = ModelSupport(prep!);
                return true;
            }
            model.BossModWindow=new(DowntimeIn:0);
            if(CombatBossModBlm90.Select(CombatBossModBlm90.Profile90,model,null,id=>NpcModelActionMetadata(source,id),_=>true) is
                    {Key:"TRANSPOSE" or "UMBRAL_SOUL"} idle&&
                BuildModelPlan(source,source,model,idle,true,out var idleCast)){support=ModelSupport(idleCast!);return true;}
        }
        if(UsesNinja90Rotation(source,preset)&&(model.Resource("MUDRA")>0||model.Resource("TEN_CHI_JIN")>0))return false;
        if(CombatJobCatalog.Find(source.ClassJob)?.Role!="healer")
        {
            if(NeedsSelfRecoverySupport(source)&&transport!.TryBind(source,out var self)&&SelectSelfRecoverySupportAction(source,model.Actions(),id=>NpcModelActionMetadata(source,id),
                action=>model.EffectActive(action,self!) || action.ActionId == CombatMnkEarthRules.Rule.RiddleAction && source.ClassJob == 20 &&
                    preset.Profile.Level == 90 && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
                        { Phase: "P1", SourceOwnsActions: true, SourceOwnsP1Support: true } flameFight &&
                    flameFight.LogTime(game.World) is >= 0 and < 88.62f ||
                    action.ActionId == 3552 && LocalEncounter90 != null && source.Health > source.MaxHealth * .5f &&
                        Core.EnemyActions.IncomingDamage.HasSelfFloor(source) ||
                    AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.HoldSelfRecovery(game.World, source, action.ActionId) == true)
                is{} recovery&&BuildModelPlan(source,source,model,recovery,true,out var recoveryCast))
            {support=ModelSupport(recoveryCast!);return true;}
            return false;
        }
        // Once the final swords are casting the remaining damage is execution. Healing each
        // sacrifice cannot save it. The normal damage rotation stays live through all three hits.
        if (source.ClassJob is 24 or 28 && preset.Profile.Level == 90 &&
            (game.ActiveScenario is Scenarios.Dragonsong.DragonsongRun finalRun ? finalRun.Current : game.ActiveScenario)
                is Scenarios.Dragonsong.P7DragonKing.DragonsongP7Scenario { ExecutingFinalSwords: true }) return false;
        var currentFight = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
        var rescueScenario = currentFight?.ActiveRescue;
        var rescueForecast = rescueScenario?.ForecastRescue();
        var friends=game.ActiveScenario is DsrScenario scenario?scenario.FriendlyCombatActors:
            rescueForecast is { } rescueTarget ? new[] { rescueTarget.Ally } : Array.Empty<SimEnemy>();
        var activeAkhWindow = currentFight?.AkhMornRecoveryRemaining(game.World);
        var imminentRaidwide = currentFight?.ObservesRaidwide(game.World, 8f) == true || activeAkhWindow is > 1.0f;
        var lastDamageWindow = preset.Profile.Level == 90 && (currentFight?.MeteorStrategy != null ||
            currentFight is { Phase: "P2" } && currentFight.ThordanBurnRemaining(game.World) is <= 12f ||
            currentFight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            currentFight.NidhoggBurnRemaining(game.World) is > 0 && currentFight.LogTime(game.World) >
                Scenarios.Dragonsong.DragonsongAutoAttack.Times.P3Nidhogg[^1] + 1.5f);
        var deadlineDamage=currentFight?.TwinBurnHealingCanWait(game.World) == true ||
            !imminentRaidwide && (rescueScenario?.ObservesFinalPierce==true || lastDamageWindow);
        var recoveryThreshold = PartyRecovery.Threshold(PartyRecovery.Priority,
            p1Healing && currentFight?.P1NextSupportHit(game.World) is >= 0 and <= 6 ? .95m : !p6Healing && imminentRaidwide ? .95m : .7m);
        var rescuePulses = !deadlineDamage && rescueForecast is { UnderFire: true };
        var endangeredRescue = rescueForecast is { Emergency: true } danger ? danger.Ally : null;
        var finalLead = preset.Profile.Level == 90 && source.ClassJob is 24 or 28 ? currentFight?.FinalRecoveryLead(game.World) : null;
        decimal RecoveryRatio(SimCharacter member) => p1Healing ? Scenarios.Dragonsong.DragonsongFight.P1RecoveryRatio(member) :
            finalLead != null ? Scenarios.Dragonsong.DragonsongFight.FinalRecoveryRatio(member.Health, member.ConfirmedShieldHp, member.MaxHealth, imminentRaidwide || activeAkhWindow != null) :
            LocalEncounter90 != null && game.World.Numbers?.ConfirmsIncomingDamage == true
                ? (member.Health + (decimal)member.ConfirmedShieldHp) / member.MaxHealth :
            member.Health / (decimal)member.MaxHealth;
        bool AlreadyRecovering(SimCharacter patient)
        {
            if (currentFight is { SourceOwnsActions: true } && preset.Profile.Level == 90 &&
                (HasReleasedHeal(patient, 140) || RecoveryRatio(patient) > .45m &&
                    (!imminentRaidwide || activeAkhWindow == null && !currentFight.ObservesRaidwide(game.World, 3f)) &&
                    HasPendingHeal(source, patient))) return true;
            if (LocalEncounter90 is { } local && game.World.Numbers?.ConfirmsIncomingDamage == true)
                return local.RecoveryCanWait(patient) || RoutineHealCovered(source, patient, local) ||
                    !imminentRaidwide && CanSpendBloodLilyBeforeRoutineHeal(source, model, patient, hostile);
            if (finalLead is { } lead)
            {
                var pending = !imminentRaidwide && RecoveryRatio(patient) > .45m && lead <= 7f && activeModelPlans.Any(healer => healer != source && healer.IsAlive() &&
                    healer.Casting.ActionId is 135 or 185 or 190 or 3610 && healer.Casting.TargetId == patient.GameObjectId &&
                    healer.Proxy is { Exists: true, IsCasting: true } proxy && healer.Casting.ActionId == proxy.CastActionId);
                if (pending && activeAkhWindow == null && RecoveryRatio(patient) >= .60m && lead > 2.5f) return true;
                return Scenarios.Dragonsong.DragonsongFight.FinalRecoveryCanWait(lead, RecoveryRatio(patient), pending, imminentRaidwide || activeAkhWindow != null);
            }
            if (preset.Profile.Level != 90 || source.ClassJob is not (24 or 28) || currentFight?.UsesNidhoggHealerPair != true ||
                currentFight.LogTime(game.World) is not { } now || imminentRaidwide || patient.Health <= .3m * patient.MaxHealth ||
                !NidhoggRecoveryHasAnotherGcd(now, Core.EnemyActions.DamageCheck.IsTank(patient))) return false;
            foreach (var healer in activeModelPlans)
            {
                if (healer == source || !healer.IsAlive() || healer.Proxy is not { Exists: true, IsCasting: true } proxy ||
                    healer.Casting.ActionId != proxy.CastActionId || healer.Casting.Total - proxy.CurrentCastTime > 2.5f) continue;
                if (proxy.CastActionId is 135 or 185 or 190 or 3610 && healer.Casting.TargetId == patient.GameObjectId) return true;
                if (proxy.CastActionId is 124 or 133 or 186 && NpcModelActionMetadata(healer, proxy.CastActionId) is { EffectRange: > 0 } area &&
                    Vector3.Distance(healer.Position, patient.Position) <= area.EffectRange && patient.MoveDestination == null) return true;
            }
            return false;
        }
        // After Soul Tether only Nidhogg's current tank takes unavoidable damage until the
        // closing lance. Both healers keep their scheduled party actions during this window.
        var p3Holder = preset.Profile.Level == 90 && source.ClassJob is 24 or 28 && currentFight?.UsesNidhoggHealerPair == true &&
            hostile is { BNpcBaseId: Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.Nidhogg } tetherBoss
                ? currentFight.Holder(tetherBoss) : null;
        var recoveryClock = p3Holder is { Dead: false } ? currentFight!.LogTime(game.World) : null;
        var scholarClock = preset.Profile.Level == 90 && source.ClassJob == 28 && currentFight?.UsesNidhoggHealerPair == true &&
            game.World.Party.Get(Core.Game.Party.PartyRole.RegenHealer) is SimPartyNpc { ClassJob: 24 } whm &&
            whm.IsAlive() && whm.AiEnabled ? currentFight.LogTime(game.World) : null;
        var adaptive = preset.Profile.Level == 90 && (currentFight?.SourceOwnsActions == true || LocalEncounter90 != null);
        var injured=game.World.Party.AllMembers().Concat(friends).Where(m=>!m.Dead&&m.Health>0&&m.MaxHealth>0&&
                !(activeAkhWindow is { } left && TowerRecoveryCanWait(m, left)) &&
                RecoveryRatio(m)<(rescuePulses && m is SimEnemy ? .95m : recoveryThreshold)&&(!p1Healing||!P1RecoveryDeferred(m)) && !AlreadyRecovering(m) &&
                (!adaptive || PartyRecovery.Direct(source.ClassJob).Any(id => NpcModelActionMetadata(source, id) is { } row && PartyRecovery.Reaches(source, m, row))) &&
                !NidhoggScholarRecoveryCanWait(scholarClock, m.Health / (decimal)m.MaxHealth, Core.EnemyActions.DamageCheck.IsTank(m)) &&
                !NidhoggRecoveryAfterTethersCanWait(recoveryClock, m.Health / (decimal)m.MaxHealth, ReferenceEquals(m, p3Holder), imminentRaidwide))
            .OrderBy(m=>ReferenceEquals(m,endangeredRescue) ? 0 : rescuePulses && source.ClassJob == 28 && m is SimEnemy ? 1 :
                imminentRaidwide && m is SimEnemy ? 3 : 2)
            .ThenBy(RecoveryRatio).ToArray();
        // P2-P7 White Mage with nobody injured: its lilies were never spent (3 of 3 all phase, no Blood Lily), so it cast Afflatus
        // Misery 0 times against the kills' 3 in P2 (~121k, the largest single skill gap; game run 2026-11-15 00:22). The kills' White
        // Mage spends each lily on Afflatus Rapture as it comes (7 in P2), and the Blood Lily those build buys a Misery per three.
        // Also when someone is injured but no heal was chosen for them (the other healer covers a chronically low tank): below.
        bool TryLilySpend(out DsrNpcSupportPlan? lilySupport)
        {
            lilySupport=null;
            // In this kill Rapture follows the dives and prepares Soul Tether. Use the lily at its
            // actual slot. The emergency and injury-driven branches can still spend it earlier.
            if (source.ClassJob == 24 && preset.Profile.Level == 90 && currentFight?.UsesNidhoggHealerPair == true &&
                currentFight.NextGroupHealSlot(game.World, source, 16534, 0) == null) return false;
            if (source.ClassJob == 24 && preset.Profile.Level == 90 && injured.Length == 0 &&
                (currentFight?.UntilSecondGigaflare(game.World) is > -9f and <= 39f ||
                 currentFight is { Phase: "P7", HasFinalRaidPlan90: true } && currentFight.LogTime(game.World) is >= 0f and < 67f) &&
                model.Resource("LILLIES") <= 2)
                return false;
            // Spend a discretionary lily on the upcoming move. Emergency and requested
            // healing have already had first choice, and two empty slots prevent overcap.
            if (source.ClassJob == 24 && preset.Profile.Level == 90 && injured.Length == 0 && !imminentRaidwide &&
                currentFight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                source.MoveDestination == null && model.Resource("LILLIES") == 1 &&
                Scenarios.Dragonsong.DragonsongFight.NidhoggCasterMovementIn(currentFight.LogTime(game.World)) is > 1.2f and <= 9f)
                return false;
            if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
                currentFight is { Phase: "P2" or "P5", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                !imminentRaidwide && game.World.Party.AllMembers().All(m => m.IsAlive() && m.Health > .90m * m.MaxHealth))
            {
                // Chip damage must not spend a damage GCD on an already full Blood Lily.
                // With one lily and two empty slots,
                // the next 20s recharge can also fit before the upcoming targetless interval.
                if (model.Resource("BLOOD_LILY") == 3 || model.Resource("LILLIES") == 1 &&
                    currentFight.LogTime(game.World) is { } lilyClock && lilyClock >= 0 &&
                    lilyClock < (currentFight.Phase == "P2" ? 100.3f : 92f) &&
                    currentFight.PartyPlanDowntimeIn(game.World) is > 0 and <= 20f &&
                    AnoMech.Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, source) != null)
                    return false;
            }
            if (injured.Length == 0 && model.Resource("LILLIES") == 1 && currentFight is { Phase: "P2", UltimateEndSupportPlanned: true } &&
                currentFight.LogTime(game.World) is >= 148.64f and < 164f) return false;
            if (injured.Length == 0 && currentFight is { Phase: "P5" } && currentFight.ThordanBurnRemaining(game.World) is <= 12f)
                return false;
            if (deadlineDamage || source.ClassJob != 24 || preset.Profile.Level != 90) return false;
            var lilyHeal = LocalEncounter90 != null ? OptionalEncounterLily(source, model, hostile) :
                currentFight is { SourceOwnsActions: true, Phase: not "P1" } && model.Resource("LILLIES") > 0
                    ? model.Actions(16534).FirstOrDefault(a => a.Key == "AFFLATUS_RAPTURE" && a.Ready) : null;
            if (lilyHeal == null || !BuildModelPlan(source, source, model, lilyHeal, true, out var lilyCast)) return false;
            lilySupport=ModelSupport(lilyCast!);return true;
        }
        if(injured.Length==0)return TryLilySpend(out support);
        if(!transport!.TryBind(injured[0],out var recipient))return TryLilySpend(out support);
        var holdP7Benediction = currentFight is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } &&
            !(currentFight.AkhMornTankWindow is { } akhWin && Core.EnemyActions.DamageCheck.IsTank(injured[0]) &&
                game.World.Events.Elapsed >= akhWin.Start && game.World.Events.Elapsed <= akhWin.End - 1.45f) &&
            !(currentFight.TrinityTankImpactAt - game.World.Events.Elapsed is > .62f and <= 2.4f && Core.EnemyActions.DamageCheck.IsTank(injured[0]));
        // Keep Benediction for a tank coming out of the double dive at 1 HP.
        // A lethal claw, breath or stack is handled by the explicit threat checks above.
        var holdDiveBenediction = currentFight is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } &&
            currentFight.LogTime(game.World) is >= 90f and < Scenarios.Dragonsong.P6Dragons.DragonsongP6State.PyreticEndAt &&
            injured[0].Health > .15m * injured[0].MaxHealth;
        if(!holdP7Benediction && !holdDiveBenediction && (ReferenceEquals(injured[0],endangeredRescue)||
            rescueForecast?.ReserveBenediction != true && injured[0].Health/(decimal)injured[0].MaxHealth<=.3m))
        {
            var emergency=model.Actions().FirstOrDefault(a=>a.Ready&&a.AbsoluteHealing&&
                (injured[0] is not SimEnemy||NpcModelActionMetadata(source,a.ActionId)?.CanTargetAlly==true));
            if(emergency!=null&&BuildModelPlan(source,injured[0],model,emergency,true,out var emergencyCast))
            {support=ModelSupport(emergencyCast!);return true;}
        }
        // Holmgang can leave a tank on one HP after Bladedance. Other injured party members must not hide
        // the single-target recovery while Thordan is visibly casting Ancient Quaga.
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            currentFight is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            Core.EnemyActions.DamageCheck.IsTank(injured[0]) &&
            injured[0].Health + (long)injured[0].ConfirmedShieldHp < injured[0].MaxHealth * .30 &&
            game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && e.IsAlive() &&
                e.Proxy is { IsCasting: true, CastActionId: Scenarios.Dragonsong.DragonsongConstants.ActionId.AncientQuaga }) is { } king &&
            TryPrepareDirectHealerRecovery(source, model, injured[0], out support, king.Casting.Total - king.Proxy!.CurrentCastTime)) return true;
        if (source.ClassJob == 24 && preset.Profile.Level == 90 &&
            currentFight is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            currentFight.PartyPlanHolds(game.World, source, 24, 3571) == false &&
            game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsAlive() && e.Targetable &&
                e.Proxy is { IsCasting: true, CastActionId: Scenarios.Dragonsong.DragonsongConstants.ActionId.AncientQuaga }) is { } quaga &&
            quaga.Casting.Total - quaga.Proxy!.CurrentCastTime > .8f &&
            NpcModelActionMetadata(source, 3571) is { EffectRange: > 0 } area &&
            Vector3.Distance(source.Position, quaga.Position) <= area.EffectRange + quaga.HitboxRadius &&
            injured.Any(member => !Core.EnemyActions.DamageCheck.IsTank(member) && member.Health + (long)member.ConfirmedShieldHp < .7m * member.MaxHealth &&
                Vector3.Distance(source.Position, member.Position) <= area.EffectRange) &&
            model.Actions(3571).FirstOrDefault(a => a.Ready) is { } assize && BuildModelPlan(source, quaga, model, assize, false, out var recoveryWeave))
        {
            support = ModelSupport(recoveryWeave!);
            return true;
        }
        var p1Sage = p1Healing && source.ClassJob == 40;
        var sageReserve = p1Sage ? currentFight!.P1SageReservations(game.World, source, model) : default;
        var p1Fallback = !p1Healing || P1NeedsRecoveryGcd(injured, p1Sage);
        var p6Fallback=!p6Healing||P6HealingFallbackNeeded(injured[0]);
        if(p6Healing&&p6Fallback&&source.ClassJob==28&&injured.Count(m=>m is not SimEnemy&&m.FindStatus(1917,source.GameObjectId)==null)>=3&&
            TryPrepareP6Consolation(source,model,out support))return true;
        var group = injured[0] is not SimEnemy && (adaptive ? injured.Count(m => m is not SimEnemy) : injured.Length) >= 3;
        string Choices(bool area) => (source.ClassJob,area) switch
        {
            (24,true)=>"AFFLATUS_RAPTURE MEDICA_II MEDICA",(24,false)=>"TETRAGRAMMATON AFFLATUS_SOLACE CURE_II CURE REGEN",
            (28,true)=>"INDOMITABILITY WHISPERING_DAWN SUCCOR",(28,false)=>"EXCOGITATION LUSTRATE PHYSICK",
            (33,true)=>"CELESTIAL_OPPOSITION ASPECTED_HELIOS HELIOS",(33,false)=>"EXALTATION ESSENTIAL_DIGNITY CELESTIAL_INTERSECTION ASPECTED_BENEFIC BENEFIC_II BENEFIC",
            (40,true)=>"IXOCHOLE HOLOS PHYSIS_II PROGNOSIS",(40,false)=>"DRUOCHOLE TAUROCHOLE DIAGNOSIS",_=>""
        };
        var firstSoil = preset.Profile.Level == 90 && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)
            is { Phase: "P2", SourceOwnsActions: true } soil && soil.LogTime(game.World) is >= 0f and < 58.175f;
        var ultimateEndSoil = preset.Profile.Level == 90 && currentFight is { Phase: "P2", UltimateEndSupportPlanned: true } &&
            currentFight.SoilReserved(game.World);
        var p7Soil = preset.Profile.Level == 90 && currentFight is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } &&
            currentFight.SoilReserved(game.World);
        var preserveWroth = source.ClassJob == 28 && preset.Profile.Level == 90 && currentFight is { Phase: "P6", SourceOwnsP6Healing: true } &&
            currentFight.P6ReservedAetherflow(game.World, source, model) is > 0 and var wrothStacks &&
            model.Resource("AETHERFLOW") <= wrothStacks && injured[0].Health > .3m * injured[0].MaxHealth;
        var reserveFlow = preserveWroth || injured[0].Health > .3m * injured[0].MaxHealth && ReserveSecondGigaflareFlow(source, model) || (firstSoil || ultimateEndSoil || p7Soil || injured[0].Health / (decimal)injured[0].MaxHealth > .3m) && (!p6Healing || !p6Fallback) &&
            HoldsFinalSoilStack(source, model);
        // HeelSwap owns the original Excogitation input on the new tank. An opportunistic
        // cast after Bladedance consumes its 45s cooldown before the scheduled swap.
        var reserveExcog = source.ClassJob == 28 && preset.Profile.Level == 90 &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is {Phase:"P2",SourceOwnsActions:true} swap &&
            swap.LogTime(game.World) is >= 0f and < 83f;
        // A routine Excogitation above its trigger threshold spends Recitation
        // without restoring any HP before the planned group heal.
        if (source.ClassJob == 28 && LocalEncounter90 is { } recoveryEncounter &&
            injured[0].Health >= .50m * injured[0].MaxHealth && recoveryEncounter.AssignedHit(injured[0]) is not { In: <= 5 })
            reserveExcog = true;
        var pendingCure = source.ClassJob == 28 && preset.Profile.Level == 90 &&
            (currentFight is { Phase: "P2", UltimateEndSupportPlanned: true } && currentFight.LogTime(game.World) is >= 148.64f and < 161f ||
             currentFight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
             currentFight.LogTime(game.World) is > 86f and < 109f) &&
            injured[0].Health > .5m * injured[0].MaxHealth && !imminentRaidwide &&
            modelPlans.Values.Any(plan => plan.Source.ClassJob == 24 && plan.Source.IsAlive() && activeModelPlans.Contains(plan.Source) &&
                plan.Healing && plan.Action.ActionId == 135 && ReferenceEquals(plan.Target, injured[0]));
        var otherDiveHeal = preset.Profile.Level == 90 && source.ClassJob is 24 or 28 && !imminentRaidwide &&
            currentFight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            currentFight.LogTime(game.World) is >= 30f and < 81f && !Core.EnemyActions.DamageCheck.IsTank(injured[0]) &&
            injured[0].Health > .5m * injured[0].MaxHealth && modelPlans.Values.Any(plan => plan.Source != source &&
                plan.Source.IsAlive() && activeModelPlans.Contains(plan.Source) && plan.Healing &&
                plan.Action.ActionId is 135 or 190 && ReferenceEquals(plan.Target, injured[0]));
        // After the third opening Might, Thordan starts the knight summon and does not swing
        // again before he disappears. The healers can recover the tank during that downtime.
        var deferOpeningTankCast = source.ClassJob is 24 or 28 && preset.Profile.Level == 90 && !imminentRaidwide &&
            currentFight is { Phase: "P2", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
            currentFight.LogTime(game.World) is >= 20f and < 32f &&
            injured[0] is SimPartyNpc { Role: Core.Game.Party.PartyRole.MainTank } openingTankAfterMights &&
            openingTankAfterMights.Health >= .50m * openingTankAfterMights.MaxHealth &&
            game.World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.KingThordan &&
                e.IsAlive() && e.Targetable);
        if (source.ClassJob is 24 or 28 && preset.Profile.Level == 90 &&
            currentFight is { Phase: "P3", SourceOwnsActions: true, SourceOwnsP1Support: true })
        {
            var clock = currentFight.LogTime(game.World);
            var patient = injured[0];
            var healthFraction = patient.Health / (decimal)patient.MaxHealth;
            // No tank swings between the third opening auto and the first jump. Keep instant
            // recovery available and leave two GCDs to top the tank before the dive.
            if (patient is SimPartyNpc { Role: Core.Game.Party.PartyRole.MainTank })
                deferOpeningTankCast = NidhoggOpeningRecoveryCanWait(clock, healthFraction, imminentRaidwide);
            else if (imminentRaidwide && clock is >= 30f and < 81f && !Core.EnemyActions.DamageCheck.IsTank(patient))
            {
                var covered = activeModelPlans.Any(healer => healer != source && healer.IsAlive() &&
                    healer.ClassJob is 24 or 28 or 33 && healer.Proxy is { Exists: true, IsCasting: true } proxy &&
                    healer.Casting.ActionId is 135 or 190 or 3610 && proxy.CastActionId == healer.Casting.ActionId &&
                    healer.Casting.TargetId == patient.GameObjectId);
                otherDiveHeal = NidhoggCoveredDiveHeal(currentFight.ObservesRaidwide(game.World, 3f), healthFraction, covered);
            }
        }
        var recoveryKeys = (group && adaptive && p6Fallback && p1Fallback
            ? Choices(true) + " " + Choices(false) : Choices(group)).Split(' ');
        var actions = preset.Profile.Level == 90 && source.ClassJob is 24 or 28 &&
            currentFight is { SourceOwnsActions: true, SourceOwnsP1Support: true }
            ? model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, recoveryKeys) : model.Actions();
        var p7ObservedRecovery = currentFight is { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true };
        var untilGiga2 = p7ObservedRecovery ? currentFight!.UntilSecondGigaflare(game.World) : null;
        var holdGiga2Indom = untilGiga2 is > -4.0f and <= 19f;
        var holdGiga2Lilies = untilGiga2 is > 2.5f and <= 19f;
        var selected=recoveryKeys.Where(key=>!reserveExcog||key!="EXCOGITATION")
            .Where(key => key != "AFFLATUS_SOLACE" || !HoldLastGroupLily(source, model, float.PositiveInfinity))
            .Where(key=>!deferOpeningTankCast || key is not ("PHYSICK" or "CURE_II" or "CURE"))
            .Where(key=>!pendingCure||key!="PHYSICK")
            .Where(key => !otherDiveHeal || key is not ("CURE" or "CURE_II" or "PHYSICK"))
            .Where(key => !reserveFlow || key is not ("EXCOGITATION" or "LUSTRATE" or "INDOMITABILITY") ||
                LocalEncounter90 != null && key != "LUSTRATE" && model.Resource("RECITATION") > 0)
            .Where(key => key is not ("SUCCOR" or "INDOMITABILITY" or "AFFLATUS_RAPTURE") ||
                LocalEncounter90?.DeferAreaRecovery(source, key switch { "SUCCOR" => 186u, "INDOMITABILITY" => 3583u, _ => 16534u },
                    float.PositiveInfinity) != true)
            .Where(key => !holdGiga2Indom || key is not ("INDOMITABILITY" or "LUSTRATE" or "EXCOGITATION"))
            .Where(key => !holdGiga2Lilies || key != "AFFLATUS_RAPTURE" || model.Resource("LILLIES") > 2)
            .Select(key=>actions.FirstOrDefault(a=>a.Key==(actions.FirstOrDefault(raw=>raw.Key==key)?.ResolvedKey??key)&&a.Ready)).OfType<CombatJobModelAction>().Where(a=>
            !sageReserve.Holds(a.ActionId) &&
            (!deadlineDamage||injured[0].Health/(decimal)injured[0].MaxHealth<=.3m||a.Kind=="ability")&&
            (p6Fallback||a.Kind=="ability"&&a.CooldownKey!="cd_GCD"&&a.SecondaryCooldownKey!="cd_GCD")&&
            (p1Fallback||a.Kind=="ability"&&a.CooldownKey!="cd_GCD"&&a.SecondaryCooldownKey!="cd_GCD"&&CanWeaveP1Support(P6GcdRemaining(model),P1SupportDowntime()))&&
            (injured[0] is not SimEnemy||NpcModelActionMetadata(source,a.ActionId)?.CanTargetAlly==true)&&!model.EffectActive(a,recipient!));
        foreach (var candidate in selected)
        {
            if (adaptive)
            {
                if (!PartyRecovery.Fits(candidate, source, game.World.Events.Elapsed, float.PositiveInfinity) ||
                    NpcModelActionMetadata(source, candidate.ActionId) is not { } row) continue;
                if (candidate.AoeHeal && row.IsSelfCenteredCircle)
                {
                    if (Vector3.Distance(source.Position, injured[0].Position) > row.EffectRange ||
                        injured.Count(m => m is not SimEnemy && Vector3.Distance(source.Position, m.Position) <= row.EffectRange) < 2) continue;
                }
                else if (!candidate.AoeHeal && !PartyRecovery.Reaches(source, injured[0], row)) continue;
            }
            if (DeferScholarSpell(source, injured[0], candidate.ActionId)) continue;
            if (BuildModelPlan(source, injured[0], model, candidate, true, out var cast, observedGroupRecovery: p7ObservedRecovery))
            {
                support = ModelSupport(cast!);
                return true;
            }
            if (!adaptive) break;
        }
        if (adaptive && hostile == null &&
            RecoveryThinAir(source, model, injured[0], id => NpcModelActionMetadata(source, id)) is { } free &&
            BuildModelPlan(source, source, model, free, true, out var recoveryAir))
        {
            support = ModelSupport(recoveryAir!);
            return true;
        }
        return TryLilySpend(out support);
    }
    private bool TryPrepareNidhoggFairy(SimPartyNpc source, CombatJobModelBridge model, float clock, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        var tank = world.Party.Get(Core.Game.Party.PartyRole.MainTank);
        SimCharacter target = source;
        uint id;
        if (clock is >= 27f and < 30.3f && model.Actions(25868).Any(action => OriginalP1ReferenceAction(action, false)))
            id = 25868; // Cover the first two jump waves and their tower soaks.
        else if (clock is >= 37f and < 43f && model.Summons.Any(pet => pet.PetRow == 6 && pet.State == "ready"))
            id = 16545; // Seraph covers the second and third jump waves.
        else if (clock is >= 39.8f and < 46.8f or >= 51.2f and < 57.9f &&
                 model.Summons.Any(pet => pet.PetRow == 15 && pet.State == "ready") &&
                 world.Party.ActiveMembers().Count(member => member.IsAlive() && member.FindStatus(1917, source.GameObjectId) == null) >= 3)
            id = 16546;
        else if (clock is >= 30f and < 36f or >= 71f and < 84f &&
                 world.Party.ActiveMembers().Count(member => member.IsAlive() && member.MaxHealth > 0 && member.Health < .85m * member.MaxHealth) >= 2 &&
                 model.Summons.Any(pet => pet.PetRow == 6 && pet.State == "ready") &&
                 model.Actions(16543).Any(action => OriginalP1ReferenceAction(action, false)))
            id = 16543;
        else if (clock is >= 90f and < 101f && model.Resource("AETHERFLOW") == 0 &&
                 model.Summons.Any(pet => pet.PetRow == 6 && pet.State == "ready") &&
                 model.Actions(3587).Any(action => OriginalP1ReferenceAction(action, false)))
            id = 3587;
        else if (clock is >= 4f and < 14f or >= 60f and < 66f or >= 85f and < 102f &&
                 tank is { MaxHealth: > 0 } && tank.IsAlive() && model.Resource("FAERIE_GAUGE") >= 10 &&
                 model.Resource("FEY_UNION") == 0 && model.Summons.Any(pet => pet.PetRow == 6 && pet.State == "ready"))
        { id = 7437; target = tank; }
        else return false;
        if (model.Actions(id).FirstOrDefault(action => action.ActionId == id && OriginalP1ReferenceAction(action, false)) is not { } selected ||
            !BuildModelPlan(source, target, model, selected, true, out var cast)) return false;
        var context = world.DamageContext;
        var phase = Scenarios.Dragonsong.DragonsongFight.Of(world)!;
        var generation = phase.PhaseGeneration;
        modelPlans[cast!] = modelPlans[cast!] with { ConfirmAtRelease = true, Valid = () =>
            ReferenceEquals(Scenarios.Dragonsong.DragonsongFight.Of(world), phase) && phase.PhaseGeneration == generation &&
            world.DamageContext == context && source.IsAlive() && target.IsAlive() };
        support = ModelSupport(cast!);
        return true;
    }

    private bool TryPrepareKingChain(SimPartyNpc source, CombatJobModelBridge model,
        Scenarios.Dragonsong.DragonsongFight fight, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        var final = fight.Phase == "P7";
        if (!final && fight.PartyPlanHolds(world, source, source.ClassJob, 7436) != false)
        {
            // One missed first-return weave can still share the live BRD/DRG burst. Limit drift
            // to three GCDs after the reservation so Chain can return inside the next P6 slot.
            if (fight.LogTime(world) is not { } now ||
                AnoMech.Scenarios.Dragonsong.DragonsongFight.PartyPlanHold("P5", now - 7.5f,
                    AnoMech.Scenarios.Dragonsong.DragonsongFight.PartyPlanSeatOf(world, source), source.ClassJob, 7436) != false ||
                !source.ActiveStatuses.Any(status => status.IsActive && status.RemainingTime > 0 && status.StatusId is 141 or 2964 or 786)) return false;
        }
        var gcd = CombatDragonsongP1Offense.GcdRemaining(model);
        var king = final ? Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.DragonKingThordan :
            Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.KingThordanP5;
        if (!(final && gcd == 0) && !CombatDragonsongP1Offense.OriginalAbilityFits("SCH", "CHAIN_STRATAGEM", gcd) ||
            world.Party.AllMembers().Any(member => member.IsAlive() && member.Health <= (final ? .5m : .3m) * member.MaxHealth) ||
            Scenarios.Dragonsong.DragonsongPartyCombat.Target(world, source) is not { } boss || boss.BNpcBaseId != king ||
            model.Actions(7436).FirstOrDefault(a => a.Key == "CHAIN_STRATAGEM" && a.Ready) is not { } chain ||
            !CombatDragonsongP1Offense.CanSubmit(chain, NpcModelActionMetadata(source, 7436), source.Position,
                source.HitboxRadius, boss.Position, boss.HitboxRadius, false) ||
            !BuildModelPlan(source, boss, model, chain, false, out var cast)) return false;
        support = ModelSupport(cast!);
        return true;
    }

    // A grown blue orb can cost a healer about 40k. While several seats are hurt the
    // group-heal list can be between its planned casts. Cover the endangered red seat
    // before it can be picked, using the observed post-mitigation dive damage by role.
    private bool TryPrepareRaidwideRecovery(SimPartyNpc source, CombatJobModelBridge model, SimCharacter[] patients, out DsrNpcSupportPlan? support, bool splitParty = false, float timeToImpact = float.PositiveInfinity, bool coverFirst = false)
    {
        support = null;
        if (patients.Length >= 2)
        {
            uint[] groupHeals = source.ClassJob == 24 ? (splitParty ? [16534, 131, 124] : [16534, 131]) : [3583, 186];
            var p7ReservedSoil = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
                { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } p7 && p7.SoilReserved(game.World);
            var untilSecondFlare = p7ReservedSoil ? AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.UntilSecondGigaflare(game.World) : null;
            var holdGigaflare2Indom = untilSecondFlare is > -4.0f and <= 19f;
            var holdGigaflare2Lilies = untilSecondFlare is > 2.5f and <= 19f;
            foreach (var id in groupHeals)
            {
                if (id == 3583 && (holdGigaflare2Indom || model.Resource("RECITATION") == 0 && (p7ReservedSoil || patients.All(m => m.Health > .3m * m.MaxHealth)) &&
                    (ReserveSecondGigaflareFlow(source, model) || HoldsFinalSoilStack(source, model)))) continue;
                if (id == 16534 && holdGigaflare2Lilies && model.Resource("LILLIES") <= 2) continue;
                if (NpcModelActionMetadata(source, id) is not { EffectRange: > 0 } healArea ||
                    model.Actions(id).FirstOrDefault(a => a.Ready && a.CastSeconds + .98f < timeToImpact && (a.CastSeconds == 0 || source.MoveDestination == null)) is not { } heal)
                    continue;
                var center = id == 131 ? patients[0] : source;
                if (id == 131 && splitParty)
                {
                    center = patients.Where(m => (!coverFirst || Vector3.Distance(m.Position, patients[0].Position) <= healArea.EffectRange) && Vector3.Distance(source.Position, m.Position) <=
                            healArea.EffectiveRange + m.HitboxRadius + source.HitboxRadius)
                        .MaxBy(m => patients.Count(other => Vector3.Distance(m.Position, other.Position) <= healArea.EffectRange)) ?? source;
                }
                if (id == 131 && Vector3.Distance(source.Position, center.Position) > healArea.EffectiveRange + center.HitboxRadius + source.HitboxRadius) continue;
                if (coverFirst && Vector3.Distance(center.Position, patients[0].Position) > healArea.EffectRange) continue;
                if (patients.Count(member => Vector3.Distance(center.Position, member.Position) <= healArea.EffectRange) >= 2 &&
                    BuildModelPlan(source, center, model, heal, true, out var groupCast, observedGroupRecovery: splitParty))
                {
                    support = ModelSupport(groupCast!);
                    return true;
                }
            }
        }
        foreach (var member in patients)
            if (TryPrepareDirectHealerRecovery(source, model, member, out support, timeToImpact)) return true;
        return false;
    }

    private bool TryPrepareTrinityTankRecovery(SimPartyNpc source, CombatJobModelBridge model, float timeToImpact, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (timeToImpact <= 0 || game.World.Numbers is not { } numbers || transport == null) return false;
        var boss = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsAlive() &&
            e.BNpcBaseId == Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.DragonKingThordan);
        if (boss == null) return false;
        var holder = Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.Holder(boss);
        var (ranks, catcher) = Scenarios.Dragonsong.P7DragonKing.DragonsongP7Scenario.TrinityTargets(game.World, boss, holder);
        double Margin(SimCharacter target)
        {
            var isTank = Core.EnemyActions.DamageCheck.IsTank(target);
            var raw = ReferenceEquals(target, catcher) ? Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P7",
                Scenarios.Dragonsong.DragonsongConstants.ActionId.TrinityBoth)!.Value.LostFor(target) : 0u;
            if (ranks.Contains(target))
            {
                var resistance = ReferenceEquals(target, ranks[0])
                    ? Scenarios.Dragonsong.DragonsongConstants.StatusId.DarkResistanceDown
                    : Scenarios.Dragonsong.DragonsongConstants.StatusId.LightResistanceDown;
                var status = target.FindStatus(resistance);
                raw += Scenarios.Dragonsong.DragonsongActions.TrinityTankHit(resistance,
                    status != null && status.RemainingTime > timeToImpact ? status.Stacks : 0);
            }
            var damage = raw * numbers.HpScale(target) * (1f + Core.EnemyActions.IncomingDamage.Variance);
            foreach (var id in target.ActiveStatusSnapshot.Where(s => s.RemainingTime > timeToImpact).Select(s => s.StatusId).Distinct())
            {
                if (id is 82 or 1836 || Core.EnemyActions.IncomingDamage.GivesHpFloor(id)) return double.PositiveInfinity;
                if (isTank && Core.UserActions.Mitigation.ByStatusId.TryGetValue(id, out var mitigation)) damage *= 1f - mitigation.Damage;
            }
            var shield = transport.TryBind(target, out var token) ? transport.ExactShieldHp(token!, game.World.Events.Elapsed + timeToImpact) : 0;
            return target.Health + (long)shield - Math.Ceiling(damage);
        }
        var candidates = game.World.Party.ActiveMembers().Where(t => t.IsAlive() && t.MaxHealth > 0 &&
            (ranks.Contains(t) || ReferenceEquals(t, catcher)));
        var ranked = candidates
            .Select(t => (Tank: t, Margin: Margin(t))).Where(t => t.Margin <= .22 * t.Tank.MaxHealth)
            .OrderBy(t => t.Margin / t.Tank.MaxHealth).ToArray();
        if (ranked.Length == 0) return false;
        var tanks = ranked.Select(t => t.Tank).ToArray();
        if (TryPrepareRaidwideRecovery(source, model, tanks, out support, splitParty: true, timeToImpact: timeToImpact, coverFirst: true))
            return true;
        return ranked[0].Margin <= .04 * ranked[0].Tank.MaxHealth &&
            (timeToImpact <= 2.2f || ranked[0].Tank.Health <= .38m * ranked[0].Tank.MaxHealth) &&
            TryPrepareEmergencyBenediction(source, model, ranked[0].Tank, timeToImpact, out support);
    }

    private static bool ProtectedByInvulnerability(SimCharacter member, float minRemaining)
        => member.ActiveStatusSnapshot.Any(s => s.RemainingTime > minRemaining &&
            (s.StatusId is 82 or 1836 || Core.EnemyActions.IncomingDamage.GivesHpFloor(s.StatusId)));

    // A tank at the Holmgang floor can still look like the most urgent patient
    // on every hit. Check the remaining train, including its last short interval.
    private static bool TowerRecoveryCanWait(SimCharacter member, float windowRemaining)
        => windowRemaining > 1f && Core.EnemyActions.DamageCheck.IsTank(member) &&
            ProtectedByInvulnerability(member, Math.Min(windowRemaining, 2.8f));

    private bool TryPrepareAkhMornTankRecovery(SimPartyNpc source, CombatJobModelBridge model, float windowRemaining, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (windowRemaining <= 0 || transport == null) return false;
        var now = game.World.Events.Elapsed;
        double EffectiveRatio(SimCharacter member)
        {
            var shield = transport.TryBind(member, out var token) ? transport.ExactShieldHp(token!, now + .5f) : 0;
            return (member.Health + (double)shield) / member.MaxHealth;
        }
        if (source.ClassJob == 28 && CanWeaveP1Support(P6GcdRemaining(model)))
        {
            uint fairyId = model.Summons.Any(pet => pet.PetRow == 15 && pet.State == "ready") &&
                    game.World.Party.ActiveMembers().Count(m => m.IsAlive() && m.FindStatus(1917, source.GameObjectId) == null) >= 3
                ? 16546u
                : windowRemaining > 4.5f && model.Summons.Any(pet => pet.PetRow == 6 && pet.State == "ready") ? 16545u : 0u;
            if (fairyId != 0 && model.Actions(fairyId).FirstOrDefault(a => a.ActionId == fairyId && OriginalP1ReferenceAction(a, false)) is { } fairy &&
                BuildModelPlan(source, source, model, fairy, true, out var fairyCast))
            {
                var context = game.World.DamageContext;
                var phase = Scenarios.Dragonsong.DragonsongFight.Of(game.World);
                var generation = phase?.PhaseGeneration ?? 0;
                modelPlans[fairyCast!] = modelPlans[fairyCast!] with
                {
                    ConfirmAtRelease = true,
                    Valid = () => ReferenceEquals(Scenarios.Dragonsong.DragonsongFight.Of(game.World), phase) &&
                        (phase?.PhaseGeneration ?? 0) == generation && game.World.DamageContext == context && source.IsAlive()
                };
                support = ModelSupport(fairyCast!);
                return true;
            }
        }
        bool CoveredByOtherHealer(SimCharacter tank) =>
            modelPlans.Values.Any(plan => plan.Source != source && activeModelPlans.Contains(plan.Source) &&
                plan.Source.IsAlive() && plan.Healing && ReferenceEquals(plan.Target, tank) &&
                plan.Action.ActionId is 135 or 130 or 140 or 3570 or 16531 or 185 or 189 or 190 or 3610 or 3594) ||
            game.World.Party.ActiveMembers().OfType<SimPartyNpc>().Any(other => other != source && other.IsAlive() &&
                other.ClassJob is 24 or 28 or 33 or 40 && other.Casting.IsCasting &&
                other.Casting.TargetId == tank.GameObjectId &&
                other.Casting.ActionId is 135 or 130 or 185 or 190 or 3610);

        // Scholar pre-shields unshielded tanks before Hit 1; pure healers (WHM/AST) wait until actual HP is missing so they do not waste a 2.5s GCD overhealing at 100% HP right as Hit 1 lands.
        bool NeedsTankHeal((SimCharacter Tank, double Ratio, bool Covered) entry)
        {
            if (source.ClassJob is 28 or 40 && windowRemaining > 2.8f && !entry.Tank.HasStatus(297))
                return entry.Ratio < 1.08;
            return entry.Tank.Health < entry.Tank.MaxHealth * .90m || entry.Ratio < .88;
        }

        var patients = game.World.Party.ActiveMembers()
            .Where(m => m.IsAlive() && m.MaxHealth > 0 && !TowerRecoveryCanWait(m, windowRemaining)).ToArray();
        var endangered = patients.Where(Core.EnemyActions.DamageCheck.IsTank)
            .Select(t => (Tank: t, Ratio: EffectiveRatio(t), Covered: CoveredByOtherHealer(t)))
            .Where(NeedsTankHeal)
            .OrderBy(t => t.Ratio)
            .ToArray();
        // The inward move after Flames can leave time for just one stationary heal
        // before the last repeat. Pair Recitation with Excogitation during the move
        // without borrowing Soil's stack or the next Gigaflare deployment.
        if (source.ClassJob == 28 && windowRemaining > 2.8f && endangered.Length > 0 &&
            endangered[0] is { Ratio: < .70, Tank: var exposed } &&
            (source.MoveDestination != null || model.Resource("RECITATION") > 0) &&
            Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.UntilSecondGigaflare(game.World) is > 101f &&
            (model.Resource("AETHERFLOW") == 0 || HoldsFinalSoilStack(source, model)) &&
            model.Resource("EXCOGITATION") == 0 && exposed.FindStatus(1220, source.GameObjectId) == null &&
            model.SecondsToNextCharge("cd_EXCOGITATION") <= 0 &&
            NpcModelActionMetadata(source, 7434) is { CanTargetParty: true } row &&
            Vector3.Distance(source.Position, exposed.Position) <= row.EffectiveRange + source.HitboxRadius + exposed.HitboxRadius)
        {
            var primed = model.Resource("RECITATION") > 0;
            var id = primed ? 7434u : 16542u;
            if (model.Actions(id).FirstOrDefault(a => OriginalP1ReferenceAction(a, false)) is { } ability &&
                BuildModelPlan(source, primed ? exposed : source, model, ability, true, out var cast))
            {
                support = ModelSupport(cast!);
                return true;
            }
        }
        // Do not spend 180s Benediction after the final tower hit has already resolved (windowRemaining <= 1.45s; End is TowerAt[^1] + 1.2s).
        if (windowRemaining > 1.45f && endangered.Length > 0 &&
            (endangered[0].Ratio < .46 || endangered[0].Tank.Health < endangered[0].Tank.MaxHealth * .46m) &&
            TryPrepareEmergencyBenediction(source, model, endangered[0].Tank, Math.Max(1.2f, windowRemaining), out support))
            return true;
        // East and West 3-man towers sit up to 17.3y apart (> 15y Medica/Indom/Succor radius) during Flames of Ascalon;
        // each healer must rescue its own local 3-man tower before later hits turn lethal.
        var localTowerWounded = windowRemaining > 1.35f
            ? patients.Where(m => Vector3.Distance(source.Position, m.Position) <= 15f &&
                    (EffectiveRatio(m) < .65 || m.Health < m.MaxHealth * .63m))
                .OrderBy(m => EffectiveRatio(m))
                .ToArray()
            : [];
        if (localTowerWounded.Length >= 2 &&
            (endangered.Length == 0 || endangered[0].Ratio >= .50 || localTowerWounded[0].Health < localTowerWounded[0].MaxHealth * .42m) &&
            TryPrepareRaidwideRecovery(source, model, localTowerWounded, out support, splitParty: true, timeToImpact: Math.Max(3.5f, windowRemaining)))
            return true;
        var partyWounded = windowRemaining > 1.35f
            ? patients.Where(m => EffectiveRatio(m) < .58 || m.Health < m.MaxHealth * .56m)
                .OrderBy(m => EffectiveRatio(m))
                .ToArray()
            : [];
        if (partyWounded.Length >= 3 &&
            (endangered.Length == 0 || endangered[0].Ratio >= .66 || partyWounded[0].Health < partyWounded[0].MaxHealth * .44m) &&
            TryPrepareRaidwideRecovery(source, model, partyWounded, out support, splitParty: true, timeToImpact: Math.Max(3.5f, windowRemaining)))
            return true;
        if (endangered.Length == 0) return false;
        // Split single-target heals across both tanks when one healer is already casting on the lower tank,
        // unless that tank is below 32% effective HP and needs immediate overlapping recovery.
        foreach (var (tank, _, _) in endangered.OrderBy(t => t.Covered && t.Ratio >= .32).ThenBy(t => t.Ratio))
            if (TryPrepareDirectHealerRecovery(source, model, tank, out support, Math.Max(3.5f, windowRemaining)))
                return true;
        return false;
    }

    private bool TryPrepareEmergencyBenediction(SimPartyNpc source, CombatJobModelBridge model, SimCharacter target, float timeToImpact, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (source.ClassJob != 24 || timeToImpact <= .62f || NpcModelActionMetadata(source, 140) is not { CanTargetParty: true } row ||
            Vector3.Distance(source.Position, target.Position) > row.EffectiveRange + source.HitboxRadius + target.HitboxRadius ||
            model.Actions(140).FirstOrDefault(a => a.Ready && a.AbsoluteHealing) is not { } instant ||
            !BuildModelPlan(source, target, model, instant, true, out var cast)) return false;
        support = ModelSupport(cast!);
        return true;
    }

    private static bool IsEyeDirectHeal(uint id) => id is 135 or 185 or 190 or 189 or 3570 or 16531;

    private bool TryPrepareMirageRecovery(SimPartyNpc source, CombatJobModelBridge model, float clock, out DsrNpcSupportPlan? support)
    {
        support = null;
        var dives = Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState.DiveAt;
        var swings = Scenarios.Dragonsong.DragonsongAutoAttack.Times.P4Eyes;
        if (clock < Scenarios.Dragonsong.P4Eyes.DragonsongP4EyesState.BlueReadyAt || clock >= swings[^1] + 1f) return false;
        var fight = Scenarios.Dragonsong.DragonsongFight.Of(game.World)!;
        const uint eye = Scenarios.Dragonsong.DragonsongAutoAttack.Id.Eye;
        const uint mirage = Scenarios.Dragonsong.DragonsongConstants.ActionId.MirageDiveAoe;
        var swing = Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P4", eye)!.Value;
        var dive = Scenarios.Dragonsong.DragonsongNumbers.Unmitigated("P4", mirage)!.Value;
        var now = game.World.Events.Elapsed;
        var threats = new List<(SimCharacter Seat, float Remaining, decimal Margin, bool Covered)>();
        var eyes = game.World.Children.OfType<SimEnemy>().Where(enemy => enemy.BNpcBaseId is
            Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.LeftEye or Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.RightEye).ToArray();
        var swingTargets = eyes.Where(enemy => enemy.IsAlive() && enemy.Targetable).Select(enemy => fight.Holder(enemy) ?? game.World.Party.Get(
            enemy.BNpcBaseId == Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId.LeftEye ? Core.Game.Party.PartyRole.OffTank : Core.Game.Party.PartyRole.MainTank)).ToArray();
        var nextDive = dives.FirstOrDefault(at => at > clock, float.PositiveInfinity);
        foreach (var seat in game.World.Party.ActiveMembers().Where(m => m.IsAlive() && m.Health < m.MaxHealth))
        {
            var hits = fight.PendingHits(seat, now).ToList();
            var eyeCount = eyes.Length == 0 ? (Core.EnemyActions.DamageCheck.IsTank(seat) ? 1 : 0) : swingTargets.Count(target => target == seat);
            foreach (var at in swings.Where(at => at > clock && at <= clock + 6.4f))
                for (int i = 0; i < eyeCount; i++) hits.Add((eye, at - clock + 1f));
            if (seat.HasStatus(Scenarios.Dragonsong.DragonsongConstants.StatusId.Clawbound) && float.IsFinite(nextDive))
                hits.Add((mirage, nextDive - clock + 1f));
            decimal total = 0;
            foreach (var (action, remaining) in hits.OrderBy(hit => hit.Remaining))
            {
                var hit = action == eye ? swing : dive;
                var raw = hit.TankDirect && Core.EnemyActions.DamageCheck.IsTank(seat) ? hit.Tank : hit.LostFor(seat);
                // Keep the long lead for a red seat already below one dive. It has other healing
                // opportunities before a distant dive, so do not carry the whole swing window into it.
                if (remaining > 7.4f) total = 0;
                total += raw * (1m + (decimal)Core.EnemyActions.IncomingDamage.Variance);
                var shields = transport != null && transport.TryBind(seat, out var token) ? transport.ExactShieldHp(token!, now + remaining) : 0;
                var margin = seat.Health + (decimal)shields - total;
                if (margin > 0) continue;
                var covered = fight.AnotherEyeHealIncoming(source, seat, now) || modelPlans.Values.Any(plan =>
                    plan.Source != source && activeModelPlans.Contains(plan.Source) && plan.Source.IsAlive() &&
                    plan.Target == seat && plan.Healing && IsEyeDirectHeal(plan.Action.ActionId));
                threats.Add((seat, remaining, margin, covered));
                break;
            }
        }
        var ordered = threats.OrderBy(t => t.Covered).ThenBy(t => t.Remaining).ThenBy(t => t.Margin).ToArray();
        var urgent = ordered.Where(t => !t.Covered && t.Remaining <= 7.4f).ToArray();
        if (urgent.Length >= 2 && TryPrepareRaidwideRecovery(source, model, urgent.Select(t => t.Seat).ToArray(),
                out support, splitParty: true, timeToImpact: urgent[0].Remaining, coverFirst: true)) return true;
        foreach (var threat in ordered)
            if (TryPrepareDirectHealerRecovery(source, model, threat.Seat, out support, threat.Remaining)) return true;
        return false;
    }

    private bool TryPrepareDirectHealerRecovery(SimPartyNpc source, CombatJobModelBridge model, SimCharacter recipient, out DsrNpcSupportPlan? support, float timeToImpact = float.PositiveInfinity)
    {
        support = null;
        uint[] heals = source.ClassJob == 28 ? [189, 185, 190] : [3570, 16531, 135];
        foreach (var id in heals)
        {
            var p7ReservedSoil = AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
                { Phase: "P7", SourceOwnsActions: true, HasFinalRaidPlan90: true } p7 && p7.SoilReserved(game.World);
            if (id == 189 && (p7ReservedSoil || recipient.Health > .3m * recipient.MaxHealth) &&
                (ReserveSecondGigaflareFlow(source, model) || HoldsFinalSoilStack(source, model))) continue;
            if (NpcModelActionMetadata(source,id) is not { CanTargetParty: true } metadata || recipient is SimEnemy && !metadata.CanTargetAlly ||
                Vector3.Distance(source.Position,recipient.Position) > metadata.EffectiveRange + source.HitboxRadius + recipient.HitboxRadius ||
                model.Actions(id).FirstOrDefault(a => a.Ready && a.CastSeconds + .98f < timeToImpact && (a.CastSeconds == 0 || source.MoveDestination == null)) is not { } heal ||
                !BuildModelPlan(source,recipient,model,heal,true,out var cast)) continue;
            support = ModelSupport(cast!);
            return true;
        }
        return false;
    }

    private bool PressModelPlan(ModelPlan plan)
    {
        if (plan.Manual is { } manual) return manual.Press(plan.Model, plan.Sequence);
        var targets = plan.Targets;
        if (plan.HostileInput is { } metadata)
        {
            if (!transport!.TryBind(plan.Target, out var primary) || primary != targets[0]) return false;
            targets = plan.Model.ReachableHostileTargets(primary!, EncounterAreaTokens(plan.Source, plan.Target, metadata, liveHostileCircle: true), metadata);
            if (targets.Count == 0) return false;
        }
        return plan.Model.Press(plan.Action.Key, plan.Sequence, targets,
            plan.Healing, true, plan.Friends, groundPosition: plan.GroundPosition,
            redMageSwordId: plan.Action.ActionId is >= 45960 and <= 45962 ? plan.Action.ActionId : null);
    }

    private bool BeginModel(SimPartyNpc source,DsrNpcCastPlan plan)
    {
        if (source.ResurrectionActionLocked) return false;
        if(!modelPlans.TryGetValue(plan,out var prepared)||prepared.Source!=source||!activeModelPlans.Add(source))return false;
        try{if(prepared.Valid?.Invoke()!=false&&(prepared.ConfirmAtRelease||PressModelPlan(prepared)))return true;}
        catch(Exception error){ReportNpcGap(source,prepared.Target,plan.ActionId,"Source input stopped without fallback: "+error.Message);}
        activeModelPlans.Remove(source);return false;
    }
    private bool ResolveModel(SimPartyNpc source,SimCharacter target,DsrNpcCastPlan plan)
    {
        if (!modelPlans.TryGetValue(plan, out var prepared) || prepared.Source != source) return false;
        if (source.ResurrectionActionLocked || prepared.Target != target) { CancelModel(source, plan); return false; }
        modelPlans.Remove(plan);
        if (!activeModelPlans.Remove(source)) return false;
        var resolved=false;
        try
        {
            if(prepared.Valid?.Invoke()==false)return false;
            if(prepared.ConfirmAtRelease&&!(PressModelPlan(prepared)))return false;
            resolved=prepared.Model.CompleteInput(prepared.Sequence);
            return resolved;
        }
        finally
        {
            if(resolved)
            {
                ConfirmEncounterAbility(source, target, prepared.Model, prepared.Sequence, prepared.Action.ActionId);
                var fight=AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World);
                if (fight is { Phase: "P4", SourceOwnsActions: true, SourceOwnsP1Support: true } &&
                    prepared.Healing && IsEyeDirectHeal(prepared.Action.ActionId))
                    fight.ReleasedEyeHeal(source, target, game.World.Events.Elapsed);
                prepared.ConfirmGroupHeal?.Invoke();
                // Tetragrammaton resolves before its HP change reaches the party snapshot.
                if (fight?.Phase == "P1" && prepared.Healing && prepared.Action.ActionId == 3570)
                    p1PendingTankHeal = (target, game.World.Events.Elapsed + .65f);
                rotationTrace.Add(new(game.World.Events.Elapsed,fight?.Phase??"",source.EntityId,source.ClassJob,
                    prepared.Action.ResolvedKey??prepared.Action.Key,prepared.Action.ActionId,prepared.Action.Kind,
                    prepared.Action.Kind!="ability",prepared.Healing));
            }
            prepared.OnResolved?.Invoke(resolved);
        }
    }
    private void CancelModel(SimPartyNpc source,DsrNpcCastPlan plan)
    {
        if(!modelPlans.Remove(plan,out var prepared)||prepared.Source!=source)return;if(activeModelPlans.Remove(source)&&!prepared.ConfirmAtRelease&&!prepared.Model.Faulted)prepared.Model.CancelInput(prepared.Sequence);
        prepared.OnResolved?.Invoke(false);
    }
    // True on the frame the job models advanced as a batch (the frame's heavy engine work).
    private bool modelsAdvancedThisFrame;
    private void TickModels(double now)
    {
        modelsAdvancedThisFrame = false;
        TickFixedDragoonPlans();
        dragonsongCombat?.CancelUnavailable(game.World);
        TickShieldFeedback();
        var seconds=now-previousModelTime;
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > 30)
        {
            if (RoomCombatPeer && Plugin.Multiplayer?.IsLan == true)
            {
                // Keep the original clock through a short correction. Never replace a running
                // job with a fresh, fully charged model after a long interruption.
                if (!double.IsFinite(seconds) || seconds is < -1 or > 30)
                    playerModelFailure ??= "联机战斗时钟中断，请返回准备区重开。";
                return;
            }
            previousModelTime = now;
            if (DragonsongFight && ConfirmedPracticeProfile is { Level: 90 })
                game.World.Fail("Dragonsong combat clock discontinuity; the pull cannot be scored.", freeze: true);
            else ClearModels();
            return;
        }
        AdvanceSelectedPlayerClock(now);
        // Source timers advance by elapsed time; snapshots need not serialize at display frame rate.
        if (seconds < CombatAutomaticInput.ModelBatchSeconds - 1e-6)
        {
            if (playerModelClock == null && playerModelFailure == null && playerModel is { } player &&
                SharedPlayerRun && player.EventDue(now - ModelWorldTime(player)))
            {
                var elapsed = now - ModelWorldTime(player);
                incomingModelWorldTimes[player] = now;
                try { AdvancePlayerModel(elapsed); }
                catch (Exception error) { playerModelFailure = error.Message; }
            }
            if (DragonsongFight && Plugin.Multiplayer is { IsHost: true } room)
                foreach (var (actor, model) in liveJobModels)
                {
                    if (!room.IsManualRoomSeat(actor)) continue;
                    var elapsed = now - ModelWorldTime(model);
                    if (!model.EventDue(elapsed)) continue;
                    incomingModelWorldTimes[model] = now;
                    try
                    {
                        AdvanceNpcClock(actor, model, elapsed);
                        SynchronizeNpcModelMana(actor, model);
                    }
                    catch (Exception error) { ReportNpcGap(actor, actor, 0, "Manual seat event stopped: " + error.Message); }
                }
            return;
        }
        modelsAdvancedThisFrame = liveJobModels.Count > 0;
        var party = ModelParty();
        if (party.Count > 0)
        {
            foreach (var model in liveJobModels.Values.Where(candidate => !candidate.Faulted)) model.SetFriendlyParty(party);
            if (playerModel is { Faulted: false }) playerModel.SetFriendlyParty(party);
        }
        TickIncomingFeedback();
        previousModelTime=now;
        foreach(var (actor,model) in liveJobModels.ToArray())
        {
            if(model.Faulted)continue;
            try
            {
                var elapsed = incomingModelWorldTimes.TryGetValue(model, out var advanced) ? now - advanced : seconds;
                if (elapsed < 0 || elapsed > 30) throw new InvalidOperationException("NPC source time changed after incoming confirmation.");
                AdvanceNpcClock(actor, model, elapsed);
                incomingModelWorldTimes.Remove(model);
                SynchronizeNpcModelMana(actor, model);
            }
            catch(Exception error){ReportNpcGap(actor,actor,0,"Shared source model stopped without fallback: "+error.Message);}
        }
        if(playerModelClock==null&&playerModel is{Faulted:false}&&playerModelFailure==null)
            try
            {
                AdvanceBatchedPlayerModel(now, seconds, AdvancePlayerModel);
            }
            catch(Exception error){playerModelFailure=error.Message;}
        TickPartyBuffs(now);
        TickPartyResources(now);
    }
    internal CombatJobModelBridge? RoomVitalCalculator => playerModel ?? liveJobModels.Values.FirstOrDefault();

    private void ClearModels()
    {
        encounterFairies.Clear();
        releasedHeals.Clear();
        scholarRecoveryAt.Clear();
        transport?.RetireEncounterHealthCaps();
        if (RoomCombatHost) transport?.RetireRoomVitals();
        ClearP1Preparation();
        ClearFixedDragoonPlans();
        ConfigureShieldFeedback(null);
        ConfigureIncomingFeedback(null);
        ConfigureResurrectionFeedback(null);
        ClearPartyResources();
        ClearPartyBuffs();
        transport?.ClearPreparedNpcs();
        ClearPlayerModel();
        encounterGear.Clear();
        encounterRoster = null;
        pendingVitals.Clear();
        assistedCasts.Clear();
        assistedFinished.Clear();
        incomingModelWorldTimes.Clear();
        foreach(var model in liveJobModels.Values)model.Dispose();liveJobModels.Clear();modelPlans.Clear();activeModelPlans.Clear();liveJobEngine?.Dispose();liveJobEngine=null;
    }
}



