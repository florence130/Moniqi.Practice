#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
namespace AnoMech.Core.Combat;
public sealed record CombatJobSummonInstance(Guid ModelLifetime,string Sequence,long Revision,CombatTimedSummonRule Rule,int Level,double SourceClock,double? Remaining,CombatActorToken? Target)
{
    internal bool ShadowstrideStarted { get; init; }
    internal bool QueenDeploying { get; init; }
    internal bool QueenAttacking { get; init; }
    internal bool QueenDeparting { get; init; }
}
public sealed record CombatSummonView(Guid ModelLifetime,string Sequence,long Revision,string Resource,uint PetRow,uint ModelCharaId,CombatActorToken? Pawn,string State,string Reason)
{
    // Local readback only. A room observer has its own native identities.
    internal CombatPetIdentity? EntryEos { get; init; }
    internal FairyOrder? FairyMovement { get; init; }
    internal bool FairyWaiting { get; init; }
    internal CombatCommandPet? ReadyCommandPet => State == "ready" && Pawn != null
        ? new(Resource, PetRow, ModelCharaId, Pawn.EntityId, EntryEos, FairyMovement, FairyWaiting) : null;
}
internal sealed record CombatCommandPet(string Resource, uint PetRow, uint ModelCharaId, uint EntityId,
    CombatPetIdentity? EntryEos = null, FairyOrder? Movement = null, bool Waiting = false);
public interface ICombatSummonTransport
{
    void SynchronizeSummons(CombatActorToken owner,Guid modelLifetime,IReadOnlyList<CombatJobSummonInstance> summons);
    string ResolveSummonEmitter(CombatActorToken owner,Guid modelLifetime,string helper,out CombatActorToken? emitter,out string reason);
    IReadOnlyList<CombatSummonView> CaptureSummons(CombatActorToken owner);
    void ClearSummons(CombatActorToken owner,Guid modelLifetime);
}
public sealed partial class OwnedWorldCombatTransport : ICombatSummonTransport
{
    private sealed record SummonKey(CombatActorToken Owner,Guid ModelLifetime,string Sequence,long Revision,string Resource);
    private sealed class SummonSlot(SummonKey key,CombatJobSummonInstance source)
    {
        public Guid RoomId;
        public bool DepartureStarted;
        public FairyOrder? Movement;
        public bool WaitingForOrders;
        public CombatPetIdentity? EntryEos;
        public CombatPetIdentity? RegisteredPet;
        public SummonKey Key{get;}=key;public CombatJobSummonInstance Source=source;public SimEnemy? Pawn;public CombatActorToken? Token;
        public string State="pending";public string Reason="Waiting for the owned native pet actor.";public double Created;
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

    private void ObserveRegisteredPet(CombatActorToken owner, uint job, CombatPetIdentity only)
    {
        if (only.OwnerEntityId != owner.EntityId || only.EntityId is 0 or 0xE0000000 || only.SubKind != 2 ||
            Natives.BattleCharas is not ICombatPetCommandContext reader) return;
        if (job == 27 && enteredCarbuncle == null && RegisteredCarbuncle(owner, only))
            enteredCarbuncle = only;
        if (job != 28 || enteredEos != null || !JobSync.IsSynchronized() || only.ModelCharaId != 407) return;
        var context = reader.ReadPetCommandContext(owner.EntityId);
        if (context is { LocalPlayer: true, MirroredArenaBuddy: false, BuddyPetRow: 6 } &&
            context.OwnerEntityId == owner.EntityId && context.LookupPet == only && context.BuddyEntityId == only.EntityId)
        {
            enteredEos = only;
            DiagnosticLog.Info("[ScholarCommand] Verified the original Eos separately from the practice summon.");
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
            Natives.BattleCharas.PetRetirement?.HasPendingPetOwner(owner.EntityId) == true ||
            retiringSummonPawns.Any(p => p.Owner == owner && p.Pawn.IsActive)) return false;
        var pets = registry.ReadOwnedPets(owner.EntityId);
        if (pets is []) return true;
        if (!actor.LocalPlayer || pets is not [var only]) return false;
        ObserveRegisteredPet(owner, rule.JobId, only);
        return rule.JobId == 28 ? only == enteredEos : rule.JobId == 27 && RegisteredCarbuncle(owner, only);
    }

