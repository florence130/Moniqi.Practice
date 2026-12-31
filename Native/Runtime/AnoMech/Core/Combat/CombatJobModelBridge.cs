#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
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
public sealed record CombatJobModelAction(
    string Key,
    uint ActionId,
    bool Ready,
    float CastSeconds,
    float RecastSeconds,
    uint ManaCost,
    JsonElement Availability,
    string Kind = "weaponskill",
    decimal DamagePotency = 0,
    decimal HealingPotency = 0,
    bool AoeHeal = false,
    JsonElement OverTime = default,
    bool ComboReady = true,
    string? ResolvedKey = null,
    bool HasCombo = false,
    bool HotbarEntry = true,
    string? GrantedResource = null,
    string? CooldownKey = null,
    string? SecondaryCooldownKey = null,
    int UnlockLevel = 0,
    string? LevelResolvedKey = null,
    bool AbsoluteHealing = false,
    bool LayeredBarrier = false,
    bool FriendlyLink = false,
    bool HitRecovery = false,
    uint PetCommandEffectActionId = 0,
    bool Dispel = false,
    bool VitalState = false,
    bool DeathProtection = false,
    bool Resurrection = false,
    bool MultiCenterHealing = false,
    bool ExplicitFriendlyLink = false,
    bool ExplicitHealingPayload = false,
    bool DynamicAuraHealing = false,
    bool ExplicitHitRecovery = false);
public sealed record CombatJobConfirmedGrant(string Sequence,uint ActionId,uint StatusId,int Stacks,double Remaining,long Revision,
    string Scope,IReadOnlyList<CombatActorToken> Recipients,string SourceKey,int SourceLevel=0,string? Profile=null)
{
    internal bool RangeCheckedAtRelease { get; init; }
}

public sealed partial class CombatJobModelBridge : IDisposable, ICombatPrecast, ICombatPlanningSource
{
    CombatPrecastChoice ICombatPrecast.SelectPrecast(uint jobId, bool allowAlternate) =>
        Level == 90 && CombatJobCatalog.Find(jobId)?.Key == job
            ? CombatCountdown.Select90(this, jobId, allowAlternate)
            : default;

    internal string JobKey => snapshot.GetProperty("job").GetString()!;
    internal int Level => snapshot.GetProperty("level").GetInt32();
    int ICombatPlanningSource.Level => Level;
    CombatJobReadiness ICombatPlanningSource.Readiness => new(this);
    CombatCooldowns ICombatPlanningSource.Cooldowns => Cooldowns;
    internal CombatCooldowns Cooldowns => new(snapshot.GetProperty("cooldowns"));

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
    private readonly (string Resource, uint Action, ushort Status)? roleDebuff;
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

    internal bool UsesLevel80JobRules => profile.Level == 80 && NumericProfileId == CombatHitSettlement.Level80 &&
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

