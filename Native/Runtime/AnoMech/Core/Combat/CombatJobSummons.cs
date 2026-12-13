#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Numerics;
namespace AnoMech.Core.Combat;
public sealed partial class CombatJobModelBridge
{
    private readonly Guid summonLifetime=Guid.NewGuid();
    private readonly List<JsonElement> pendingSummonEvents=[];
    private readonly Dictionary<string,Dictionary<int,CombatActorToken>> summonInputTargets=[];
    private readonly Dictionary<string,CombatActorToken?> summonInputPrimary=[];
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
    private readonly bool selectedSummoner;
    private (string Sequence, CombatTimedSummonRule Rule)? currentPrimal;

    internal CombatJobModelAction? MissingPersistentPetSpell()
    {
        var pet = PersistentSummonRules.FirstOrDefault(rule => rule.Job == job);
        if (pet == null || Summons.Count != 0 ||
            pet.SuppressedResources.Concat(pet.InputBlockedResources).Any(key => Resource(key) > 0)) return null;
        if (Resource(pet.Resource) > 0 && !snapshot.GetProperty("resources").EnumerateArray().Any(row =>
            row.GetProperty("key").GetString() == pet.Resource && row.TryGetProperty("grant", out var grant) &&
            grant.ValueKind == JsonValueKind.Object && grant.GetProperty("sequence").GetString() is { } origin &&
            retiredPersistentOrigins.Contains(origin))) return null;
        if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true }) return null;
        return ActionByKey(pet.InputKey) is { Ready: true } spell ? spell : null;
    }

    internal bool HasReadyCarbuncle()
    {
        if (job != "SMN" || Resource("MONIQI_PERSISTENT_CARBUNCLE") == 0 ||
            Summons is not [{ Resource: "MONIQI_PERSISTENT_CARBUNCLE", PetRow: 23 } pet] ||
            pet.ModelLifetime != summonLifetime) return false;
        if (pet.State == "registered") return true;
        return pet.State == "ready" && pet.Pawn is { } pawn && transport.TryRead(pawn, out var actor, out _) && actor is { Alive: true };
    }

    private void CaptureSummonTargets(string sequence)
    {
        if(!CombatTimedSummonRules.Embedded.Rules.Any(r=>r.Job==job))return;
        summonInputTargets[sequence]=new(enemies);summonInputPrimary[sequence]=autoTarget;
        if(friendlyInputs.Contains(sequence)&&autoTarget!=null)summonInputTargets[sequence][1]=autoTarget;
    }
    private CombatActorToken? SummonTarget(JsonElement potency,int index)=>
        potency.TryGetProperty("originSequence",out var origin)&&origin.ValueKind==JsonValueKind.String&&
        summonInputTargets.TryGetValue(origin.GetString()!,out var targets)?targets.GetValueOrDefault(index):null;
    private readonly HashSet<(string Sequence,long Revision)> retiredSourceSummons=[];
    private readonly HashSet<string> retiredPersistentOrigins=[];
    public IReadOnlyList<CombatPersistentPetRule> PersistentSummonRules=>CombatPersistentPetRules.Embedded.Rules;
    public string? SummonReason{get;private set;}
    public int PendingSummonEvents=>pendingSummonEvents.Count;
    public IReadOnlyList<CombatSummonView> Summons=>transport is ICombatSummonTransport pets?pets.CaptureSummons(source):[];
    public IReadOnlyList<CombatJobSummonInstance> ConfirmedSummons()
    {
        var result=new List<CombatJobSummonInstance>();
        var alive=transport.TryRead(source,out var actor,out _)&&actor is{Alive:true};
        foreach(var resource in snapshot.GetProperty("resources").EnumerateArray())
        {
            var key=resource.GetProperty("key").GetString()!;var value=(int)resource.GetProperty("value").GetDecimal();
            var rule = selectedSummoner && profile.Level == 100 && key == SolarBahamut.Resource && value == SolarBahamut.Value
                ? SolarBahamut : CombatTimedSummonRules.Embedded.Find(job,key,value);
            if(rule==null||!resource.TryGetProperty("grant",out var grant)||grant.ValueKind!=JsonValueKind.Object||
                grant.GetProperty("sequence").GetString() is not{} sequence)continue;
            var revision=grant.GetProperty("revision").GetInt64();
            var persistent=PersistentSummonRules.Any(r=>r.Job==job&&r.Resource==key);
            if(!alive){retiredSourceSummons.Add((sequence,revision));if(persistent)retiredPersistentOrigins.Add(sequence);}
            if(!alive||!resource.GetProperty("enabled").GetBoolean()||persistent&&retiredPersistentOrigins.Contains(sequence)||retiredSourceSummons.Contains((sequence,revision))||!confirmedInputs.Contains(sequence)||pendingInputs.Contains(sequence)||cancelledInputs.Contains(sequence))continue;
            var remaining=resource.GetProperty("remaining").ValueKind==JsonValueKind.Number?resource.GetProperty("remaining").GetDouble():(double?)null;
            if(remaining is<=0)continue;
            result.Add(new(summonLifetime,sequence,revision,rule,profile.Level,snapshot.GetProperty("time").GetDouble(),remaining,summonInputPrimary.GetValueOrDefault(sequence)));
        }
        if (currentPrimal is { } primal)
        {
            var carbuncle = snapshot.GetProperty("resources").EnumerateArray()
                .FirstOrDefault(r => r.GetProperty("key").GetString() == "MONIQI_PERSISTENT_CARBUNCLE");
            if (!alive || result.Count != 0 || cancelledInputs.Contains(primal.Sequence) ||
                carbuncle.ValueKind != JsonValueKind.Object || carbuncle.GetProperty("enabled").GetBoolean())
                currentPrimal = null;
            else if (confirmedInputs.Contains(primal.Sequence) && !pendingInputs.Contains(primal.Sequence))
                result.Add(new(summonLifetime, primal.Sequence, 1, primal.Rule, profile.Level,
                    snapshot.GetProperty("time").GetDouble(), null, summonInputPrimary.GetValueOrDefault(primal.Sequence)));
        }
        return result;
    }
    private void SynchronizeSummons(bool preserveEnding=false)
    {
        if(transport is not ICombatSummonTransport pets)return;
        var states=ConfirmedSummons();
        if(preserveEnding&&states.Count==0&&transport.TryRead(source,out var owner,out _)&&owner is{Alive:true}&&pets.CaptureSummons(source).Any(s=>s.State=="ready"))return;
        pets.SynchronizeSummons(source,summonLifetime,states);
        foreach(var state in pets.CaptureSummons(source))if(state.State=="unsupported")SummonReason=state.Reason;
    }
    private bool SummonHelper(JsonElement potency)
    {
        var skill = potency.GetProperty("skill").GetString()!;
        return selectedSummoner && profile.Level == 100 && SolarBahamut.Helpers.Any(h => h.Key == skill) ||
            CombatTimedSummonRules.Embedded.Helper(job, skill) || selectedSummoner && skill is ("INFERNO" or "EARTHEN_FURY" or "AERIAL_BLAST");
    }
    private bool DeferSummonEvent(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];
        if(AttachedPetPeriodic(potency))return false;
        if(transport is not ICombatSummonTransport pets||!SummonHelper(potency))return false;
        if(!PetCommandCurrent(potency)){CancelledTargets++;return true;}
        var state=pets.ResolveSummonEmitter(source,summonLifetime,potency.GetProperty("skill").GetString()!,out var emitter,out var reason);
        SummonReason=reason;
        var helper=potency.GetProperty("skill").GetString()!;
        var follows=CombatTimedSummonRules.Embedded.Rules.Any(r=>r.Job==job&&r.FollowTarget&&r.Helpers.Any(h=>h.Key==helper));
        var chaseTargets=potency.GetProperty("targets").EnumerateArray().Select(t=>SummonTarget(potency,t.GetInt32()))
            .Where(t=>t!=null).Select(t=>transport.TryRead(t!,out var enemy,out _)?enemy:null).Where(e=>e is{Alive:true,Targetable:true}).ToArray();
        if(state=="pending"||follows&&state=="ready"&&emitter!=null&&transport.TryRead(emitter,out var pet,out _)&&pet!=null&&
            metadata(potency.GetProperty("actionId").GetUInt32()) is{} action&&chaseTargets.Length>0&&
            chaseTargets.All(enemy=>Vector3.Distance(pet.Position,enemy!.Position)>action.EffectiveRange+pet.HitboxRadius+enemy.HitboxRadius))
        {
            if(pendingSummonEvents.Count>=128)throw new InvalidOperationException("Pending pet helper event capacity reached.");
            var id=emitted.GetProperty("eventId").GetInt64();
            if(!pendingSummonEvents.Any(e=>e.GetProperty("eventId").GetInt64()==id))pendingSummonEvents.Add(emitted.Clone());
            return true;
        }
        if(state!="ready"){CancelledTargets++;return true;}
        return false;
    }
    private void DrainSummonEvents()
    {
        foreach(var emitted in pendingSummonEvents.ToArray())
        {pendingSummonEvents.Remove(emitted);Deliver(emitted);if(Faulted)break;}
    }
    private CombatActorToken SummonEmitter(JsonElement potency)
    {
        if(AttachedPetPeriodic(potency))return source;
        if(transport is not ICombatSummonTransport pets||!SummonHelper(potency))return source;
        if(pets.ResolveSummonEmitter(source,summonLifetime,potency.GetProperty("skill").GetString()!,out var emitter,out var reason)!="ready"||emitter==null)
            throw new InvalidOperationException("The owned pet emitter is no longer ready: "+reason);
        return emitter;
    }
    private void ClearSummons()
    {
        pendingSummonEvents.Clear();summonInputTargets.Clear();summonInputPrimary.Clear();
        if(transport is ICombatSummonTransport pets)pets.ClearSummons(source,summonLifetime);
    }
}