    private readonly Dictionary<CombatActorToken,SummonSlot> summonedPawns=[];
    private readonly HashSet<SummonKey> retiredSummons=[];
    private readonly List<(CombatActorToken Owner,SimEnemy Pawn)> retiringSummonPawns=[];
    public int PendingSummonRetirements=>Natives.BattleCharas?.PetRetirement?.PendingPetRetirements??retiringSummonPawns.Count(p=>p.Pawn.IsActive);
    private bool SupportsPet(CombatJobSummonInstance summon) => summon.Level == 90 ||
        summon.Level == 100 && summon.Rule is { Job: "DRK", JobId: 32, Resource: "ESTEEM_TRACKER", PetRow: 17,
            ModelCharaId: 2621, BNpcBaseId: 10489, NameId: 8229 } ||
        UsesLevel100Rules && summon.Level == 100 && summon.Rule.JobId == 27 && summon.Rule.PetRow is (10 or 14 or 23 or 30 or 31 or 32 or 46) ||
        UsesLevel80Rules && summon.Level == 80 &&
        (summon.Rule.JobId, summon.Rule.Resource, summon.Rule.PetRow) == (27u, "MONIQI_PERSISTENT_CARBUNCLE", 23u) ||
        (UsesLevel100Rules && summon.Level == 100 || UsesLevel80Rules && summon.Level == 80) &&
        (summon.Rule.JobId, summon.Rule.Resource, summon.Rule.PetRow) == (31u, "QUEEN", 18u) ||
        (UsesLevel100Rules && summon.Level == 100 || UsesLevel80Rules && summon.Level == 80) && summon.Rule.JobId == 28 &&
        (summon.Rule.Resource, summon.Rule.PetRow) is ("MONIQI_PERSISTENT_EOS", 6) or ("SERAPH_SUMMON_TIMER", 15);
    private const double SummonNativeReadyDeadline=5;
    public void SynchronizeSummons(CombatActorToken owner,Guid modelLifetime,IReadOnlyList<CombatJobSummonInstance> summons)
    {
        if(!Ready||summons.Count>1||summons.Any(s=>s.ModelLifetime!=modelLifetime))throw new InvalidOperationException("A summon lifecycle requires one current model/owner on Framework.");
        if(!TryRead(owner,out var actor,out _)||actor is not{Alive:true,PartyMember:true,Hostile:false})
        {ClearSummons(owner,modelLifetime);return;}
        if(summons.Count==0){ClearSummons(owner,modelLifetime);return;}
        retiringSummonPawns.RemoveAll(p=>!p.Pawn.IsActive);
        var state=summons.Single();var rule=state.Rule;
        var key=new SummonKey(owner,modelLifetime,state.Sequence,state.Revision,rule.Resource);
        if(summonedPawns.TryGetValue(owner,out var old)&&old.Key!=key){RetireSummon(old,"retired","Source summon instance was replaced.");summonedPawns.Remove(owner);}
        if(!summonedPawns.TryGetValue(owner,out var slot))
        {
            if(retiredSummons.Contains(key))return;
            slot=new(key,state){Created=world.Events.CombatElapsed};summonedPawns.Add(owner,slot);
        }
        if (slot.State == "registered")
        {
            if (enteredCarbuncle == null || !RegisteredCarbuncle(owner, enteredCarbuncle) ||
                Natives.BattleCharas is not ICombatPetRegistry census ||
                census.ReadOwnedPets(owner.EntityId) is not [var only] || only != enteredCarbuncle)
            {
                // A UI refresh can momentarily clear Buddy. Never spawn a second
                // Carbuncle or transfer the original grant to a different entity.
                if (!JobSync.IsSynchronized()) RetireSummon(slot, "unsupported", "The registered Carbuncle identity changed.");
                else
                {
                    slot.State = "pending";
                    slot.Created = world.Events.CombatElapsed;
                    slot.Reason = "Waiting for the original Carbuncle registration to return.";
                }
            }
            return;
        }
        if(slot.Pawn==null&&slot.State=="pending")
        {
            if(Natives.BattleCharas?.PetRetirement?.HasPendingPetOwner(owner.EntityId)==true||retiringSummonPawns.Any(p=>p.Owner==owner&&p.Pawn.IsActive)){slot.Reason="Waiting for the previous reserved pet spawn to retire safely.";return;}
            if(Get(owner).Proxy.ClassJob!=rule.JobId||!SupportsPet(state)||Natives.BattleCharas is not ICombatPetRegistry registry)
            {RetireSummon(slot,"unsupported",UsesLevel100Rules ? "Level 100 pet registry/provider identity is unavailable." : "Native level90 pet registry/provider identity is unavailable.");return;}
            if (registry.ReadOwnedPets(owner.EntityId) is not { } prior)
            {
                const string reason = "The native owner pet list is unavailable.";
                if (!actor.LocalPlayer || !WaitingForRegistration(slot, reason)) RetireSummon(slot, "unsupported", reason);
                return;
            }
            if (actor.LocalPlayer && prior is [var original])
                ObserveRegisteredPet(owner, rule.JobId, original);
            if (slot.RegisteredPet is { } registered && (prior is not [var listed] || listed != registered ||
                !RegisteredCarbuncle(owner, registered)))
            {
                const string reason = "The registered Carbuncle identity changed.";
                if (!WaitingForRegistration(slot, reason)) RetireSummon(slot, "unsupported", reason);
                return;
            }
            if (prior is [var existing] && actor.LocalPlayer && rule.JobId == 27 && RegisteredCarbuncle(owner, existing) &&
                (rule.PetRow == 23 || (rule.PetRow is 10 or 14 or 30 or 31 or 32 || UsesLevel100Rules && rule.PetRow == 46) && enteredCarbuncle == existing))
            {
                if (rule.PetRow == 23)
                {
                    enteredCarbuncle = existing;
                    slot.RegisteredPet = existing;
                    slot.State = "registered";
                    slot.Reason = "Confirmed Carbuncle spell and matching native owner/Buddy registration.";
                    return;
                }
            }
            else if (prior.Count > 0 && !(actor.LocalPlayer && rule.JobId == 28 &&
                rule.PetRow is 6 or 15 && prior is [var parked] && parked == enteredEos &&
                parked.OwnerEntityId == owner.EntityId))
            {
                if (actor.LocalPlayer && prior is [{ SubKind: 2 } candidate] && candidate.OwnerEntityId == owner.EntityId &&
                    (rule.JobId, candidate.ModelCharaId) is (28, 407) or (27, 411) &&
                    WaitingForRegistration(slot, "Waiting for matching native pet and Buddy identities.")) return;
                RetireSummon(slot,"unsupported","An existing native pet belongs to this owner; it will not be adopted, replaced or despawned.");
                return;
            }
            slot.Created = world.Events.CombatElapsed;
            var spawn=new EnemySpawnConfig(rule.BNpcBaseId,NameId:rule.NameId,Level:(byte)state.Level,Targetable:false,EnemyList:EnemyListMode.Never,
                Placement:new(SummonSpawnPosition(actor, rule),actor.Rotation),ModelCharaId:rule.ModelCharaId,IsHostile:false,
                MaxHealth:actor.MaxHealth,InitialHealth:actor.MaxHealth,PetOwnership:new(owner.EntityId,rule.PetRow));
            slot.Pawn=world.SpawnEnemy(spawn);
            if(slot.Pawn==null){RetireSummon(slot,"unsupported","Native pet spawn was rejected; no substitute actor was used.");return;}
        }
        slot.Source=state;
        if(slot.State is "unsupported" or "retired")return;
        if(slot.Pawn is not{IsActive:true} pawn||pawn.PacketSpawnFailed)
        {RetireSummon(slot,"unsupported","The reserved pet pawn failed to arrive or was removed.");return;}
        if(pawn.PacketSpawnPending||pawn.Proxy is not{Exists:true,IsModelReady:true})
        {
            if(world.Events.CombatElapsed-slot.Created>SummonNativeReadyDeadline)RetireSummon(slot,"unsupported","Owned pet native model did not become ready within the bounded preparation window.");
            return;
        }
        if(pawn.Proxy is not ICombatPetReadback read||read.ReadPetIdentity() is not{} native||native.OwnerEntityId!=owner.EntityId||native.ModelCharaId!=rule.ModelCharaId||native.SubKind!=2||native.EntityId!=pawn.ExpectedPacketEntityId||
            Natives.BattleCharas is not ICombatPetRegistry currentRegistry||Get(owner).Proxy.ClassJob!=rule.JobId)
        {RetireSummon(slot,"unsupported","Owned pet owner/subkind/model/slot readback changed; no foreign actor was modified.");return;}
        var pets = currentRegistry.ReadOwnedPets(owner.EntityId);
        if (actor.LocalPlayer && pets is [var first, var second] &&
            (first == native) != (second == native))
        {
            var other = first == native ? second : first;
            if (other.EntityId != native.EntityId && other.OwnerEntityId == owner.EntityId)
            {
                ObserveRegisteredPet(owner, rule.JobId, other);
                if (rule.JobId == 27 && rule.PetRow == 23 && other == enteredCarbuncle &&
                    RegisteredCarbuncle(owner, other))
                {
                    // A genuine Buddy arrived after our spawn. Release only the
                    // verified practice pawn and keep this exact confirmed cast.
                    ReleaseSummonPawn(slot);
                    slot.RegisteredPet = other;
                    slot.State = "registered";
                    slot.Reason = "The original Carbuncle finished registering after the practice summon.";
                    return;
                }
            }
        }
        if (pets == null || !ExpectedSummonCensus(pets, native, actor.LocalPlayer, owner, rule) || !TryBind(pawn, out var token))
        {
            if (actor.LocalPlayer && slot.State == "pending" &&
                WaitingForRegistration(slot, "Waiting for the owned pet to appear in the native owner list.")) return;
            RetireSummon(slot, "unsupported", "The owned pet did not match the native owner list.");
            return;
        }
        var firstReady = slot.State == "pending";
        slot.EntryEos = rule.JobId == 28 && actor.LocalPlayer && pets.Count == 2 ? enteredEos : null;
        slot.Token=token;slot.State="ready";slot.Reason="Owned native Pet pawn and exact owner/model identity read back.";
        if (firstReady && actor.LocalPlayer && rule.JobId == 28)
            DiagnosticLog.Info($"[ScholarCommand] Ready pet={rule.PetRow} level={state.Level} revision={state.Revision} entryEos={slot.EntryEos != null}.");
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
        return localPlayer && rule.JobId == 27 && (rule.PetRow is 10 or 14 or 30 or 31 or 32 || UsesLevel100Rules && rule.PetRow == 46) && pets.Count == 2 &&
            enteredCarbuncle is { } original && original.EntityId != pawn.EntityId &&
            pets.Contains(pawn) && pets.Contains(original) && RegisteredCarbuncle(owner, original);
    }
    private void RetireSummon(SummonSlot slot,string state,string reason)
    {
        if (state == "unsupported" && slot.Source.Rule.JobId is 27 or 28)
            DiagnosticLog.Warn($"[PracticePet] pet={slot.Source.Rule.PetRow} unavailable. {reason}");
        if (slot.Source.Rule.JobId is 28 or 31 && world.Party.Player?.EntityId == slot.Key.Owner.EntityId)
            Natives.UserActions.RestoreSummonerBuddy();
        retiredSummons.Add(slot.Key);slot.State=state;slot.Reason=reason;
        ReleaseSummonPawn(slot);
    }
    private void ReleaseSummonPawn(SummonSlot slot)
    {
        if(slot.Pawn is{} pawn)
        {
            if(pawn.PacketSpawnPending){pawn.RetirePacketSafely();retiringSummonPawns.Add((slot.Key.Owner,pawn));}
            else if(pawn.Proxy is ICombatPetReadback reader&&reader.ReadPetIdentity() is{} identity&&
                identity.OwnerEntityId==slot.Key.Owner.EntityId&&identity.ModelCharaId==slot.Source.Rule.ModelCharaId&&identity.SubKind==2&&
                identity.EntityId==pawn.ExpectedPacketEntityId)pawn.Despawn();
            else
            {
                if(pawn.Proxy is{} foreign&&Natives.BattleCharas?.PetRetirement is { } retirement)
                {
                    retirement.RetirePendingPet(new(foreign.Slot,pawn.ExpectedPacketEntityId,slot.Key.Owner.EntityId,slot.Source.Rule.ModelCharaId));
                    pawn.AbandonNativeOwnership(false);
                }
                else pawn.AbandonNativeOwnership();
            }
            slot.Pawn=null;
        }
        slot.Token=null;
    }
    public string ResolveSummonEmitter(CombatActorToken owner,Guid modelLifetime,string helper,out CombatActorToken? emitter,out string reason)
    {
        emitter=null;reason="No matching confirmed timed summon owns this helper.";
        if(!summonedPawns.TryGetValue(owner,out var slot)||slot.Key.ModelLifetime!=modelLifetime||!slot.Source.Rule.Helpers.Any(h=>h.Key==helper))return "retired";
        reason=slot.Reason;
        if(slot.State!="ready"||slot.Token==null)return slot.State;
        if(!TryRead(owner,out var actor,out _)||actor is not{Alive:true}||Get(owner).Proxy.ClassJob!=slot.Source.Rule.JobId||
            !TryRead(slot.Token,out var pet,out _)||pet is not{Alive:true}||slot.Pawn?.Proxy is not ICombatPetReadback read||
            read.ReadPetIdentity() is not{} native||native.EntityId!=slot.Token.EntityId||native.OwnerEntityId!=owner.EntityId||native.SubKind!=2||native.ModelCharaId!=slot.Source.Rule.ModelCharaId)
        {RetireSummon(slot,"retired","Pet emitter or its source owner is no longer alive/current.");reason=slot.Reason;return slot.State;}
        emitter=slot.Token;return "ready";
    }
    internal void FaceSummonVictim(CombatActorToken owner, Guid lifetime, CombatActorToken emitter, CombatActorToken target)
    {
        if (!summonedPawns.TryGetValue(owner, out var slot) || slot.Key.ModelLifetime != lifetime ||
            slot.State != "ready" || slot.Token != emitter || slot.Pawn is not { IsActive: true } pawn ||
            !TryRead(target, out var actor, out _) || actor is not { Alive: true, Hostile: true, Targetable: true }) return;
        pawn.Face(world.Coordinates.ToLocal(actor.Position));
    }

    public IReadOnlyList<CombatSummonView> CaptureSummons(CombatActorToken owner)=>summonedPawns.TryGetValue(owner,out var slot)?
        [new(slot.Key.ModelLifetime,slot.Key.Sequence,slot.Key.Revision,slot.Source.Rule.Resource,slot.Source.Rule.PetRow,slot.Source.Rule.ModelCharaId,slot.Token,slot.State,slot.Reason)
            { EntryEos = slot.EntryEos, FairyMovement = slot.Movement, FairyWaiting = slot.WaitingForOrders }]:[];
    public void ClearSummons(CombatActorToken owner,Guid modelLifetime)
    {
        if(!summonedPawns.TryGetValue(owner,out var slot)||slot.Key.ModelLifetime!=modelLifetime)return;
        RetireSummon(slot,"retired","Source summon ownership expired, died or was disposed.");summonedPawns.Remove(owner);
    }
}