    internal bool AllowsNativeEnemySelection(uint issued) => RequiresManualTarget(issued) &&
        metadata(issued) is { CanTargetHostile: true };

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
        if(profile.Level!=90||BossModWindow?.Impact.SimulatedMedicine != true || SourceDeathStateReason!=null||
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

    public string? EncounterPartyDefenseProfile { get; }

    public void SetFriendlyParty(IReadOnlyList<CombatActorToken> party)
    {
        Guard();
        var unchanged = party.Count == friendlyParty.Length;
        for (var i = 0; unchanged && i < party.Count; i++)
            unchanged = party[i] == friendlyParty[i];
        if (!unchanged)
        {
            if (party.Count is < 1 or > 8 || party.Distinct().Count() != party.Count ||
                party.Any(t => t.WorldId != source.WorldId || t.Generation != source.Generation))
                throw new InvalidOperationException("Invalid owned friendly party roster.");
            friendlyParty = party.ToImmutableArray();
        }
        if (Resource("PARTY_SIZE") != party.Count)
            ReadState(dispatch(new { op = "partySize", id, count = party.Count }));
    }
    // A rejected input may be retried with a fresh native sequence. Never downgrade a
    // source fault or a failure after the engine has already consumed the action.
    internal bool CanDeclineInput(string sequence) => !Faulted && SourceDeathStateReason == null && !sequences.ContainsKey(sequence);

    public string? UnsupportedActionReason { get; private set; }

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
        var owner = SynchronizeAdvanceInputs();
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
            var endpoint = ObserveAdvanceHealing(seconds);
            var state = dispatch(new { op = "advance", id, seconds, holdSwing, autoTarget = preparedAutoTarget,
                holdJobTimers = UsesLevel80JobRules && owner is { Alive: true, TimersHeld: true },
                cancelFlamethrower = job == "MCH" && ManualTargeting && snapshot.GetProperty("time").GetDouble() <= cancelFlameUntil,
                cancelMeditate = job == "SAM" && snapshot.GetProperty("time").GetDouble() <= cancelMeditationUntil,
                partyEngaged = partyEngaged && ManualTargeting,
                autoAvailable = autoAttack == null ? (bool?)null : autoAvailable,
                autoEnabled = localPlayer || remotePlayerAutoInput || delegatedAutoInput ? (bool?)autoEnabled : null });
            if (endpoint is { } observed) lastHealingTick = new(observed, state.GetProperty("time").GetDouble());
            ReadDeathAdvanceState(state);
        }
        catch (Exception error) { Faulted = true; Failure = error.Message; throw; }
    }

    private CombatActorState? SynchronizeAdvanceInputs()
    {
        RetireSubmittedResurrections();
        ObserveBrotherhoodLifetime();
        ValidatePartner();
        ValidateFriendlyLinks();
        ValidatePetChannel();
        ValidateHealingPayloadTargets();
        ValidateConditionalTargets();
        ValidateAbsoluteTargets();
        ValidateLayeredTargets();
        ValidateDsrBenisons();
        if (transport.TryRead(source, out var owner, out _) && owner is { Alive: false }) CancelUnavailableOwnerInputs();
        SynchronizeDsrLeyLinesGeometry();
        UpdatePainterLandscape();
        SynchronizeGroundRecipients();
        SynchronizeAuraGeometry();
        return owner;
    }

    private double? ObserveAdvanceHealing(double seconds)
    {
        if (healingMagicWindows == null && receivedHealingWindows == null) return null;
        var endpoint = lastHealingTick.ObservationTime(snapshot.GetProperty("time").GetDouble() + seconds);
        if (healingMagicWindows != null) ObserveSourceHealingMagic(endpoint);
        if (receivedHealingWindows != null) ObserveReceivedHealing(endpoint);
        return endpoint;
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

    // A slot hint survives a snapshot, but its amount never does. Jobs can replace
    // their resource table during a press, revive or level change.
    private readonly Dictionary<string, int> resourceSlots = new(StringComparer.Ordinal);

    public decimal Resource(string key)
    {
        var resources = snapshot.GetProperty("resources");
        if (resourceSlots.TryGetValue(key, out var slot) && slot < resources.GetArrayLength())
        {
            var current = resources[slot];
            if (current.GetProperty("key").ValueEquals(key)) return current.GetProperty("value").GetDecimal();
        }
        var index = 0;
        foreach (var row in resources.EnumerateArray())
        {
            if (row.GetProperty("key").ValueEquals(key))
            {
                resourceSlots[key] = index;
                return row.GetProperty("value").GetDecimal();
            }
            index++;
        }
        return 0;
    }

    internal (double Ready, double Recast)? SingleUseCooldown(uint action)
    {
        if (Actions(action).FirstOrDefault() is not { } skill) return null;
        // Technical Step has a separate 120s recast in addition to the global recast.
        var key = skill.SecondaryCooldownKey ?? skill.CooldownKey;
        if (key == null || key == "cd_GCD") return null;
        return Cooldowns.Find(key) is { MaxCharges: 1 } row ? (row.ReadyIn, row.Recast) : null;
    }

    internal double SecondsToNextCharge(string key) => Cooldowns.ReadyIn(key);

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


    private void Guard()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (awaitingNpcBinding) throw new InvalidOperationException("NPC source is still in preparation.");
        if (Faulted) throw new InvalidOperationException("An uncertain source session cannot accept more actions: " + Failure);
    }

    public void Dispose()
    {
        if (resurrectionInputUncertain) throw new InvalidOperationException(ResurrectionReason);
        if (disposed) return;
        var cleanup = new CleanupSteps();
        if (!awaitingNpcBinding) cleanup.Run(() => CombatBossModBlm90.Release(this));
        disposed = true;
        if (!awaitingNpcBinding)
        {
            DetachModelInputs(cleanup);
            RetireModelEffects(cleanup);
            ReleaseActorBindings(cleanup);
        }
        cleanup.Run(CloseEngineSession);
        cleanup.ThrowIfFailed();
    }

    private void DetachModelInputs(CleanupSteps cleanup)
    {
        pendingManual.Clear();
        releasedManualWindows.Clear();
        if (transport is ICombatResurrectionTransport resurrection)
            cleanup.Run(() => resurrection.ResurrectionConfirmed -= ObserveSubmittedResurrection);
        submittedResurrections.Clear();
        cleanup.Run(RetireThreeHitApplications);
        cleanup.Run(() => RetireBunshinApplications());
        if (transport is ICombatSourceLifeObserver life)
            cleanup.Run(() => life.UnregisterSourceLifeObserver(source, this));
        if (transport is ICombatMnkEarthTransport earth)
            cleanup.Run(() => earth.ConfigureMnkEarthSource(source, false));
    }

    private void RetireModelEffects(CleanupSteps cleanup)
    {
        cleanup.Run(ClearDeathProtection);
        cleanup.Run(ClearVitalEffects);
        cleanup.Run(ClearGroundFields);
        cleanup.Run(ClearSeraphism);
        cleanup.Run(ClearCollective);
        cleanup.Run(ClearAuras);
        cleanup.Run(ClearPetCommandEffects);
        cleanup.Run(ClearSummons);
        cleanup.Run(ClearLayeredBindings);
        cleanup.Run(ClearDsrBenisons);
        cleanup.Run(ClearDsrTemperance);
        cleanup.Run(ClearDsrLeyLines);
        cleanup.Run(ClearConditionalHealing);
        cleanup.Run(ClearRekindle);
        ClearCosmos();
        cleanup.Run(ClearFriendlyLinks);
        cleanup.Run(ClearHealingPayloads);
    }

    private void ReleaseActorBindings(CleanupSteps cleanup)
    {
        if (EnemyAreaMitigationEnabled && transport is ICombatEnemyAreaMitigationTransport area)
            cleanup.Run(() => area.ClearEnemyAreaMitigations(source));
        multiCenterInputs.Clear();
        if (transport is ICombatDancePartnerTransport dance) cleanup.Run(() => dance.ClearDancePartner(source));
        if (transport is ICombatJobStateTransport mirror) cleanup.Run(() => mirror.ClearJobState(source));
    }

    private void CloseEngineSession()
    {
        try { dispatch(new { op = "dispose", id }); }
        catch (Control.EmbeddedJobEngine.RequestFailure error) when (awaitingNpcBinding || retirementFailed)
        {
            DiagnosticLog.Warn($"[Combat] Could not close {job} session. {error}");
        }
    }
}
