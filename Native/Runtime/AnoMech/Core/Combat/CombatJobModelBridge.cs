#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed record CombatJobActionMetadata(uint ActionId, float Range, byte AttackType,
    bool CanTargetSelf = false, bool CanTargetParty = false, bool CanTargetHostile = true, byte CastType = 1, byte EffectRange = 0,bool CanTargetAlly=false,bool HasTargetPermissions=false,byte DeadTargetBehaviour=0)
{
    public float EffectiveRange=>Range==0&&EffectRange>0?EffectRange:Range;
    // A selected enemy or ally is not the recipient of a caster-only button.
    internal bool UsesCasterTarget => Range == 0 && CanTargetSelf && !CanTargetHostile && CastType != 7;
    internal bool IsSelfCenteredCircle => Range == 0 && CanTargetSelf && CastType == 2 && EffectRange > 0;
}
public sealed record CombatJobModelAction(string Key, uint ActionId, bool Ready, float CastSeconds,
    float RecastSeconds, uint ManaCost, JsonElement Availability, string Kind = "weaponskill",
    decimal DamagePotency = 0, decimal HealingPotency = 0, bool AoeHeal = false, JsonElement OverTime = default, bool ComboReady = true,string? ResolvedKey=null,bool HasCombo=false,bool HotbarEntry=true,string? GrantedResource=null,
    string? CooldownKey=null,string? SecondaryCooldownKey=null,int UnlockLevel=0,string? LevelResolvedKey=null,bool AbsoluteHealing=false,bool LayeredBarrier=false,bool FriendlyLink=false,bool HitRecovery=false,uint PetCommandEffectActionId=0,bool Dispel=false,bool VitalState=false,bool DeathProtection=false,bool Resurrection=false,bool MultiCenterHealing=false,bool ExplicitFriendlyLink=false,bool ExplicitHealingPayload=false,bool DynamicAuraHealing=false,bool ExplicitHitRecovery=false);
public sealed record CombatJobConfirmedGrant(string Sequence,uint ActionId,uint StatusId,int Stacks,double Remaining,long Revision,
    string Scope,IReadOnlyList<CombatActorToken> Recipients,string SourceKey,int SourceLevel=0,string? Profile=null)
{
    internal bool RangeCheckedAtRelease { get; init; }
}

public sealed partial class CombatJobModelBridge : IDisposable
{
    private JsonElement? sourceActionCatalog;
    private readonly Dictionary<uint, JsonElement> sourceActionRows = [];
    private readonly Dictionary<string, JsonElement> sourceActionKeys = new(StringComparer.Ordinal);
    private long sourceActionCatalogRevision = -1;
    private readonly Func<long>? sourceRevision;
    public const string Revision = "shell-native-events-v1";
    private readonly Func<object, JsonElement> dispatch;
    private readonly ICombatResolutionTransport transport;
    private readonly Func<uint, CombatJobActionMetadata?> metadata;
    private readonly Action<CombatResolutionResult> completed;
    private ushort deliveringSequence;
    internal ushort DeliveringSequence => deliveringSequence;
    private readonly string id;
    private readonly CombatActorToken source;
    private readonly CombatNumericProfile originalProfile;
    internal CombatNumericProfile BaseNumericProfile => originalProfile;
    private CombatNumericProfile profile=>originalProfile;
    private readonly DirectFormula damageFormula;
    private readonly string job;
    private readonly CombatJobNativeData? nativeData;
    private readonly bool localPlayer;
    private readonly bool selectedJob90;
    private readonly bool selectedManual90;
    private readonly bool manualSeat;
    private bool ManualTargeting => selectedManual90 || manualSeat && (UsesLevel80JobRules || UsesLevel100JobRules);
    private readonly bool ownedMnk100;
    private bool Mnk100Enabled=>ownedMnk100;
    private bool SelectedMnk100 => job == "MNK" && profile.Level == 100 && (Mnk100Enabled || selectedMonkEarth100 || UsesLevel100JobRules);
    private readonly CombatAutoAttackProfile? autoAttack;
    private CombatActorToken? autoTarget;
    private CombatActorToken? lastAcceptedEnemy;
    private CombatActorToken? SummonEnemy => autoTarget ?? (job == "DRK" && profile.Level is 80 or 90 or 100 &&
        lastAcceptedEnemy is { } previous && enemyNumbers.ContainsKey(previous) && transport.TryRead(previous, out var actor, out _) &&
        actor is { Alive: true, Targetable: true, Hostile: true } ? previous : null);
    internal CombatActorToken? AutoTarget => autoTarget;
    private CombatHealerBarrierRules? healerBarrierRules;
    private readonly CombatPartnerBinding? partnerBinding;
    private readonly Dictionary<string,ushort> nativeSequences=[];
    private (string Origin, CombatActorToken Donor)? releasedAdloquium;
    private (string Origin, string Deployment, float Radius)? pendingDeployment;
    // A room response follows the model input through cast completion and delayed application.
    // Local ActionManager sequences are never written to another player's proxy.
    private readonly Dictionary<string, Func<uint, bool>> manualResponses = [];
    internal void ObserveManualRelease(string sequence, Func<uint, bool> acknowledge)
    {
        if (manualResponses.Count >= 64) manualResponses.Remove(manualResponses.Keys.First());
        manualResponses[sequence] = acknowledge;
    }
    private uint EmitInputEffect(string? origin, CombatActorToken emitter, ActionEffectData effect)
    {
        var global = transport.Emit(emitter, effect);
        if (emitter == source && origin != null) AcknowledgeInputEffect(origin, global);
        return global;
    }

    // A manual combo or a dual-effect action can acknowledge the button
    // before damage lands. That release is the only packet that plays the
    // animation. Include immune area contacts in it, leaving HP settlement
    // and the original primary confirmation with their existing owners.
    private uint EmitMarkerRelease(string sequence, ActionEffectData effect)
    {
        if (transport is not OwnedWorldCombatTransport { Encounter90: not null } ||
            !directTargetSnapshots.TryGetValue(sequence, out var area) || area.Action != effect.ActionId ||
            !area.Confirmed || !Player.PlayerTargeting.EffectArea(area.Metadata).Active ||
            effect.Targets is not [var primary]) return EmitInputEffect(sequence, source, effect);
        var entries = new List<ActionEffectTarget> { primary };
        var confirmations = new List<CombatActorState>();
        foreach (var token in area.Targets.Values)
        {
            if (!transport.TryRead(token, out var target, out _) || target is not { Alive: true, Targetable: true } ||
                CombatDamageAdmission.Quote(transport, source, token, effect.ActionId, CombatDamageCategory.Direct)
                    is not { Decision.State: CombatDamageAdmissionState.Denied } quote) continue;
            if (token.GameObjectId == primary.Id.Id)
                entries[0] = primary with { Effects = CombatBlockedDamage.Effects(quote, comboContinuations.Contains(sequence)) };
            else if (entries.Count < 16)
            {
                entries.Add(new(new GameObjectId { Id = token.GameObjectId }, CombatBlockedDamage.Effects(quote, marker: false)));
                confirmations.Add(target);
            }
        }
        var global = EmitInputEffect(sequence, source, effect with { Targets = entries });
        if (global != 0)
            for (var i = 0; i < confirmations.Count; ++i)
                transport.Confirm(confirmations[i].Token, global, (byte)(i + 1), confirmations[i].Health);
        return global;
    }
    private void AcknowledgeInputEffect(string origin, uint global)
    {
        if (global != 0 && manualResponses.TryGetValue(origin, out var callback) && callback(global))
            manualResponses.Remove(origin);
    }
    private readonly HashSet<string> releasedSequences=[];
    private readonly Dictionary<string,(uint Action,CombatActorToken Target)> statusInputs=[];
    private readonly HashSet<string> comboContinuations=[];
    private readonly Dictionary<string, (uint Action, CombatActorToken Target)> pendingDirectReleases = [];
    // A single input may produce a release, damage and healing at different times.
    // Retain the original response for that action, never share it across presses or child actions.
    private readonly Dictionary<(string Origin, uint Action), uint> presentedActions = [];
    private readonly HashSet<string> friendlyOnlyAreaInputs = [];
    private readonly HashSet<string> fukaGrants = [];
    private readonly HashSet<string> friendlyInputs=[];
    private readonly Dictionary<string,IReadOnlyList<CombatActorToken>> friendlyEffects=[];
    private readonly (string Resource, uint Action, ushort Status)? dsrRoleDebuff;
    private (string Sequence, CombatActorToken Target)? roleDebuffInput;
    private readonly Dictionary<CombatActorToken, int> enemyNumbers = [];
    private readonly Dictionary<int, CombatActorToken> enemies = [];
    private readonly Dictionary<(string Skill, double Time), ImmutableArray<CombatActorToken>> friendlyOrigins = [];
    private readonly Dictionary<long, string> consumed = [];
    private readonly Dictionary<string, (string Fingerprint, bool Accepted, CombatAiBonus Bonus)> sequences = [];
    private readonly Dictionary<string, ImmutableArray<CombatActorToken>> friendlySequences = [];
    private readonly HashSet<string> pendingInputs = [];
    internal bool AwaitingInputResponse => pendingInputs.Count != 0;
    private readonly HashSet<string> confirmedInputs=[];
    private sealed record ConfirmedDirectTargets(uint Action, CombatJobActionMetadata Metadata,
        CombatActorToken Primary, Dictionary<int, CombatActorToken> Targets, bool Confirmed);
    private readonly Dictionary<string, ConfirmedDirectTargets> directTargetSnapshots = [];

    internal static bool SelectedDsrPhase(string? phase)
        => phase is "P1" or "P1.5" or "P2" or "P3" or "P4" or "P4.5" or "P5" or "P6" or "P7";

    private bool DirectTargetsEligible(ConfirmedDirectTargets input)
        => transport.TryRead(source, out var caster, out _) && caster is { Alive: true } &&
            input.Targets.Values.All(token => transport.TryRead(token, out var target, out _) &&
                target is { Alive: true, Targetable: true } && caster.Hostile != target.Hostile &&
                WithinActionRange(caster, target, input.Metadata, input.Primary, true));

    internal IReadOnlyList<CombatActorToken> ReachableHostileTargets(CombatActorToken primary,
        IReadOnlyList<CombatActorToken> candidates, CombatJobActionMetadata metadata)
        => ReachableHostileTargets(primary, candidates, metadata, out _);

    internal IReadOnlyList<CombatActorToken> ReachableHostileTargets(CombatActorToken primary,
        IReadOnlyList<CombatActorToken> candidates, CombatJobActionMetadata metadata, out string reason)
    {
        reason = "The primary target or its caster is unavailable.";
        if (candidates.Count == 0 || candidates[0] != primary ||
            !transport.TryRead(source, out var caster, out _) || caster is not { Alive: true }) return [];
        bool Reachable(CombatActorToken token, out string rejection)
        {
            if (token.WorldId != source.WorldId || token.Generation != source.Generation)
                rejection = "Target belongs to another world or generation.";
            else if (!transport.TryRead(token, out var target, out rejection) || target == null) return false;
            else if (!target.Alive) rejection = "Target is dead.";
            else if (!target.Targetable) rejection = "Target is untargetable.";
            else if (target.Hostile == caster.Hostile) rejection = "Target is friendly.";
            else if (!WithinActionRange(caster, target, metadata, primary, true)) rejection = "Target is outside action range.";
            else { rejection = string.Empty; return true; }
            return false;
        }
        if (!Reachable(primary, out reason)) return [];
        return candidates.Count == 1 ? candidates : candidates.Take(1).Concat(candidates.Skip(1).Where(t => Reachable(t, out _))).ToArray();
    }

    private bool UwuPlumeArea => profile.Level == 70 && transport is OwnedWorldCombatTransport { UwuPlumeArea70: true };

