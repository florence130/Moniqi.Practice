#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport : ICombatJobStateTransport
{
    private sealed record ModelStatus(CombatActorToken Source,CombatActorToken Target,string Key,ushort Id,SimStatus Status,double Expires,ushort Stacks,string? Grant);
    private readonly Dictionary<(CombatActorToken Source,CombatActorToken Target,string Key),ModelStatus> modelStatuses=[];
    private readonly HashSet<(CombatActorToken Source,CombatActorToken Target,string Key)> removedModelStatuses=[];
    // A dispelled DoT loses its remaining ticks. Natural expiry still allows the final scheduled tick.
    internal bool HostileGrantRemoved(CombatActorToken source, CombatActorToken target, string key, string grant) =>
        modelStatuses.TryGetValue((source, target, key), out var current) && current.Grant == grant &&
        current.Status.LastLossReason == Game.StatusLossReason.Removed;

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

    // Most resources are gauges without timers. Avoid allocating their key strings on every tick.
    private static bool SupportsUntimed(string job, JsonElement resource, CombatJobNativeData data)
        => job switch
        {
            "PLD" or "WAR" or "DRK" or "GNB" => data.Status(job, resource.GetProperty("key").GetString()!) is 79 or 91 or 743 or 1833,
            "SMN" => data.ProjectSummonerFavors && resource.TryGetProperty("grant", out var origin) &&
                origin.ValueKind == JsonValueKind.Object && origin.GetProperty("sequence").ValueKind == JsonValueKind.String &&
                (resource.GetProperty("key").GetString(), CombatJobNativeData.GrantActionId(origin)) is
                    ("IFRITS_FAVOR", 25838) or ("GARUDAS_FAVOR", 25840) or
                    ("TITANS_FAVOR", 25824 or 25833) or ("CRIMSON_STRIKE_READY", 25835),
            "BLM" => resource.GetProperty("key").ValueEquals("THUNDERHEAD") && data.Status(job, "THUNDERHEAD") != null ||
                resource.GetProperty("key").ValueEquals("FIRESTARTER") && data.Status(job, "FIRESTARTER") != null,
            "PCT" => (resource.GetProperty("key").ValueEquals("SUBTRACTIVE_PALETTE") || resource.GetProperty("key").ValueEquals("MONOCHROME_TONES")) &&
                data.Status(job, "AETHERHUES_II") != null,
            "RPR" => resource.GetProperty("key").ValueEquals("SOULSOW") && data.Status(job, "SOULSOW") != null,
            _ => false
        };

    public void SynchronizeJobState(CombatActorToken source,string job,JsonElement state,CombatJobNativeData data,
        IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friendlyEffects)
        => SynchronizeVisibleJobState(source, job, state, data, enemies, friendlyEffects, null, null);

    internal void SynchronizeVisibleJobState(CombatActorToken source, string job, JsonElement state, CombatJobNativeData data,
        IReadOnlyDictionary<int,CombatActorToken> enemies, IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friendlyEffects,
        bool[]? hiddenResources, bool[]? hiddenDebuffs, Func<string?, CombatActorToken, bool>? currentLife = null)
    {
        if(!TryRead(source,out var owner,out _)||owner is not {Alive:true})return;
        var wanted=new HashSet<(CombatActorToken Source,CombatActorToken Target,string Key)>();
        var now=world.Events.CombatElapsed;
        void Keep(string key,CombatActorToken target,decimal value,double remaining,bool untimed=false,ushort? selectedStatus=null,string? grant=null,
            ushort? parameter=null)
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
                !TryRead(target, out var actor, out _) || actor == null) return;
            var identity=(source,target,key);wanted.Add(identity);
            // A dead recipient is still accounted for until this exact grant
            // ends. Dropping the entry here would reapply it on resurrection.
            if (!actor.Alive) return;
            // Fuka is present for forty seconds with a zero status parameter. Its resource value
            // is one while active, but that value is not a stack on the character.
            bool fuka = job == "SAM" && key == "FUKA" && status == 1299;
            ushort stacks = parameter ?? (fuka || untimed && status is 79 or 91 or 743 or 1833
                ? (ushort)0 : (ushort)Math.Clamp(value, 1, ushort.MaxValue));
            var expires=untimed?double.MaxValue:now+remaining;
            // A new application can replace a dispelled status. Only an active
            // stance retained by the job model can survive its own death cleanup.
            if (modelStatuses.TryGetValue(identity, out var old) && !old.Status.IsActive &&
                (grant != null && old.Grant != grant ||
                 untimed && target == source && status is 79 or 91 or 743 or 1833 &&
                 old.Status.LastLossReason == Game.StatusLossReason.Died))
            {
                modelStatuses.Remove(identity);
                removedModelStatuses.Remove(identity);
            }
            if(removedModelStatuses.Contains(identity))return;
            if(modelStatuses.TryGetValue(identity,out var prior))
            {
                if(!prior.Status.IsActive||!ReferenceEquals(Get(target).Actor.FindStatus(status,Get(source).Actor.GameObjectId),prior.Status))
                {removedModelStatuses.Add(identity);return;}
                // The confirmed six-second grant owns its expiry. Clock drift must not reapply the native status.
                if (status is (1209 or 160) && source == target && roleResistanceGrants.TryGetValue(source, out var resistance) &&
                    resistance.Grant.SourceKey == key && ReferenceEquals(resistance.Status, prior.Status)) return;
                if(prior.Stacks==stacks&&Math.Abs(prior.Expires-expires)<.2)
                {
                    if (prior.Grant != grant) modelStatuses[identity] = prior with { Grant = grant };
                    return;
                }
            }
            var existing=Get(target).Actor.FindStatus(status,Get(source).Actor.GameObjectId);
            if(existing!=null&&prior==null)return;
            var caster = Get(source).Actor.GameObjectId;
            float duration = untimed ? 0 : (float)Math.Min(remaining, 86400);
            var added = stacks == 0 ? Get(target).Actor.GrantFrom(status, duration, stacks, caster) :
                Get(target).Actor.AddStatus(status, duration, stacks, true, caster, broadcastAddEvent: false);
            if (added != null)
            {
                if (key == "TINCTURE" && source == target && status == CombatMedicineProfile.StatusId &&
                    data.MedicineParameter == stacks) added.IsPracticeMedicine = true;
                modelStatuses[identity]=new(source,target,key,status,added,expires,stacks,grant);
            }
        }
        var resources = state.GetProperty("resources");
        var resourceIndex = -1;
        foreach(var resource in resources.EnumerateArray())
        {
            ++resourceIndex;
            if (hiddenResources?[resourceIndex] == true) continue;
            var timer = resource.GetProperty("remaining");
            var untimed = timer.ValueKind == JsonValueKind.Null && SupportsUntimed(job, resource, data);
            if (!untimed && timer.ValueKind != JsonValueKind.Number || !resource.GetProperty("enabled").GetBoolean()) continue;
            var key = resource.GetProperty("key").GetString()!;
            var application = resource.TryGetProperty("grant", out var granted) && granted.ValueKind == JsonValueKind.Object &&
                granted.TryGetProperty("sequence", out var sequence) && sequence.ValueKind == JsonValueKind.String
                ? sequence.GetString() : null;
            var targets=friendlyEffects.TryGetValue(key,out var roster)?roster:new[]{source};
            foreach (var target in targets)
            {
                if (!untimed && currentLife?.Invoke(application, target) == false) continue;
                var value = resource.GetProperty("value").GetDecimal();
                var remaining = untimed ? 0 : timer.GetDouble();
                if (job == "NIN" && data.Status(job, "MUDRA") == 496 &&
                    (key == "MUDRA" || key == "TEN_CHI_JIN" && data.Status(job, key) == 1186))
                {
                    // 1186 is active before the first sign. Its parameter is the ordered signs,
                    // never the model's boolean grant (1 would already mean Ten).
                    var index = -1;
                    ushort? signs = 0;
                    foreach (var tracker in resources.EnumerateArray())
                    {
                        ++index;
                        if (!tracker.GetProperty("key").ValueEquals("MUDRA_TRACKER")) continue;
                        signs = hiddenResources?[index] == true ? null : MudraStatusParameter(tracker.GetProperty("value").GetInt32());
                        break;
                    }
                    if (signs.HasValue && (key == "TEN_CHI_JIN" || signs > 0))
                        Keep(key, target, value, remaining, grant: application, parameter: signs);
                }
                else if (key == "TINCTURE" && data.MedicineParameter is { } medicine)
                    Keep(key, target, value, remaining, grant: application, parameter: medicine);
                else if (job == "PLD" && key == "INTERVENTION" && target != source)
                {
                    Keep(key, target, value, remaining, selectedStatus: 1174, grant: application);
                    Keep("INTERVENTION_RESOLVE", target, value, remaining - 4, selectedStatus: 2675, grant: application);
                }
                else if (job == "PCT" && key == "AETHERHUES" && data.Status(job,"AETHERHUES_II") != null)
                {
                    if (value is 1 or 2) Keep(value == 1 ? key : "AETHERHUES_II", target, 1, remaining, grant: application);
                }
                else if (job == "SAM" && key == "TSUBAME_GAESHI_READY" && resource.TryGetProperty("grant", out var grant))
                    Keep(CombatJobNativeData.GrantedStatusKey(job, key, grant), target, value, remaining, grant: application);
                else Keep(key, target, value, remaining, untimed, grant: application);
            }
        }
        var debuffIndex = -1;
        foreach(var resource in state.GetProperty("debuffs").EnumerateArray())
        {
            ++debuffIndex;
            if (hiddenDebuffs?[debuffIndex] == true) continue;
            if(enemies.TryGetValue(resource.GetProperty("target").GetInt32(),out var target))
            {
                var sequence = (UsesLevel80Rules || UsesLevel90Rules || UsesLevel100Rules) && resource.TryGetProperty("grant", out var grant) &&
                    grant.ValueKind == JsonValueKind.Object
                    ? grant.GetProperty("sequence").GetString() : null;
                Keep(resource.GetProperty("key").GetString()!, target, resource.GetProperty("value").GetDecimal(),
                    resource.GetProperty("remaining").GetDouble(), grant: sequence);
            }
        }
        foreach(var (identity,status) in modelStatuses.Where(pair=>pair.Key.Source==source&&!wanted.Contains(pair.Key)).ToArray())
        {
            RetireModelStatus(status);
            modelStatuses.Remove(identity);
            removedModelStatuses.Remove(identity);
        }
        removedModelStatuses.RemoveWhere(identity=>identity.Source==source&&!wanted.Contains(identity));
    }

    private void RetireModelStatus(ModelStatus entry)
    {
        if (!entry.Status.IsActive) return;
        entry.Status.Despawn();
        // The equipment guard can run again before the next character tick. Do not leave
        // a native consumable visible after its model grant has been withdrawn.
        if (entry.Status.IsPracticeMedicine && TryRead(entry.Target, out var actor, out _) && actor is { LocalPlayer: true })
            Get(entry.Target).Actor.FlushPendingStatuses();
    }

    public void ClearJobState(CombatActorToken source)
    {
        feintGrants.Remove(source);
        ClearArmsLengthGrant(source);
        ClearRoleResistance(source);
        ClearPartyEffects(source);
        foreach(var (identity,status) in modelStatuses.Where(pair=>pair.Key.Source==source).ToArray())
        {RetireModelStatus(status);modelStatuses.Remove(identity);}
        removedModelStatuses.RemoveWhere(identity=>identity.Source==source);
    }
}
