#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatHealerBarrierRule(uint Job,uint Action,int MinimumLevel,uint Status,uint CriticalStatus,
    int Ratio,int EnhancedLevel,int EnhancedRatio,double Duration,bool EmergencyTactics,string Resource="");
public sealed record CombatHealerBarrierDocument(string Profile,int Revision,string GameVersion,string Source,CombatHealerBarrierRule[] Rules);
public sealed record CombatHealerBarrierGrant(uint Status,uint Amount,double Duration);
public sealed record CombatHealerBarrierAmount(string Profile,uint Job,uint Action,int Level,uint NominalHealing,bool Critical,
    bool EmergencyTactics,uint TotalHealing,IReadOnlyList<CombatHealerBarrierGrant> Barriers);

public sealed class CombatHealerBarrierRules
{
    internal const string ShakeGalvanize90 = "cn-2026.10.06-shake-galvanize90-v1";
    internal const string ShakeConsolation90 = "cn-2026.10.06-shake-consolation90-v1";
    internal const string DsrShellShake90 = "cn-2026.10.06-dsr-brutal-shell-shake90-v1";
    internal const string DsrShellOrderEvidence = "KhP3V2qRFDYfHZN8-4 target 8 at 686732: Brutal Shell 3509, Shake It Off 0. " +
        "cXFZCvJL3j8KYM4n-33 target 2942 at 55210390: pre-existing Brutal Shell 5114, Shake It Off 0";
    internal const string DsrHolosBenison90 = "cn-2026.10.06-dsr-holos-benison90-v1";
    internal const string DsrHolosOrderEvidence = "xVPK8gR21qap63Ff-6 target 8 at 1436956: Benison 12517, Eukrasian Prognosis 12051, Holosakos 0; Holosakos 7353 at 1438780";
    public const string DsrPetStacking90="cn-2026.10.06-owned-dsr-sch-pet-stacking90-v1";
    internal static bool CanStackDsrPet(string? selected,CombatHealerBarrierAmount amount,CombatShieldActor source,IReadOnlyList<CombatShieldEntry> current)
        => selected == DsrPetStacking90 && amount is { Job: 28, Level: 90 } && (amount.Action switch
        {
            16547 => current.All(entry => entry.Key.SourceInstanceId == source.InstanceId && entry.Key.StatusId is 297 or 1918),
            185 or 186 => !amount.EmergencyTactics && current is [{ Key.StatusId: 1917 } veil] && veil.Key.SourceInstanceId == source.InstanceId,
            _ => false,
        });
    internal const string AdloStacking100 = "owned-eden-100-adlo-stacking-v1";
    internal static bool CanStackHealerBarriers(string? profile, CombatHealerBarrierAmount amount,
        CombatShieldActor source, IReadOnlyList<CombatShieldEntry> current)
    {
        if (profile == CombatHealerShieldPolicy.Profile)
            return amount is { Job: 28 or 40, Level: 80 or 90 or 100, EmergencyTactics: false, Barriers.Count: > 0 } &&
                amount.Barriers.All(g => CombatHealerShieldPolicy.Managed(g.Status));
        if (profile == CombatShieldDefinitions.DivineVeil90)
            return amount is { Job: 28, Level: 90, Action: 185 or 186, EmergencyTactics: false } &&
                amount.Barriers.Any(b => b.Status == 297) &&
                current.Any(e => e.Key.StatusId == 1362 && e.Evidence == CombatShieldDefinitions.DivineVeil90) &&
                current.Select(e => e.Key.StatusId).Distinct().Count() == current.Count &&
                current.All(e => e.Key.SourceInstanceId != source.InstanceId &&
                    (e.Key.StatusId == 1362 || e.Key.StatusId == 1457 && e.Evidence == CombatPercentBarrierRules.CurrentProfile));
        if (profile == ShakeGalvanize90)
            return amount is { Job: 28, Level: 90, Action: 185 or 186, EmergencyTactics: false, Barriers: [{ Status: 297 }] } &&
                current is [{ Key.StatusId: 1457, Evidence: CombatPercentBarrierRules.CurrentProfile } shakeEntry] &&
                shakeEntry.Key.SourceInstanceId != source.InstanceId;
        if (profile == ShakeConsolation90)
            return amount is { Profile: PetProfile, Job: 28, Level: 90, Action: 16547, Barriers: [{ Status: 1917 }] } &&
                current is [{ Key.StatusId: 1457, Evidence: CombatPercentBarrierRules.CurrentProfile } existingShake] &&
                existingShake.Key.SourceInstanceId != source.InstanceId;
        if (profile == DsrShellShake90)
            return amount is { Profile: ComboProfile, Job: 37, Level: 90, Action: 16139, Barriers: [{ Status: 1898 }] } &&
                current is [{ Key.StatusId: 1457, Evidence: CombatPercentBarrierRules.CurrentProfile } shake] &&
                shake.Key.SourceInstanceId != source.InstanceId;
        if (profile == DsrHolosBenison90)
            return amount is { Job: 40, Level: 90, Action: 24310, Barriers: [{ Status: 3365 }] } &&
                current is [{ Key.StatusId: CombatDsrHealerSupportRules.BenisonStatus, Evidence: CombatDsrHealerSupportRules.Profile90 } benison] &&
                benison.Key.SourceInstanceId != source.InstanceId;
        if (profile != AdloStacking100) return CanStackDsrPet(profile, amount, source, current);
        if (amount is { Job: 28, Level: 100, Action: 37013, EmergencyTactics: false } &&
            amount.Barriers is [{ Status: 297 }] && current.Count > 0)
        {
            // The existing layers keep their owner and balance. A same-status refresh
            // still needs its own replacement decision.
            return current.All(e => e.Key.StatusId != 297) && CombatPartyBarrierOrder100.Find(
                current.Select(e => e.Key.StatusId).Append(297u).ToArray()) != null;
        }
        if (amount is { Job: 28, Level: 100, Action: 185, EmergencyTactics: false } &&
            current.Any(e => e.Key.StatusId == 1917) && current.All(e => e.Key.StatusId == 2697 ||
                e.Key.StatusId == 1917 && e.Key.SourceInstanceId == source.InstanceId))
            return CombatPartyBarrierOrder100.HasScholarPartyOrder(current.Select(e => e.Key.StatusId)
                .Concat(amount.Barriers.Select(b => b.Status)).ToArray());
        // The recorded PLD opens with Benison and both Adlo statuses. SCH receives Adlo
        // under Divine Veil before the first Cyclonic Break. Each shield retains its owner.
        return amount is { Job: 28, Level: 100, Action: 185, EmergencyTactics: false } &&
            current.Count > 0 && current.All(e => e.Key.SourceInstanceId != source.InstanceId && e.Key.StatusId is 1218 or 1362 or 3903) &&
            (current.All(e => e.Key.StatusId != 3903) || CombatPartyBarrierOrder100.Find(current.Select(e => e.Key.StatusId)
                .Concat(amount.Barriers.Select(b => (uint)b.Status)).Distinct().ToArray()) != null);
    }
    internal static int ScholarShieldPriority(uint status)=>status switch{1917=>0,1918=>1,297=>2,_=>-1};
    public const string PetProfile="cn-2026.10.06-pet-healer-barriers-v1";
    public const string ComboProfile="cn-2026.10.06-combo-barriers-v1";
    public const string LegacyProfile="cn-2026.10.06-healer-barriers-v1";
    public const string CurrentProfile="cn-2026.10.06-healer-barriers-v2";
    private static readonly Lazy<CombatHealerBarrierRules> current=new(()=>ReadResource("Moniqi.Combat.HealerBarriersV2.json"));
    private static readonly Lazy<CombatHealerBarrierRules> pet=new(()=>ReadResource("Moniqi.Combat.PetHealerBarriers.json"));
    public static CombatHealerBarrierRules LoadPet()=>pet.Value;
    public static CombatHealerBarrierRules ForAction(uint job,uint action)=>pet.Value.rules.ContainsKey((job,action))?pet.Value:LoadEmbedded();
    private readonly Dictionary<(uint Job,uint Action),CombatHealerBarrierRule> rules=new();
    public string Profile {get;}
    public int Count=>rules.Count;
    public CombatHealerBarrierRules(string json)
    {
        var document=JsonSerializer.Deserialize<CombatHealerBarrierDocument>(json)??throw new ArgumentException("Missing barrier rules.");
        var petProfile=document.Profile==PetProfile;
        var combo=document.Profile==ComboProfile;
        var legacy=document.Profile==LegacyProfile;
        if(combo&&document.Rules!=null)document=document with{Rules=Array.FindAll(document.Rules,r=>r.Status!=0)};
        if(!petProfile&&!combo&&!legacy&&document.Profile!=CurrentProfile || document.Revision!=(petProfile||combo||legacy?1:2) || document.GameVersion!=CombatPeriodicDefinitions.GameVersion ||
            string.IsNullOrWhiteSpace(document.Source)||document.Rules==null||document.Rules.Length!=(petProfile||combo?1:legacy?8:9))throw new ArgumentException("Unreviewed barrier rule version.");
        Profile=document.Profile;
        foreach(var rule in document.Rules)
        {
            if((combo?rule.Job!=37||rule.Action!=16139||rule.Status!=1898||rule.Ratio!=100||rule.CriticalStatus!=0:rule.Job is not(28 or 40))||rule.MinimumLevel is <1 or >100||rule.EnhancedLevel<rule.MinimumLevel||rule.EnhancedLevel>100||
                rule.Status==0||rule.Duration!=30||rule.Ratio is <=0 or >400||rule.EnhancedRatio is <=0 or >400||
                rule.EmergencyTactics!=(!petProfile&&rule.Job==28)||!rules.TryAdd((rule.Job,rule.Action),rule))throw new ArgumentException("Invalid or duplicate barrier rule.");
        }
    }
    public bool OwnsResource(string job,string key)=>CombatJobCatalog.Jobs.FirstOrDefault(j=>j.Key==job) is{} identity&&rules.Values.Any(r=>r.Job==identity.JobId&&r.Resource==key);
    public bool ContainsStatus(ushort status)=>status!=0&&rules.Values.Any(r=>r.Status==status||r.CriticalStatus==status);
    internal bool ContainsAction(uint job, uint action) => rules.ContainsKey((job, action));
    public bool RulesForFeedback(uint job,uint action,uint status)=>rules.TryGetValue((job,action),out var rule)&&rule.Status==status&&!string.IsNullOrWhiteSpace(rule.Resource);
    public static CombatHealerBarrierRules LoadEmbedded()=>current.Value;
    public static CombatHealerBarrierRules LoadLegacy()=>ReadResource("Moniqi.Combat.HealerBarriers.json");
    private static CombatHealerBarrierRules ReadResource(string resource)
    {
        using var stream=typeof(CombatHealerBarrierRules).Assembly.GetManifestResourceStream(resource)
            ??throw new InvalidOperationException("Barrier rules payload is missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
    public static CombatHealerBarrierRules LoadCombo()
    {
        using var stream=typeof(CombatHealerBarrierRules).Assembly.GetManifestResourceStream("Moniqi.Combat.ComboBarriers.json")??throw new InvalidOperationException("Combo barrier profile missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
    public CombatHealerBarrierAmount? Calculate(string profile,uint job,uint action,int level,uint nominalHealing,bool critical,bool emergencyTactics)
    {
        if(profile!=Profile||level is not(70 or 80 or 90 or 100)||nominalHealing==0||!rules.TryGetValue((job,action),out var rule)||
            level<rule.MinimumLevel || emergencyTactics&&!rule.EmergencyTactics)return null;
        var ratio=level>=rule.EnhancedLevel?rule.EnhancedRatio:rule.Ratio;
        var amount=(ulong)nominalHealing*(uint)ratio/100;
        var extra=critical&&rule.CriticalStatus!=0?amount:0;
        if(amount>uint.MaxValue||extra>uint.MaxValue||emergencyTactics&&(ulong)nominalHealing+amount+extra>uint.MaxValue)return null;
        if(emergencyTactics)return new(Profile,job,action,level,nominalHealing,critical,true,(uint)((ulong)nominalHealing+amount+extra),ImmutableArray<CombatHealerBarrierGrant>.Empty);
        var grants=ImmutableArray.CreateBuilder<CombatHealerBarrierGrant>();
        if(amount>0)grants.Add(new(rule.Status,(uint)amount,rule.Duration));
        if(extra>0)grants.Add(new(rule.CriticalStatus,(uint)extra,rule.Duration));
        return new(Profile,job,action,level,nominalHealing,critical,false,nominalHealing,grants.ToImmutable());
    }
}
