#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly Guid summonLifetime = Guid.NewGuid();
    private readonly bool tracksSummons;
    private readonly List<(CombatSummonView Owner, JsonElement Event)> pendingSummonEvents = [];
    private readonly object summonLifeObserver = new();
    private bool observingSummonLife;
    private bool LivingShadowEnabled => job == "DRK" && (UsesLevel80JobRules || selectedJob90 || UsesLevel100JobRules ||
        profile.Level == 90 && PetProfileId == CombatPetSettlement.Level90 ||
        profile.Level == 100 && PetProfileId == CombatPetSettlement.Level100);
    private readonly Dictionary<string, Dictionary<int, CombatActorToken>> summonInputTargets = [];
    private readonly Dictionary<string, CombatActorToken?> summonInputPrimary = [];
    // The pinned source disables the persistent Carbuncle during each primal's own summon lockout.
    // The following action, Pet, ModelChara, BNpcBase and BNpcName rows come from the installed CN sheets.
    private static readonly Dictionary<uint, CombatTimedSummonRule> PrimalSummons = new()
    {
        [25838] = new("SMN", 27, "SUMMON_IFRIT_II", 1, 30, 3122, 13505, 10262, false, [new("INFERNO", 25852)]),
        [25839] = new("SMN", 27, "SUMMON_TITAN_II", 1, 31, 3124, 13507, 10264, false, [new("EARTHEN_FURY", 25853)]),
        [25840] = new("SMN", 27, "SUMMON_GARUDA_II", 1, 32, 3123, 13506, 10263, false, [new("AERIAL_BLAST", 25854)])
    };
    private static readonly CombatTimedSummonRule SolarBahamut = new("SMN", 27, "ACTIVE_DEMI", 1, 46, 4038, 16926, 13159, false,
        [new("LUXWAVE", 36993), new("EXODUS", 36999)]);
    internal static IEnumerable<CombatTimedSummonRule> SummonIdentities =>
        CombatTimedSummonRules.Embedded.Rules.Concat(PrimalSummons.Values).Append(SolarBahamut);
    // Both replay and a locally owned seat must match one reviewed summon.
    // Matching individual rows across different summons is insufficient.
    internal static bool MatchesSummon(uint petRow, uint npc, uint model, uint name, uint? job = null) =>
        SummonIdentities.Any(rule => (job == null || rule.JobId == job) && rule.PetRow == petRow &&
            rule.BNpcBaseId == npc && rule.ModelCharaId == model && rule.NameId == name);

    private readonly bool selectedSummoner;
    private (string Sequence, CombatTimedSummonRule Rule)? currentPrimal;
    private string? firstFailedPersistentCast;

    internal CombatJobModelAction? MissingPersistentPetSpell()
    {
        var pet = PersistentSummonRules.FirstOrDefault(rule => rule.Job == job);
        if (pet == null || AwaitingInputResponse ||
            pet.SuppressedResources.Concat(pet.InputBlockedResources).Any(key => Resource(key) > 0)) return null;
        var current = Summons;
        if (current.Count == 0 && HasUnsuppressedEntryCarbuncle()) return null;
        // A failed native spawn can leave a positive source resource. Allow one
        // fresh AI cast after the slot clears, never a replay of the failed input.
        if (current.Count != 0)
        {
            if (current is not [{ State: "unsupported" } failed] || failed.ModelLifetime != summonLifetime ||
                failed.Resource != pet.Resource || failed.Sequence != firstFailedPersistentCast ||
                transport is not OwnedWorldCombatTransport world || !world.CanRetryPersistentPet(source, pet)) return null;
        }
        else if (Resource(pet.Resource) > 0 && !snapshot.GetProperty("resources").EnumerateArray().Any(row =>
            row.GetProperty("key").GetString() == pet.Resource && row.TryGetProperty("grant", out var grant) &&
            grant.ValueKind == JsonValueKind.Object && grant.GetProperty("sequence").GetString() is { } origin &&
            retiredPersistentOrigins.Contains(origin))) return null;
        if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true }) return null;
        return ActionByKey(pet.InputKey) is { Ready: true } spell ? spell : null;
    }

    internal bool HasReadyCarbuncle()
    {
        if (job != "SMN") return false;
        if (Summons.Count == 0) return HasUnsuppressedEntryCarbuncle();
        if (Resource("MONIQI_PERSISTENT_CARBUNCLE") == 0 ||
            Summons is not [{ Resource: "MONIQI_PERSISTENT_CARBUNCLE", PetRow: 23 } pet] ||
            pet.ModelLifetime != summonLifetime) return false;
        if (pet.State == "registered") return true;
        return pet.State == "ready" && pet.Pawn is { } pawn && transport.TryRead(pawn, out var actor, out _) && actor is { Alive: true };
    }

    private bool HasUnsuppressedEntryCarbuncle() =>
        selectedSummoner && localPlayer && !AwaitingInputResponse && !ResurrectionActionLocked &&
        Resource("ACTIVE_DEMI") == 0 && Resource("MONIQI_PERSISTENT_CARBUNCLE") == 0 &&
        (!snapshot.TryGetProperty("primalLockRemaining", out var timer) || timer.GetDouble() <= 0) &&
        transport is OwnedWorldCombatTransport world && world.HasEntryCarbuncle(source);

    private readonly Dictionary<string, (string Sequence, long Revision)> enkindleOwners = [];

    private void CaptureSummonTargets(string sequence)
    {
        if (!tracksSummons) return;
        if (ManualTargeting && job == "MCH")
        {
            if (inputActions[sequence] != "AUTOMATON_QUEEN") return;
            summonInputTargets[sequence] = [];
            summonInputPrimary[sequence] = null;
            BindQueenEnemy(sequence);
            return;
        }
        if (job == "DRK" && (!LivingShadowEnabled || inputActions[sequence] != "LIVING_SHADOW")) return;
        if (ManualTargeting && job == "SMN" && inputActions[sequence] is ("ENKINDLE_BAHAMUT" or "ENKINDLE_PHOENIX" or "ENKINDLE_SOLAR_BAHAMUT") &&
            Summons.SingleOrDefault(s => s.ModelLifetime == summonLifetime) is { Resource: "ACTIVE_DEMI", State: "pending" or "ready" } demi)
            enkindleOwners[sequence] = (demi.Sequence, demi.Revision);
        var primary = SummonEnemy;
        if (job == "DRK")
        {
            // A self input uses slot 1 except when the encounter supplied the actual enemy slot.
            // Never inherit a stale enemy just because it previously occupied slot 1.
            summonInputTargets[sequence] = [];
            summonInputPrimary[sequence] = null;
            BindSelfSummonEnemy(sequence, primary);
            return;
        }
        summonInputTargets[sequence] = new(enemies);
        summonInputPrimary[sequence] = primary;
        if (friendlyInputs.Contains(sequence) && primary != null) summonInputTargets[sequence][1] = primary;
    }
    private void BindQueenEnemy(string sequence)
    {
        // A self cast reserves slot one even when the current enemy uses another slot.
        // Fill a missing target once, without redirecting subsequent queued attacks.
        BindSelfSummonEnemy(sequence, autoTarget);
        if (lastAcceptedEnemy is { } previous && enemyNumbers.ContainsKey(previous))
            BindSelfSummonEnemy(sequence, previous);
    }
    private void BindSelfSummonEnemy(string sequence, CombatActorToken? target)
    {
        if (target == null || !summonInputTargets.TryGetValue(sequence, out var targets) || targets.Count != 0 ||
            !transport.TryRead(target, out var actor, out _) || actor is not { Alive: true, Hostile: true, Targetable: true }) return;
        summonInputPrimary[sequence] = target;
        targets[1] = target;
        if (enemyNumbers.TryGetValue(target, out var number)) targets[number] = target;
    }
    private CombatActorToken? SummonTarget(JsonElement potency, int index) =>
        potency.TryGetProperty("originSequence", out var origin) && origin.ValueKind == JsonValueKind.String &&
        summonInputTargets.TryGetValue(origin.GetString()!, out var targets) ? targets.GetValueOrDefault(index) : null;

    private readonly HashSet<(string Sequence, long Revision)> retiredSourceSummons = [];
    private readonly HashSet<string> retiredPersistentOrigins = [];
    public IReadOnlyList<CombatPersistentPetRule> PersistentSummonRules => CombatPersistentPetRules.Embedded.Rules;
    public string? SummonReason { get; private set; }
    public int PendingSummonEvents => pendingSummonEvents.Count;
    public IReadOnlyList<CombatSummonView> Summons => transport is ICombatSummonTransport pets ? pets.CaptureSummons(source) : [];

    // CN secondary cost 40 requires a pet in the local Buddy list. A Queen can
    // still be finishing on screen after the source has closed Overdrive.
    internal CombatSummonView? LocalCommandPet => localPlayer && ManualTargeting && !disposed && !Faulted &&
        (job == "SCH" || job == "MCH" && snapshot.TryGetProperty("queenCanOverdrive", out var command) && command.GetBoolean()) &&
        Summons is [{ State: "ready", Pawn: not null } pet] && pet.ModelLifetime == summonLifetime ? pet : null;

    public IReadOnlyList<CombatJobSummonInstance> ConfirmedSummons()
    {
        if (!tracksSummons) return [];
        var alive = transport.TryRead(source, out var actor, out _) && actor is { Alive: true };
        List<CombatJobSummonInstance>? result = null;
        foreach (var resource in snapshot.GetProperty("resources").EnumerateArray())
        {
            if (!resource.TryGetProperty("grant", out var grant) || grant.ValueKind != JsonValueKind.Object) continue;
            if (ReadGrantedSummon(resource, grant, alive) is { } summon) (result ??= []).Add(summon);
        }
        if (ReadCurrentPrimal(alive, result != null) is { } primal) return [primal];
        return result is null ? [] : result;
    }

    private CombatJobSummonInstance? ReadGrantedSummon(JsonElement resource, JsonElement grant, bool alive)
    {
        var key = resource.GetProperty("key").GetString()!;
        var shadow = job == "DRK" && key == "ESTEEM_TRACKER";
        if (shadow && !LivingShadowEnabled) return null;
        var value = (int)resource.GetProperty("value").GetDecimal();
        // The final Esteem attack consumes the counter before the pawn actually despawns.
        double? shadowTime = shadow && snapshot.TryGetProperty("summonTimeRemaining", out var timer) &&
            timer.ValueKind == JsonValueKind.Number ? timer.GetDouble() : null;
        var rule = selectedSummoner && profile.Level == 100 && key == SolarBahamut.Resource && value == SolarBahamut.Value
            ? SolarBahamut : CombatTimedSummonRules.Embedded.FindActive(job, key, value, shadowTime is > 0);
        if (rule == null || grant.GetProperty("sequence").GetString() is not { } sequence) return null;
        if (shadow && (!grant.TryGetProperty("actionId", out var action) || action.ValueKind != JsonValueKind.Number ||
            action.GetUInt32() != 16472 || !summonInputTargets.ContainsKey(sequence))) return null;
        var revision = grant.GetProperty("revision").GetInt64();
        if (!IsCurrentSummonGrant(rule, sequence, revision, alive) || !resource.GetProperty("enabled").GetBoolean()) return null;

        var duration = resource.GetProperty("remaining");
        var remaining = shadowTime ?? (duration.ValueKind == JsonValueKind.Number ? duration.GetDouble() : (double?)null);
        if (remaining is <= 0) return null;
        if (summonInputPrimary.GetValueOrDefault(sequence) == null)
        {
            if (shadow) BindSelfSummonEnemy(sequence, SummonEnemy);
            if (ManualTargeting && job == "MCH" && key == "QUEEN") BindQueenEnemy(sequence);
        }
        var clock = snapshot.GetProperty("time").GetDouble();
        var instance = new CombatJobSummonInstance(summonLifetime, sequence, revision, rule, profile.Level, clock,
            remaining, summonInputPrimary.GetValueOrDefault(sequence)) { ShadowstrideStarted = shadow && value <= 4 };
        return key == "QUEEN" ? WithQueenDeployment(instance) : instance;
    }

    private bool IsCurrentSummonGrant(CombatTimedSummonRule rule, string sequence, long revision, bool alive)
    {
        if (!alive)
        {
            RetireSummonGrant(rule.Resource, sequence, revision);
            return false;
        }
        return !retiredSourceSummons.Contains((sequence, revision)) &&
            !(retiredPersistentOrigins.Contains(sequence) && IsPersistentSummon(rule.Resource)) &&
            confirmedInputs.Contains(sequence) && !pendingInputs.Contains(sequence) && !cancelledInputs.Contains(sequence);
    }

    private bool IsPersistentSummon(string resource) =>
        PersistentSummonRules.Any(rule => rule.Job == job && rule.Resource == resource);

    private void RetireSummonGrant(string resource, string sequence, long revision)
    {
        retiredSourceSummons.Add((sequence, revision));
        if (IsPersistentSummon(resource)) retiredPersistentOrigins.Add(sequence);
    }

    private CombatJobSummonInstance WithQueenDeployment(CombatJobSummonInstance instance)
    {
        // m7104 mon_sp005 runs for 140 frames. Movement may begin after deployment,
        // while the source still owns the first damage event.
        var deploying = Resource("QUEEN_PUNCHES") == 4 &&
            instance.SourceClock - nativeInputConfirmedAt[instance.Sequence] < 140d / 30;
        return instance with
        {
            QueenDeploying = deploying,
            QueenAttacking = !deploying && (Resource("QUEEN_FINISHERS") > 0 || pendingSummonEvents.Count > 0),
            QueenDeparting = snapshot.TryGetProperty("queenDeparting", out var leaving) && leaving.GetBoolean()
        };
    }

    private CombatJobSummonInstance? ReadCurrentPrimal(bool alive, bool hasGrant)
    {
        if (currentPrimal is not { } primal) return null;
        // An entry Carbuncle has no in-session persistent grant. Its primal lockout owns this window.
        var remaining = snapshot.TryGetProperty("primalLockRemaining", out var timer) ? timer.GetDouble() : 0;
        if (!alive || hasGrant || cancelledInputs.Contains(primal.Sequence) || remaining <= 0)
        {
            currentPrimal = null;
            return null;
        }
        if (!confirmedInputs.Contains(primal.Sequence) || pendingInputs.Contains(primal.Sequence)) return null;
        return new(summonLifetime, primal.Sequence, 1, primal.Rule, profile.Level,
            snapshot.GetProperty("time").GetDouble(), remaining, summonInputPrimary.GetValueOrDefault(primal.Sequence));
    }

    private bool MatchesSummonOrigin(CombatSummonView pet, string helper, string? origin)
    {
        if (job is "DRK" or "MCH") return origin == pet.Sequence;
        if (!ManualTargeting || job != "SMN") return true;
        // Demi autos and primal attacks use the summon node. Enkindle has its own input.
        if (helper is "AKH_MORN" or "REVELATION" or "EXODUS")
            return origin != null && enkindleOwners.TryGetValue(origin, out var owner) && owner == (pet.Sequence, pet.Revision);
        return origin == pet.Sequence;
    }

    private bool ReturningPetHasFinalEvent(ICombatSummonTransport pets, CombatJobSummonInstance next)
    {
        if (!ManualTargeting || job is not ("SMN" or "SCH") || snapshot.GetProperty("events").GetArrayLength() == 0 ||
            !IsPersistentSummon(next.Rule.Resource)) return false;
        var previous = pets.CaptureSummons(source).SingleOrDefault(s => s.ModelLifetime == summonLifetime);
        if (previous is not { State: "ready" } || previous.Resource == next.Rule.Resource ||
            cancelledInputs.Contains(previous.Sequence)) return false;

        // One advance can contain both the last helper and the return of Carbuncle/Eos.
        // Keep the outgoing emitter only for its own unconsumed events.
        foreach (var emitted in snapshot.GetProperty("events").EnumerateArray())
        {
            if (emitted.GetProperty("kind").GetString() is not ("damage" or "healing" or "petApplication") ||
                consumed.ContainsKey(emitted.GetProperty("eventId").GetInt64()) ||
                Origin(emitted) is not { } origin || cancelledInputs.Contains(origin) || pendingInputs.Contains(origin)) continue;
            var potency = emitted.GetProperty("args")[0];
            if (!SummonHelper(potency) || !IsInputCurrent(origin)) continue;
            var helper = SummonHelperKey(potency);
            if (!MatchesSummonOrigin(previous, helper, origin)) continue;
            if (job == "SCH" && (!petCommandInputs.TryGetValue(origin, out var command) || command.PetSequence != previous.Sequence ||
                command.PetRevision != previous.Revision || command.Rule.PetRow != previous.PetRow ||
                command.PetEndsAt is { } end && potency.GetProperty("applicationTime").GetDouble() >= end)) continue;
            if (pets.ResolveSummonEmitter(source, summonLifetime, helper, out _, out _) == "ready") return true;
        }
        return false;
    }
    private void SynchronizeSummons(bool preserveEnding = false)
    {
        if (!tracksSummons || transport is not ICombatSummonTransport pets) return;
        var states = ConfirmedSummons();
        if (states.Count != 0 && !observingSummonLife && transport is ICombatSourceLifeObserver life)
        {
            life.RegisterSourceLifeObserver(source, summonLifeObserver, RetireSourceSummons);
            observingSummonLife = true;
        }
        if (preserveEnding && states.Count == 0 && transport.TryRead(source, out var owner, out _) && owner is { Alive: true } &&
            pets.CaptureSummons(source).Any(s => s.ModelLifetime == summonLifetime && s.State == "ready" && !cancelledInputs.Contains(s.Sequence))) return;
        if (states.Count == 1 && ReturningPetHasFinalEvent(pets, states[0])) return;
        pets.SynchronizeSummons(source, summonLifetime, states);
        var current = pets.CaptureSummons(source).SingleOrDefault(s => s.ModelLifetime == summonLifetime);
        if (current?.State == "unsupported")
        {
            SummonReason = current.Reason;
            if (IsPersistentSummon(current.Resource))
                firstFailedPersistentCast ??= current.Sequence;
        }
        else if (current is { State: "ready" or "registered" })
        {
            firstFailedPersistentCast = null;
            SummonReason = null;
        }
        if (pendingSummonEvents.Count != 0)
            CancelledTargets += pendingSummonEvents.RemoveAll(e => current is not { State: "pending" or "ready" } ||
                current.Sequence != e.Owner.Sequence || current.Revision != e.Owner.Revision || current.Resource != e.Owner.Resource);
    }
    // The native helper table is keyed by the command. Seraph can report an
    // effect name (Angels' Whisper) different from its input (Whispering Dawn).
    private string SummonHelperKey(JsonElement potency)
    {
        var key = potency.GetProperty("skill").GetString()!;
        if (ManualTargeting && job == "SCH" && OriginOf(potency) is { } origin &&
            petCommandInputs.TryGetValue(origin, out var command) && key == command.Rule.EffectKey &&
            potency.TryGetProperty("petCommand", out var tag) && tag.ValueKind == JsonValueKind.Object &&
            potency.TryGetProperty("actionId", out var action) && action.ValueKind == JsonValueKind.Number &&
            action.GetUInt32() == command.Rule.EffectActionId) return command.Rule.InputKey;
        return key;
    }

    private bool SummonHelper(JsonElement potency)
    {
        if (!tracksSummons || job == "DRK" && !LivingShadowEnabled) return false;
        var skill = SummonHelperKey(potency);
        return selectedSummoner && profile.Level == 100 && SolarBahamut.Helpers.Any(h => h.Key == skill) ||
            CombatTimedSummonRules.Embedded.Helper(job, skill) || selectedSummoner && skill is ("INFERNO" or "EARTHEN_FURY" or "AERIAL_BLAST");
    }

    private bool DeferSummonEvent(JsonElement emitted)
    {
        if (!tracksSummons || transport is not ICombatSummonTransport pets) return false;
        var potency = emitted.GetProperty("args")[0];
        if (AttachedPetPeriodic(potency) || !SummonHelper(potency)) return false;
        if (!PetCommandCurrent(potency)) return CancelSummonEvent();

        var helper = SummonHelperKey(potency);
        var state = pets.ResolveSummonEmitter(source, summonLifetime, helper, out var emitter, out var reason);
        SummonReason = reason;
        var instance = pets.CaptureSummons(source).SingleOrDefault(s => s.ModelLifetime == summonLifetime);
        if (instance == null || !MatchesSummonOrigin(instance, helper, Origin(emitted))) return CancelSummonEvent();
        if (state == "pending" || state == "ready" && NeedsSummonApproach(helper, emitter, potency))
        {
            QueueSummonEvent(instance, emitted);
            return true;
        }
        if (state != "ready") return CancelSummonEvent();
        if (job != "DRK" || helper != "SHADOWSTRIDE_PET") return false;
        try
        {
            if (emitter != null) PresentShadowstride(emitter, potency);
        }
        catch (Exception error)
        {
            Faulted = true;
            Failure = error.Message;
        }
        return true;
    }

    private bool CancelSummonEvent()
    {
        CancelledTargets++;
        return true;
    }

    private bool NeedsSummonApproach(string helper, CombatActorToken? emitter, JsonElement potency)
    {
        if (!CombatTimedSummonRules.Embedded.FollowsTarget(job, helper) || emitter == null ||
            !transport.TryRead(emitter, out var pet, out _) || pet == null ||
            metadata(potency.GetProperty("actionId").GetUInt32()) is not { } action) return false;
        var hasTarget = false;
        foreach (var slot in potency.GetProperty("targets").EnumerateArray())
        {
            var target = SummonTarget(potency, slot.GetInt32());
            if (target == null || !transport.TryRead(target, out var enemy, out _) || enemy is not { Alive: true, Targetable: true }) continue;
            hasTarget = true;
            if (Vector3.Distance(pet.Position, enemy.Position) <= action.EffectiveRange + pet.HitboxRadius + enemy.HitboxRadius) return false;
        }
        return hasTarget;
    }

    private void QueueSummonEvent(CombatSummonView instance, JsonElement emitted)
    {
        var id = emitted.GetProperty("eventId").GetInt64();
        foreach (var pending in pendingSummonEvents)
            if (pending.Event.GetProperty("eventId").GetInt64() == id) return;
        if (pendingSummonEvents.Count >= 128) throw new InvalidOperationException("Pending pet helper event capacity reached.");
        pendingSummonEvents.Add((instance, emitted.Clone()));
    }

    private void DrainSummonEvents()
    {
        // Deliver may defer an event again or cancel siblings. Retry each original event at most once.
        foreach (var pending in pendingSummonEvents.ToArray())
        {
            if (pendingSummonEvents.Remove(pending)) Deliver(pending.Event);
            if (Faulted) break;
        }
    }

    private void CancelPendingQueenAttacks()
    {
        // A dash or punch can have reached the bridge while the pawn was still spawning
        // or out of range. Do not replay it when the two finishers become deliverable.
        if (pendingSummonEvents.Count == 0 || Summons.SingleOrDefault() is not { Resource: "QUEEN" } queen) return;
        CancelledTargets += pendingSummonEvents.RemoveAll(p => p.Owner.ModelLifetime == summonLifetime &&
            p.Owner.Sequence == queen.Sequence && p.Owner.Revision == queen.Revision &&
            SummonHelperKey(p.Event.GetProperty("args")[0]) is "ROLLER_DASH" or "ARM_PUNCH");
    }
    private CombatActorToken SummonEmitter(JsonElement potency)
    {
        if (!tracksSummons || AttachedPetPeriodic(potency) || transport is not ICombatSummonTransport pets || !SummonHelper(potency))
            return source;
        if (pets.ResolveSummonEmitter(source, summonLifetime, SummonHelperKey(potency), out var emitter, out var reason) != "ready" || emitter == null)
            throw new InvalidOperationException("The owned pet emitter is no longer ready: " + reason);
        // An Enkindle command can target a different enemy from the initial summon.
        // Face the retained victim from this event without changing the pet's target.
        if (ManualTargeting && job == "SMN" && transport is OwnedWorldCombatTransport native &&
            potency.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Array &&
            targets.GetArrayLength() > 0 && SummonTarget(potency, targets[0].GetInt32()) is { } victim)
            native.FaceSummonVictim(source, summonLifetime, emitter, victim);
        return emitter;
    }
    private void RetireSourceSummons()
    {
        foreach (var pet in Summons)
            if (pet.ModelLifetime == summonLifetime) RetireSummonGrant(pet.Resource, pet.Sequence, pet.Revision);
        ClearSummons();
    }
    private void ClearSummons()
    {
        firstFailedPersistentCast = null;
        if (observingSummonLife && transport is ICombatSourceLifeObserver life)
            life.UnregisterSourceLifeObserver(source, summonLifeObserver);
        observingSummonLife = false;
        currentPrimal = null;
        enkindleOwners.Clear();
        pendingSummonEvents.Clear();
        summonInputTargets.Clear();
        summonInputPrimary.Clear();
        if (transport is ICombatSummonTransport pets) pets.ClearSummons(source, summonLifetime);
    }
}
