#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatJobSummonInstance(Guid ModelLifetime, string Sequence, long Revision, CombatTimedSummonRule Rule, int Level, double SourceClock, double? Remaining, CombatActorToken? Target)
{
    internal bool ShadowstrideStarted { get; init; }
    internal bool QueenDeploying { get; init; }
    internal bool QueenAttacking { get; init; }
    internal bool QueenDeparting { get; init; }
}

public sealed record CombatSummonView(Guid ModelLifetime, string Sequence, long Revision, string Resource, uint PetRow, uint ModelCharaId, CombatActorToken? Pawn, string State, string Reason)
{
    // Local readback only. A room observer has its own native identities.
    internal CombatPetIdentity? EntryEos { get; init; }
    internal FairyOrder? FairyMovement { get; init; }
    internal bool FairyWaiting { get; init; }
    internal CombatCommandPet? ReadyCommandPet => State == "ready" && Pawn != null
        ? new(Resource, PetRow, ModelCharaId, Pawn.EntityId, EntryEos, FairyMovement, FairyWaiting) : null;
}

// CN Pet 6/7 and BNpcBase 1008/1009. Accept an original only when
// the actual local Buddy and typed owner census agree on the same entity.
internal static class ScholarEntryFairy
{
    internal static uint? Model(byte? row) => row switch { 6 => 407, 7 => 408, _ => null };
}

internal sealed record CombatCommandPet(string Resource, uint PetRow, uint ModelCharaId, uint EntityId,
    CombatPetIdentity? EntryEos = null, FairyOrder? Movement = null, bool Waiting = false);

public interface ICombatSummonTransport
{
    void SynchronizeSummons(CombatActorToken owner, Guid modelLifetime, IReadOnlyList<CombatJobSummonInstance> summons);
    string ResolveSummonEmitter(CombatActorToken owner, Guid modelLifetime, string helper, out CombatActorToken? emitter, out string reason);
    IReadOnlyList<CombatSummonView> CaptureSummons(CombatActorToken owner);
    void ClearSummons(CombatActorToken owner, Guid modelLifetime);
}

public sealed partial class OwnedWorldCombatTransport : ICombatSummonTransport
{
    private readonly record struct SummonKey(CombatActorToken Owner, Guid ModelLifetime, string Sequence, long Revision, string Resource);
    private sealed class SummonSlot(SummonKey key, CombatJobSummonInstance source)
    {
        public Guid RoomId;
        public bool DepartureStarted;
        public FairyOrder? Movement;
        public bool Channeling;
        public bool WaitingForOrders;
        public CombatPetIdentity? EntryEos;
        public CombatPetIdentity? RegisteredPet;
        public SummonKey Key { get; } = key;
        public CombatJobSummonInstance Source = source;
        public SimEnemy? Pawn;
        public CombatActorToken? Token;
        public string State = "pending";
        public string Reason = "Waiting for the owned native pet actor.";
        public double Created;

        public void RegisterOriginal(CombatPetIdentity pet, string reason)
        {
            RegisteredPet = pet;
            State = "registered";
            Reason = reason;
        }
    }
    // The registered Carbuncle remains outside the practice world. Only our separately
    // spawned summon can have a binding, emit damage or be retired by this transport.
    internal bool ObserveRegisteredSummonerPet { get; init; }
    private CombatPetIdentity? enteredCarbuncle;
    private CombatPetIdentity? enteredEos;
    private (CombatActorToken Owner, long Life)? summonerEntry;

    // The character table and Buddy UI can finish loading on different frames.
    // Only the original, independently registered pet may coexist with our pawn.
    internal void ObserveEntryPet(CombatActorToken owner, uint job)
    {
        if (!Ready || !IsFrameworkThread || job is not (27 or 28) ||
            !TryRead(owner, out var actor, out _) || actor is not { LocalPlayer: true, Alive: true, PartyMember: true } ||
            Get(owner).Proxy.ClassJob != job) return;
        if (job == 27 && ObserveRegisteredSummonerPet && BoundLife(owner) is { } life)
            summonerEntry ??= (owner, life);
        if (Natives.BattleCharas is not ICombatPetRegistry registry ||
            registry.ReadOwnedPets(owner.EntityId) is not [var only]) return;
        ObserveRegisteredPet(owner, job, only);
    }

