#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport : ICombatJobStateTransport
{
    private sealed record ModelStatus(CombatActorToken Source,CombatActorToken Target,string Key,ushort Id,SimStatus Status,double Expires,ushort Stacks);
    private readonly Dictionary<(CombatActorToken Source,CombatActorToken Target,string Key),ModelStatus> modelStatuses=[];
    private readonly HashSet<(CombatActorToken Source,CombatActorToken Target,string Key)> removedModelStatuses=[];
    // The first sign occupies the low two bits of the native Mudra status parameter.
    internal static ushort MudraStatusParameter(int tracker)
    {
        if (tracker is < 1 or > 333) return 0;
        var packed = 0;
        while (tracker > 0)
        {
            var sign = tracker % 10;
            if (sign is < 1 or > 3) return 0;
            packed = (packed << 2) | sign;
            tracker /= 10;
        }
        return (ushort)packed;
    }

    public void SynchronizeJobState(CombatActorToken source,string job,JsonElement state,CombatJobNativeData data,
        IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friendlyEffects)
    {
        if(!TryRead(source,out var owner,out _)||owner is not {Alive:true})return;
        var wanted=new HashSet<(CombatActorToken Source,CombatActorToken Target,string Key)>();
        var now=world.Events.Elapsed;
        void Keep(string key,CombatActorToken target,decimal value,double remaining,bool untimed=false,ushort? selectedStatus=null)
        {
            if (value <= 0 || !double.IsFinite(remaining) || !untimed && remaining <= 0 ||
                (selectedStatus ?? data.Status(job, key)) is not { } status || status is 297 or 1918 or 2607 or 2608 or 2609 ||
                partyEffectStatuses.Contains(status)) return;
            if (ownedAuraResources.Contains((job, key)) || ownedFriendlyResources.Contains((job, key)) ||
                CombatDeathProtectionRule.ForJob(job)?.Owns(job, key) == true || CombatMaxHealthRules.Embedded.Owns(job, key) ||
                CombatHealerBarrierRules.LoadEmbedded().OwnsResource(job, key) || CombatHealerBarrierRules.LoadPet().OwnsResource(job, key) ||
                CombatPetCommandRules.Embedded.OwnsResource(job, key) || CombatGroundEffectRules.Embedded.Rules.Any(r =>
                    r.Kind == "periodic" && r.Job == job && (r.Resource == key || r.PeriodicResource == key)) ||
                CombatComboHealingRules.Embedded.Owns(job, key) || CombatConditionalHealingRules.Embedded.Owns(job, key) ||
                CombatLayeredBarrierRules.Embedded.Owns(job, key) || CombatPercentBarrierRules.Embedded.OwnsResource(job, key) ||
                !TryRead(target, out var actor, out _) || actor is not { Alive: true }) return;
            var identity=(source,target,key);wanted.Add(identity);
            // Fuka is present for forty seconds with a zero status parameter. Its resource value
            // is one while active, but that value is not a stack on the character.
            bool fuka = job == "SAM" && key == "FUKA" && status == 1299;
            ushort stacks = fuka ? (ushort)0 : (ushort)Math.Clamp(value, 1, ushort.MaxValue);
            var expires=untimed?double.MaxValue:now+remaining;
            if(removedModelStatuses.Contains(identity))return;
            if(modelStatuses.TryGetValue(identity,out var prior))
            {
                if(!prior.Status.IsActive||!ReferenceEquals(Get(target).Actor.FindStatus(status,Get(source).Actor.GameObjectId),prior.Status))
                {removedModelStatuses.Add(identity);return;}
                // The confirmed six-second grant owns its expiry. Clock drift must not reapply the native status.
                if (status is (1209 or 160) && source == target && roleResistanceGrants.TryGetValue(source, out var resistance) &&
                    resistance.Grant.SourceKey == key && ReferenceEquals(resistance.Status, prior.Status)) return;
                if(prior.Stacks==stacks&&Math.Abs(prior.Expires-expires)<.2)return;
            }
            var existing=Get(target).Actor.FindStatus(status,Get(source).Actor.GameObjectId);
            if(existing!=null&&prior==null)return;
            var caster = Get(source).Actor.GameObjectId;
            float duration = untimed ? 0 : (float)Math.Min(remaining, 86400);
            var added = fuka ? Get(target).Actor.GrantFrom(status, duration, stacks, caster) :
                Get(target).Actor.AddStatus(status, duration, stacks, true, caster, broadcastAddEvent: false);
            if(added!=null)modelStatuses[identity]=new(source,target,key,status,added,expires,stacks);
        }
        foreach(var resource in state.GetProperty("resources").EnumerateArray())
        {
            var key=resource.GetProperty("key").GetString()!;
            var summonerFavor = job == "SMN" && data.ProjectSummonerFavors &&
                resource.TryGetProperty("grant", out var origin) && origin.ValueKind == JsonValueKind.Object &&
                origin.GetProperty("sequence").ValueKind == JsonValueKind.String && (key, CombatJobNativeData.GrantActionId(origin)) is
                    ("IFRITS_FAVOR", 25838) or ("GARUDAS_FAVOR", 25840) or
                    ("TITANS_FAVOR", 25824 or 25833) or ("CRIMSON_STRIKE_READY", 25835);
            var supportsUntimed = summonerFavor || job == "BLM" && key is "THUNDERHEAD" or "FIRESTARTER" &&
                data.Status(job, key) != null ||
                job == "PCT" && key is "SUBTRACTIVE_PALETTE" or "MONOCHROME_TONES" && data.Status(job, "AETHERHUES_II") != null ||
                job == "RPR" && key == "SOULSOW" && data.Status(job, key) != null;
            var untimed = supportsUntimed && resource.GetProperty("remaining").ValueKind == JsonValueKind.Null;
            if(!untimed&&resource.GetProperty("remaining").ValueKind!=JsonValueKind.Number||!resource.GetProperty("enabled").GetBoolean())continue;
            var targets=friendlyEffects.TryGetValue(key,out var roster)?roster:new[]{source};
            foreach (var target in targets)
            {
                var value = resource.GetProperty("value").GetDecimal();
                var remaining = untimed ? 0 : resource.GetProperty("remaining").GetDouble();
                if (job == "NIN" && key == "MUDRA" && data.Status(job, key) == 496)
                {
                    var tracker = state.GetProperty("resources").EnumerateArray().FirstOrDefault(r => r.GetProperty("key").GetString() == "MUDRA_TRACKER");
                    if (tracker.ValueKind == JsonValueKind.Object)
                        Keep(key, target, MudraStatusParameter(tracker.GetProperty("value").GetInt32()), remaining);
                }
                else if (job == "PLD" && key == "INTERVENTION" && target != source)
                {
                    Keep(key, target, value, remaining, selectedStatus: 1174);
                    Keep("INTERVENTION_RESOLVE", target, value, remaining - 4, selectedStatus: 2675);
                }
                else if (job == "PCT" && key == "AETHERHUES" && data.Status(job,"AETHERHUES_II") != null)
                {
                    if (value is 1 or 2) Keep(value == 1 ? key : "AETHERHUES_II", target, 1, remaining);
                }
                else if (job == "SAM" && key == "TSUBAME_GAESHI_READY" && resource.TryGetProperty("grant", out var grant))
                    Keep(CombatJobNativeData.GrantedStatusKey(job, key, grant), target, value, remaining);
                else Keep(key, target, value, remaining, untimed);
            }
        }
        foreach(var resource in state.GetProperty("debuffs").EnumerateArray())
            if(enemies.TryGetValue(resource.GetProperty("target").GetInt32(),out var target))
                Keep(resource.GetProperty("key").GetString()!,target,resource.GetProperty("value").GetDecimal(),resource.GetProperty("remaining").GetDouble());
        foreach(var (identity,status) in modelStatuses.Where(pair=>pair.Key.Source==source&&!wanted.Contains(pair.Key)).ToArray())
        {
            if(status.Status.IsActive)status.Status.Despawn();modelStatuses.Remove(identity);removedModelStatuses.Remove(identity);
        }
        removedModelStatuses.RemoveWhere(identity=>identity.Source==source&&!wanted.Contains(identity));
    }
    public void ClearJobState(CombatActorToken source)
    {
        feintGrants.Remove(source);
        ClearArmsLengthGrant(source);
        ClearRoleResistance(source);
        ClearPartyEffects(source);
        foreach(var (identity,status) in modelStatuses.Where(pair=>pair.Key.Source==source).ToArray())
        {if(status.Status.IsActive)status.Status.Despawn();modelStatuses.Remove(identity);}
        removedModelStatuses.RemoveWhere(identity=>identity.Source==source);
    }
}