    private bool WithinActionRange(CombatActorState caster, CombatActorState target, CombatJobActionMetadata metadata,
        CombatActorToken primary, bool hostile)
    {
        if (hostile && target.Token != primary && (ManualTargeting || transport is OwnedWorldCombatTransport { Encounter90: not null }) &&
            Player.PlayerTargeting.EffectArea(metadata) is { Active: true } area)
            return transport.TryRead(primary, out var origin, out _) && origin is { Alive: true, Targetable: true } &&
                area.Hits(caster.Position, caster.Rotation, area.SelfCentred && !metadata.CanTargetHostile ? caster.Position : origin.Position,
                    target.Position, target.HitboxRadius, caster.HitboxRadius);
        if (hostile && target.Token != primary && (UwuPlumeArea || profile.Level == 100 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true }) &&
            metadata.EffectRange > 0 && Natives.Data.Action(metadata.ActionId) is { } sheet)
            return transport.TryRead(primary, out var selected, out _) && selected is { Alive: true, Targetable: true } &&
                Player.PlayerTargeting.SecondaryHit(metadata.CastType, metadata.EffectRange, sheet.XAxisModifier, metadata.Range == 0,
                    caster.Position, caster.Rotation, selected.Position, target.Position, target.HitboxRadius);
        if (hostile && target.Token != primary && profile.Level == 90 && SelectedDsrPhase(BossModWindow?.Phase) &&
            metadata is { CastType: 2, CanTargetHostile: true, CanTargetSelf: false, EffectRange: > 0 })
            return transport.TryRead(primary, out var center, out _) && center is { Alive: true, Targetable: true } &&
                System.Numerics.Vector3.Distance(center.Position, target.Position) <= metadata.EffectRange + target.HitboxRadius;
        return System.Numerics.Vector3.Distance(caster.Position, target.Position) <=
            metadata.EffectiveRange + caster.HitboxRadius + target.HitboxRadius;
    }

    private readonly Dictionary<string,ImmutableArray<CombatActorToken>> inputParties=[];
    private readonly Dictionary<string,CombatActorToken> healingCentres=[];
    private readonly Dictionary<string,int> inputBarrierStacks=[];
    private readonly Dictionary<string,string> inputActions=[];
    private readonly HashSet<string> cancelledInputs = [];
    private readonly List<JsonElement> pendingEvents = [];
    private IReadOnlyList<CombatPartyBuffWindow> partyWindows=[];
    private ImmutableArray<CombatActorToken> friendlyParty;
    private CombatActorToken? singleHealingTarget;
    private JsonElement snapshot;
    private bool disposed;
    private bool awaitingNpcBinding;
    public bool Faulted { get; private set; }
    public JsonElement Snapshot => snapshot;
    internal string? BardProfile { get; }
    internal string? JobRotationProfile { get; }
    // A projected resource belongs to the same confirmed local input as the status that enables its spender.
    internal string? LocalGaugeProfile => BardProfile ?? (localPlayer && OwnedActionTiming100
        ? CombatJobActionPolicy.Level100GaugeProfile(job)
        : JobRotationProfile == CombatJobActionPolicy.Level100GaugeProfile(job) ? JobRotationProfile : null);
    private bool CanPresentJobGauge => LocalGaugeProfile != null && localPlayer && !disposed && !Faulted &&
        pendingInputs.Count == 0 && SourceDeathStateReason == null && transport.TryRead(source, out var owner, out _) && owner is { LocalPlayer: true, Alive: true };
    internal bool SourceCanAct => snapshot.GetProperty("sourceCanAct").GetBoolean();
    public int AppliedEvents { get; private set; }
    public int DeferredAutoAttacks { get; private set; }
    public int CancelledTargets { get; private set; }
    public int LateCancellationConfirmations { get; private set; }
    public int AppliedBarriers {get;private set;}
    public int RejectedBarriers {get;private set;}
    public string? BarrierReason {get;private set;}
    public string? Failure { get; private set; }
    public string? TankStatusProfile { get; }
    public string? DsrShakeProfile { get; }
    internal string? DivineVeil90Profile { get; }
    public string? DsrPetBarrierProfile { get; }
    public CombatActorToken SourceActor=>source;
    public IReadOnlyList<CombatPartyMitigationRule> PartyMitigationRules=>CombatPartyMitigationRules.Embedded.Rules;
    public CombatActorToken? DancePartner=>partnerBinding?.Partner;
    internal bool CanSelectDancePartner => partnerBinding is { Partner: null } && SourceCanAct &&
        Actions(16006).Any(action => action.Key == "CLOSED_POSITION" && action.Ready);

    public CombatJobModelBridge(Func<object, JsonElement> dispatch, ICombatResolutionTransport transport,
        Func<uint, CombatJobActionMetadata?> metadata, Action<CombatResolutionResult> completed,
        string id, string job, CombatActorToken source, CombatNumericProfile profile, DirectFormula damageFormula,
        object? stats = null,CombatJobNativeData? nativeData=null,bool localPlayer=false,CombatAutoAttackProfile? autoAttack=null,CombatMnk100Context? mnk100=null,
        CombatHitSettlementContext? hitSettlement=null,string? autoApplicationProfile=null,string? enemyAreaMitigationProfile=null,string? roleResistanceProfile=null,string? encounterTargetProfile=null,double? encounterWorldOrigin=null,Func<long>? sourceRevision=null,string? encounterPartyDefenseProfile=null,string? tankStatusProfile=null,string? dsrHealerSupportProfile=null,string? dsrLeyLinesProfile=null,string? dsrShakeProfile=null,string? dsrPetBarrierProfile=null,bool selectedDsrCaster=false, string? edenSheltronProfile=null, string? bardProfile=null, string? jobRotationProfile=null, bool remotePlayer90=false, bool remotePlayer100=false,
        bool prepareNpc = false)
    {
        if (prepareNpc && (localPlayer || remotePlayer90 || remotePlayer100))
            throw new InvalidOperationException("Only unclaimed NPCs may defer source binding.");
        if(dsrPetBarrierProfile!=null&&(dsrPetBarrierProfile!=CombatHealerBarrierRules.DsrPetStacking90||job!="SCH"||profile.Level!=90||nativeData==null||transport is not ICombatHealerBarrierTransport))
            throw new InvalidOperationException("Selected pet stacking requires the independent owned SCH90 barrier contract.");
        DsrPetBarrierProfile=dsrPetBarrierProfile;
        this.dispatch = dispatch;
        ConfigureDsrLeyLines(dsrLeyLinesProfile,job,profile.Level,hitSettlement,transport,nativeData);
        if(tankStatusProfile!=null)
        {
            CombatDsrTankStatusRules.Validate(tankStatusProfile,job,profile.Level);
            if(nativeData==null||transport is not ICombatJobStateTransport)
                throw new InvalidOperationException("Selected DSR90 tank status projection requires owned native job-state transport and metadata.");
        }
        TankStatusProfile=tankStatusProfile;
        if(dsrShakeProfile!=null&&(dsrShakeProfile!=CombatShieldDefinitions.DsrShakeProfile||job!="WAR"||profile.Level!=90||
            hitSettlement?.ProfileId!=CombatHitSettlement.Level90||nativeData==null||transport is not ICombatDsrShakeTransport||transport is not ICombatHealingPayloadTransport))
            throw new InvalidOperationException("Shake requires selected owned numerical WAR90 healing and shield transport.");
        DsrShakeProfile=dsrShakeProfile;
        if (job == "PLD" && profile.Level == 90 && tankStatusProfile == CombatDsrTankStatusRules.Profile90 &&
            nativeData != null && hitSettlement?.ProfileId == CombatHitSettlement.Level90 &&
            transport is OwnedWorldCombatTransport party && party.JobSync.IsLevel90())
            DivineVeil90Profile = CombatShieldDefinitions.DivineVeil90;
        if (edenSheltronProfile != null && (edenSheltronProfile != HolySheltron100 || job != "PLD" || profile.Level != 100 ||
            hitSettlement?.PeriodicProfileId != CombatPeriodicSettlement.Level100 || hitSettlement.HealingProfileId != CombatHealingSettlement.Level100 ||
            transport is not ICombatHealingPayloadTransport)) throw new InvalidOperationException("Holy Sheltron requires owned level 100 periodic healing.");
        SheltronProfile100 = edenSheltronProfile;
        if(dsrHealerSupportProfile!=null)
        {
            CombatDsrHealerSupportRules.Validate(dsrHealerSupportProfile,job,profile.Level);
            if(hitSettlement?.ProfileId!=CombatHitSettlement.Level90||nativeData==null||
                transport is not ICombatDsrHealerSupportTransport||transport is not ICombatJobStateTransport)
                throw new InvalidOperationException("DSR WHM support requires selected numerical90 and owned source/recipient native transport.");
        }
        DsrHealerSupportProfile=dsrHealerSupportProfile;
        if (encounterPartyDefenseProfile != null && (!CombatEncounterPartyDefense.Supports(encounterPartyDefenseProfile, CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId, profile.Level) || transport is not ICombatPartyEffectTransport || transport is not ICombatEncounterPartyDefenseTransport))
            throw new InvalidOperationException("Encounter party defense requires a supported source profile and party-effect transport.");
        EncounterPartyDefenseProfile = encounterPartyDefenseProfile;
        this.sourceRevision = sourceRevision;
        this.transport = transport;
        this.metadata = metadata;
        this.completed = receipt => completed(deliveringSequence == 0 ? receipt : receipt with { IssuedSequence = deliveringSequence });
        this.id = id; this.source = source; this.originalProfile = profile; this.damageFormula = damageFormula;
        if(enemyAreaMitigationProfile!=null&&(enemyAreaMitigationProfile!=CombatEnemyAreaMitigation.ProfileFor(job,profile.Level)||
            transport is not ICombatEnemyAreaMitigationTransport))
            throw new InvalidOperationException("Enemy-area mitigation requires a matching tank contract.");
        this.enemyAreaMitigationProfile=enemyAreaMitigationProfile;
        if(roleResistanceProfile!=null&&(roleResistanceProfile!=CombatRoleResistance.ProfileFor(profile.Level)||
            CombatRoleResistance.For(job,profile.Level)==null||transport is not ICombatRoleResistanceTransport))
            throw new InvalidOperationException("Role resistance requires its matching source and level contract.");
        this.roleResistanceProfile=roleResistanceProfile;
        if(autoApplicationProfile!=null&&(autoAttack==null||autoApplicationProfile!=(profile.Level==80?AutoApplication80:profile.Level==90?AutoApplication90:profile.Level==100?AutoApplication100:"")))
            throw new InvalidOperationException("Auto application requires an independent matching level contract and weapon profile.");
        AutoApplicationProfile=autoApplicationProfile;
        if(mnk100!=null&&(job!="MNK"||mnk100.Stats.EntityId!=source.EntityId||damageFormula!=DirectFormula.PhysicalDamage||!CombatMnk100Profile.Matches(mnk100,profile)||
            autoAttack!=null&&autoAttack!=mnk100.AutoAttack))
            throw new InvalidOperationException("Owned MNK100 requires its independently built actual-stat context.");
        ownedMnk100=mnk100!=null;
        selectedMonkEarth100 = jobRotationProfile == CombatJobActionPolicy.Monk100 && job == "MNK" && profile.Level == 100;
        if(mnk100!=null)stats=new{skillSpeed=mnk100.Stats.SkillSpeed,spellSpeed=mnk100.Stats.SpellSpeed,determination=mnk100.Stats.Determination,
            criticalHit=mnk100.Stats.CriticalHit,directHit=mnk100.Stats.DirectHit};
        if(encounterTargetProfile!=null&&(encounterTargetProfile!=CombatEncounterTargetGrant.Profile90||profile.Level!=90||
            hitSettlement?.ProfileId!=CombatHitSettlement.Level90||transport is not ICombatEncounterTargetEffectTransport||
            encounterWorldOrigin==null||!double.IsFinite(encounterWorldOrigin.Value)||encounterWorldOrigin.Value<0)||
            encounterTargetProfile==null&&encounterWorldOrigin!=null)
            throw new InvalidOperationException("Encounter target effects require an independent numeric90 contract and an explicit world/model origin.");
        EncounterTargetProfile=encounterTargetProfile;
        this.encounterWorldOrigin=encounterWorldOrigin??0;
        this.hitSettlement=hitSettlement;
        if(hitSettlement!=null)
        {
            CombatHitSettlement.ValidateProfile(hitSettlement.ProfileId,profile);
            if(hitSettlement.CnPotencyProfileId is{} cnPotency && cnPotency != $"cn-2026.10.06-potencies{profile.Level}-v1")
                throw new InvalidOperationException("CN potency corrections require an independent matching level contract.");
            if(hitSettlement.CnConditionalProfileId is{} conditional &&
                (conditional!=$"cn-2026.10.06-conditional{profile.Level}-v1"||hitSettlement.CnPotencyProfileId!=$"cn-2026.10.06-potencies{profile.Level}-v1"))
                throw new InvalidOperationException("CN conditional potencies require matching independent base-potency and level contracts.");
            CombatHitSettlement.ValidateAttributes(hitSettlement.Attributes,profile);
            if (hitSettlement.HealingProfileId != null)
            {
                CombatHealingSettlement.ValidateProfile(hitSettlement.HealingProfileId, hitSettlement.ProfileId, profile);
                if (hitSettlement.HealingRoll == null) throw new InvalidOperationException("Healing settlement requires an owned random stream.");
            }
            else if (hitSettlement.HealingRoll != null) throw new InvalidOperationException("A healing random stream requires its versioned contract.");
            if(hitSettlement.PeriodicProfileId!=null)
            {
                CombatPeriodicSettlement.ValidateProfile(hitSettlement.PeriodicProfileId,hitSettlement.ProfileId,profile);
                if(hitSettlement.PeriodicDamageRoll==null||hitSettlement.HealingProfileId!=null&&hitSettlement.PeriodicHealingRoll==null)
                    throw new InvalidOperationException("Periodic settlement requires separate owned random streams.");
            }
            else if(hitSettlement.PeriodicDamageRoll!=null||hitSettlement.PeriodicHealingRoll!=null)
                throw new InvalidOperationException("Periodic random streams require a versioned contract.");
            if(hitSettlement.AutoProfileId!=null)
            {
                CombatAutoSettlement.ValidateProfile(hitSettlement.AutoProfileId,hitSettlement.ProfileId,profile);
                if(hitSettlement.AutoRoll==null||autoApplicationProfile==null||autoAttack==null)
                    throw new InvalidOperationException("Auto settlement requires full attribute frames, an application owner and a separate random stream.");
                if (hitSettlement.Weapon100 is { } recorded)
                {
                    if (hitSettlement.Timeline != null || hitSettlement.PresetAutoAttributes != null || recorded != autoAttack ||
                        profile.Level != 100 || nativeData?.JobInputProfile != CombatJobNativeData.Level100Inputs ||
                        transport is not OwnedWorldCombatTransport { UsesLevel100Rules: true })
                        throw new InvalidOperationException("The equipped weapon requires the level 100 job rules and the matching weapon profile.");
                }
                else
                {
                    if ((hitSettlement.Timeline == null) == (hitSettlement.PresetAutoAttributes == null))
                        throw new InvalidOperationException("Exactly one source of weapon attributes is required.");
                    var attributes = AutoAttributesAt(0);
                    if(CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId!=attributes.JobId||autoAttack.DelayMilliseconds!=attributes.Weapon.DelayMilliseconds ||
                    ExpectedAutoHitAttributes(attributes) != hitSettlement.Attributes || (attributes.Numeric with { Source = profile.Source }) != profile)
                        throw new InvalidOperationException("Auto source identity or intrinsic weapon delay differs from its attributes.");
                }
            }
            else if(hitSettlement.AutoRoll!=null || hitSettlement.PresetAutoAttributes!=null || hitSettlement.Weapon100!=null)throw new InvalidOperationException("An auto random stream requires its versioned contract.");
            if(hitSettlement.PetProfileId!=null)
            {
                var recorded = hitSettlement.RecordedPetOwner;
                if (hitSettlement.PetRoll == null || (recorded == null) == (hitSettlement.Timeline == null))
                    throw new InvalidOperationException("Pet settlement requires one owner stat source and its own random stream.");
                var ownsRecordedPet = job switch
                {
                    "MCH" => recorded?.Job == 31 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true },
                    "DRK" => hitSettlement.RecordedShadowOwner?.Job == 32 && hitSettlement.PetProfileId == CombatPetSettlement.Level100 &&
                        EncounterPartyDefenseProfile == CombatEncounterPartyDefense.DarkMissionary100,
                    "SMN" => recorded?.Job == 27 && hitSettlement.PetProfileId == CombatSmnPetSettlement.Level100 &&
                        transport is OwnedWorldCombatTransport { UsesLevel100Rules: true },
                    _ => false
                };
                if (recorded != null && (profile.Level != 100 || nativeData?.JobInputProfile != CombatJobNativeData.Level100Inputs || !ownsRecordedPet ||
                    hitSettlement.Weapon100 == null || new[] { hitSettlement.RecordedQueenOwner, hitSettlement.RecordedSummonerOwner, hitSettlement.RecordedShadowOwner }.Count(owner => owner != null) != 1))
                    throw new InvalidOperationException("The recorded pet requires its equipped owner and matching level 100 profile.");
                var petJob = recorded?.Job ?? hitSettlement.Timeline!.At(0).Attributes.JobId;
                CombatPetSettlement.ValidateProfile(hitSettlement.PetProfileId,hitSettlement.ProfileId,profile,petJob);
                if(CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId!=petJob)
                    throw new InvalidOperationException("Pet owner differs from its original attribute profile.");
            }
            else if(hitSettlement.PetRoll!=null || hitSettlement.RecordedPetOwner!=null)throw new InvalidOperationException("A pet random stream requires its versioned contract.");
            if(hitSettlement.BarrageProfileId!=null)
            {
                CombatBarrageSettlement.ValidateProfile(hitSettlement.BarrageProfileId,hitSettlement.ProfileId,profile,job);
                if(hitSettlement.BarrageRoll==null||transport is not ICombatSourceLifeObserver)
                    throw new InvalidOperationException("Barrage requires its own outcome stream and target life observer.");
            }
            else if(hitSettlement.BarrageRoll!=null)throw new InvalidOperationException("Barrage outcomes require a versioned contract.");
            if(hitSettlement.DreamProfileId!=null)
            {
                CombatDreamSettlement.ValidateProfile(hitSettlement.DreamProfileId,hitSettlement.ProfileId,profile,job);
                if(hitSettlement.DreamRoll==null||transport is not ICombatSourceLifeObserver)
                    throw new InvalidOperationException("Dream Within a Dream requires its own outcome stream and target life observer.");
            }
            else if(hitSettlement.DreamRoll!=null)throw new InvalidOperationException("Dream outcomes require a versioned contract.");
            if(hitSettlement.BunshinProfileId!=null)
            {
                var bunshinOwner = hitSettlement.Timeline?.At(0).Attributes ?? hitSettlement.PresetAutoAttributes;
                if (hitSettlement.BunshinRoll == null || transport is not ICombatSourceLifeObserver || job != "NIN" ||
                    bunshinOwner == null && !CombatBunshinSettlement.RecordedOwner(profile, hitSettlement.Weapon100))
                    throw new InvalidOperationException("Bunshin requires a matching NIN owner, its own outcome stream and target life observer.");
                CombatBunshinSettlement.ValidateProfile(hitSettlement.BunshinProfileId, hitSettlement.ProfileId, profile, bunshinOwner?.JobId ?? 30u);
            }
            else if(hitSettlement.BunshinRoll!=null)throw new InvalidOperationException("Bunshin outcomes require a versioned contract.");
            hitSettlement.Medicine?.Validate(profile,hitSettlement.Attributes);
            hitSettlement.Timeline?.Validate(profile,hitSettlement.Attributes);
            if(hitSettlement.Medicine!=null&&hitSettlement.Timeline!=null)throw new InvalidOperationException("Use medicine frames or a fixed medicine profile, not both.");
            if(hitSettlement.Roll==null)throw new InvalidOperationException("Per-hit settlement requires an owned random stream.");
            var supplied=JsonSerializer.SerializeToElement(stats);
            var a=hitSettlement.Attributes;
            if(supplied.ValueKind!=JsonValueKind.Object||supplied.GetProperty("criticalHit").GetInt32()!=a.CriticalHit||
                supplied.GetProperty("directHit").GetInt32()!=a.DirectHit||supplied.GetProperty("determination").GetInt32()!=a.Determination||
                supplied.GetProperty("skillSpeed").GetInt32()!=a.SkillSpeed||supplied.GetProperty("spellSpeed").GetInt32()!=a.SpellSpeed)
                throw new InvalidOperationException("Per-hit settlement and source state must use the same explicit attributes.");
        }
        if(nativeData?.DsrDragoonStatusProfile is{} dragoonProfile)CombatDsrDragoonNativeRules.Validate(dragoonProfile,job,profile.Level);
        this.job=job;this.nativeData=MnkEarthEnabled?nativeData?.WithMnkEarth():nativeData;this.localPlayer=localPlayer;this.autoAttack=autoAttack;
        // Food can change between attribute frames. The selected medicine is fixed for the run.
        if ((hitSettlement?.Medicine ?? hitSettlement?.Timeline?.At(0).Medicine) is { } medicine)
            this.nativeData = this.nativeData?.WithMedicine(job, medicine);
        selectedJob90 = selectedDsrCaster && profile.Level == 90;
        if (SamuraiRecovery90)
            this.nativeData = this.nativeData?.WithJobStatus("SAM", "TENGENTSU", 3853)
                .WithJobStatus("SAM", "TENGENTSUS_FORESIGHT", 3854).WithJobStatus("SAM", "MEDITATE", 1231);
        selectedManual90 = (localPlayer || remotePlayer90) && selectedJob90;
        manualSeat = localPlayer || selectedManual90 || remotePlayer100 && profile.Level == 100;
        if (UsesLevel80JobRules || selectedJob90 || profile.Level == 100 && nativeData?.JobInputProfile == CombatJobNativeData.Level100Inputs)
            this.nativeData = this.nativeData?.WithPveFollowUps(job, profile.Level);
        selectedSummoner = job == "SMN" && (UsesLevel80JobRules || selectedDsrCaster && profile.Level == 90 ||
            profile.Level == 100 && hitSettlement?.PetProfileId == CombatSmnPetSettlement.Level100 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true });
        if (localPlayer && (selectedSummoner || job == "SCH") && transport is OwnedWorldCombatTransport petWorld)
            petWorld.ObserveEntryPet(source, job == "SCH" ? 28u : 27u);
        if (UsesLevel80JobRules)
            this.nativeData = job switch
            {
                "PLD" => this.nativeData?.WithJobStatus(job, "SENTINEL", 74),
                "WAR" => this.nativeData?.WithJobStatus(job, "VENGEANCE", 89),
                "DRK" => this.nativeData?.WithJobStatus(job, "SHADOW_WALL", 747),
                "GNB" => this.nativeData?.WithJobStatus(job, "NEBULA", 1834),
                "BLM" => this.nativeData?.WithBlackMageCastStatuses(),
                _ => this.nativeData
            };
        if (UsesLevel80JobRules || selectedJob90)
        {
            if (ManualTargeting && job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN"))
                this.nativeData = this.nativeData?.WithJobStatus(job, "SWIFTCAST", 167);
            if (ManualTargeting && job == "AST") this.nativeData = this.nativeData?.WithJobStatus(job, "LIGHTSPEED", 841);
            if (job is "SAM" or "RPR" or "VPR" or "SMN") this.nativeData = this.nativeData?.WithJobFollowUps(job);
            dsrRoleDebuff = job switch
            {
                "BLM" or "SMN" or "RDM" or "PCT" => ("ADDLE", 7560u, (ushort)1203),
                "DRG" or "SAM" or "NIN" or "RPR" or "VPR" => ("FEINT", 7549u, (ushort)1195),
                _ => null,
            };
            if (dsrRoleDebuff is { } role)
                this.nativeData = this.nativeData?.WithJobStatus(job, role.Resource, role.Status);
        }
        if (jobRotationProfile is CombatJobActionPolicy.Summoner100 or CombatReaperActionPolicy.Level100 or CombatJobActionPolicy.Viper100)
            this.nativeData = this.nativeData?.WithJobFollowUps(job);
        if (jobRotationProfile == CombatReaperActionPolicy.Level100)
            this.nativeData = this.nativeData?.WithJobStatus("RPR", "PERFECTIO_PARATA", 3860);
        if (job == "PCT" && (UsesLevel80JobRules || selectedJob90 || jobRotationProfile == CombatJobActionPolicy.Pictomancer100))
            this.nativeData = this.nativeData?.WithPictomancerColors();
        if (jobRotationProfile == CombatWhiteMageActionPolicy.Level100)
            this.nativeData = this.nativeData?.WithJobStatus(job, "AQUAVEIL", CombatDsrHealerSupportRules.AquaveilStatus);
        if (jobRotationProfile == CombatJobActionPolicy.Warrior100)
            this.nativeData = this.nativeData?.WithJobStatus(job, "STEM_THE_FLOW", CombatDsrTankStatusRules.StemTheFlow);
        if(Mnk100Enabled || selectedMonkEarth100)this.nativeData=this.nativeData?.WithMnk100();
        if(MeleeUtilityEnabled)this.nativeData=this.nativeData?.WithMeleeUtilities();
        if(RoleResistanceEnabled)this.nativeData=this.nativeData?.WithRoleResistance(profile.Level);
        if (bardProfile != null && (bardProfile != CombatBardSongPolicy.Level100 || job != "BRD" || profile.Level != 100 ||
            hitSettlement?.BarrageProfileId != CombatBarrageSettlement.Level100 || nativeData == null || transport is not ICombatJobStateTransport))
            throw new InvalidOperationException("The selected bard rotation requires its level 100 job, barrage and status contracts.");
        BardProfile = bardProfile;
        if (jobRotationProfile != null && (profile.Level != 100 ||
            jobRotationProfile != CombatJobActionPolicy.Level100Rotation(job)))
            throw new InvalidOperationException("The selected rotation requires its matching level 100 job.");
        JobRotationProfile = jobRotationProfile;
        if (JobRotationProfile != null && job is ("WHM" or "SCH" or "AST" or "SGE" or "SMN" or "PCT"))
            this.nativeData = this.nativeData?.WithSelectedCastStatuses100(job);
        if ((UsesLevel80JobRules || selectedJob90) && job == "NIN" || jobRotationProfile == CombatNinja90Rotation.Level100)
            this.nativeData = this.nativeData?.WithNinjaMudra(includeBunshin: manualSeat || UsesLevel80JobRules);
        if (job == "DNC" && (UsesLevel80JobRules || selectedJob90 || jobRotationProfile == CombatJobActionPolicy.DancerCombo100))
            this.nativeData = this.nativeData?.WithDancerFans();
        if (job == "MCH" && (UsesLevel80JobRules || selectedJob90 || jobRotationProfile == CombatJobActionPolicy.Machinist100))
            this.nativeData = this.nativeData?.WithMachinistStatuses(includeFollowUps: ManualTargeting || profile.Level == 100);
        if (jobRotationProfile == CombatJobActionPolicy.BlackMage100)
            this.nativeData = this.nativeData?.WithBlackMageCastStatuses();
        if (jobRotationProfile == CombatJobActionPolicy.Samurai100) this.nativeData = this.nativeData?.WithSamurai100();
        if (job == "RDM" && (UsesLevel80JobRules || selectedJob90 || jobRotationProfile == CombatRedMageActionPolicy.Level100))
            this.nativeData = this.nativeData?.WithRedMageStatuses(profile.Level);
        if (hitSettlement?.BarrageProfileId is CombatBarrageSettlement.Level80 or CombatBarrageSettlement.Level90 || BardProfile != null)
            this.nativeData = this.nativeData?.WithBardStatuses(profile.Level);
        if(TankStatusProfile!=null)this.nativeData=this.nativeData!.WithDsrTankStatus90(job,profile.Level,TankStatusProfile);
        if(DsrHealerSupportProfile!=null)this.nativeData=this.nativeData!.WithDsrHealerSupport90(job,profile.Level,DsrHealerSupportProfile);
        if(DsrLeyLinesProfile==CombatDsrLeyLinesRules.Profile90)this.nativeData=this.nativeData!.WithBossModBlm90(job,profile.Level,CombatBossModBlm90.NativeStateProfile90);
        friendlyParty=[source];singleHealingTarget=source;
        if (profile.GameVersion != "2026.10.06.0000.0000")
            throw new InvalidOperationException("The source model and native numeric profile need an explicit matching version adapter.");
        if(job=="DNC")partnerBinding=new(source,token=>transport.TryRead(token,out var actor,out _)&&actor is{PartyMember:true,Hostile:false});
        awaitingNpcBinding = prepareNpc;
        if(!prepareNpc && transport is ICombatMnkEarthTransport earth)earth.ConfigureMnkEarthSource(source,MnkEarthEnabled);
        snapshot = CreateNumericSession(new { op = "create", id, job, actionTimingProfile = OwnedActionTiming100 ? "cn-action-timing100-v1" : null, painterLandscapeProfile = selectedManual90 && job == "PCT" ? "cn-2026.10.06-pct-landscape90-v1" : null, painterProfile = JobRotationProfile == CombatJobActionPolicy.Pictomancer100 ? JobRotationProfile : null, ordinaryRecastProfile = OrdinaryRecast100 ? "cn-ordinary-recast100-v1" : null, edenDanceProfile = job == "DNC" && UsesLevel100JobRules ? "fru-recorded-dnc-finishes-100-v1" : null, edenSheltronProfile=SheltronProfile100,dsrShakeProfile=DsrShakeProfile,divineVeil90Profile=DivineVeil90Profile,tankStatusProfile=TankStatusProfile,dsrHealerSupportProfile=DsrHealerSupportProfile,dsrLeyLinesProfile=DsrLeyLinesProfile, level = profile.Level, stats,ownedMnk100=Mnk100Enabled,ownedMnkEarth=MnkEarthEnabled,monkEarthProfile=selectedMonkEarth100 ? CombatMnk100Profile.Rule.EarthProfile : null,ownedMeleeUtilities=MeleeUtilityEnabled,roleResistanceProfile,ownedTankStance=UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules,ownedParty=true,ownedGround=true,ownedConditional=true,ownedAbsolute=true,ownedDispel=true,ownedResurrection=true,ownedMultiCenter=true,ownedAuras=true,ownedWeaponRecovery=true,ownedVitals=true,ownedDeathProtection=true,ownedLayered=true,ownedCombo=true,ownedHitRecovery=true,ownedFriendlyLinks=true,ownedHealingPayloads=true,ownedPetCommands=true,ownedPersistentSummons=true,ownedPartner=partnerBinding!=null,autoApplicationProfile=AutoApplicationProfile,autoAttackSeconds=autoAttack==null?(double?)null:autoAttack.DelayMilliseconds/1000d, ruleProfile = "cn-2026.10.06-shell7.5-additions-v1" });
        if (!prepareNpc) BindSource();
    }

    internal void BindPreparedNpc(double now)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!awaitingNpcBinding) throw new InvalidOperationException("NPC source was already bound.");
        awaitingNpcBinding = false;
        if (EncounterTargetProfile != null) encounterWorldOrigin = now;
        if (transport is ICombatMnkEarthTransport earth) earth.ConfigureMnkEarthSource(source, MnkEarthEnabled);
        BindSource();
    }

    private void BindSource()
    {
        InitializeDeathWorldAnchor();
        InitializeResurrectionMana();
        InitializeSourceLifeContext();
        InitializeFriendlyLinkBindings();
        InitializeHealingPayloadBindings();
        InitializeMultiCenterHealing();
        InitializeLinkedHealing();
        InitializeAuraHealing();
        InitializeSeraphism();
        InitializeWeaponRecovery();
        if(transport is ICombatPartyEffectTransport partyEffects)
            partyEffects.ConfigurePartyEffectStatuses(PartyBuffCatalog().GetProperty("buffs").EnumerateArray().Select(b=>b.GetProperty("statusId").GetUInt32())
                .Concat(PartyMitigationRules.Select(r=>(uint)r.StatusId)).Concat(EncounterPartyDefenseProfile == null ? Array.Empty<uint>() : CombatEncounterPartyDefense.Rules.Where(rule => rule.JobId == CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId).Select(rule => (uint)rule.StatusId))
                .Append((uint)CombatMantraRules.Embedded.Rule.StatusId).Concat(MnkEarthEnabled?new uint[]{1182}:Array.Empty<uint>()).ToHashSet());
        if (EncounterPartyDefenseProfile != null)
            ((ICombatEncounterPartyDefenseTransport)transport).ConfigureEncounterPartyDefenseSource(source, EncounterPartyDefenseProfile, profile.Level);
        if(transport is ICombatSourceLifeObserver life)life.RegisterSourceLifeObserver(source,this,RetireUnreleasedSourceInputs);
    }

    public IReadOnlyList<CombatJobModelAction> Actions() => ReadActions(null);

    private readonly Dictionary<string, uint> redMageSwordInputs = [];
    private readonly HashSet<string> untargetedDanceInputs = [];
    private readonly HashSet<string> painterCastInputs = [];
    private readonly HashSet<string> completedSourceInputs = [];
    private (string Origin, System.Numerics.Vector3 Point)? painterLandscape;
    private bool UsesPainterLandscape => JobRotationProfile == CombatJobActionPolicy.Pictomancer100 || selectedManual90 && job == "PCT";
    private void UpdatePainterLandscape()
    {
        if (painterLandscape is not { } field || !confirmedInputs.Contains(field.Origin)) return;
        var inspiration = snapshot.GetProperty("resources").EnumerateArray().FirstOrDefault(r => r.GetProperty("key").ValueEquals("INSPIRATION"));
        if (inspiration.ValueKind != JsonValueKind.Object || inspiration.GetProperty("value").GetInt32() == 0 ||
            inspiration.GetProperty("grant") is not { ValueKind: JsonValueKind.Object } grant ||
            grant.GetProperty("sequence").GetString() != field.Origin || !transport.TryRead(source, out var actor, out _) || actor is not { Alive: true })
        { painterLandscape = null; return; }
        bool inside = CombatJobActionPolicy.InsidePictomancerLandscape(actor.Position, field.Point);
        if (inside != inspiration.GetProperty("enabled").GetBoolean())
            ReadState(dispatch(new { op = "painterLandscape", id, origin = field.Origin, inside }));
    }

    private bool UsesLevel80JobRules => profile.Level == 80 && NumericProfileId == CombatHitSettlement.Level80 &&
        transport is OwnedWorldCombatTransport { UsesLevel80Rules: true };
    private bool UsesLevel100JobRules => profile.Level == 100 && nativeData?.JobInputProfile == CombatJobNativeData.Level100Inputs &&
        transport is OwnedWorldCombatTransport { UsesLevel100Rules: true };
    private bool RedMageSwordsEnabled => job == "RDM" && (UsesLevel80JobRules || selectedJob90) || JobRotationProfile == CombatRedMageActionPolicy.Level100 ||
        job == "RDM" && UsesLevel100JobRules && EncounterPartyDefenseProfile == CombatEncounterPartyDefense.PartyDefense100;

    public IReadOnlyList<CombatJobModelAction> Actions(uint actionId)
    {
        if (!RedMageSwordsEnabled || actionId is < 45960 or > 45962) return ReadActions(actionId);
        bool extended = Resource("MANAFICATION") > 0;
        return ReadActions(actionId - 45960 + 7527).Select(skill => skill with
            { ActionId = actionId, Ready = skill.Ready && extended }).ToArray();
    }

    // Ownership is independent of readiness. The issued ID still identifies the native response.
    internal uint ManualButton(uint issued) => job switch
    {
        "NIN" => CombatJobNativeData.MudraButton(issued),
        "SCH" when profile.Level == 100 && issued == SeraphismTactics => EmergencyTactics,
        _ => issued
    };

    // Register native variants even while their shared button is cooling down.
    // ManualActions performs the actual proc and resource checks on each press.
    internal uint? AlternateManualButton(uint action) => job switch
    {
        "NIN" => CombatJobNativeData.ContinuationMudraId(action),
        "SCH" when profile.Level == 100 && action == EmergencyTactics => SeraphismTactics,
        "RDM" when action is >= 7527 and <= 7529 => action - 7527 + 45960,
        _ => null
    };

    internal bool OwnsManualButton(uint issued) => issued != 0 && Actions(ManualButton(issued)).Any(a => a.Kind != "limitbreak");
    internal bool SharedLocalInput => localPlayer && ManualTargeting &&
        transport is OwnedWorldCombatTransport owner && owner.JobSync.IsSynchronized();

    internal IReadOnlyList<CombatJobModelAction> ManualActions(uint issued)
    {
        var button = ManualButton(issued);
        if (job == "NIN" && button != issued && !CanContinueMudra) return [];
        if (job == "SCH" && button == EmergencyTactics && profile.Level == 100 &&
            (!SeraphismEnabled100 || (issued == SeraphismTactics) != (Resource(Seraphism.ChannelResource) > 0))) return [];
        if (job == "RDM" && issued is >= 45960 and <= 45962 && (!RedMageSwordsEnabled || Resource("MANAFICATION") <= 0)) return [];
        var rows = Actions(button);
        if (button != issued || rows.Count == 0 || rows.Any(a => a.Ready) || button is >= 45960 and <= 45962) return rows;
        foreach (var row in rows)
        {
            var resolved = UsesLevel80JobRules && row.UnlockLevel > profile.Level && row.LevelResolvedKey != row.Key
                ? row.LevelResolvedKey : row.ResolvedKey;
            if (resolved is not { Length: > 0 } key || key == row.Key ||
                !row.HotbarEntry && row.LevelResolvedKey != key) continue;
            var replacement = ActionByKey(key);
            // A level upgrade can itself have a conditional follow-up on the current hotbar.
            if (key == row.LevelResolvedKey && replacement?.ResolvedKey is { Length: > 0 } followUp &&
                followUp != key && followUp != row.Key) replacement = ActionByKey(followUp);
            if (replacement is { Kind: not "limitbreak" } && replacement.UnlockLevel <= profile.Level &&
                replacement.ResolvedKey == replacement.Key && replacement.ActionId != 0 &&
                (replacement.Ready || Player.ManualActionQueue.TryDelay(replacement, out _))) return [replacement];
        }
        return rows;
    }

    internal CombatJobModelAction? SelectManualAction(uint issued, Player.ManualActionQueue.Retry? retry = null, bool allowQueue = true)
    {
        // Re-read the issued button, including ranged swords. A key alone loses the native
        // range and ID, and a changed proc must never redirect an already queued request.
        return SelectManualAction(ManualActions(issued), retry, allowQueue);
    }

    private static CombatJobModelAction? SelectManualAction(IReadOnlyList<CombatJobModelAction> choices,
        Player.ManualActionQueue.Retry? retry, bool allowQueue)
    {
        bool Matches(CombatJobModelAction a) => a.Kind != "limitbreak" &&
            (retry == null || a.Key == retry.Value.Key && a.ActionId == retry.Value.ActionId);
        return choices.FirstOrDefault(a => Matches(a) && a.Ready) ?? (allowQueue
            ? choices.FirstOrDefault(a => Matches(a) && Player.ManualActionQueue.TryDelay(a, out _)) : null);
    }

    internal bool RequiresManualTarget(uint issued) =>
        SharedLocalInput && issued is not (24403 or 7419) &&
        Natives.Data?.Action(issued) is { TargetArea: false, IsPlayerAction: true } &&
        metadata(issued) is { HasTargetPermissions: true, CanTargetSelf: false } row &&
        (row.CanTargetHostile || row.CanTargetParty || row.CanTargetAlly);

    internal bool AcceptsSelectedPartyMember(uint issued) => SharedLocalInput &&
        metadata(issued) is { HasTargetPermissions: true, CanTargetSelf: true, CanTargetParty: true,
            CanTargetHostile: false, Range: > 0 };

    internal bool SelfOnlyButton(uint issued) => SharedLocalInput &&
        metadata(issued) is { HasTargetPermissions: true, CanTargetSelf: true, CanTargetParty: false,
            CanTargetAlly: false, CanTargetHostile: false };

    // The client still owns queueing and cast start. Do not predict the outcome
    // of a pending cast, an imminent resource event or a conditional replacement.
    internal string? ManualButtonBlock(uint issued)
    {
        if (issued == 0 || !SharedLocalInput || AwaitingInputResponse) return null;
        var choices = ManualActions(issued);
        if (choices.Count == 0 || SelectManualAction(choices, null, true) != null || EventDue(.5)) return null;
        if (choices.Any(a => a.Kind == "limitbreak" || a.ResolvedKey != a.Key || a.LevelResolvedKey != a.Key))
            return null;
        bool AllBlockedBy(string reason) => choices.All(a => a.Availability.GetProperty("status")
            .GetProperty("unavailableReasons").EnumerateArray().Any(value => value.ValueEquals(reason)));
        if (AllBlockedBy("not enough MP")) return "魔力不足。";
        if (AllBlockedBy("blocked by CD, animation lock or caster tax") || AllBlockedBy("blocked by secondary CD"))
            return "技能尚未冷却。";
        if (AllBlockedBy("not in combat (must wait for first damage application)"))
            return "该技能需要进入战斗后才能使用。";
        if (AllBlockedBy("skill requirements not satisfied"))
            return "尚未满足这个技能的使用条件。";
        return null;
    }

    internal bool CanContinueMudra => job == "NIN" && Resource("TEN_CHI_JIN") == 0 &&
        (Resource("MUDRA") > 0 || Resource("KASSATSU") > 0);

    internal CombatJobModelAction? ActionByKey(string key) => ReadActions(null, key).SingleOrDefault();
    internal bool RepeatedRecently(string key, double seconds)
    {
        var now = snapshot.GetProperty("time").GetDouble();
        var count = 0;
        foreach (var (sequence, time) in nativeInputConfirmedAt)
            if (time <= now && now - time <= seconds && inputActions.GetValueOrDefault(sequence) == key && ++count == 2)
                return true;
        return false;
    }

    // Simulator-owned consumable: source availability, lock, duration and recast remain authoritative.
    // This never requests a live inventory item or changes the captured food/party attributes.
    public bool TryUseDsrMedicine()
    {
        Guard();
        if(profile.Level!=90||!SelectedDsrPhase(BossModWindow?.Phase)||SourceDeathStateReason!=null||
            pendingInputs.Count!=0||job=="SMN"||job=="NIN"&&(Resource("MUDRA")>0||Resource("TEN_CHI_JIN")>0)||
            job=="RDM"&&Resource("DUALCAST")>0||
            (hitSettlement?.Medicine??hitSettlement?.Timeline?.At(snapshot.GetProperty("time").GetDouble()).Medicine)==null||
            !transport.TryRead(source,out var actor,out _)||actor is not{Alive:true})return false;
        var accepted = PressSourceMedicine();
        if(accepted)DiagnosticLog.Info($"[DsrMedicine] {job} sourceTime={snapshot.GetProperty("time").GetDouble():F3} phase={BossModWindow?.Phase}");
        return accepted;
    }

    internal bool TryUseMedicine100(uint item)
    {
        Guard();
        if (profile.Level != 100 || hitSettlement?.Medicine?.MedicineItem100 != item || SourceDeathStateReason != null ||
            pendingInputs.Count != 0 || !transport.TryRead(source, out var actor, out _) || actor is not { Alive: true }) return false;
        return PressSourceMedicine();
    }

    // A resolved item and the quick button share the scheduler's model-owned input.
    // The practice response never calls item use or touches inventory.
    internal bool TryUseMedicineItem(uint item)
    {
        Guard();
        var medicine = hitSettlement?.Medicine ??
            hitSettlement?.Timeline?.At(snapshot.GetProperty("time").GetDouble()).Medicine;
        if (medicine?.ItemId != item || !UsesLevel80JobRules && profile.Level is not (90 or 100) || SourceDeathStateReason != null ||
            !transport.TryRead(source, out var actor, out _) || actor is not { Alive: true } ||
            UsesLevel80JobRules && actor.TimersHeld) return false;
        return PressSourceMedicine();
    }

    private bool PressSourceMedicine()
    {
        var row=SourceActions(null,"TINCTURE").EnumerateArray().FirstOrDefault(a=>a.GetProperty("key").GetString()=="TINCTURE");
        if(row.ValueKind!=JsonValueKind.Object||row.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength()!=0)return false;
        var sequence = "medicine-" + Guid.NewGuid().ToString("N");
        var result=dispatch(new{op="press",id,action="TINCTURE",sequence,targets=new[]{1}});
        ReadState(result.GetProperty("state"));
        if (!result.GetProperty("accepted").GetBoolean() || Faulted) return false;
        return PresentMedicine(sequence);
    }

    private bool OrdinaryRecast100 => JobRotationProfile == CombatJobActionPolicy.Samurai100 ||
        CombatJobActionPolicy.OrdinaryAttackButton(JobRotationProfile) != 0;
    private bool OwnedActionTiming100 => UsesLevel100JobRules && NumericProfileId == CombatHitSettlement.Level100;
    private bool CaptureSelectedRecast => DsrLeyLinesProfile != null || OrdinaryRecast100 || OwnedActionTiming100;

    private JsonElement SourceActions(uint? actionId, string? actionKey = null)
    {
        if (sourceRevision == null || sourceActionCatalogRevision != sourceRevision())
        {
            sourceActionCatalog = null;
            sourceActionRows.Clear();
            sourceActionKeys.Clear();
        }
        // The complete catalog contains settlement IDs. A level-synced native
        // button may only be defined by the engine's exact-ID alias lookup.
        if (sourceActionCatalog is { } all && (actionId == null ||
            all.EnumerateArray().Any(a => InputActionId(a) == actionId))) return all;
        if (actionKey is { } selectedKey && sourceActionKeys.TryGetValue(selectedKey, out var keyed)) return keyed;
        if (actionId is { } selected && sourceActionRows.TryGetValue(selected, out var row)) return row;
        var catalog = (actionKey is { } requestedKey
            ? dispatch(new { op = "actions", id, actionKey = requestedKey, captureRecast = CaptureSelectedRecast })
            : actionId is { } query
                ? dispatch(new { op = "actions", id, actionId = query, captureRecast = CaptureSelectedRecast })
                : dispatch(new { op = "actions", id, captureRecast = CaptureSelectedRecast })).GetProperty("actions").Clone();
        if (sourceRevision != null)
        {
            sourceActionCatalogRevision = sourceRevision();
            if (actionKey is { } key)
            {
                if (catalog.GetArrayLength() > 0) sourceActionKeys[key] = catalog;
            }
            else if (actionId is { } selectedId)
            {
                sourceActionRows[selectedId] = catalog;
                // Exact button aliases are request-local. Never cache their
                // native input metadata under the canonical settlement key.
                foreach (var action in catalog.EnumerateArray())
                    if (!action.TryGetProperty("manualInputActionId", out _))
                        sourceActionKeys[action.GetProperty("key").GetString()!] = catalog;
            }
            else { sourceActionCatalog = catalog; sourceActionRows.Clear(); sourceActionKeys.Clear(); }
        }
        return catalog;
    }

    // A direct request can resolve to itself even after the base button has lost its follow-up.
    // Require the resource earned by the preceding weaponskill for both direct inputs and AI.
    private bool FollowUpReady(uint action) => (JobRotationProfile, action) switch
    {
        (CombatJobActionPolicy.DancerCombo100, 36985) => Resource("DANCE_OF_THE_DAWN_READY") > 0,
        (_, >= 34640 and <= 34643) when job == "VPR" => Resource("LEGACY_READY") == action - 34639,
        (_, 34644 or 34645) when job == "VPR" => Resource("UNCOILED_OGCD_READY") > 0,
        (_, 34636 or 34637) when job == "VPR" => Resource("COIL_OGCD_READY") > 0,
        (_, 34638 or 34639) when job == "VPR" => Resource("DEN_OGCD_READY") > 0,
        (_, 34634) when job == "VPR" => Resource("DEATH_RATTLE_READY") > 0,
        (_, 34635) when job == "VPR" => Resource("LAST_LASH_READY") > 0,
        _ => true,
    };

    private IReadOnlyList<CombatJobModelAction> ReadActions(uint? actionId, string? actionKey = null, IEnumerable<JsonElement>? sourceRows = null)
    {
        Guard();
        SynchronizeDsrLeyLinesGeometry();
        if (sourceRows == null && actionId == null && actionKey != null &&
            (priorityActionRows.HasValue || seatActionRows.HasValue) && sourceRevision?.Invoke() is { } revision)
        {
            var captureRecast = CaptureSelectedRecast;
            sourceRows = priorityActionRows?.ExactKey(actionKey, revision, captureRecast)
                ?? seatActionRows?.ExactKey(actionKey, revision, captureRecast);
        }
        // Native admission flags stay live even when source query rows are unchanged.
        var resurrectionLocked = ResurrectionActionLocked;
        uint? scholarRow = null;
        return (sourceRows ?? SourceActions(actionId, actionKey).EnumerateArray())
            .Where(a => InputActionId(a)>0 && (actionId == null || InputActionId(a) == actionId ||
                    a.TryGetProperty("manualInputActionId", out var alias) && alias.GetUInt32() == actionId)
                && (actionKey == null || a.GetProperty("key").GetString() == actionKey)).Select(a =>
            {
                var inputId = InputActionId(a);
                var availability = a.GetProperty("availability");
                var absolute=a.TryGetProperty("absoluteHealing",out var absoluteValue)&&absoluteValue.GetBoolean();
                var layered=a.TryGetProperty("layeredBarrier",out var layeredValue)&&layeredValue.GetBoolean();
                var healingPotency = a.GetProperty("healingPotency").GetDecimal();
                var overTime = a.GetProperty("overTime");
                var areaHeal = a.GetProperty("aoeHeal").GetBoolean();
                var healing = absolute || layered || healingPotency > 0 || overTime.EnumerateArray().Any(e => e.GetProperty("healing").GetBoolean());
                var native = healing && !areaHeal ? NativeMetadata(inputId) : null;
                var aoe = CombatGroundEffectRules.Embedded.Placement(job, inputId, profile.Level)?.Kind == "periodic" ||
                    areaHeal || healing && native is { HasTargetPermissions: true, CanTargetSelf: true, CastType: 2, EffectRange: > 0 };
                var key = a.GetProperty("key").GetString()!;
                var resolved = a.GetProperty("resolvedAction").GetString();
                var helperId = a.TryGetProperty("petCommandEffectActionId", out var helper) ? helper.GetUInt32() : 0u;
                return new CombatJobModelAction(key, inputId,
                    !resurrectionLocked && SourceDeathStateReason == null && FollowUpReady(inputId) &&
                    ScholarPetReady(key, helperId, ref scholarRow) && MnkMovementDenial(key) == null &&
                    availability.GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0 &&
                    resolved == key,
                    availability.GetProperty("instantCast").GetBoolean() ? 0 : availability.GetProperty("castTime").GetSingle(),
                    Math.Max(.6f, CaptureSelectedRecast&&availability.TryGetProperty("capturedRecastTime",out var nextRecast)
                        ?nextRecast.GetSingle():availability.GetProperty("cdRecastTime").GetSingle()),
                    availability.GetProperty("capturedManaCost").GetUInt32(), availability.Clone(), a.GetProperty("kind").GetString()!,
                    a.GetProperty("damagePotency").GetDecimal(),healingPotency,aoe,overTime.Clone(),a.GetProperty("comboReady").GetBoolean(),resolved,a.GetProperty("hasCombo").GetBoolean(),a.GetProperty("hotbarEntry").GetBoolean(),a.GetProperty("grantedResource").GetString(),a.GetProperty("cdName").GetString(),a.GetProperty("secondaryCdName").GetString(),a.GetProperty("unlockLevel").GetInt32(),a.GetProperty("levelResolvedAction").GetString(),absolute,layered,friendlyBindings.Values.Any(v=>v.Rule.ActionId==inputId),a.TryGetProperty("hitRecovery",out var recovery)&&recovery.GetBoolean(),helperId,a.TryGetProperty("dispel",out var dispel)&&dispel.GetBoolean(),a.TryGetProperty("vitalState",out var vital)&&vital.GetBoolean(),a.TryGetProperty("deathProtection",out var death)&&death.GetBoolean(),a.TryGetProperty("resurrection",out var raise)&&raise.GetBoolean(),FindMultiCenterHealingRule(inputId)!=null,friendlyBindings.Values.Any(v=>v.Rule.ActionId==inputId&&v.Rule.ExplicitOnly),healingPayloadRules.Any(r=>r.ActionId==inputId&&r.ExplicitOnly),a.TryGetProperty("dynamicAuraHealing",out var auraFlag)&&auraFlag.GetBoolean(),a.TryGetProperty("explicitHitRecovery",out var weaponFlag)&&weaponFlag.GetBoolean());
            }).ToArray();
    }
    public string? EncounterPartyDefenseProfile { get; }
    private static uint InputActionId(JsonElement action)=>action.GetProperty("id").ValueKind==JsonValueKind.Number?action.GetProperty("id").GetUInt32():
        action.TryGetProperty("nativeInputActionId",out var alias)&&alias.ValueKind==JsonValueKind.Number?alias.GetUInt32():0;

    public void SetFriendlyParty(IReadOnlyList<CombatActorToken> party)
    {
        Guard();
        var unchanged = party.Count == friendlyParty.Length;
        for (var i = 0; unchanged && i < party.Count; i++)
            unchanged = party[i] == friendlyParty[i];
        if (!unchanged)
        {
            if(party.Count is <1 or >8||party.Distinct().Count()!=party.Count||party.Any(t=>t.WorldId!=source.WorldId||t.Generation!=source.Generation))
                throw new InvalidOperationException("Invalid owned friendly party roster.");
            friendlyParty=party.ToImmutableArray();
        }
        if(Resource("PARTY_SIZE")!=party.Count)ReadState(dispatch(new{op="partySize",id,count=party.Count}));
    }
    // A rejected input may be retried with a fresh native sequence. Never downgrade a
    // source fault or a failure after the engine has already consumed the action.
    internal bool CanDeclineInput(string sequence) => !Faulted && SourceDeathStateReason == null && !sequences.ContainsKey(sequence);

    public string? UnsupportedActionReason { get; private set; }
    public bool Press(string action, string sequence, IReadOnlyList<CombatActorToken> targets, bool healing = false, bool deferNative = false,
        IReadOnlyList<CombatActorToken>? friendlyTargets = null,ushort nativeSequence=0,System.Numerics.Vector3? groundPosition=null, uint? acceptedMudraId=null, uint? redMageSwordId=null, bool finishWithoutTarget=false, bool manualRequest=false)
    {
        Guard();
        if (ResurrectionActionLocked)
        {
            UnsupportedActionReason = "Only movement is available during resurrection protection.";
            return false;
        }
        UnsupportedActionReason = MnkMovementDenial(action) ?? (MnkEarthEnabled?null:CombatMnkNativeAdmission.Denial(job, profile.Level, action));
        if (UnsupportedActionReason != null) return false;
        ObserveBrotherhoodLifetime();
        if(MnkEarthEnabled&&action=="EARTHS_REPLY"&&Resource("EARTHS_RESOLVE")>0&&transport is ICombatMnkEarthTransport earth&&
            !earth.HasOwnedMnkEarthStatus(source,"EARTHS_RESOLVE",CombatMnkEarthRules.Rule.ResolveStatus))
            throw new InvalidOperationException("Enhanced Earth's Reply requires its confirmed owned native Resolve status.");
        if(SourceDeathStateReason!=null)throw new InvalidOperationException(SourceDeathStateReason);
        if (groundPosition is { } location && (!float.IsFinite(location.X) || !float.IsFinite(location.Y) || !float.IsFinite(location.Z)))
            throw new InvalidOperationException("A ground input requires finite coordinates.");
        var fingerprint = JsonSerializer.Serialize(new { action, targets, healing, friendlyTargets, ground = groundPosition is { } point ? new { point.X, point.Y, point.Z } : null, acceptedMudraId, redMageSwordId, finishWithoutTarget });
        if (sequences.TryGetValue(sequence, out var retained))
        {
            if (retained.Fingerprint != fingerprint) throw new InvalidOperationException("A source sequence changed its frozen action or targets.");
            return retained.Accepted;
        }
        if (sequences.Count >= 4096 || targets.Count is < 1 or > 16 || healing && targets.Count > 8 || targets.Distinct().Count() != targets.Count)
            throw new InvalidOperationException("The source input or target capacity is invalid.");
        var skill = ActionByKey(action);
        if (skill == null || !skill.Ready) return false;
        if (redMageSwordId is { } sword)
        {
            if (!RedMageSwordsEnabled || sword is < 45960 or > 45962 || skill.ActionId != sword - 45960 + 7527 ||
                Resource("MANAFICATION") <= 0 || healing || targets.Count != 1) return false;
            skill = skill with { ActionId = sword };
        }
        if (acceptedMudraId.HasValue && (job != "NIN" || (!UsesLevel80JobRules && !selectedJob90 && JobRotationProfile != CombatNinja90Rotation.Level100) ||
            CombatJobNativeData.ContinuationMudraId(skill.ActionId) != acceptedMudraId))
            throw new InvalidOperationException("The accepted mudra does not match the selected sign.");
        if (acceptedMudraId.HasValue && !CanContinueMudra) return false;
        if (!TryPrepareMnkMovement(action, targets, healing, groundPosition, out var move)) return false;
        PrepareMeleeUtility(skill,targets,healing);
        PrepareRoleResistance(skill,targets,healing);
        var barrierRule=CombatPercentBarrierRules.Embedded.Find(CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,skill.ActionId,profile.Level);
        if(barrierRule?.StackPercentages!=null)
        {
            var resource=snapshot.GetProperty("resources").EnumerateArray().FirstOrDefault(r=>r.GetProperty("key").GetString()==barrierRule.StackResource);
            inputBarrierStacks[sequence]=resource.ValueKind==JsonValueKind.Object?(int)resource.GetProperty("value").GetDecimal():0;
        }
        ValidatePartner();
        ValidateFriendlyLinks();
        if(action=="CLOSED_POSITION"&&(targets.Count!=1||targets[0]==source||!friendlyParty.Contains(targets[0])))
            throw new InvalidOperationException("Closed Position requires another owned party target.");
        if (ManualTargeting && skill.ActionId is 7571 or 7537 && (!healing || targets.Count != 1 || targets[0] == source || !friendlyParty.Contains(targets[0]))) return false;
        if (TankStatusProfile != null && action == "INTERVENTION" &&
            (!healing || targets.Count != 1 || targets[0] == source || !friendlyParty.Contains(targets[0])))
            return false;
        partnerBinding?.CaptureInput(sequence);
        if ((redMageSwordId.HasValue ? NativeMetadata(skill.ActionId) : metadata(skill.ActionId)) is not { } native || !transport.TryRead(source, out var caster, out _) || caster == null || !caster.Alive || caster.LocalPlayer!=localPlayer || localPlayer&&nativeSequence==0)
            throw new InvalidOperationException("The source action cannot be admitted without native ownership and metadata.");
        if (finishWithoutTarget && (job != "DNC" || !(UsesLevel100JobRules || selectedManual90 || UsesLevel80JobRules && ManualTargeting) ||
            skill.ActionId is not (16192 or 16196) || !healing || targets.Count != 1 || targets[0] != source ||
            native is not { CanTargetSelf: true, Range: 0, CastType: 2, EffectRange: > 0 } ||
            (skill.ActionId == 16192 ? Resource("STANDARD_DANCE") != 2 : Resource("TECHNICAL_DANCE") != 4))) return false;
        var edenSeraphism = SeraphismEnabled100 && skill.ActionId == SeraphismAction;
        if (edenSeraphism && (!healing || targets.Count != 1 || targets[0] != source || !friendlyParty.Contains(source) ||
            native is not { HasTargetPermissions: true, CanTargetSelf: true, CanTargetParty: false, Range: 0, EffectRange: 0 } ||
            !CanReleaseSeraphism())) return false;
        ValidateEnemyAreaInput(skill,targets,healing,native);
        if(CombatPersistentPetRules.Embedded.Find(job,skill.ActionId,profile.Level)!=null&&(!healing||targets.Count!=1||targets[0]!=source||!native.HasTargetPermissions||!native.CanTargetSelf))
            throw new InvalidOperationException("A persistent summon requires its exact owned self spell input.");
        var dsrLeyLines=PrepareDsrLeyLinesInput(skill,sequence,targets,healing,groundPosition,nativeSequence,native);
        var groundInstance=PrepareGroundPlacement(skill,sequence,groundPosition,caster);
        if(groundInstance!=null&&pendingGroundPlacements[sequence].Rule.Kind=="periodic")targets=new[]{source};
        SynchronizeGroundRecipients();
        var multiCenter=PrepareMultiCenterHealing(skill,sequence,healing,targets,friendlyTargets??targets,native);
        if(multiCenter!=null)targets=new[]{source};
        var aura=PrepareAuraInput(skill,sequence,healing,targets,friendlyTargets??targets,native,caster);
        if(aura!=null)targets=new[]{source};
        // The button targets the caster. Shield recipients are selected at release.
        var selfAreaHeal = healing && (UsesLevel80JobRules || profile.Level == 90 || profile.Level == 100 &&
            transport is OwnedWorldCombatTransport { UsesLevel100Rules: true }) && skill.AoeHeal && skill.DamagePotency == 0 &&
            skill.PetCommandEffectActionId == 0 && job is ("WHM" or "SCH" or "AST" or "SGE") &&
            native is { HasTargetPermissions: true, CanTargetSelf: true, CanTargetHostile: false, CastType: 2, Range: 0, EffectRange: > 0 };
        bool snapshotPlumeArea = UwuPlumeArea && deferNative && !healing && skill.CastSeconds > 0 && native is { EffectRange: > 0, CastType: > 1 };
        foreach (var target in targets)
            if (target.WorldId != source.WorldId || target.Generation != source.Generation ||
                !transport.TryRead(target, out var state, out _) || state == null || (!state.Alive != skill.Resurrection) ||
                healing == (caster.Hostile != state.Hostile) ||
                native.HasTargetPermissions&&healing&&target!=source&&!state.PartyMember&&!native.CanTargetAlly ||
                !(selfAreaHeal && (target == source || friendlyParty.Contains(target))) && !(snapshotPlumeArea && target != targets[0]) &&
                !((skill.LayeredBarrier || HealingPayloadPartyArea(skill)) && skill.AoeHeal) && !WithinActionRange(caster, state, native, targets[0], !healing))
            {
                if (ManualTargeting)
                {
                    UnsupportedActionReason = "Input target unavailable or outside the action range.";
                    return false;
                }
                throw new InvalidOperationException("The source input references a stale or dead target.");
            }
        if (ManualTargeting && deferNative && move == null && !TryPrepareManualMovement(native, targets[0], groundPosition, out move)) return false;
        PrepareResurrectionInput(skill,sequence,targets,healing,native,caster);
        if (skill.Resurrection) friendlyTargets = targets;
        PrepareMnkFeintInput(skill,targets,healing);
        PrepareMeleeControlInput(skill,sequence,targets,healing);
        var petCommand=PreparePetCommand(skill,sequence,healing,targets,friendlyTargets);
        var friendlyLink=PrepareFriendlyLink(skill,sequence,targets,healing,native);
        var healingPayload=PrepareHealingPayload(skill,sequence,healing,HealingPayloadPartyArea(skill)?friendlyTargets??targets:targets);
        var time = snapshot.GetProperty("time").GetDouble();
        var groundPop=CombatGroundEffectRules.Embedded.Pop(job,skill.ActionId,profile.Level);
        var stellarInput = job == "AST" && skill.ActionId is 7439 or 8324 && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules);
        var recipients=petCommand != null ? petCommandInputs[sequence].Recipients :
            edenSeraphism || stellarInput ? friendlyParty : groundInstance!=null&&pendingGroundPlacements[sequence].Rule.Kind=="periodic"?pendingGroundPlacements[sequence].Recipients:groundPop!=null&&groundPlacements.TryGetValue(groundPop.Resource,out var ground)?GroundRecipients(ground):
            MnkEarthEnabled&&skill.ActionId==CombatMnkEarthRules.Rule.ReplyAction?MnkReplyRecipients(skill,healing,targets,friendlyTargets):
            (friendlyTargets??(healing?targets:new[]{source})).ToImmutableArray();
        var pepsis = PreparePepsis(skill, sequence, native, ref recipients);
        if(recipients.Length>8||groundPop==null&&recipients.Length<1)throw new InvalidOperationException("Invalid healing recipients.");
        var layeredRecipients=PrepareLayeredRecipients(skill,sequence,healing,recipients);
        var dsrWhmTarget=PrepareDsrWhmInput(skill,sequence,healing,targets,recipients);
        PrepareDispelInput(skill,sequence,targets,recipients,healing,native,caster);
        var vitalTarget=PrepareVitalInput(skill,sequence,targets,recipients,healing,native,caster);
        if(skill.DeathProtection){
            var deathRule=CombatDeathProtectionRule.Find(job,skill.ActionId,profile.Level);
            if(deathRule==null||targets.Count!=1||recipients.Length!=1||!native.HasTargetPermissions||
                (targets[0]==source? !healing||!native.CanTargetSelf:healing||!deathRule.AllowHostileBinding||!native.CanTargetHostile))throw new InvalidOperationException("Death protection requires its exact reviewed self or hostile native input identity");
            deathInputTargets.Add(sequence,targets[0]);
        }
        if(skill.AbsoluteHealing)
        {
            var rule=CombatAbsoluteHealingRules.Embedded.Find(job,skill.ActionId,profile.Level)??throw new InvalidOperationException("Absolute healing requires a matching native version profile.");
            if(!healing||targets.Count!=1||recipients.Length!=1||recipients[0]!=targets[0]||
                !AbsoluteRecipientAllowed(native,caster,targets[0]))throw new InvalidOperationException("Absolute healing requires its single selected owned friendly recipient.");
            absoluteInputs.Add(sequence,(rule,targets[0]));
        }
        friendlyOrigins[(action,time)]=recipients;
        SetFriendlySequence(sequence, recipients);
        if (ManualTargeting && healing && skill.AoeHeal && native.Range > 0 && native.EffectRange > 0 && targets.Count == 1)
            healingCentres[sequence] = targets[0];
        inputParties[sequence] = UsesPainterLandscape && skill.ActionId == 34675
            ? friendlyParty.Where(t => transport.TryRead(t, out var ally, out _) && ally is { Alive: true } &&
                System.Numerics.Vector3.Distance(caster.Position, ally.Position) <= native.EffectRange + ally.HitboxRadius).ToImmutableArray()
            : friendlyParty;
        inputActions[sequence]=action;
        inputKinds[sequence]=skill.Kind;
        if(skill.OverTime.EnumerateArray().Any(effect=>!effect.GetProperty("healing").GetBoolean()))periodicDamageInputs.Add(sequence);
        if(!healing&&(skill.DamagePotency>0||periodicDamageInputs.Contains(sequence)))hostileDamageInputs.Add(sequence);
        if(CombatConditionalHealingRules.Embedded.Find(job,skill.ActionId,profile.Level) is{} conditional)
        {
            if(!healing||targets.Count!=1||conditional.SelfOnly&&targets[0]!=source||targets[0]!=source&&!native.CanTargetParty)
                throw new InvalidOperationException("Conditional healing requires its permitted selected self/party target.");
            conditionalInputs.Add(sequence,(conditional,targets.Single()));
        }
        foreach(var effect in skill.OverTime.EnumerateArray().Where(e=>e.GetProperty("healing").GetBoolean()))
            friendlyEffects[effect.GetProperty("effect").GetString()!]=recipients;
        if (petCommand != null)
            statusInputs[sequence] = (skill.ActionId, targets[0]);
        else if (edenSeraphism || job == "WHM" && profile.Level == 100 && skill.ActionId == 37011 && transport is OwnedWorldCombatTransport { UsesLevel100Rules: true } ||
            skill.PetCommandEffectActionId > 0 || skill.Key == "KERACHOLE" &&
            EncounterPartyDefenseProfile is CombatEncounterPartyDefense.SageProfile80 or CombatEncounterPartyDefense.SageProfile90)
            statusInputs[sequence] = (skill.ActionId, source);
        if(healing&&recipients.Length==1)singleHealingTarget=recipients[0];
        if(deferNative || edenSeraphism || pepsis != null)pendingInputs.Add(sequence);
        if(localPlayer)nativeSequences.Add(sequence,nativeSequence);
        bool viperContinuation = job == "VPR" && skill.ActionId is
            (>= 34608 and <= 34613) or (>= 34616 and <= 34619) or 34621 or 34622 or 34624 or 34625;
        // Drakesbane accepts either fourth step. The upstream single-resource nativeCombo cannot describe both.
        bool drakesbane = job == "DRG" && skill.Key == "DRAKESBANE" && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules) &&
            (Resource("DRG_CHAOS_COMBO_TRACKER") == 4 || Resource("DRG_HEAVENS_COMBO_TRACKER") == 4);
        if (skill.HasCombo && skill.ComboReady || viperContinuation || drakesbane) comboContinuations.Add(sequence);
        if(healing)friendlyInputs.Add(sequence);
        if(!IsDsrBenison(skill)&&!IsEnemyAreaMitigation(skill)&&!IsMeleeControl(skill)&&(!skill.DynamicAuraHealing&&!skill.Resurrection&&!skill.DeathProtection&&!skill.VitalState&&!skill.Dispel&&!skill.FriendlyLink&&!skill.AbsoluteHealing&&!skill.LayeredBarrier&&skill.DamagePotency==0&&skill.HealingPotency==0&&skill.OverTime.GetArrayLength()==0||CombatGroundEffectRules.Embedded.Pop(job,skill.ActionId,profile.Level)!=null||MnkEarthEnabled&&skill.ActionId==CombatMnkEarthRules.Rule.RiddleAction))statusInputs[sequence]=(acceptedMudraId ?? skill.ActionId,targets[0]);
        var sourceHealingMagicWindowed=skill.Kind=="spell"&&(skill.DamagePotency==0||skill.ActionId==24318)&&(skill.HealingPotency>0||skill.OverTime.EnumerateArray().Any(e=>e.GetProperty("healing").GetBoolean()))&&transport is ICombatSourceHealingMagic;
        if (pepsis != null) statusInputs[sequence] = (skill.ActionId, source);
        var receivedHealingWindowed=transport is ICombatSourceHealingMagic&&(pepsis != null||IsDsrBenison(skill)||skill.HealingPotency>0||skill.OverTime.EnumerateArray().Any(e=>e.GetProperty("healing").GetBoolean())||CombatComboHealingRules.Embedded.Find(job,skill.ActionId,profile.Level)!=null||weaponHitRecoveryRules.Count>0);
        var receivedTargets=receivedHealingWindowed?recipients.Select(t=>t.InstanceId.ToString("N")).ToArray():null;
        var fieldTargets=FieldTargets(sequence);
        var sourceHealingMagic=Array.Empty<string>();
        var dsrColor = job == "PCT" && profile.Level == 90 && (selectedJob90 || SelectedDsrPhase(BossModWindow?.Phase)) &&
            !healing && skill.ActionId is >= 34650 and <= 34661;
        var painterCast = deferNative && JobRotationProfile == CombatJobActionPolicy.Pictomancer100 && skill.CastSeconds > 0 &&
            skill.ActionId is (>= 34650 and <= 34661) or (>= 34664 and <= 34669) or 34688;
        var saltBurst = skill.ActionId == 25755 && SharedSalt ? CaptureSaltBurst() : null;
        var emptyAttack = healing && ManualTargeting && targets.Count == 1 && targets[0] == source &&
            Player.PlayerTargeting.AllowsEmptyAttack(skill, native);
        var noHostileContact = emptyAttack || finishWithoutTarget ||
            healing && Player.PlayerTargeting.IsDualEffectCircle(skill, native);
        JsonElement result;
        try
        {
            if (sourceHealingMagicWindowed) ObserveSourceHealingMagic(snapshot.GetProperty("time").GetDouble());
            if (receivedHealingWindowed) ObserveReceivedHealing(snapshot.GetProperty("time").GetDouble());
            var sourceTargets = healing ? new[] { 1 } : targets.Select(t => AssignEnemyNumber(t) ?? throw new InvalidOperationException("All source enemy slots remain active.")).ToArray();
            // Living Shadow targets its owner on input. The pet's five damaging attacks use the
            // owner's established enemy, which can be a different target slot after a phase kill.
            if (healing && LivingShadowEnabled && skill.ActionId == 16472 &&
                SummonEnemy is { } enemy && transport.TryRead(enemy, out var locked, out _) &&
                locked is { Alive: true, Targetable: true, Hostile: true } && enemyNumbers.TryGetValue(enemy, out var enemyIndex))
                sourceTargets = [enemyIndex];
            if (saltBurst is { Targets.Count: > 0 }) sourceTargets = saltBurst.Targets.Keys.ToArray();
            ProjectEncounterTargetEffects();result = dispatch(new { op = "press", id, action, sequence, noHostileContact, pepsis,
            targets = sourceTargets, dsrColor, painterCast, healTargetCount = Math.Max(1,recipients.Length),dsrLeyLines,groundInstance,layeredRecipients,dsrWhmTarget,friendlyLink,healingPayload,petCommand,multiCenter,aura,sourceHealingMagic,sourceHealingMagicWindowed,receivedTargets,fieldTargets,vitalTarget,ownedActorToken=source.InstanceId.ToString("N") }); }
        catch (Exception error) { Faulted = true; Failure = error.Message; throw; }
        var accepted = result.GetProperty("accepted").GetBoolean();
        if (!accepted && pepsis != null) { pepsisInputs.Remove(sequence); pendingInputs.Remove(sequence); statusInputs.Remove(sequence); }
        if (!accepted && skill.Resurrection) resurrectionInputs.Remove(sequence);
        if (accepted && !healing && (!ManualTargeting || hostileDamageInputs.Contains(sequence))) lastAcceptedEnemy = autoTarget = targets[0];
        sequences.Add(sequence, (fingerprint, accepted, accepted ? CurrentAiBonus : default));
        if (accepted && ManagedSourceLife && !skill.Resurrection && transport is OwnedWorldCombatTransport lifeOwner &&
            (healing || friendlyTargets != null || skill.HealingPotency > 0 || PartyGrantActions.Contains(action)) &&
            groundInstance == null && !skill.DynamicAuraHealing && !edenSeraphism)
        {
            // A self-targeted button can release a party mitigation or a pet
            // command. Keep selected allies outside the party as well.
            var roster = inputParties[sequence];
            var lives = new (CombatActorToken Target, long? Life)[roster.Length];
            for (int i = 0; i < roster.Length; ++i) lives[i] = (roster[i], lifeOwner.BoundLife(roster[i]));
            foreach (var ally in recipients)
            {
                if (roster.Contains(ally)) continue;
                Array.Resize(ref lives, lives.Length + 1);
                lives[^1] = (ally, lifeOwner.BoundLife(ally));
            }
            friendlyLives[sequence] = lives;
        }
        if (accepted && painterCast) painterCastInputs.Add(sequence);
        if (accepted && deferNative && transport is OwnedWorldCombatTransport synced && synced.JobSync.IsSynchronized())
            PrepareProtectionRecipients(sequence, skill, native, healing);
        if (accepted && ManualTargeting && transport is OwnedWorldCombatTransport && skill.ActionId is 16 or 7540 or 7571 && targets.Count == 1)
            utilityInputs[sequence] = (skill.ActionId, targets[0]);
        // A remote seat's native sequence belongs only to the requesting client.
        bool showRelease = deferNative && (localPlayer ? nativeSequence != 0 : manualRequest && ManualTargeting);
        if (accepted && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules || manualRequest && healing && profile.Level is 90 or 100) &&
            Player.PlayerTargeting.IsDualEffectCircle(skill, native))
        {
            // Only the friendly-only manual path needs a placeholder outside selected combat.
            // When enemies are present the ordinary release must keep their actual target list.
            if (healing) friendlyOnlyAreaInputs.Add(sequence);
            if (showRelease) pendingDirectReleases[sequence] = (skill.ActionId, source);
            else if (healing) statusInputs[sequence] = (skill.ActionId, source);
        }
        if (accepted && emptyAttack && !finishWithoutTarget && !Player.PlayerTargeting.IsDualEffectCircle(skill, native))
        {
            // The engine still has one slot for the cast. It must never damage the caster.
            friendlyOnlyAreaInputs.Add(sequence);
            if (showRelease) pendingDirectReleases[sequence] = (skill.ActionId, source);
            else statusInputs[sequence] = (skill.ActionId, source);
        }
        if (accepted && finishWithoutTarget)
        {
            untargetedDanceInputs.Add(sequence);
            statusInputs[sequence] = (skill.ActionId, source);
        }
        if (accepted && UsesPainterLandscape && skill.ActionId == 34675 && groundPosition is { } landscape)
            painterLandscape = (sequence, landscape);
        if (accepted && skill.ActionId == 3639 && SharedSalt)
        {
            saltPlacement = (sequence, caster.Position);
            statusInputs[sequence] = (skill.ActionId, source);
        }
        if (accepted && (saltBurst is { Targets.Count: 0 } || stellarInput)) statusInputs[sequence] = (skill.ActionId, source);
        if (accepted && saltBurst != null) saltBursts.Add(sequence, saltBurst);
        if (accepted && redMageSwordId.HasValue) redMageSwordInputs.Add(sequence, redMageSwordId.Value);
        if(!accepted)RetireDsrLeyLinesInput(sequence);
        if(accepted&&IsEnemyAreaMitigation(skill))enemyAreaInputs.Add(sequence);
        if (accepted && (UwuPlumeArea || UsesLevel100JobRules || ManualTargeting || profile.Level == 90 && SelectedDsrPhase(BossModWindow?.Phase) ||
            targets.Count > 1 && transport is OwnedWorldCombatTransport { Encounter90: not null }) &&
            !healing && (skill.DamagePotency > 0 || job == "MCH" && skill.ActionId == 2878) && groundPosition == null)
        {
            var captured = new ConfirmedDirectTargets(skill.ActionId, native, targets[0],
                targets.ToDictionary(t => enemyNumbers[t], t => t), false);
            directTargetSnapshots[sequence] = captured with
                { Confirmed = !(UwuPlumeArea && deferNative) && skill.CastSeconds == 0 && DirectTargetsEligible(captured) };
        }
        if (accepted && dsrRoleDebuff is { } debuff && skill.ActionId == debuff.Action && !healing && targets.Count == 1 &&
            (debuff.Action != 7549 || UsesLevel80JobRules || BossModWindow?.HasMovementPlan == true || BossModWindow?.Phase is "P1" or "P1.5" or "P6"))
            roleDebuffInput = (sequence, targets[0]);
        // Capture the pre-press combo. The pinned job model consumes Meikyo on confirmation.
        if (accepted && JobRotationProfile == CombatJobActionPolicy.Samurai100 && skill.ActionId is (7479 or 7482 or 7485) &&
            (Resource("MEIKYO_SHISUI") > 0 || skill.ActionId != 7482 && skill.HasCombo && skill.ComboReady))
            fukaGrants.Add(sequence);
        if(accepted)CaptureDsrDragoonNativeInput(skill,sequence);
        if(accepted)CaptureThreeHitInput(skill,sequence,targets,healing);
        if(accepted)CaptureBunshinInput(skill,sequence,targets,healing);
        // A pure regeneration has no direct hit to acknowledge the button. The ticks stay on their own clock.
        if (accepted && showRelease && ManualTargeting && healing && targets.Count == 1 &&
            skill.HealingPotency == 0 && skill.DamagePotency == 0 && groundInstance == null && !skill.DynamicAuraHealing &&
            !skill.MultiCenterHealing && skill.PetCommandEffectActionId == 0 && !conditionalInputs.ContainsKey(sequence) &&
            skill.OverTime.EnumerateArray().Any(effect => effect.GetProperty("healing").GetBoolean()))
            statusInputs.TryAdd(sequence, (skill.ActionId, targets[0]));
        if (accepted && ManualTargeting && job == "MCH" && skill.ActionId == 7418)
            statusInputs[sequence] = (skill.ActionId, source);
        if (accepted && selectedSummoner && PrimalSummons.TryGetValue(skill.ActionId, out var primal))
        {
            currentPrimal = (sequence, primal);
            // Acknowledge the summoner's input once. The delayed attack belongs to the primal.
            statusInputs[sequence] = (skill.ActionId, targets[0]);
        }
        // A marker-only release consumes the one native action and forces a separate HUD
        // message at impact. Let ordinary attacks carry damage and hit flags themselves.
        // Manual chains and Machinist attacks start their animation before a delayed hit.
        if (accepted && showRelease && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules) &&
            !pendingDirectReleases.ContainsKey(sequence) && !statusInputs.ContainsKey(sequence) &&
            !threeHitApplications.ContainsKey(sequence) && !fukaGrants.Contains(sequence) && skill.PetCommandEffectActionId == 0)
        {
            bool manualAttack = ManualTargeting && !healing && skill.DamagePotency > 0 &&
                (selectedManual90 && job == "DRG" && skill.Kind == "weaponskill" ||
                 manualRequest && transport is ICombatPeriodicTransport &&
                    (CombatJobActionPolicy.NeedsManualAttackRelease(job, skill) ||
                     selectedManual90 && job == "DRK" && skill.ActionId == 7392 && Resource("DELIRIUM") > 0));
            bool manualHeal = healing && ManualTargeting && transport is ICombatPeriodicTransport &&
                skill.Kind is ("weaponskill" or "spell" or "ability") && groundPosition == null &&
                !redMageSwordId.HasValue && saltBurst == null && groundInstance == null &&
                !IsMeleeControl(skill) && !IsEnemyAreaMitigation(skill) &&
                skill.HealingPotency > 0 && !skill.MultiCenterHealing && !skill.DynamicAuraHealing &&
                !skill.Resurrection && !skill.VitalState && !skill.LayeredBarrier && !skill.AbsoluteHealing &&
                !skill.FriendlyLink && !skill.Dispel && !conditionalInputs.ContainsKey(sequence) && !IsDsrBenison(skill);
            if (manualAttack || manualHeal)
                pendingDirectReleases[sequence] = (skill.ActionId, native.CanTargetSelf && native.Range == 0 ? source : targets[0]);
        }
        CaptureSummonTargets(sequence);
        if(accepted)ObserveAcceptedResurrectedAction(skill.ActionId);
        ReadState(result.GetProperty("state"));
        if (accepted && !Faulted && move != null)
        {
            if (pendingManual.TryGetValue(sequence, out var held)) held.Move = move;
            else move();
        }
        return accepted && !Faulted && (deferNative || !edenSeraphism && pepsis == null || CompleteInput(sequence));
    }

    internal Func<string, bool>? InputContextCurrent { get; set; }

    public bool CompleteInput(string sequence)
    {
        Guard();
        if (!IsInputCurrent(sequence)) { CancelInput(sequence); return false; }
        return pendingManual.TryGetValue(sequence, out var held) ? ReleaseManual(sequence, held) : CompletePendingInput(sequence);
    }

    private bool CompletePendingInput(string sequence)
    {
        // A cancelled request was accepted at cast start but can no longer be confirmed.
        if (cancelledInputs.Contains(sequence)) return false;
        if (SeraphismInput100(sequence))
        {
            if (!pendingInputs.Contains(sequence)) return nativeInputGlobals.ContainsKey(sequence);
            if (!CanReleaseSeraphism()) { CancelInput(sequence); return false; }
        }
        if(!pendingInputs.Remove(sequence))return sequences.TryGetValue(sequence,out var input)&&input.Accepted;
        CaptureProtectionRecipients(sequence);
        CaptureRaisePosition(sequence);
        if (ManualTargeting && job == "MCH") BeginOrEndFlamethrower(sequence);
        if (SamuraiRecovery90) ObserveSamuraiAction(sequence);
        if (painterCastInputs.Remove(sequence))
        {
            ReadState(dispatch(new { op = "settlePainterCast", id, sequence }));
            if (Faulted) return false;
        }
        if (directTargetSnapshots.TryGetValue(sequence, out var direct) && !direct.Confirmed)
        {
            if (UwuPlumeArea || direct.Targets.Count > 1 &&
                (ManualTargeting || transport is OwnedWorldCombatTransport { Encounter90: not null }))
            {
                var allowed = ReachableHostileTargets(direct.Primary, direct.Targets.Values.ToArray(), direct.Metadata);
                directTargetSnapshots[sequence] = direct with { Confirmed = true, Targets = direct.Targets.Where(t => allowed.Contains(t.Value)).ToDictionary() };
            }
            else directTargetSnapshots[sequence] = direct with { Confirmed = DirectTargetsEligible(direct) };
        }
        // A completed cast or instant request can unlock the next action before impact.
        // Only project resources already generated by the model. Hit effects still require a receipt.
        if (directTargetSnapshots.TryGetValue(sequence, out var completedDirect)
            ? completedDirect.Confirmed && completedDirect.Targets.Count > 0
            : ManualTargeting || JobRotationProfile == CombatJobActionPolicy.Pictomancer100 ||
              job is "VPR" or "RPR" or "BLM" or "SAM" || job == "PCT" && profile.Level == 90)
            completedSourceInputs.Add(sequence);
        if (pendingDirectReleases.Remove(sequence, out var marker) && !releasedSequences.Contains(sequence) &&
            (!directTargetSnapshots.TryGetValue(sequence, out var captured) || marker.Target == source || captured.Confirmed && captured.Targets.ContainsValue(marker.Target)) &&
            transport.TryRead(source, out var owner, out _) && owner is { Alive: true } &&
            transport.TryRead(marker.Target, out var victim, out _) && victim is { Alive: true, Targetable: true })
        {
            // Acknowledge the release once. HP, procs and recovery still wait for impact.
            var target = new GameObjectId { Id = marker.Target.GameObjectId };
            var release = EmitMarkerRelease(sequence, new(marker.Action, ActionType.Action, 0, (ushort)marker.Action,
                0, 0, owner.Rotation, owner.Position, AnimationTarget: target,
                Targets: [new(target, [ActionEffectEntry.ActionMarker(marker.Action, comboContinuations.Contains(sequence))])],
                SourceSequence: nativeSequences.GetValueOrDefault(sequence)));
            if (release == 0) { Faulted = true; Failure = "Direct action release failed."; return false; }
            releasedSequences.Add(sequence);
            presentedActions[(sequence, marker.Action)] = release;
            transport.Confirm(marker.Target, release, 0, victim.Health);
            if (friendlyOnlyAreaInputs.Contains(sequence) || untargetedDanceInputs.Contains(sequence))
            {
                nativeInputGlobals[sequence] = release;
                ConfirmNativeInput(sequence);
            }
        }
        if(enemyAreaInputs.Contains(sequence)){SynchronizeJobState();return !Faulted;}
        // A delayed native acknowledgement may already have queued the impact.
        // Confirm the conversion before draining any of its healing events.
        if ((petCommandInputs.ContainsKey(sequence) || pepsisInputs.ContainsKey(sequence)) &&
            statusInputs.Remove(sequence, out var early) && !ReleaseStatusInput(sequence, early.Action, early.Target)) return false;
        if(conditionalInputs.ContainsKey(sequence)){statusInputs.Remove(sequence);SynchronizeJobState();return !Faulted;}
        if(statusInputs.TryGetValue(sequence,out var derived)&&CombatGroundEffectRules.Embedded.Pop(job,derived.Action,profile.Level)!=null)
        {
            statusInputs.Remove(sequence);
            if(!ReleaseStatusInput(sequence,derived.Action,derived.Target))return false;
        }
        foreach(var emitted in pendingEvents.Where(e=>Origin(e)==sequence).ToArray())
        {pendingEvents.Remove(emitted);Deliver(emitted);if(Faulted)return false;}
        if(utilityInputs.TryGetValue(sequence, out var utility) && utility.Action == 7571) statusInputs.Remove(sequence);
        if(statusInputs.Remove(sequence,out var status)&&!releasedSequences.Contains(sequence))
        {
            if(QueuePercentBarrier(sequence,status.Action,status.Target))
            {SynchronizeJobState();return !Faulted;}
            if(!ReleaseStatusInput(sequence,status.Action,status.Target))return false;
        }
        SynchronizeJobState();return true;
    }
    private readonly Dictionary<string,uint> nativeInputGlobals=[];
    private bool ReleaseStatusInput(string sequence,uint actionId,CombatActorToken recipient)
    {
        try
        {
            if(!transport.TryRead(source,out var actor,out _)||actor is not{Alive:true}||!transport.TryRead(recipient,out var target,out _)||target is not{Alive:true})return true;
            if (presentedActions.TryGetValue((sequence, actionId), out var existing))
            {
                nativeInputGlobals[sequence] = existing;
                releasedSequences.Add(sequence);
                ConfirmNativeInput(sequence);
                return true;
            }
            AssessShieldCopy(actionId,recipient);
            if (actionId == 7385 && Natives.Data?.Action(actionId)?.ReleaseTimeline is { } timeline)
                Natives.TimelinePreload?.Preload([timeline], "Passage of Arms");
            var native=localPlayer&&nativeSequences.TryGetValue(sequence,out var request)?request:(ushort)0;
            // Give the native release its actual status recipient and effect. The job clock
            // still owns the duration, interruption and damage of each application.
            var effect = (job, actionId) switch
            {
                ("PLD", 7385) => ActionEffectEntry.StatusGain(1175),
                ("MCH", 2878) when recipient != source => ActionEffectEntry.StatusGain(861),
                ("MCH", 2887) when recipient != source && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules)
                    => ActionEffectEntry.StatusGain(860),
                ("MCH", 7418) when recipient == source => ActionEffectEntry.StatusGain(1205),
                _ => ActionEffectEntry.ActionMarker(actionId)
            };
            var response=EmitMarkerRelease(sequence,new(actionId,ActionType.Action,0,(ushort)actionId,0,0,actor.Rotation,DsrLeyLinesReleasePosition(sequence,ReleasePosition(sequence,actor.Position)),
                AnimationTarget:new GameObjectId{Id=recipient.GameObjectId},Targets:[new(new GameObjectId{Id=recipient.GameObjectId},[effect])],SourceSequence:native));
            if(response==0)throw new InvalidOperationException("Source status release was not emitted.");
            transport.Confirm(recipient,response,0,target.Health);
            if(!transport.TryRead(recipient,out var after,out _)||after?.Health!=target.Health)throw new InvalidOperationException("Source status confirmation did not preserve readable HP.");
            if (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules) presentedActions[(sequence, actionId)] = response;
            nativeInputGlobals[sequence]=response;releasedSequences.Add(sequence);ConfirmNativeInput(sequence);
            if (actionId is 7538 or 7551 or 3561 or 7385 && transport is OwnedWorldCombatTransport utility)
                utility.ApplyReleasedUtility(source, recipient, actionId);
            if (actionId == SeraphismAction && SeraphismInput100(sequence)) BeginSeraphism(sequence);
            return true;
        }
        catch(Exception error){Faulted=true;Failure=error.Message;RetireDsrLeyLinesInput(sequence);return false;}
    }
    public bool CancelInput(string sequence)
    {
        Guard();
        if(!pendingInputs.Contains(sequence))return false;
        var cancellingPepsis = pepsisInputs.Remove(sequence);
        RetireBunshinApplications(sequence);
        var dream=DreamProfileId!=null&&threeHitApplications.TryGetValue(sequence,out var dreamPlan)&&dreamPlan.ActionId==3566;
        if(dream)
        {
            var pending=threeHitApplications[sequence];pending.Retired=true;
            ((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(pending.Target,pending);
        }
        var multicenter=multiCenterInputs.ContainsKey(sequence);var resurrection=resurrectionInputs.ContainsKey(sequence);var absolute=absoluteInputs.ContainsKey(sequence);var dispel=dispelInputs.ContainsKey(sequence);var vital=vitalInputs.ContainsKey(sequence);var death=inputActions.TryGetValue(sequence,out var deathKey)&&DeathRule is{} deathRule&&deathKey==deathRule.ActionKey;
        var layered=layeredInputTargets.ContainsKey(sequence);
        var conditional=conditionalInputs.ContainsKey(sequence);
        var meleeControl=meleeControlInputs.ContainsKey(sequence);
        var roleResistance=RoleResistanceEnabled&&inputActions.TryGetValue(sequence,out var roleAction)&&
            CombatRoleResistance.For(job,profile.Level)?.Resource==roleAction;
        var percent=statusInputs.TryGetValue(sequence,out var percentStatus)&&
            CombatPercentBarrierRules.Embedded.Find(CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,percentStatus.Action,profile.Level)!=null;
        var composite=comboContinuations.Contains(sequence)&&inputActions.TryGetValue(sequence,out var comboAction)&&
            CombatComboHealingRules.Embedded.Rules.Any(r=>r.JobKey==job&&r.ActionKey==comboAction);
        var weaponRecovery=inputActions.TryGetValue(sequence,out var recoveryAction)&&weaponHitRecoveryRules.Any(r=>r.ActionKey==recoveryAction);
        var partyDefense=inputActions.TryGetValue(sequence,out var defenseAction)&&(PartyMitigationRules.Any(r=>r.Job==job&&r.Resource==defenseAction)||
            EncounterPartyDefenseProfile!=null&&defenseAction is "EXPEDIENT" or "KERACHOLE" or "MAGICK_BARRIER");
        var tankStatus=TankStatusProfile!=null&&inputActions.TryGetValue(sequence,out var tankAction)&&
            (tankAction == "INTERVENTION" || CombatDsrTankStatusRules.For(job,profile.Level).Any(rule=>rule.ActionKey==tankAction));
        var dsrWhm=inputActions.TryGetValue(sequence,out var whmAction) && (DsrHealerSupportProfile!=null&&CombatDsrHealerSupportRules.ProtectsCancellation(whmAction) || HasTemperanceProfile && whmAction=="TEMPERANCE" || JobRotationProfile == CombatWhiteMageActionPolicy.Level100 && whmAction == "AQUAVEIL");
        var leyLines=DsrLeyLinesProfile!=null&&(leyLineInputs.ContainsKey(sequence)||pendingRetraces.ContainsKey(sequence));
        var fieldPlacement=pendingGroundPlacements.TryGetValue(sequence,out var pendingField);
        var predictedSummon=(job!="DRK" || LivingShadowEnabled) && snapshot.GetProperty("resources").EnumerateArray().Any(r=>
            CombatTimedSummonRules.Embedded.Find(job,r.GetProperty("key").GetString()!,(int)r.GetProperty("value").GetDecimal())!=null&&
            r.TryGetProperty("grant",out var g)&&g.ValueKind==JsonValueKind.Object&&g.GetProperty("sequence").GetString()==sequence);
        var persistentSummon=inputActions.TryGetValue(sequence,out var summonAction)&&PersistentSummonRules.Any(r=>r.Job==job&&r.InputKey==summonAction);
        var result=dispatch(new {op="cancelInput",id,sequence,retireMultiCenter=multicenter,retireResurrection=resurrection,retireAbsolute=absolute,retireDispel=dispel,retireVital=vital,retireDeath=death,retirePersistentSummon=persistentSummon});
        ReadState(result.GetProperty("state"));
        // A native interruption before release overrides an engine-side prediction.
        // The existing late-confirmation policy still applies to scripted actions.
        if(!cancellingPepsis && !pendingManual.ContainsKey(sequence) && result.GetProperty("confirmed").GetBoolean() && IsInputCurrent(sequence))
        {LateCancellationConfirmations++;if(!SeraphismInput100(sequence)&&!leyLines&&!dsrWhm&&!tankStatus&&!roleResistance&&!enemyAreaInputs.Contains(sequence)&&!dream&&!auraInputs.ContainsKey(sequence)&&!multicenter&&!resurrection&&!death&&!vital&&!dispel&&!fieldPlacement&&!absolute&&!layered&&!conditional&&!meleeControl&&!percent&&!composite&&!weaponRecovery&&!partyDefense&&!predictedSummon&&!persistentSummon&&!friendlyLinkInputs.ContainsKey(sequence)&&!healingPayloadInputs.ContainsKey(sequence)&&!areaHealingInputs.ContainsKey(sequence)&&!petCommandInputs.ContainsKey(sequence))return CompleteInput(sequence);}
        pendingDirectReleases.Remove(sequence);
        directTargetSnapshots.Remove(sequence);
        if(auraInputs.TryGetValue(sequence,out var cancelledAura))RetireAura(cancelledAura);
        if (fieldPlacement)
        {
            if (pendingField!.Rule.Kind == "periodic") RetireGroundField(pendingField);
            pendingGroundPlacements.Remove(sequence);
        }
        RetireUnreleasedInput(sequence);
        painterCastInputs.Remove(sequence);completedSourceInputs.Remove(sequence);
        if(dsrWhm)RetireDsrBenisonInput(sequence);
        if(leyLines)RetireDsrLeyLinesInput(sequence);
        multiCenterInputs.Remove(sequence);resurrectionInputs.Remove(sequence);absoluteInputs.Remove(sequence);dispelInputs.Remove(sequence);vitalInputs.Remove(sequence);
        conditionalInputs.Remove(sequence);statusInputs.Remove(sequence);
        meleeControlInputs.Remove(sequence);
        utilityInputs.Remove(sequence);
        healingCentres.Remove(sequence);
        if(layered)foreach(var target in layeredInputTargets[sequence])RetireLayered("layered:"+sequence+":"+target.InstanceId.ToString("N"),target);
        pendingEvents.RemoveAll(e=>Origin(e)==sequence);
        return true;
    }
    private static string? Origin(JsonElement emitted)=>emitted.GetProperty("args")[0].TryGetProperty("originSequence",out var origin)&&origin.ValueKind==JsonValueKind.String?origin.GetString():null;
    private ushort NativeSequence(JsonElement emitted,bool periodic)
    {
        var origin=Origin(emitted);
        return !periodic&&origin!=null&&nativeSequences.TryGetValue(origin,out var native)&&releasedSequences.Add(origin)?native:(ushort)0;
    }
    private bool ComboContinuation(JsonElement emitted)=>Origin(emitted) is{} origin&&comboContinuations.Contains(origin);

    private void ConfirmNativeInput(string sequence,double? applicationTime=null)
    {
        completedSourceInputs.Remove(sequence);
        if(!confirmedInputs.Add(sequence))return;
        if (job == "SGE" && pepsisInputs.ContainsKey(sequence)) ConfirmPepsis(sequence);
        if (job == "MCH" && inputActions.GetValueOrDefault(sequence) == "QUEEN_OVERDRIVE")
            CancelPendingQueenAttacks();
        ConfirmGroundPlacement(sequence);
        ConfirmDsrLeyLinesInput(sequence);
        nativeInputConfirmedAt.Add(sequence,applicationTime??snapshot.GetProperty("time").GetDouble());
        SynchronizeSummons();
        if (localPlayer && selectedSummoner && inputActions.GetValueOrDefault(sequence) == "SUMMON_CARBUNCLE")
            DiagnosticLog.Info($"[PracticePet] confirmed=SUMMON_CARBUNCLE state={Summons.SingleOrDefault()?.State ?? "awaiting application"}");
        if (localPlayer && ManualTargeting && job == "SCH" &&
            inputActions.GetValueOrDefault(sequence) is "SUMMON_EOS" or "SUMMON_SERAPH" or "ENERGY_DRAIN")
        {
            var pet = Summons.SingleOrDefault(s => s.ModelLifetime == summonLifetime);
            DiagnosticLog.Info($"[ScholarCommand] confirmed={inputActions[sequence]} pet={pet?.PetRow ?? 0} " +
                $"state={pet?.State ?? "absent"} gauge={Resource("FAERIE_GAUGE")} dissipation={Resource("DISSIPATION")}");
        }
        if(partnerBinding==null||!inputActions.TryGetValue(sequence,out var action))return;
        if(action=="CLOSED_POSITION")partnerBinding.ConfirmSelection(sequence,friendlySequences[sequence].Single());
        else if(action=="ENDING")partnerBinding.ConfirmSelection(sequence,null);
        else return;
        if(transport is ICombatDancePartnerTransport dance)dance.SynchronizeDancePartner(source,partnerBinding.Partner);
    }
    private void ValidatePartner()
    {
        if(partnerBinding?.ValidatePresence()!=true)return;
        if(transport is ICombatDancePartnerTransport dance)dance.ClearDancePartner(source);
        ReadState(dispatch(new{op="partnerLost",id}));
    }

    private int? AssignEnemyNumber(CombatActorToken token)
    {
        if (enemyNumbers.TryGetValue(token, out var number)) return number;
        number = Enumerable.Range(1, 16).FirstOrDefault(index => !enemies.ContainsKey(index));
        if (number == 0)
        {
            var retired = enemies.FirstOrDefault(pair => !transport.TryRead(pair.Value, out var actor, out _) ||
                actor is not { Alive: true, Targetable: true });
            if (retired.Value == null) return null;
            number = retired.Key;
            if (AutoApplicationProfile != null && autoApplicationTargets.ContainsKey(retired.Value.InstanceId.ToString("N")))
                recycledAutoSlots.Add((retired.Value, number));
            ReadState(dispatch(new { op = "releaseTarget", id, target = number }));
            enemyNumbers.Remove(retired.Value);
            enemies.Remove(number);
        }
        enemyNumbers.Add(token, number);
        enemies.Add(number, token);
        ProjectPartyEffects();
        return number;
    }

    public void SetAutoTarget(CombatActorToken? target)=>autoTarget=target;
    private bool enteredThordanOpening;
    internal static void EnterThordanOpening(IReadOnlyList<CombatJobModelBridge> party, int remoteSeats = 0)
    {
        if (remoteSeats is < 0 or > 7 || party.Count + remoteSeats != 8 || party.Select(model => model.SourceActor).Distinct().Count() != party.Count)
            throw new InvalidOperationException("The P2 opening requires eight distinct party members.");
        foreach (var model in party)
        {
            model.Guard();
            if (model.enteredThordanOpening || model.profile.Level != 90 ||
                !model.snapshot.TryGetProperty("encounterTargetProfile", out var selected) || selected.GetString() != CombatEncounterTargetGrant.Profile90)
                throw new InvalidOperationException($"{model.job} ({model.id}) is ineligible for the P2 opening.");
        }
        foreach (var model in party)
        {
            var state = model.dispatch(new { op = "dsrThordanOpening", model.id });
            model.enteredThordanOpening = true;
            model.ReadState(state);
        }
    }

    // Only for manual network players between inputs. Active casts, swings, fields,
    // death transitions and incoming confirmations still advance synchronously.
    private CombatActorToken? lastRemoteAuto;
    private bool lastRemoteInRange;
    private bool AutoInRange(CombatActorToken? enemy) => autoAttack != null && enemy != null && !ResurrectionActionLocked &&
        transport.TryRead(source, out var actor, out _) && actor is { Alive: true } &&
        transport.TryRead(enemy, out var target, out _) && target is { Alive: true, Targetable: true } &&
        System.Numerics.Vector3.Distance(actor.Position, target.Position) <= autoAttack.Range + actor.HitboxRadius + target.HitboxRadius;

    // Only wake an individual seat between batches when its source event is due.
    // The caller reserves the elapsed interval in the same ledger as a normal advance.
    internal bool EventDue(double elapsed) => elapsed > 0 && !Faulted &&
        snapshot.TryGetProperty("nextEventSeconds", out var next) && next.TryGetDouble(out var due) && due <= elapsed;

    internal int CoalescedRemoteFrames { get; private set; }
    internal bool CanCoalesceRemoteFrame(double elapsed, CombatActorToken? swingTarget)
    {
        if (swingTarget != lastRemoteAuto || swingTarget != null && AutoInRange(swingTarget) != lastRemoteInRange) return false;
        if (!BeforeNextRemoteEvent(elapsed)) return false;
        CoalescedRemoteFrames++;
        return true;
    }

    private bool BeforeNextRemoteEvent(double elapsed) => elapsed is > 0 and < .5 &&
        pendingInputs.Count == 0 && SourceDeathStateReason == null &&
        snapshot.TryGetProperty("nextEventSeconds", out var next) && next.TryGetDouble(out var due) && due > elapsed + .001 &&
        snapshot.GetProperty("groundFields").GetArrayLength() == 0 && snapshot.GetProperty("auras").GetArrayLength() == 0;

    public void Advance(double seconds, bool autoEnabled = true, bool remotePlayerAutoInput = false, bool holdSwing = false,
        bool partyEngaged = false, bool delegatedAutoInput = false)
    {
        Guard();
        RetireSubmittedResurrections();
        ObserveBrotherhoodLifetime();
        ValidatePartner();
        ValidateFriendlyLinks();
        ValidatePetChannels();
        ValidateHealingPayloadTargets();
        ValidateConditionalTargets();
        ValidateAbsoluteTargets();
        ValidateLayeredTargets();
        ValidateDsrBenisons();
        if(transport.TryRead(source,out var owner,out _)&&owner is{Alive:false})CancelUnavailableOwnerInputs();
        SynchronizeDsrLeyLinesGeometry();
        UpdatePainterLandscape();
        SynchronizeGroundRecipients();
        SynchronizeAuraGeometry();
        if (!double.IsFinite(seconds) || seconds is < 0 or > 30) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (ResurrectionActionLocked) holdSwing = true;
        if (flamethrower != null && ChannelStillActive()) autoEnabled = false;
        if (meditation != null && StillMeditating()) autoEnabled = false;
        var autoAvailable = autoEnabled && !holdSwing && AutoInRange(autoTarget);
        if (remotePlayerAutoInput) { lastRemoteAuto = autoEnabled ? autoTarget : null; lastRemoteInRange = autoAvailable; }
        try
        {
            var preparedAutoTarget = PrepareAutoApplicationTarget(autoAvailable);
            if (AutoApplicationProfile != null && preparedAutoTarget == null) autoAvailable = false;
            ProjectEncounterTargetEffects();
            var trackHealing = healingMagicWindows != null || receivedHealingWindows != null;
            var endpoint = trackHealing ? lastHealingTick.ObservationTime(snapshot.GetProperty("time").GetDouble() + seconds) : 0;
            if (healingMagicWindows != null) ObserveSourceHealingMagic(endpoint);
            if (receivedHealingWindows != null) ObserveReceivedHealing(endpoint);
            var state = dispatch(new { op = "advance", id, seconds, holdSwing, autoTarget = preparedAutoTarget,
                holdJobTimers = UsesLevel80JobRules && owner is { Alive: true, TimersHeld: true },
                cancelFlamethrower = job == "MCH" && ManualTargeting && snapshot.GetProperty("time").GetDouble() <= cancelFlameUntil,
                cancelMeditate = job == "SAM" && snapshot.GetProperty("time").GetDouble() <= cancelMeditationUntil,
                partyEngaged = partyEngaged && ManualTargeting,
                autoAvailable = autoAttack == null ? (bool?)null : autoAvailable,
                autoEnabled = localPlayer || remotePlayerAutoInput || delegatedAutoInput ? (bool?)autoEnabled : null });
            if (trackHealing) lastHealingTick = new(endpoint, state.GetProperty("time").GetDouble());
            ReadDeathAdvanceState(state);
        }
        catch (Exception error) { Faulted = true; Failure = error.Message; throw; }
    }

    private void ReadState(JsonElement state)
    {
        snapshot = state.Clone();
        SynchronizeSeraphism();
        var endingPetEvents=state.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString() is "damage" or "healing"&&SummonHelper(e.GetProperty("args")[0]));
        if(SourceDeathStateReason==null){SynchronizeSummons(endingPetEvents);DrainSummonEvents();}
        foreach (var emitted in state.GetProperty("events").EnumerateArray())
        {
            var kind = emitted.GetProperty("kind").GetString();
            if (kind is not ("damage" or "healing" or "dot" or "hot" or "auraApplication" or "absoluteHealing" or "friendlyLink" or "healingPayload" or "petApplication" or "groundFieldApplication" or "dispel" or "vitalApplication" or "deathProtectionApplication" or "deathProtectionExpired" or "resurrection" or "meleeControl" or "utilityApplication")) continue;
            var eventId = emitted.GetProperty("eventId").GetInt64();
            var fingerprint = emitted.GetRawText();
            if (consumed.TryGetValue(eventId, out var known))
            {
                if (known != fingerprint) throw new InvalidOperationException("A source event id changed its frozen payload.");
                continue;
            }
            if (consumed.Count >= 16384) throw new InvalidOperationException("Native source event retention capacity reached.");
            consumed.Add(eventId, fingerprint);
            var origin=Origin(emitted);
            if(origin!=null&&cancelledInputs.Contains(origin))continue;
            if(origin!=null&&pendingInputs.Contains(origin)){pendingEvents.Add(emitted.Clone());continue;}
            Deliver(emitted);
            if(Faulted)break;
        }
        SynchronizeJobState();
        SynchronizeGroundRecipients();
        if(SourceDeathStateReason==null)SynchronizeSummons();
    }
    private void SynchronizeJobState()
    {
        if(SourceDeathStateReason!=null)return;
        SynchronizeEnemyAreaMitigation();
        SynchronizeDeathProtection();
        SynchronizeVitalEffects();
        SynchronizeFieldStatuses();
        SynchronizePetCommandEffects();
        SynchronizeHealingPayloadStatuses();
        SynchronizeAuraStatuses();
        ApplyConditionalHealing();
        AdvanceRekindle();
        ApplyLayeredBarriers();
        ApplyDsrBenisons();
        SynchronizeDsrTemperance();
        SynchronizeDsrLeyLinesStatuses();
        ApplyPercentBarriers();
        // A source instant mutation is a prediction until its native response has succeeded.
        if((pendingInputs.Count==0||DsrLeyLinesProfile!=null)&&!Faulted&&nativeData!=null&&transport is ICombatJobStateTransport mirror)
        {
            bool Unconfirmed(JsonElement r, bool hostile = false)=>DsrDragoonNativeResourceUnconfirmed(r)||r.TryGetProperty("grant",out var grant)&&grant.ValueKind==JsonValueKind.Object&&
                grant.GetProperty("sequence").GetString() is{} origin&&(!(confirmedInputs.Contains(origin)||
                    !hostile&&completedSourceInputs.Contains(origin)&&!cancelledInputs.Contains(origin))||
                    (selectedSummoner||TankStatusProfile!=null||DsrHealerSupportProfile!=null||DsrLeyLinesProfile!=null)&&cancelledInputs.Contains(origin));
            // Freeze visibility before projecting any status. A hidden row used to force a JSON
            // round trip for every resource and debuff, even for the in-process world.
            bool[]? HiddenRows(JsonElement rows, bool hostile)
            {
                bool[]? hidden = null;
                var index = 0;
                foreach (var row in rows.EnumerateArray())
                {
                    if (Unconfirmed(row, hostile) || !hostile && PreviousLifeGrant(row) || (hostile
                        ? HostileGrantBlocked(row) || OriginalHostileGrantBlocked(row)
                        : OwnedEnemyAreaResource(row) || OwnsDsrLeyLinesResource(row)))
                        (hidden ??= new bool[rows.GetArrayLength()])[index] = true;
                    ++index;
                }
                return hidden;
            }
            var state = snapshot;
            var resourceRows = state.GetProperty("resources");
            var debuffRows = state.GetProperty("debuffs");
            var hiddenResources = HiddenRows(resourceRows, false);
            var hiddenDebuffs = HiddenRows(debuffRows, true);
            var resources = resourceRows.EnumerateArray();
            if (TankStatusProfile != null && job == "PLD")
            {
                var grant = resources.FirstOrDefault(r => r.GetProperty("key").GetString() == "INTERVENTION");
                friendlyEffects["INTERVENTION"] = grant.ValueKind == JsonValueKind.Object &&
                    grant.TryGetProperty("grant", out var origin) && origin.ValueKind == JsonValueKind.Object &&
                    origin.GetProperty("actionId").GetUInt32() == 7382 && origin.GetProperty("sequence").GetString() is { } sequence &&
                    confirmedInputs.Contains(sequence) && !cancelledInputs.Contains(sequence) && friendlySequences.TryGetValue(sequence, out var selected)
                    ? selected : [];
            }
            if (dsrRoleDebuff is { } debuff)
            {
                // The job engine stores role debuffs on the user. Only its confirmed hostile target receives the status.
                var active = roleDebuffInput is { } input && confirmedInputs.Contains(input.Sequence) &&
                    !cancelledInputs.Contains(input.Sequence) && transport.TryRead(input.Target, out var target, out _) &&
                    target is { Alive: true, Hostile: true } && resources.Any(r => r.GetProperty("key").GetString() == debuff.Resource &&
                        r.TryGetProperty("grant", out var grant) && grant.ValueKind == JsonValueKind.Object &&
                        grant.GetProperty("actionId").GetUInt32() == debuff.Action && grant.GetProperty("sequence").GetString() == input.Sequence);
                friendlyEffects[debuff.Resource] = active ? [roleDebuffInput!.Value.Target] : [];
            }
            if (DsrHealerSupportProfile != null || JobRotationProfile == CombatWhiteMageActionPolicy.Level100)
            {
                var veil = resources.FirstOrDefault(r => r.GetProperty("key").ValueEquals("AQUAVEIL"));
                friendlyEffects["AQUAVEIL"] = veil.ValueKind == JsonValueKind.Object && veil.TryGetProperty("grant", out var grant) &&
                    grant.ValueKind == JsonValueKind.Object && grant.GetProperty("sequence").GetString() is { } origin &&
                    confirmedInputs.Contains(origin) && !cancelledInputs.Contains(origin) && friendlySequences.TryGetValue(origin, out var recipient) ? recipient : [];
            }
            if (mirror is OwnedWorldCombatTransport owned)
                owned.SynchronizeVisibleJobState(source, job, state, nativeData, enemies, friendlyEffects, hiddenResources, hiddenDebuffs, SameRecipientLife);
            else
                mirror.SynchronizeJobState(source, job, SanitizeJobState(state, hiddenResources, hiddenDebuffs), nativeData, enemies, friendlyEffects);
            if (localPlayer && job == "AST" && ManualTargeting) SynchronizeLightspeed();
            if (CanPresentJobGauge && transport is OwnedWorldCombatTransport)
                Natives.UserActions.PresentJobGauge(this);
            SynchronizeMnkFeintGrant();
            SynchronizeMeleeUtilities();
            SynchronizeRoleResistance();
        }
    }

    private readonly HashSet<string> deployedGalvanize = [];
    internal void DeployReleasedGalvanize(string sequence, CombatActorToken donor)
    {
        if (!HasConfirmedPlannedInput(sequence) || transport is not OwnedWorldCombatTransport owned ||
            NativeMetadata(3585) is not { } row || !deployedGalvanize.Add(sequence)) return;
        // The cast can release before its heal lands. Only that cast's own
        // barrier commit can complete the spread, never a later replacement.
        if (releasedAdloquium is { } cast && cast.Donor == donor && IsInputCurrent(cast.Origin) &&
            SameRecipientLife(cast.Origin, donor))
        {
            pendingDeployment = (cast.Origin, sequence, row.EffectRange);
            return;
        }
        if (!owned.DeployGalvanize(source, donor, row.EffectRange))
            BarrierReason = "Deployment could not confirm Galvanize and its recipients.";
    }

    private void FinishAdloquium(string? origin, CombatActorToken donor, bool registered)
    {
        if (releasedAdloquium is not { } cast || origin != cast.Origin || donor != cast.Donor) return;
        releasedAdloquium = null;
        var waiting = pendingDeployment;
        pendingDeployment = null;
        if (registered && waiting is { } spread && spread.Origin == origin &&
            IsInputCurrent(spread.Deployment) && HasConfirmedPlannedInput(spread.Deployment) &&
            SameRecipientLife(spread.Deployment, donor) && SameRecipientLife(origin, donor) &&
            transport is OwnedWorldCombatTransport owned && !owned.DeployGalvanize(source, donor, spread.Radius))
            BarrierReason = "Deployment could not confirm the released Adloquium.";
    }

    // Other transports still receive a sanitized snapshot, never the raw hidden rows.
    internal static JsonElement SanitizeJobState(JsonElement state, bool[]? hiddenResources, bool[]? hiddenDebuffs)
    {
        if (hiddenResources == null && hiddenDebuffs == null) return state;
        static object Visible(JsonElement row, bool hidden) => !hidden ? row : row.EnumerateObject().ToDictionary(
            p => p.Name, p => p.Name is "value" or "remaining" ? JsonSerializer.SerializeToElement(0) : p.Value);
        return JsonSerializer.SerializeToElement(new
        {
            resources = state.GetProperty("resources").EnumerateArray().Select((row, i) => Visible(row, hiddenResources?[i] == true)),
            debuffs = state.GetProperty("debuffs").EnumerateArray().Select((row, i) => Visible(row, hiddenDebuffs?[i] == true))
        });
    }

    // A seated job advances before the encounter clock starts. Both player
    // adapters use the same input confirmation and party ledger as combat.
    internal bool AdvancePreparedPlayer(double seconds)
    {
        if (seconds <= 0 || disposed || Faulted) return false;
        Advance(seconds, autoEnabled: false);
        if (Faulted) return false;
        if (transport is OwnedWorldCombatTransport { JobSync: not CombatJobSync.Standalone } party)
            party.SynchronizePartyEffects(source, ConfirmedGrants().Where(g => g.Scope != "enemy").ToArray(), metadata);
        return true;
    }

    public IReadOnlyList<CombatJobConfirmedGrant> ConfirmedGrants()
    {
        if(Faulted||SourceDeathStateReason!=null)return Array.Empty<CombatJobConfirmedGrant>();
        ValidatePartner();
        var grants=new List<CombatJobConfirmedGrant>();
        void Add(JsonElement resource,bool hostile)
        {
            if(!resource.TryGetProperty("grant",out var grant)||grant.ValueKind!=JsonValueKind.Object||
                grant.GetProperty("sequence").ValueKind!=JsonValueKind.String||grant.GetProperty("sequence").GetString() is not{} origin||
                !confirmedInputs.Contains(origin)||pendingInputs.Contains(origin)||cancelledInputs.Contains(origin)||!hostile&&previousLifeInputs.Contains(origin)||
                resource.GetProperty("remaining").ValueKind!=JsonValueKind.Number||resource.GetProperty("remaining").GetDouble() is not >0||
                resource.GetProperty("value").GetDecimal()<=0||!hostile&&!resource.GetProperty("enabled").GetBoolean())return;
            var key=resource.GetProperty("key").GetString()!;
            if(!hostile&&(OwnedEnemyAreaResource(resource)||OwnsDsrLeyLinesResource(resource)))return;
            if(!hostile&&CombatConditionalHealingRules.Embedded.Owns(job,key))return;
            var status=grant.TryGetProperty("partyStatusId",out var partyStatus)&&partyStatus.ValueKind==JsonValueKind.Number?partyStatus.GetUInt16():
                nativeData?.Status(job,CombatJobNativeData.GrantedStatusKey(job, key, grant))??(resource.GetProperty("statusId").ValueKind==JsonValueKind.Number?resource.GetProperty("statusId").GetUInt16():(ushort)0);
            if(!inputActions.TryGetValue(origin,out var action))return;
            var defense=hostile?null:CombatPartyMitigationRules.Embedded.Find(job,grant.GetProperty("actionId").GetUInt32(),key,profile.Level);
            var encounterDefense=hostile||EncounterPartyDefenseProfile==null?null:CombatEncounterPartyDefense.Find(key,grant.GetProperty("actionId").GetUInt32());
            if(defense!=null)status=defense.StatusId;
            if(encounterDefense!=null)status=encounterDefense.StatusId;
            if(status==0)return;
            var scope=hostile?"enemy":defense!=null||encounterDefense!=null||(PartyGrantActions.Contains(action) && (action != "STARRY_MUSE" || key == "STARRY_MUSE"))?"party":(action is "THE_BALANCE" or "THE_SPEAR" || action == "AQUAVEIL" && (DsrHealerSupportProfile != null || JobRotationProfile == CombatWhiteMageActionPolicy.Level100))?"selected":"self";
            IReadOnlyList<CombatActorToken> recipients=hostile&&enemies.TryGetValue(resource.GetProperty("target").GetInt32(),out var enemy)?new[]{enemy}:
                scope=="party"?inputParties[origin]:scope=="selected"?friendlySequences[origin]:new[]{source};
            if(hostile&&recipients[0]==source)return;
            if(hostile&&HostileGrantBlocked(resource))return;
            if (!hostile && friendlyLives.ContainsKey(origin))
                recipients = recipients.Where(target => SameRecipientLife(origin, target)).ToArray();
            var confirmedGrant=new CombatJobConfirmedGrant(origin,grant.GetProperty("actionId").GetUInt32(),status,grant.TryGetProperty("partyStacks",out var stacks)?stacks.GetInt32():(int)resource.GetProperty("value").GetDecimal(),
                resource.GetProperty("remaining").GetDouble(),grant.GetProperty("revision").GetInt64(),scope,recipients,key,profile.Level,encounterDefense==null?null:EncounterPartyDefenseProfile);
            if (scope == "party" && releaseRecipients.TryGetValue(origin, out var selected) &&
                selected.Action == confirmedGrant.ActionId)
                confirmedGrant = confirmedGrant with { RangeCheckedAtRelease = true,
                    Recipients = recipients.Where(selected.Members.Contains).ToArray() };
            grants.Add(confirmedGrant);
            if(job=="DNC"&&key is "STANDARD_FINISH" or "DEVILMENT"&&partnerBinding?.RecipientFor(origin) is{} partner&&SameRecipientLife(origin,partner))
                grants.Add(confirmedGrant with{Scope="partner",Recipients=new[]{partner},SourceKey=key+":partner"});
        }
        foreach(var resource in snapshot.GetProperty("resources").EnumerateArray())Add(resource,false);
        foreach(var resource in snapshot.GetProperty("debuffs").EnumerateArray())Add(resource,true);
        AppendBrotherhoodProjections(grants);
        return grants;
    }
    private static readonly HashSet<string> PartyGrantActions=new(StringComparer.Ordinal){"ARCANE_CIRCLE","BATTLE_LITANY","BATTLE_VOICE","BROTHERHOOD","DIVINATION","EMBOLDEN","RADIANT_FINALE","SEARING_LIGHT","STARRY_MUSE","TECHNICAL_FINISH","SINGLE_TECHNICAL_FINISH","DOUBLE_TECHNICAL_FINISH","TRIPLE_TECHNICAL_FINISH","QUADRUPLE_TECHNICAL_FINISH","WANDERERS_MINUET","THE_WANDERERS_MINUET","MAGES_BALLAD","ARMYS_PAEON","MANTRA"};
    public decimal Resource(string key)
    {
        foreach (var resource in snapshot.GetProperty("resources").EnumerateArray())
        {
            if (resource.GetProperty("key").ValueEquals(key)) return resource.GetProperty("value").GetDecimal();
        }
        return 0;
    }
    internal (double Ready, double Recast)? SingleUseCooldown(uint action)
    {
        if (Actions(action).FirstOrDefault() is not { } skill) return null;
        // Technical Step has a separate 120s recast in addition to the global recast.
        var key = skill.SecondaryCooldownKey ?? skill.CooldownKey;
        if (key == null || key == "cd_GCD") return null;
        foreach (var row in snapshot.GetProperty("cooldowns").EnumerateArray())
            if (row.GetProperty("key").ValueEquals(key) && row.GetProperty("maxStacks").GetInt32() == 1)
                return (SecondsToNextCharge(key), row.GetProperty("currentStackCd").GetDouble());
        return null;
    }
    internal double SecondsToNextCharge(string key)
    {
        foreach (var cooldown in snapshot.GetProperty("cooldowns").EnumerateArray())
            if (cooldown.GetProperty("key").ValueEquals(key))
                return cooldown.GetProperty("stacks").GetInt32() > 0 ? 0 : cooldown.GetProperty("nextStack").GetDouble();
        return double.PositiveInfinity;
    }
    public double HostileEffectRemaining(string key, CombatActorToken target)
    {
        Guard();
        if (!enemyNumbers.TryGetValue(target, out var number)) return 0;
        return snapshot.GetProperty("debuffs").EnumerateArray()
            .Where(effect => effect.GetProperty("key").GetString() == key
                && effect.GetProperty("target").GetInt32() == number
                && effect.GetProperty("value").GetDecimal() > 0)
            .Select(effect => effect.GetProperty("remaining").GetDouble()).DefaultIfEmpty(0).Max();
    }
    public JsonElement ResolveBuff(uint statusId,int? stacks=null)=>dispatch(new{op="resolveBuff",id,statusId,stacks});
    public JsonElement PartyBuffCatalog()=>dispatch(new{op="buffCatalog"});
    internal bool HasActiveBurstEffect(CombatActorToken target) => ActiveBurstSeconds(target) > 0;

    internal float ActiveBurstSeconds(CombatActorToken target)
    {
        var now = snapshot.GetProperty("time").GetDouble();
        var end = now;
        // Sustained Bard songs and Standard Finish still apply to damage.
        // Their remaining duration must not open or extend an item window.
        for (var i = 0; i < partyWindows.Count; ++i)
        {
            var window = partyWindows[i];
            if (window.Start <= now && window.End > end && (window.Target == null || window.Target == target) &&
                window.StatusId is not (2216 or 2217 or 2218 or 2105))
                end = window.End;
        }
        return (float)(end - now);
    }

    public void SetPartyEffects(IReadOnlyList<CombatPartyBuffWindow> windows)
    {
        Guard();
        if(windows.Count>16384||windows.Any(w=>w.Target!=null&&(w.Target.WorldId!=source.WorldId||w.Target.Generation!=source.Generation)))
            throw new InvalidOperationException("Party effects reference another model generation or exceed capacity.");
        partyWindows=windows.ToArray();ProjectPartyEffects();
    }
    private void ProjectPartyEffects()
    {
        // Only slots already admitted by this session may receive hostile debuffs. Do not recycle
        // a retired target merely to project a party observation into the wrong boss identity.
        var admitted=partyWindows.Where(w=>w.Target==null||enemyNumbers.ContainsKey(w.Target)).Select(w=>new{
            statusId=w.StatusId,stacks=w.Stacks,start=w.Start,end=w.End,
            targets=w.Target==null?null:new[]{enemyNumbers[w.Target]},ownSource=w.OwnSource}).ToArray();
        dispatch(new{op="partyEffects",id,windows=admitted});
    }
    public bool EffectActive(CombatJobModelAction action,CombatActorToken target)
    {
        if(healingPayloadRules.Any(r=>r.ActionId==action.ActionId&&r.Hot!=null))return HealingPayloadEffectActive(action,target);
        if(action.OverTime.ValueKind!=JsonValueKind.Array||action.OverTime.GetArrayLength()==0)return false;
        enemyNumbers.TryGetValue(target,out var number);
        return action.OverTime.EnumerateArray().All(effect=>effect.GetProperty("healing").GetBoolean()
            ? Resource(effect.GetProperty("effect").GetString()!)>0
            : snapshot.GetProperty("debuffs").EnumerateArray().Any(d=>d.GetProperty("key").GetString()==effect.GetProperty("effect").GetString()&&
                d.GetProperty("target").GetInt32()==number&&d.GetProperty("remaining").GetDouble()>3));
    }
    private void Deliver(JsonElement emitted)
    {
        // Effect delivery may run well after the native release, or inside the
        // advance for a different button. Keep the originating press through all
        // hits and nested callbacks, including fields with a separate event ID.
        var origin = Origin(emitted) is { } input ? ContextOrigin(emitted, input) : null;
        if (origin != null && !IsInputCurrent(origin)) { CancelledTargets++; return; }
        if (emitted.GetProperty("kind").ValueEquals("healing") && StaleConditionalEvent(emitted))
        { CancelledTargets++; return; }
        // A released button may still have a delayed hit after a fast raise.
        // Existing periodic applications retain their own recipient checks.
        if (origin != null && previousLifeInputs.Contains(origin) &&
            emitted.GetProperty("kind").GetString() is not ("dot" or "hot") &&
            (!emitted.GetProperty("kind").ValueEquals("healing") || ConditionalEvent(emitted) == null))
        { CancelledTargets++; return; }
        var previous = deliveringSequence;
        deliveringSequence = origin == null ? (ushort)0 : nativeSequences.GetValueOrDefault(origin);
        try { DeliverEvent(emitted); }
        finally { deliveringSequence = previous; }
    }

    private void DeliverEvent(JsonElement emitted)
    {
            if(transport.TryRead(source,out var owner,out _)&&owner is{Alive:false}&&ConditionalEvent(emitted)==null){CancelledTargets++;return;}
            if(DeferSummonEvent(emitted))return;
            var kind=emitted.GetProperty("kind").GetString();
            if(emitted.GetProperty("args")[0].TryGetProperty("bunshin",out var bunshin)&&bunshin.ValueKind==JsonValueKind.Object)
            {try{if(ApplyBunshin(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="utilityApplication"){try{if(ApplyManualUtility(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="meleeControl"){try{if(ApplyMeleeControl(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="auraApplication"){try{if(ApplyAuraApplication(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="deathProtectionApplication"){ApplyDeathProtectionApplication(emitted);return;}
            if(kind=="deathProtectionExpired"){ApplyDeathExpiry(emitted);return;}
            if(kind=="vitalApplication"){try{if(ApplyVitalApplication(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="resurrection"){try{if(ApplyResurrection(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="dispel"){try{if(ApplyDispel(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;}
            if(kind=="groundFieldApplication"){ApplyFieldApplication(emitted);return;}
        if(kind=="petApplication")
            {
                try{if(ApplyPetCommandApplication(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;
            }
            if(kind=="healingPayload")
            {
                try{if(ApplyHealingPayloadApplication(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;
            }
            if(kind=="friendlyLink")
            {
                try{if(ApplyFriendlyLinkSelection(emitted))AppliedEvents++;}catch(Exception error){Faulted=true;Failure=error.Message;}return;
            }
            if(kind=="absoluteHealing")
            {
                try{if(ApplyAbsoluteHealing(emitted))AppliedEvents++;}
                catch(Exception error){Faulted=true;Failure=error.Message;}
                return;
            }
            if(kind=="hot"&&CancelUnavailableShieldHealing(emitted))return;
            if(emitted.GetProperty("args")[0].TryGetProperty("comboHealing",out var attached)&&attached.ValueKind==JsonValueKind.Object)
            {
                try{if(ApplyComboHealing(emitted)){AppliedEvents++;DrainDeathRecoveries();}}catch(Exception error){Faulted=true;Failure=error.Message;}return;
            }
            if (emitted.GetProperty("args")[0].GetProperty("skill").GetString() == "ATTACK")
            { if(autoAttack==null){DeferredAutoAttacks++;return;} }
            try { if (Apply(emitted, kind is "healing" or "hot", kind is "dot" or "hot"||LayeredHealingTarget(emitted)!=null)){AppliedEvents++;DrainDeathRecoveries();} }
            catch (Exception error) { Faulted = true; Failure = error.Message; }
            finally
            {
                // If the donor ceased to be eligible before impact, the normal
                // per-target registration callback never ran. Retire that cast only.
                if (kind == "healing" && releasedAdloquium is { } cast && cast.Origin == Origin(emitted) &&
                    emitted.GetProperty("args")[0].GetProperty("skill").ValueEquals("ADLOQUIUM"))
                    FinishAdloquium(cast.Origin, cast.Donor, false);
            }
    }
    private void CancelUnavailableOwnerInputs()
    {
        ClearRekindle();
        RetireAutoApplications();
        RetireThreeHitApplications();
        RetireBunshinApplications();
        foreach(var sequence in pendingInputs.ToArray())
        {
            dispatch(new{op="cancelInput",id,sequence});
            cancelledInputs.Add(sequence);pendingGroundPlacements.Remove(sequence);statusInputs.Remove(sequence);
            conditionalInputs.Remove(sequence);
        }
        foreach(var sequence in percentInputs.Keys)cancelledInputs.Add(sequence);
        percentInputs.Clear();pendingGroundPlacements.Clear();statusInputs.Clear();
        resurrectionInputs.Clear();completedSourceInputs.Clear();pendingInputs.Clear();pendingEvents.Clear();directTargetSnapshots.Clear();
        pendingManual.Clear();
        pendingDirectReleases.Clear();
        manualResponses.Clear();
        utilityInputs.Clear();
        pepsisInputs.Clear();
        pepsisConverted.Clear();
        deployedGalvanize.Clear();
        protectionInputs.Clear();
        releaseRecipients.Clear();
        releasedAdloquium = null;
        pendingDeployment = null;
        healingCentres.Clear();
        presentedActions.Clear();
        friendlyOnlyAreaInputs.Clear();
        saltPlacement = null;
        saltBursts.Clear();
        lastSaltTick = null;
        flamethrower = null;
    }

    private readonly record struct SettlementTarget(CombatActorState Actor, uint Amount, Guid Execution,
        CombatDamageAdmissionQuote? Admission, IReadOnlyDictionary<string, decimal>? ReferenceSteps);

    private bool Apply(JsonElement emitted, bool healing, bool periodic)
    {
        if (!healing && Origin(emitted) is { } dance && (untargetedDanceInputs.Contains(dance) || friendlyOnlyAreaInputs.Contains(dance))) return false;
        var conditional=ConditionalEvent(emitted);
        if (!transport.IsFrameworkThread || !transport.Ready || !transport.TryRead(source, out var actor, out var reason) || actor == null || !actor.Alive&&conditional==null || actor.LocalPlayer!=localPlayer)
            throw new InvalidOperationException("Native source ownership is unavailable.");
        var potency = emitted.GetProperty("args")[0];
        var multi=potency.TryGetProperty("multiCenter",out var multiTag)&&multiTag.ValueKind==JsonValueKind.Object?MultiCenterDeliveryAt(potency):null;
        if(multiTag.ValueKind==JsonValueKind.Object&&multi==null){CancelledTargets++;return false;}
        var numericProfile=NumericProfileAt(potency,out var primaryPercent);
        var ground=TryGroundEvent(potency,out var groundPosition);
        var emitter=SummonEmitter(potency);var petHelper=emitter!=source;
        if(!transport.TryRead(emitter,out var emissionActor,out _)||emissionActor==null||!emissionActor.Alive&&conditional==null)throw new InvalidOperationException("Native presentation emitter is unavailable.");
        var isAuto=potency.GetProperty("skill").GetString()=="ATTACK"&&autoAttack!=null;
        if(isAuto&&AutoApplicationProfile!=null&&AutoApplicationTarget(potency)==null){CancelledTargets++;return false;}
        var actionId=isAuto?autoAttack!.ActionId:potency.GetProperty("actionId").ValueKind==JsonValueKind.Number?potency.GetProperty("actionId").GetUInt32():0;
        if (!periodic && !healing && actionId is >= 7527 and <= 7529 && Origin(emitted) is { } swordOrigin &&
            redMageSwordInputs.TryGetValue(swordOrigin, out var extended) && actionId == extended - 45960 + 7527) actionId = extended;
        var stellar = job == "AST" && potency.GetProperty("skill").ValueEquals("STELLAR_DETONATION") && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules);
        if (stellar && !ground) return false;
        var saltTick = periodic && !healing && actionId == 3639 && SharedSalt;
        if (saltTick)
        {
            if (saltPlacement is not { } field || !confirmedInputs.Contains(field.Sequence) ||
                Origin(emitted) is { } ownerInput && ownerInput != field.Sequence || !IsInputCurrent(field.Sequence)) return false;
            var tick = (field.Sequence, potency.GetProperty("applicationTime").GetDouble());
            if (lastSaltTick == tick) return false;
            lastSaltTick = tick;
            ground = true;
            groundPosition = field.Centre;
        }
        SaltBurst? salt = null;
        if (!periodic && !healing && actionId == 25755 && SharedSalt)
        {
            if (Origin(emitted) is not { } key || !saltBursts.TryGetValue(key, out salt) || salt.Targets.Count == 0 ||
                !IsInputCurrent(key)) return false;
            actionId = CombatJobNativeData.SaltHelperActionId;
            ground = true;
            groundPosition = salt.Position;
        }
        // The selected level 100 shield starts each recipient's Divine Aura at its own break
        // or expiry. The source model also schedules a ten-second fallback for every ally.
        if (healing && periodic && actionId == 37011 && Temperance100) return false;
        var action=salt != null ? NativeMetadata(actionId) : isAuto?new CombatJobActionMetadata(actionId,autoAttack!.Range,autoAttack.AttackType): RedMageSwordsEnabled && actionId is >= 45960 and <= 45962 ? NativeMetadata(actionId) : metadata(actionId);
        // The detonation button is non-damaging in the sheet. Its field deals magic damage.
        if (stellar && action is { AttackType: 0 }) action = action with { AttackType = 5 };
        var basePotency = potency.GetProperty("base").GetDecimal();
        var starPlacement = stellar ? PresentDetonation() : null;
        if (action==null || action.ActionId != actionId || actionId > ushort.MaxValue ||
            !float.IsFinite(action.Range) || action.Range < 0 || !healing && basePotency > 0 && action.AttackType is < 1 or > 6)
            throw new InvalidOperationException("The emitted source action has no explicit native presentation and range metadata: "+potency.GetProperty("skill").GetString()+" / "+potency.GetProperty("actionId").GetRawText());
        if(basePotency==0)
        {
            // Some source role actions create a second, unattributed zero-potency event after their marker.
            if (!periodic && Origin(emitted) == null &&
                (InputContextCurrent != null || ManualTargeting && !petHelper && !isAuto)) return false;
            // Provoke also applies a delayed, unowned zero after the NPC's confirmed release.
            if (actionId == 7533 && !periodic && !healing && !petHelper && !isAuto && Origin(emitted) == null &&
                (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules) && presentedActions.Keys.Any(key => key.Action == actionId)) return false;
            if (Origin(emitted) is { } released && (releasedSequences.Contains(released) ||
                utilityInputs.TryGetValue(released, out var rescue) && rescue.Action == 7571)) return false;
            var targets=Origin(emitted) is{} zeroOrigin&&(healing||friendlyInputs.Contains(zeroOrigin))&&friendlySequences.TryGetValue(zeroOrigin,out var zeroFriends)?zeroFriends.ToArray():
                potency.GetProperty("targets").EnumerateArray().Select(n=>enemies.GetValueOrDefault(n.GetInt32())).Where(t=>t!=null).ToArray();
            if(targets.Length==0)targets=[source];
            var zeroTargets=targets.Where(t=>transport.TryRead(t!,out var live,out _)&&live is {Alive:true}).ToArray();
            if(zeroTargets.Length==0)return false;
            var zeroQuotes=zeroTargets.Select(t=>healing||Origin(emitted) is not{} origin||!hostileDamageInputs.Contains(origin)?null:
                CombatDamageAdmission.Quote(transport,source,t!,actionId,DamageCategory(emitted,periodic,ground,isAuto,0))).ToArray();
            var zeroEntries=zeroTargets.Select((t,index)=>new ActionEffectTarget(new GameObjectId{Id=t!.GameObjectId},
                zeroQuotes[index] is{} quote&&quote.Decision.State!=CombatDamageAdmissionState.Allowed?CombatBlockedDamage.Effects(quote):[ActionEffectEntry.ActionMarker(actionId)])).ToArray();
            var releasePosition = Origin(emitted) is { } zeroInput ? ReleasePosition(zeroInput, actor.Position) : actor.Position;
            var zeroSequence=EmitInputEffect(periodic ? null : Origin(emitted), source,new(actionId,ActionType.Action,0,(ushort)actionId,0,0,actor.Rotation,releasePosition,AnimationTarget:zeroEntries[0].Id,Targets:zeroEntries,SourceSequence:NativeSequence(emitted,periodic)));
            if(zeroSequence==0)throw new InvalidOperationException("The source status action response was not emitted.");
            if(Origin(emitted) is{} completedOrigin)
            {
                releasedSequences.Add(completedOrigin);
                if (!periodic && !petHelper && !isAuto && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules))
                    presentedActions[(completedOrigin, actionId)] = zeroSequence;
            }
            for(byte index=0;index<zeroTargets.Length;index++)
                if(transport.TryRead(zeroTargets[index]!,out var live,out _)&&live!=null)
                {
                    transport.Confirm(zeroTargets[index]!,zeroSequence,index,live.Health);
                    if(!transport.TryRead(zeroTargets[index]!,out var confirmed,out _)||confirmed?.Health!=live.Health)throw new InvalidOperationException("Source status application confirmation was not readable.");
                    if(zeroQuotes[index] is{} quote)
                    {
                        RecordHostileApplication(potency,zeroTargets[index]!,zeroSequence,quote.Decision.State,periodic,initialStatus:true);
                        if(quote.Decision.State!=CombatDamageAdmissionState.Allowed)ReportBlockedDamage(quote,Guid.NewGuid(),zeroSequence,live.Health);
                    }
                }
            if(!periodic&&Origin(emitted) is{} zeroConfirmed)ConfirmNativeInput(zeroConfirmed);
            SynchronizeJobState();ConfirmHostileStatusApplications(potency);
            return true;
        }
        if (basePotency < 0 || basePotency > 100000) throw new InvalidOperationException("Unsupported source base potency.");
        if (!healing && !periodic && !isAuto && !petHelper && !ground && CancelRecycledDirectHit(emitted, potency, actionId))
            return false;
        var directHitInputs=DirectHitInputs(potency,healing,periodic,isAuto,petHelper,multi!=null||conditional!=null);
        var referenceTiming=SmnAutoTiming(potency);
        if(potency.TryGetProperty("barrage",out _)||potency.TryGetProperty("dream",out _))
        {
            if(healing||periodic||isAuto||petHelper||ground||multi!=null||conditional!=null||directHitInputs==null)
                throw new InvalidOperationException("Unexpected mixed three-hit component.");
            return ApplyThreeHit(emitted,potency,actor,action,numericProfile,primaryPercent,directHitInputs);
        }
        uint baseline;
        if (healing)
        {
            var result = CombatSourceHealingCalculator.Calculate((int)basePotency, numericProfile);
            if (!result.Supported) throw new InvalidOperationException(result.Reason);
            baseline = result.Baseline;
        }
        else
        {
            var result = DirectCombatCalculator.Calculate(new(damageFormula, (int)basePotency, numericProfile));
            if (!result.Supported) throw new InvalidOperationException(result.Reason);
            baseline = isAuto?autoAttack!.Baseline(basePotency,numericProfile,primaryPercent):result.Amount;
        }
        var aiBonus = isAuto ? CurrentAiBonus : BonusForInput(Origin(emitted));
        var selected = new List<SettlementTarget>();
        var settledHits=new Dictionary<Guid,CombatHitResult>();
        var barrierPlans=new Dictionary<Guid,CombatNativeHealerBarrierPlan>();
        var barrier=healing&&!periodic&&potency.TryGetProperty("barrier",out var effect)&&effect.ValueKind==JsonValueKind.Object?effect:(JsonElement?)null;
        if(barrier is{} contract&&(contract.GetProperty("profile").GetString()!=CombatHealerBarrierRules.ForAction(CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,actionId).Profile||
            contract.GetProperty("contract").GetString()!="source-confirmed-healing-barrier-v1"||contract.GetProperty("actionId").GetUInt32()!=actionId))
            throw new InvalidOperationException("Unrecognized source healing/barrier confirmation contract.");
        var skill = potency.GetProperty("skill").GetString()!;
        friendlyOrigins.TryGetValue((skill, potency.GetProperty("sourceTime").GetDouble()), out var friends);
        if(Origin(emitted) is { } origin&&friendlySequences.TryGetValue(origin,out var roster))friends=roster;
        if(conditional!=null)friends=[conditional.Target];
        if(LayeredHealingTarget(emitted) is{} layeredTarget)friends=[layeredTarget];
        if(healing&&FriendlyLinkRecipient(potency) is{} linkedFriends)
        {if(linkedFriends.Length==0){CancelledTargets++;return false;}friends=linkedFriends;}
        if(healing&&HealingPayloadRecipient(potency) is{} payloadFriends)
        {if(payloadFriends.Length==0){CancelledTargets++;return false;}friends=payloadFriends;}
        if(healing&&PetCommandIdentity(potency) is{} petInput)friends=petInput.Recipients;
        if(multi!=null)friends=multi.Input.Targets;
        if(healing&&friends.IsDefault)
            friends=potency.GetProperty("targetCount").GetInt32()==1?[singleHealingTarget??source]:friendlyParty;
        if (stellar && healing) friends = friendlyParty;
        var fieldRadius = (stellar ? CombatGroundEffectRules.Star : CombatGroundEffectRules.Salt).HealingRadius;
        var applicationRange = stellar ? fieldRadius : healing && actionId == 24318 ? Player.PlayerTargeting.PneumaHealRadius :
            salt == null ? action.EffectiveRange : action.EffectRange;
        var applicationCentre = ground ? groundPosition : emissionActor.Position;
        var centreReach = ground ? 0 : emissionActor.HitboxRadius;
        if (healing && !ground && !periodic && Origin(emitted) is { } healOrigin && healingCentres.TryGetValue(healOrigin, out var centre))
        {
            if (!SameRecipientLife(healOrigin, centre) || !transport.TryRead(centre, out var anchor, out _) ||
                anchor is not { Alive: true, Targetable: true }) return false;
            applicationCentre = anchor.Position;
            applicationRange = action.EffectRange;
            centreReach = 0;
        }
        foreach (var (entry, fieldVictim) in FieldApplications(potency.GetProperty(barrier!=null?"nativePerTarget":"perTarget"),
            saltTick || stellar && !healing, groundPosition, fieldRadius, potency, periodic && !healing))
        {
            var index = entry.GetProperty("target").GetInt32();
            CombatActorToken target;
            if (healing)
            {
                if (friends.IsDefault || index < 1 || index > friends.Length)
                    throw new InvalidOperationException("A healing source event has no frozen friendly target roster.");
                target = friends[index - 1];
                if (actionId == 24301 && !PepsisRecipientConfirmed(Origin(emitted), target)) { CancelledTargets++; continue; }
                if (!ground && !SameRecipientLife(Origin(emitted), target)) { CancelledTargets++; continue; }
            }
            else if (fieldVictim != null) target = fieldVictim;
            else if (salt != null)
            {
                if (!salt.Targets.TryGetValue(index, out var victim)) { CancelledTargets++; continue; }
                target = victim;
            }
            else if(petHelper)
            {
                if(SummonTarget(potency,index) is not{} frozen){CancelledTargets++;continue;}
                target=frozen;
            }
            else if(isAuto&&AutoApplicationTarget(potency) is{} frozenAuto)target=frozenAuto;
            else if ((UwuPlumeArea || ManualTargeting || transport is OwnedWorldCombatTransport { Encounter90: not null }) &&
                Origin(emitted) is { } areaOrigin && directTargetSnapshots.TryGetValue(areaOrigin, out var areaHit) &&
                areaHit.Confirmed && areaHit.Action == actionId && !areaHit.Targets.ContainsKey(index)) { CancelledTargets++; continue; }
            else if (Origin(emitted) is { } targetOrigin && directTargetSnapshots.TryGetValue(targetOrigin, out var capturedTarget) &&
                capturedTarget.Action == actionId && capturedTarget.Targets.TryGetValue(index, out var originalTarget)) target = originalTarget;
            else if (!enemies.TryGetValue(index, out target!))
                throw new InvalidOperationException("A source enemy index has no owned actor binding.");
            if(!healing&&periodic&&OriginalPeriodicApplicationFailed(potency,target))
            {CancelledTargets++;continue;}
            if(multi!=null&&!multi.Allowed.Contains(target)){CancelledTargets++;continue;}
            if (healing && periodic && actionId == SeraphismAction && SeraphismEnabled100 &&
                !SeraphismRecipientAllowed(potency, target)) { CancelledTargets++; continue; }
            if(healing&&!AuraRecipientAllowed(potency,target)){CancelledTargets++;continue;}
            if(healing&&!PetCommandRecipientAllowed(potency,target)){CancelledTargets++;continue;}
            if(healing&&AreaHealingRecipientRetired(potency,target)){CancelledTargets++;continue;}
            var confirmedDirect = !healing && !periodic && !isAuto && !petHelper && !ground &&
                Origin(emitted) is { } directOrigin && directTargetSnapshots.TryGetValue(directOrigin, out var frozenDirect) &&
                frozenDirect.Confirmed && frozenDirect.Action == actionId && frozenDirect.Targets.GetValueOrDefault(index) == target;
            // Pepsis has already spent the shield in range. Moving during the
            // application delay must not cancel the corresponding recovery.
            var convertedShield = healing && actionId == 24301 && Origin(emitted) is { } conversion &&
                pepsisConverted.ContainsKey(conversion);
            var releasedShield = healing && !periodic && (barrier != null || actionId is 3540 or 7388)
                ? ProtectionRecipient(Origin(emitted), actionId, target) : null;
            if (!transport.TryRead(target, out var fresh, out reason) || releasedShield == false || fresh == null || !fresh.Alive || !fresh.Targetable && (!confirmedDirect || UsesLevel100JobRules || UwuPlumeArea || selectedManual90 && !SelectedDsrPhase(BossModWindow?.Phase)) ||
                healing == (actor.Hostile != fresh.Hostile) || !healing && fresh.LocalPlayer ||
                action.HasTargetPermissions&&healing&&target!=source&&!fresh.PartyMember&&!action.CanTargetAlly ||
                releasedShield != true && !confirmedDirect && !convertedShield && multi==null && !(healing&&MnkEarthEnabled&&actionId==CombatMnkEarthRules.Rule.ReplyAction) && !periodic && conditional==null && !(healing&&potency.TryGetProperty("friendlyLink",out var linked)&&linked.ValueKind==JsonValueKind.Object) && System.Numerics.Vector3.Distance(applicationCentre, fresh.Position) > applicationRange + centreReach + fresh.HitboxRadius)
            {
                CancelledTargets++;
                var cancelledOrigin = Origin(emitted);
                var captured = cancelledOrigin != null ? directTargetSnapshots.GetValueOrDefault(cancelledOrigin) : null;
                completed(new(Guid.NewGuid(), "cancelled", "The delayed source target is no longer eligible; remaining owned targets continue." +
                    (profile.Level == 90 && SelectedDsrPhase(BossModWindow?.Phase) && !periodic && !isAuto ?
                        $" snapshot={captured != null}/{captured?.Confirmed}; input={captured?.Action}; emitted={actionId}; origin={cancelledOrigin}; " +
                        $"source={actor.Position}; target={fresh?.Position}; range={action.EffectiveRange}; hitboxes={actor.HitboxRadius}/{fresh?.HitboxRadius}." : ""),
                    FormulaRevision: Revision, ActionId: actionId, SourceEntityId: source.EntityId, TargetEntityId: target.EntityId));
                continue;
            }
            var normalized = entry.GetProperty("potency").GetDecimal();
            var admission=healing?null:CombatDamageAdmission.Quote(transport,source,target,actionId,petHelper||directHitInputs?.GetValueOrDefault(index)?.Pet!=null?CombatDamageCategory.Pet:DamageCategory(emitted,periodic,ground,isAuto,basePotency));
            var amount = admission is{} denied&&denied.Decision.State!=CombatDamageAdmissionState.Allowed?0:decimal.Floor(baseline * normalized / basePotency);
            var execution=Guid.NewGuid();
            if(directHitInputs!=null&&admission is{Decision.State:CombatDamageAdmissionState.Allowed})
            {
                if(!directHitInputs.TryGetValue(index,out var input))throw new InvalidOperationException("Missing target-specific numerical snapshot.");
                var hit=input.Pet!=null?SettlePetDamage(numericProfile, input, primaryPercent):
                    isAuto ? SettleAutoDamage(numericProfile, input, primaryPercent) :
                    periodic ? CombatPeriodicSettlement.Damage(PeriodicProfileId!,numericProfile,damageFormula,input,hitSettlement!.PeriodicDamageRoll!(),MedicineAt(input),primaryPercent) :
                    CombatHitSettlement.Direct(numericProfile,damageFormula,input,hitSettlement!.Roll(),MedicineAt(input),primaryPercent);
                hit=aiBonus.Apply(admission.Decision.Adjust(hit));
                amount=hit.Amount;settledHits.Add(execution,hit);
            }
            else if (admission is { Decision.DamageDivisor: > 1 })
                amount = admission.Decision.Adjust(checked((uint)amount));
            if (healing && directHitInputs != null)
            {
                if (!directHitInputs.TryGetValue(index, out var input)) throw new InvalidOperationException("Missing healing numerical snapshot.");
                var hit = periodic ? CombatPeriodicSettlement.Healing(PeriodicProfileId!,HealingProfileId!,numericProfile,input,hitSettlement!.PeriodicHealingRoll!(),MedicineAt(input),primaryPercent) :
                    CombatHealingSettlement.Direct(HealingProfileId!, numericProfile, input, hitSettlement!.HealingRoll!(),
                    barrier != null ? entry.GetProperty("critical").GetBoolean() : null, MedicineAt(input), primaryPercent);
                hit = aiBonus.Apply(hit, healing: true);
                amount = hit.Amount; settledHits.Add(execution, hit);
            }
            var referenceSteps = referenceTiming;
            if (directHitInputs == null && amount > 0)
                (amount, referenceSteps) = aiBonus.Apply(checked((uint)amount), healing, referenceTiming);
            if(barrier is{} context)
            {
                var critical=entry.GetProperty("critical").GetBoolean();
                var nominal=checked((uint)amount);var emergency=context.GetProperty("emergencyTactics").GetBoolean();
                healerBarrierRules=CombatHealerBarrierRules.ForAction(CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,actionId);
                var quote=healerBarrierRules.Calculate(healerBarrierRules.Profile,CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,actionId,profile.Level,nominal,critical,emergency)
                    ??throw new InvalidOperationException("The source barrier input has no matching versioned native effect rule.");
                var barrierReason="The selected native transport does not implement exact healer barriers.";
                CombatNativeHealerBarrierPlan? plan=null;
                if(transport is ICombatHealerBarrierTransport barriers)
                    plan=DsrPetBarrierProfile!=null&&actionId==16547&&context.TryGetProperty("remaining",out var petRemaining)
                        ?barriers.PrepareDsrPetBarrierAtApplication(source,target,nominal,critical,petRemaining.GetDouble()-Math.Max(0,snapshot.GetProperty("time").GetDouble()-potency.GetProperty("applicationTime").GetDouble()),out barrierReason,execution)
                        :context.TryGetProperty("remaining",out var sourceRemaining)&&sourceRemaining.ValueKind==JsonValueKind.Number?
                        barriers.PrepareHealerBarrierAtApplication(source,target,CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,actionId,profile.Level,nominal,critical,emergency,
                            sourceRemaining.GetDouble()-Math.Max(0,snapshot.GetProperty("time").GetDouble()-potency.GetProperty("applicationTime").GetDouble()),out barrierReason,execution):
                        barriers.PrepareHealerBarrier(source,target,CombatJobCatalog.Jobs.Single(j=>j.Key==job).JobId,actionId,profile.Level,nominal,critical,emergency,out barrierReason,execution);
                amount=quote.TotalHealing;
                if(plan!=null)barrierPlans.Add(execution,plan);
                else{RejectedBarriers++;BarrierReason=barrierReason;}
            }
            if (healing && transport is OwnedWorldCombatTransport { EncounterHealingPercent: not null } owner &&
                owner.HealingPercent(target) is var percent and < 100)
            {
                // Apply the encounter's received-healing modifier before the HP quote and receipt.
                // Direct full restores use their own absolute rule. Barriers retain the spell's quoted strength.
                amount = decimal.Floor(amount * percent / 100m);
                if (settledHits.TryGetValue(execution, out var heal))
                    settledHits[execution] = heal with { Amount = (uint)amount, Steps = new Dictionary<string, decimal>(heal.Steps)
                        { ["encounterHealingPercent"] = percent } };
            }
            if (amount < 0 || amount > 0xFFFFFF)
                throw new InvalidOperationException("Source event amount exceeds the retained native encoding.");
            selected.Add(new(fresh, (uint)amount, execution, admission, referenceSteps));
        }
        void SettleColor(bool hit)
        {
            if (potency.TryGetProperty("dsrColor", out var color) && color.GetBoolean())
                snapshot = dispatch(new { op = "settleDsrColor", id, sequence = Origin(emitted), hit }).Clone();
        }
        if (selected.Count == 0)
        {
            SettleColor(false);
            return false;
        }
        if (selected.Count > 16 || selected.Select(s => s.Actor.Token).Distinct().Count() != selected.Count)
            throw new InvalidOperationException("Source event target roster is empty or ambiguous.");
        if(multi is{Center:1})return ApplySecondaryHealingCenter(multi,selected,actionId);
        if((periodic||conditional!=null)&&transport is ICombatPeriodicTransport ticks)
        {
            foreach(var item in selected)
            {
                if(item.Admission is{} blocked&&blocked.Decision.State!=CombatDamageAdmissionState.Allowed)
                {ReportBlockedDamage(blocked,item.Execution,health:item.Actor.Health);continue;}
                var issued=false;
                try
                {
                    issued=true;
                    var delta=healing?transport.ApplyHealing(item.Actor.Token,item.Amount):CombatDamageAdmission.Apply(transport,item.Admission!,item.Amount,item.Execution);
                    var expected=healing?Math.Min(item.Amount,item.Actor.MaxHealth-item.Actor.Health):item.Actor.BoundedDamage(item.Amount);
                    var health=healing?item.Actor.Health+expected:item.Actor.Health-expected;
                    if(delta!=expected||!transport.TryRead(item.Actor.Token,out var after,out _)||after?.Health!=health)
                        throw new InvalidOperationException("Periodic source HP application did not match its bounded delta.");
                    ticks.PresentPeriodicTick(item.Actor.Token,!healing&&item.Actor.PracticeProtected?0:item.Amount,healing);
                    var receipt=new CombatResolutionResult(item.Execution,"applied","Source periodic tick updated HP and floating text without replaying the ability.",item.Amount,
                        delta,item.Actor.Health,health,ResponseEmissionStarted:true,FormulaRevision:Revision,Calibration:"source-normalized-reference-unvalidated",
                        ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:item.Actor.Token.EntityId,
                        CalculationSteps:item.ReferenceSteps);
                    receipt=WithHitEvidence(receipt,settledHits.GetValueOrDefault(item.Execution),healing,periodic);
                    if (healing && actionId == SeraphismAction && SeraphismEnabled100)
                        receipt = receipt with { Calibration = $"{receipt.Calibration};{SeraphismProfile100}" };
                    if(healing)ConfirmHealingFeedback(receipt,item.Actor.Token);
                    completed(receipt);
                }
                catch(Exception error)
                {
                    completed(new(item.Execution,"partial","Periodic source result stopped without replay: "+error.Message,ResponseEmissionStarted:issued,
                        FormulaRevision:Revision,ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:item.Actor.Token.EntityId));throw;
                }
            }
            return true;
        }
        var entries = selected.Select(s => new ActionEffectTarget(new GameObjectId { Id = s.Actor.Token.GameObjectId },
            s.Admission is{} blocked&&blocked.Decision.State!=CombatDamageAdmissionState.Allowed?CombatBlockedDamage.Effects(blocked,ComboContinuation(emitted),!isAuto):
            isAuto?[WithHitFlags(ActionEffectEntry.Damage(s.Actor.PracticeProtected?0:s.Amount,action.AttackType),settledHits.GetValueOrDefault(s.Execution))]:
            [WithHitFlags(healing ? ActionEffectEntry.Healing(s.Amount) : ActionEffectEntry.Damage(s.Actor.PracticeProtected ? 0 : s.Amount, action.AttackType),settledHits.GetValueOrDefault(s.Execution)),
                ActionEffectEntry.ActionMarker(actionId,ComboContinuation(emitted))])).ToArray();
        if (!periodic && !isAuto && actionId is (7479 or 7482 or 7485) && Origin(emitted) is { } fukaOrigin &&
            fukaGrants.Remove(fukaOrigin) && selected[0].Admission?.Decision.State == CombatDamageAdmissionState.Allowed &&
            entries[0].Effects is [var damage, var marker])
        {
            // The first enemy hit also grants Fuka to its caster. Enhanced Fuka carries -13
            // in the hit effect; the separate status list carries zero stacks.
            ActionEffectEntry fuka = new(0x0F, unchecked((byte)-13), 0, 0, 0, 0x80, 1299);
            entries[0] = entries[0] with { Effects = [damage, fuka, marker] };
        }
        // A zero animation ID still sends a complete action to the client. Once a cast has
        // played, present damage with its action and hit style only. The receipts,
        // hit flags, HP changes and dependencies still use the normal direct-hit path below.
        var presentationOrigin = !periodic && !isAuto && !petHelper && multi == null && conditional == null &&
            (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules) && transport is ICombatPeriodicTransport ? Origin(emitted) : null;
        if (stellar && transport is ICombatPeriodicTransport)
            presentationOrigin ??= detonationOrigin ?? (groundPlacements.GetValueOrDefault(CombatGroundEffectRules.Star.Resource) ?? detonatingStar)?.Origin;
        uint sequence = 0;
        var impactOnly = presentationOrigin != null && presentedActions.TryGetValue((presentationOrigin, actionId), out sequence);
        if (starPlacement?.Explosion is { } explosion)
        {
            // Both halves use the field's response. A missing visual can reuse the
            // placement receipt, never send a synthetic 8324 on a casting player.
            if (explosion.Sequence != 0) sequence = explosion.Sequence;
            else if (sequence == 0) sequence = nativeInputGlobals.GetValueOrDefault(starPlacement.Origin);
            if (sequence == 0) return false;
            impactOnly = true;
        }
        var started = false;
        try
        {
            started = true;
            if (!impactOnly)
            {
                var selfCentered = !healing && presentationOrigin != null && ManualTargeting &&
                    directTargetSnapshots.TryGetValue(presentationOrigin, out var directHit) && directHit.Action == actionId &&
                    directHit.Metadata is { CanTargetSelf: true, Range: 0 };
                var animationTarget = multi != null || selfCentered ? new GameObjectId { Id = source.GameObjectId } :
                    petHelper && action is { CanTargetSelf: true, Range: 0, CastType: 2 } ? new GameObjectId { Id = emitter.GameObjectId } : entries[0].Id;
                sequence = EmitInputEffect(periodic || isAuto || petHelper ? null : Origin(emitted), emitter, new(actionId, ActionType.Action, isAuto?.1f:0, checked((ushort)actionId), 0, 0,
                    emissionActor.Rotation, ground?groundPosition:emissionActor.Position, AnimationTarget:animationTarget, Targets: entries,SourceSequence:petHelper?(ushort)0:NativeSequence(emitted,periodic)));
                if (sequence != 0 && presentationOrigin != null) presentedActions[(presentationOrigin, actionId)] = sequence;
            }
            if (sequence == 0) throw new InvalidOperationException("The native source response was not emitted.");
            for (byte i = 0; i < selected.Count; i++)
            {
                var item = selected[i];
                if(item.Admission is{} blocked&&blocked.Decision.State!=CombatDamageAdmissionState.Allowed)
                {
                    if(!CombatDamageAdmission.Current(transport,blocked)||!transport.TryRead(item.Actor.Token,out var blockedAfter,out _)||blockedAfter?.Health!=item.Actor.Health)
                        throw new InvalidOperationException("Blocked target policy or HP changed after emission.");
                    if (!impactOnly) transport.Confirm(item.Actor.Token,sequence,i,item.Actor.Health);
                    RecordHostileApplication(potency,item.Actor.Token,sequence,blocked.Decision.State,periodic);
                    if(Origin(emitted) is{} blockedOrigin&&periodicDamageInputs.Contains(blockedOrigin))RecordHostileApplication(potency,item.Actor.Token,sequence,blocked.Decision.State,periodic,initialStatus:true);
                    ReportBlockedDamage(blocked,item.Execution,sequence,item.Actor.Health);continue;
                }
                var delta = healing ? transport.ApplyHealing(item.Actor.Token, item.Amount) :
                    CombatDamageAdmission.Apply(transport,item.Admission!,item.Amount,item.Execution);
                var expected = healing ? Math.Min(item.Amount, item.Actor.MaxHealth - item.Actor.Health) :
                    item.Actor.BoundedDamage(item.Amount);
                var expectedHealth = healing ? item.Actor.Health + expected : item.Actor.Health - expected;
                if (delta != expected || !transport.TryRead(item.Actor.Token, out var after, out reason) || after?.Health != expectedHealth)
                    throw new InvalidOperationException("Native source HP application did not match its bounded target delta.");
                if (!impactOnly) transport.Confirm(item.Actor.Token, sequence, i, expectedHealth);
                else if (item.Amount > 0 && (healing || !item.Actor.PracticeProtected))
                {
                    var display = (ICombatPeriodicTransport)transport;
                    if (healing) display.PresentPeriodicTick(item.Actor.Token, item.Amount, true);
                    else
                    {
                        if (actionId == 2878 && job == "MCH" && transport is OwnedWorldCombatTransport owned)
                            owned.PresentWildfireImpact(item.Actor.Token);
                        display.PresentDirectDamage(source, item.Actor.Token, actionId, item.Amount, entries[i].Effects![0].Param0);
                    }
                }
                if (!transport.TryRead(item.Actor.Token, out after, out reason) || after?.Health != expectedHealth)
                    throw new InvalidOperationException("Native source HP confirmation was not readable.");
                var receipt=new CombatResolutionResult(item.Execution, "applied", "Source model event applied through the shared native execution chain.", item.Amount,
                    delta, item.Actor.Health, expectedHealth, sequence, true, Revision, "source-normalized-reference-unvalidated", false,
                    actionId, source.EntityId, item.Actor.Token.EntityId,CalculationSteps:item.ReferenceSteps,
                    NativeEmitterEntityId:starPlacement?.Explosion is { Sequence: > 0 } visual ? visual.Emitter : emitter.EntityId);
                receipt=WithHitEvidence(receipt,settledHits.GetValueOrDefault(item.Execution),healing,isAuto:isAuto);
                if(isAuto)ConfirmAutoApplication(potency,item.Actor.Token,receipt);
                var galvanize = false;
                if(barrierPlans.TryGetValue(item.Execution,out var plan))
                {
                    var committed=((ICombatHealerBarrierTransport)transport).CommitHealerBarrier(plan,receipt);BarrierReason=committed.Reason;
                    if(committed.State=="registered")
                    {
                        AppliedBarriers+=committed.Barriers.Count;
                        RegisterSourceShields(plan,item.Actor.Token,committed,Origin(emitted));
                        galvanize = actionId == 185 && (committed.Barriers.Any(b => b.Status == 297) ||
                            transport is OwnedWorldCombatTransport owner && owner.HasConfirmedShield(source, item.Actor.Token, 297, 0));
                    }
                    else RejectedBarriers++;
                    if(committed.State=="uncertain")throw new InvalidOperationException(committed.Reason);
                    receipt=receipt with{ShieldRemaining=checked((uint)committed.Barriers.Sum(b=>(long)b.Amount)),Reason=committed.Reason,
                        CalculationSteps=new Dictionary<string,decimal>(receipt.CalculationSteps??new Dictionary<string,decimal>()){{"sourceCritical",plan.Amount.Critical?1:0},{"emergencyTactics",plan.Amount.EmergencyTactics?1:0},{"nominalHealingBeforeConversion",plan.Amount.NominalHealing}}};
                }
                if (healing && actionId == 185 && !periodic) FinishAdloquium(Origin(emitted), item.Actor.Token, galvanize);
                if(healing){ConfirmHealingFeedback(receipt,item.Actor.Token);receipt=ConfirmAreaHealingRecipient(potency,item.Actor.Token,receipt);}
                if (PublishConfirmedAction(potency, receipt, healing, periodic) is { } confirmed)
                    receipt = receipt with { ConfirmedAction = confirmed };
                if(!healing)
                {
                    RecordHostileApplication(potency,item.Actor.Token,sequence,CombatDamageAdmissionState.Allowed,periodic);
                    if(Origin(emitted) is{} statusOrigin&&periodicDamageInputs.Contains(statusOrigin))RecordHostileApplication(potency,item.Actor.Token,sequence,CombatDamageAdmissionState.Allowed,periodic,initialStatus:true);
                }
                completed(receipt);
                if (healing && !periodic && actionId == 25830) AttachRekindle(item.Actor.Token, receipt, numericProfile, aiBonus);
                if(healing&&!periodic){ApplyConfirmedHealingDependency(potency,receipt,item.Actor.Token);ApplyConfirmedLinkedHealing(potency,receipt,item.Actor.Token);}
                if(!healing&&!periodic&&!isAuto){ApplyConfirmedHitRecovery(potency,receipt,action.AttackType,item.Actor.Token);ApplyConfirmedWeaponRecovery(potency,receipt,item.Actor.Token);}
            }
        }
        catch (Exception error)
        {
            completed(new(selected[0].Execution, started ? "partial" : "failed", "Source event stopped without replay: " + error.Message,
                GlobalSequence: sequence, ResponseEmissionStarted: started, FormulaRevision: Revision,
                ActionId: actionId, SourceEntityId: source.EntityId, TargetEntityId: selected[0].Actor.Token.EntityId));
            throw;
        }
        if (potency.TryGetProperty("dsrColor", out _))
            SettleColor(selected.Any(hit => hit.Admission?.Decision.State == CombatDamageAdmissionState.Allowed));
        if(multi!=null)CompleteHealingCenter(multi,sequence,selected[0].Execution);
        if(!periodic&&Origin(emitted) is{} confirmedOrigin)ConfirmNativeInput(confirmedOrigin,potency.GetProperty("applicationTime").GetDouble());
        if(!healing&&!periodic){SynchronizeJobState();ConfirmHostileStatusApplications(potency);}
        return true;
    }

    private void Guard()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (awaitingNpcBinding) throw new InvalidOperationException("NPC source is still in preparation.");
        if (Faulted) throw new InvalidOperationException("An uncertain source session cannot accept more actions: " + Failure);
    }
    public void Dispose()
    {
        if(resurrectionInputUncertain)throw new InvalidOperationException(ResurrectionReason);
        if (disposed) return;
        if (awaitingNpcBinding)
        {
            disposed = true;
            try { dispatch(new { op = "dispose", id }); }
            catch (Control.EmbeddedJobEngine.RequestFailure error)
            {
                DiagnosticLog.Warn($"[Combat] Could not discard prepared {job} session. {error.Message}");
            }
            return;
        }
        CombatBossModBlm90.Release(this);
        disposed = true;
        pendingManual.Clear();
        releasedManualWindows.Clear();
        if (transport is ICombatResurrectionTransport resurrection) resurrection.ResurrectionConfirmed -= ObserveSubmittedResurrection;
        submittedResurrections.Clear();
        RetireThreeHitApplications();
        RetireBunshinApplications();
        if(transport is ICombatSourceLifeObserver life)life.UnregisterSourceLifeObserver(source,this);
        if(transport is ICombatMnkEarthTransport earth)earth.ConfigureMnkEarthSource(source,false);
        try
        {
            ClearDeathProtection();
            ClearVitalEffects();
            ClearGroundFields();
            ClearSeraphism();
            ClearAuras();
            ClearPetCommandEffects();
        }
        finally
        {
            // A failed status readback must not strand a practice pawn in
            // the next party's native pet census.
            ClearSummons();
        }
        ClearLayeredBindings();
        ClearDsrBenisons();
        ClearDsrTemperance();
        ClearDsrLeyLines();
        ClearConditionalHealing();
        ClearRekindle();
        ClearFriendlyLinks();
        ClearHealingPayloads();
        if(EnemyAreaMitigationEnabled&&transport is ICombatEnemyAreaMitigationTransport area)area.ClearEnemyAreaMitigations(source);
        multiCenterInputs.Clear();
        if(transport is ICombatDancePartnerTransport dance) dance.ClearDancePartner(source);
        if(transport is ICombatJobStateTransport mirror)mirror.ClearJobState(source);
        try { dispatch(new { op = "dispose", id }); }
        catch (Control.EmbeddedJobEngine.RequestFailure error) when (retirementFailed)
        {
            // The owning engine is disposed after its models. A second error on
            // this retired session must not prevent the other seats from leaving.
            DiagnosticLog.Warn($"[Combat] Job {job} failed to close its retired session. {error}");
        }
    }
}