    // An existing Buddy can satisfy the opener without a practice cast. It never
    // acquires a summon token, and cannot carry this permission across death.
    internal bool HasEntryCarbuncle(CombatActorToken owner)
    {
        if (!Ready || !IsFrameworkThread || !JobSync.IsSynchronized() || summonerEntry is not { } entry ||
            entry.Owner != owner || BoundLife(owner) != entry.Life || summonedPawns.ContainsKey(owner) ||
            !TryRead(owner, out var actor, out _) || actor is not { LocalPlayer: true, Alive: true, PartyMember: true } ||
            Get(owner).Proxy.ClassJob != 27 || Natives.BattleCharas is not ICombatPetRegistry registry ||
            registry.ReadOwnedPets(owner.EntityId) is not [var only] ||
            Natives.BattleCharas is not ICombatPetCommandContext reader) return false;
        var context = reader.ReadPetCommandContext(owner.EntityId);
        if (context.MirroredArenaBuddy || context.OwnerEntityId != owner.EntityId ||
            context.LocalCarbuncleListed != true || context.LookupPet != only) return false;
        enteredCarbuncle ??= only;
        return enteredCarbuncle == only;
    }

    private void ObserveRegisteredPet(CombatActorToken owner, uint job, CombatPetIdentity only, CombatPetIdentity? practicePawn = null)
    {
        if (only.OwnerEntityId != owner.EntityId || only.EntityId is 0 or 0xE0000000 || only.SubKind != 2 ||
            Natives.BattleCharas is not ICombatPetCommandContext reader) return;
        if (job == 27 && enteredCarbuncle == null && RegisteredCarbuncle(owner, only))
            enteredCarbuncle = only;
        if (job != 28 || enteredEos != null || !JobSync.IsSynchronized()) return;
        var context = reader.ReadPetCommandContext(owner.EntityId);
        if (context is { LocalPlayer: true, MirroredArenaBuddy: false } &&
            ScholarEntryFairy.Model(context.BuddyPetRow) == only.ModelCharaId &&
            context.OwnerEntityId == owner.EntityId && context.BuddyEntityId == only.EntityId &&
            // The owner census supplies the exact original. Single-pet lookup may
            // be empty or select our independently verified pawn during a handoff.
            (context.LookupPet == null || context.LookupPet == only || context.LookupPet == practicePawn))
        {
            enteredEos = only;
            DiagnosticLog.Info("[ScholarCommand] Verified the original fairy separately from the practice summon.");
        }
    }

    private bool RegisteredCarbuncle(CombatActorToken owner, CombatPetIdentity pet)
    {
        if (!ObserveRegisteredSummonerPet || enteredCarbuncle != null && enteredCarbuncle != pet ||
            Natives.BattleCharas is not ICombatPetCommandContext reader) return false;
        var context = reader.ReadPetCommandContext(owner.EntityId);
        if (context.MirroredArenaBuddy) return false;
        var listed = enteredCarbuncle == pet ? context.LocalSummonerBuddyListed : context.LocalCarbuncleListed;
        return context.OwnerEntityId == owner.EntityId && listed == true && context.LookupPet == pet;
    }

    private bool WaitingForRegistration(SummonSlot slot, string reason)
    {
        if (!JobSync.IsSynchronized() || slot.Source.Rule.JobId is not (27 or 28) ||
            world.Events.CombatElapsed - slot.Created >= SummonNativeReadyDeadline) return false;
        slot.Reason = reason;
        return true;
    }

    internal bool CanRetryPersistentPet(CombatActorToken owner, CombatPersistentPetRule rule)
    {
        if (!JobSync.IsSynchronized() || !TryRead(owner, out var actor, out _) || actor is not { Alive: true } ||
            Get(owner).Proxy.ClassJob != rule.JobId || Natives.BattleCharas is not ICombatPetRegistry registry ||
            RetirementPending(owner)) return false;
        var pets = registry.ReadOwnedPets(owner.EntityId);
        if (pets is []) return true;
        if (!actor.LocalPlayer || pets is not [var only]) return false;
        ObserveRegisteredPet(owner, rule.JobId, only);
        return rule.JobId == 28 ? only == enteredEos : rule.JobId == 27 && RegisteredCarbuncle(owner, only);
    }

    private readonly Dictionary<CombatActorToken, SummonSlot> summonedPawns = [];
    private readonly HashSet<SummonKey> retiredSummons = [];
    private readonly List<(CombatActorToken Owner, SimEnemy Pawn)> retiringSummonPawns = [];
    private const double SummonNativeReadyDeadline = 5;
    public int PendingSummonRetirements => Natives.BattleCharas?.PetRetirement?.PendingPetRetirements ??
        retiringSummonPawns.Count(entry => entry.Pawn.IsActive);

    private bool RetirementPending(CombatActorToken owner)
    {
        if (Natives.BattleCharas?.PetRetirement?.HasPendingPetOwner(owner.EntityId) == true) return true;
        foreach (var entry in retiringSummonPawns)
            if (entry.Owner == owner && entry.Pawn.IsActive) return true;
        return false;
    }

    private bool SupportsPet(CombatJobSummonInstance summon)
    {
        if (summon.Level == 90) return true;
        var rule = summon.Rule;
        if (summon.Level == 100 && rule is { Job: "DRK", JobId: 32, Resource: "ESTEEM_TRACKER", PetRow: 17,
            ModelCharaId: 2621, BNpcBaseId: 10489, NameId: 8229 }) return true;
        var level100 = UsesLevel100Rules && summon.Level == 100;
        if (!level100 && !(UsesLevel80Rules && summon.Level == 80)) return false;
        return rule.JobId switch
        {
            27 when level100 => rule.PetRow is 10 or 14 or 23 or 30 or 31 or 32 or 46,
            27 => (rule.Resource, rule.PetRow) == ("MONIQI_PERSISTENT_CARBUNCLE", 23u),
            28 => (rule.Resource, rule.PetRow) is ("MONIQI_PERSISTENT_EOS", 6) or ("SERAPH_SUMMON_TIMER", 15),
            31 => (rule.Resource, rule.PetRow) == ("QUEEN", 18u),
            _ => false
        };
    }

    public void SynchronizeSummons(CombatActorToken owner, Guid modelLifetime, IReadOnlyList<CombatJobSummonInstance> summons)
    {
        if (!Ready || summons.Count > 1 || summons.Count == 1 && summons[0].ModelLifetime != modelLifetime)
            throw new InvalidOperationException("A summon lifecycle requires one current model/owner on Framework.");
        if (!TryRead(owner, out var actor, out _) || actor is not { Alive: true, PartyMember: true, Hostile: false } || summons.Count == 0)
        {
            ClearSummons(owner, modelLifetime);
            return;
        }
        retiringSummonPawns.RemoveAll(entry => !entry.Pawn.IsActive);
        var state = summons[0];
        var slot = CurrentSummon(owner, state);
        if (slot == null) return;
        if (slot.State == "registered")
        {
            ValidateRegisteredCarbuncle(slot);
            return;
        }
        if (slot.State == "pending" && slot.Pawn == null && !TrySpawnSummon(slot, actor, state)) return;
        slot.Source = state;
        if (slot.State is not ("unsupported" or "retired")) ConfirmSummon(slot, actor.LocalPlayer);
    }

    private SummonSlot? CurrentSummon(CombatActorToken owner, CombatJobSummonInstance state)
    {
        var key = new SummonKey(owner, state.ModelLifetime, state.Sequence, state.Revision, state.Rule.Resource);
        if (summonedPawns.TryGetValue(owner, out var current))
        {
            if (current.Key == key) return current;
            RetireSummon(current, "retired", "Source summon instance was replaced.");
            summonedPawns.Remove(owner);
        }
        if (retiredSummons.Contains(key)) return null;
        var slot = new SummonSlot(key, state) { Created = world.Events.CombatElapsed };
        summonedPawns.Add(owner, slot);
        return slot;
    }

    private void ValidateRegisteredCarbuncle(SummonSlot slot)
    {
        var owner = slot.Key.Owner;
        if (enteredCarbuncle != null && RegisteredCarbuncle(owner, enteredCarbuncle) &&
            Natives.BattleCharas is ICombatPetRegistry census &&
            census.ReadOwnedPets(owner.EntityId) is [var only] && only == enteredCarbuncle) return;
        // The Buddy UI can briefly clear during a refresh. Keep the identity pinned.
        if (!JobSync.IsSynchronized())
        {
            RetireSummon(slot, "unsupported", "The registered Carbuncle identity changed.");
            return;
        }
        slot.State = "pending";
        slot.Created = world.Events.CombatElapsed;
        slot.Reason = "Waiting for the original Carbuncle registration to return.";
    }

    private bool TrySpawnSummon(SummonSlot slot, CombatActorState actor, CombatJobSummonInstance state)
    {
        var owner = slot.Key.Owner;
        var rule = state.Rule;
        if (RetirementPending(owner))
        {
            slot.Reason = "Waiting for the previous reserved pet spawn to retire safely.";
            return false;
        }
        if (Get(owner).Proxy.ClassJob != rule.JobId || !SupportsPet(state) || Natives.BattleCharas is not ICombatPetRegistry registry)
        {
            // Standalone worlds keep the original level90 provider, even when
            // the numerical model itself requests a different level.
            var providerLevel = JobSync.IsSynchronized() ? JobSync.SynchronizedLevel() : 90;
            RetireSummon(slot, "unsupported",
                $"Native level{providerLevel} pet registry/provider identity is unavailable for level {state.Level} {rule.Job}.");
            return false;
        }
        if (!CanReserveSummon(slot, actor.LocalPlayer, rule, registry.ReadOwnedPets(owner.EntityId))) return false;
        slot.Created = world.Events.CombatElapsed;
        var spawn = new EnemySpawnConfig(rule.BNpcBaseId, NameId: rule.NameId, Level: (byte)state.Level, Targetable: false,
            EnemyList: EnemyListMode.Never, Placement: new(SummonSpawnPosition(actor, rule), actor.Rotation),
            ModelCharaId: rule.ModelCharaId, IsHostile: false, MaxHealth: actor.MaxHealth, InitialHealth: actor.MaxHealth,
            PetOwnership: new(owner.EntityId, rule.PetRow));
        slot.Pawn = world.SpawnEnemy(spawn);
        if (slot.Pawn != null) return true;
        RetireSummon(slot, "unsupported", "Native pet spawn was rejected; no substitute actor was used.");
        return false;
    }

    private bool CanReserveSummon(SummonSlot slot, bool local, CombatTimedSummonRule rule, IReadOnlyList<CombatPetIdentity>? prior)
    {
        var owner = slot.Key.Owner;
        if (prior == null)
        {
            const string reason = "The native owner pet list is unavailable.";
            if (!local || !WaitingForRegistration(slot, reason)) RetireSummon(slot, "unsupported", reason);
            return false;
        }
        if (local && prior is [var original]) ObserveRegisteredPet(owner, rule.JobId, original);
        if (slot.RegisteredPet is { } registered &&
            (prior is not [var listed] || listed != registered || !RegisteredCarbuncle(owner, registered)))
        {
            const string reason = "The registered Carbuncle identity changed.";
            if (!WaitingForRegistration(slot, reason)) RetireSummon(slot, "unsupported", reason);
            return false;
        }
        if (prior.Count == 0) return true;
        if (local && prior is [var existing] && existing.OwnerEntityId == owner.EntityId)
        {
            if (rule.JobId == 28 && rule.PetRow is 6 or 15 && existing == enteredEos) return true;
            if (rule.JobId == 27 && RegisteredCarbuncle(owner, existing))
            {
                if (rule.PetRow == 23)
                {
                    enteredCarbuncle = existing;
                    slot.RegisterOriginal(existing, "Confirmed Carbuncle spell and matching native owner/Buddy registration.");
                    return false;
                }
                if (SharesCarbuncleSlot(rule) && enteredCarbuncle == existing) return true;
            }
            if (existing.SubKind == 2 && (rule.JobId, existing.ModelCharaId) is (28, 407 or 408) or (27, 411) &&
                WaitingForRegistration(slot, "Waiting for matching native pet and Buddy identities.")) return false;
        }
        RetireSummon(slot, "unsupported", "An existing native pet belongs to this owner; it will not be adopted, replaced or despawned.");
        return false;
    }

    private bool SharesCarbuncleSlot(CombatTimedSummonRule rule) => rule.JobId == 27 &&
        (rule.PetRow is 10 or 14 or 30 or 31 or 32 || UsesLevel100Rules && rule.PetRow == 46);

    private bool RestoreLateRegistration(SummonSlot slot, IReadOnlyList<CombatPetIdentity>? pets, CombatPetIdentity native)
    {
        if (pets is not [var first, var second] || (first == native) == (second == native)) return false;
        var other = first == native ? second : first;
        var owner = slot.Key.Owner;
        var rule = slot.Source.Rule;
        if (other.EntityId == native.EntityId || other.OwnerEntityId != owner.EntityId) return false;
        ObserveRegisteredPet(owner, rule.JobId, other, native);
        if (rule.JobId != 27 || rule.PetRow != 23 || other != enteredCarbuncle || !RegisteredCarbuncle(owner, other)) return false;
        // Only release the verified practice pawn. Keep the original confirmed cast.
        ReleaseSummonPawn(slot);
        slot.RegisterOriginal(other, "The original Carbuncle finished registering after the practice summon.");
        return true;
    }

    private static bool MatchesSummon(SummonSlot slot, CombatPetIdentity native, uint expectedId) =>
        native.EntityId == expectedId && native.OwnerEntityId == slot.Key.Owner.EntityId &&
        native.ModelCharaId == slot.Source.Rule.ModelCharaId && native.SubKind == 2;

    private void ConfirmSummon(SummonSlot slot, bool localPlayer)
    {
        var owner = slot.Key.Owner;
        var state = slot.Source;
        var rule = state.Rule;
        if (slot.Pawn is not { IsActive: true } pawn || pawn.PacketSpawnFailed)
        {
            RetireSummon(slot, "unsupported", "The reserved pet pawn failed to arrive or was removed.");
            return;
        }
        if (pawn.PacketSpawnPending || pawn.Proxy is not { Exists: true, IsModelReady: true })
        {
            if (world.Events.CombatElapsed - slot.Created > SummonNativeReadyDeadline)
                RetireSummon(slot, "unsupported", "Owned pet native model did not become ready within the bounded preparation window.");
            return;
        }
        if (pawn.Proxy is not ICombatPetReadback read || read.ReadPetIdentity() is not { } native ||
            !MatchesSummon(slot, native, pawn.ExpectedPacketEntityId) || Natives.BattleCharas is not ICombatPetRegistry registry ||
            Get(owner).Proxy.ClassJob != rule.JobId)
        {
            RetireSummon(slot, "unsupported", "Owned pet owner/subkind/model/slot readback changed; no foreign actor was modified.");
            return;
        }
        var pets = registry.ReadOwnedPets(owner.EntityId);
        if (localPlayer && RestoreLateRegistration(slot, pets, native)) return;
        if (pets == null || !ExpectedSummonCensus(pets, native, localPlayer, owner, rule) || !TryBind(pawn, out var token))
        {
            if (localPlayer && slot.State == "pending" &&
                WaitingForRegistration(slot, "Waiting for the owned pet to appear in the native owner list.")) return;
            RetireSummon(slot, "unsupported", "The owned pet did not match the native owner list.");
            return;
        }
        var firstReady = slot.State == "pending";
        slot.EntryEos = rule.JobId == 28 && localPlayer && pets.Count == 2 ? enteredEos : null;
        slot.Token = token;
        slot.State = "ready";
        slot.Reason = "Owned native Pet pawn and exact owner/model identity read back.";
        if (firstReady && localPlayer && rule.JobId == 28)
            DiagnosticLog.Info($"[ScholarCommand] Ready pet={rule.PetRow} level={state.Level} revision={state.Revision} entryEos={slot.EntryEos != null}.");
        UpdateSummonMovement(slot, pawn, firstReady);
    }

    private void UpdateSummonMovement(SummonSlot slot, SimEnemy pawn, bool firstReady)
    {
        var owner = slot.Key.Owner;
        var state = slot.Source;
        var rule = state.Rule;
        if (firstReady && state.QueenDeploying) pawn.PlayActionTimeline(3205);
        if (state.QueenDeparting && !slot.DepartureStarted)
        {
            slot.DepartureStarted = true;
            pawn.StopMoving();
            // CN m7104 has a one-second mon_sp006 after its four combat actions.
            pawn.PlayActionTimeline(3206);
            // The source event retires this exact summon. Do not schedule a second despawn.
            pawn.ActorControl.FadeOut();
        }
        if (rule.JobId == 28 && rule.PetRow is 6 or 15)
        {
            // The navigator tracks the owner itself. Reissuing Follow every
            // model tick would reset its arrival cooldown and cancel Place.
            if (slot.Movement == null)
            {
                pawn.Follow(Get(owner).Actor);
                slot.Movement = FairyOrder.Follow;
            }
        }
        else if (!slot.DepartureStarted) PositionSummon(pawn, state);
    }

    private bool ExpectedSummonCensus(IReadOnlyList<CombatPetIdentity> pets, CombatPetIdentity pawn,
        bool localPlayer, CombatActorToken owner, CombatTimedSummonRule rule)
    {
        if (pets is [var only]) return only == pawn;
        if (localPlayer && rule.JobId == 28 && rule.PetRow is 6 or 15)
            return pets.Count == 2 && enteredEos is { } eos && eos.OwnerEntityId == owner.EntityId &&
                eos.EntityId != pawn.EntityId && pets.Contains(eos) && pets.Contains(pawn);
        return localPlayer && SharesCarbuncleSlot(rule) && pets.Count == 2 &&
            enteredCarbuncle is { } original && original.EntityId != pawn.EntityId &&
            pets.Contains(pawn) && pets.Contains(original) && RegisteredCarbuncle(owner, original);
    }

    private void RetireSummon(SummonSlot slot, string state, string reason)
    {
        if (state == "unsupported" && slot.Source.Rule.JobId is 27 or 28)
            DiagnosticLog.Warn($"[PracticePet] pet={slot.Source.Rule.PetRow} unavailable. {reason}");
        if (slot.Source.Rule.JobId is 28 or 31 && world.Party.Player?.EntityId == slot.Key.Owner.EntityId)
            Natives.UserActions.RestoreSummonerBuddy();
        retiredSummons.Add(slot.Key);
        slot.State = state;
        slot.Reason = reason;
        ReleaseSummonPawn(slot);
    }

    private void ReleaseSummonPawn(SummonSlot slot)
    {
        if (slot.Pawn is { } pawn) ReleaseNativePawn(slot, pawn);
        slot.Pawn = null;
        slot.Token = null;
    }

    private void ReleaseNativePawn(SummonSlot slot, SimEnemy pawn)
    {
        if (pawn.PacketSpawnPending)
        {
            pawn.RetirePacketSafely();
            retiringSummonPawns.Add((slot.Key.Owner, pawn));
            return;
        }
        if (pawn.Proxy is ICombatPetReadback reader && reader.ReadPetIdentity() is { } identity &&
            MatchesSummon(slot, identity, pawn.ExpectedPacketEntityId))
        {
            pawn.Despawn();
            return;
        }
        // A slot can be reused before readback. Retire only the expected identity.
        if (pawn.Proxy is { } foreign && Natives.BattleCharas?.PetRetirement is { } retirement)
        {
            retirement.RetirePendingPet(new(foreign.Slot, pawn.ExpectedPacketEntityId,
                slot.Key.Owner.EntityId, slot.Source.Rule.ModelCharaId));
            pawn.AbandonNativeOwnership(false);
            return;
        }
        pawn.AbandonNativeOwnership();
    }

    public string ResolveSummonEmitter(CombatActorToken owner, Guid modelLifetime, string helper,
        out CombatActorToken? emitter, out string reason)
    {
        emitter = null;
        reason = "No matching confirmed timed summon owns this helper.";
        if (!summonedPawns.TryGetValue(owner, out var slot) || slot.Key.ModelLifetime != modelLifetime ||
            !OwnsHelper(slot.Source.Rule, helper)) return "retired";

        if (slot.State == "ready" && slot.Token is { } token)
        {
            if (IsCurrentEmitter(slot, token)) emitter = token;
            else RetireSummon(slot, "retired", "Pet emitter or its source owner is no longer alive/current.");
        }
        reason = slot.Reason;
        return slot.State;
    }

    private static bool OwnsHelper(CombatTimedSummonRule rule, string key)
    {
        foreach (var helper in rule.Helpers)
            if (helper.Key == key) return true;
        return false;
    }

    private bool IsCurrentEmitter(SummonSlot slot, CombatActorToken token)
    {
        var owner = slot.Key.Owner;
        return TryRead(owner, out var actor, out _) && actor is { Alive: true } &&
            Get(owner).Proxy.ClassJob == slot.Source.Rule.JobId &&
            TryRead(token, out var pet, out _) && pet is { Alive: true } &&
            slot.Pawn?.Proxy is ICombatPetReadback read && read.ReadPetIdentity() is { } native &&
            MatchesSummon(slot, native, token.EntityId);
    }

    internal void FaceSummonVictim(CombatActorToken owner, Guid lifetime, CombatActorToken emitter, CombatActorToken target)
    {
        if (!summonedPawns.TryGetValue(owner, out var slot) || slot.Key.ModelLifetime != lifetime ||
            slot.State != "ready" || slot.Token != emitter || slot.Pawn is not { IsActive: true } pawn ||
            !TryRead(target, out var actor, out _) || actor is not { Alive: true, Hostile: true, Targetable: true }) return;
        pawn.Face(world.Coordinates.ToLocal(actor.Position));
    }

    public IReadOnlyList<CombatSummonView> CaptureSummons(CombatActorToken owner)
    {
        if (!summonedPawns.TryGetValue(owner, out var slot)) return [];
        var key = slot.Key;
        var rule = slot.Source.Rule;
        return [new(key.ModelLifetime, key.Sequence, key.Revision, rule.Resource, rule.PetRow, rule.ModelCharaId,
            slot.Token, slot.State, slot.Reason)
        {
            EntryEos = slot.EntryEos,
            FairyMovement = slot.Movement,
            FairyWaiting = slot.WaitingForOrders
        }];
    }

    public void ClearSummons(CombatActorToken owner, Guid modelLifetime)
    {
        if (!summonedPawns.TryGetValue(owner, out var slot) || slot.Key.ModelLifetime != modelLifetime) return;
        RetireSummon(slot, "retired", "Source summon ownership expired, died or was disposed.");
        summonedPawns.Remove(owner);
    }
}
