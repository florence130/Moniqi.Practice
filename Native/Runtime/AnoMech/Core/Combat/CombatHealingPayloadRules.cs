#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatHealingPayloadHot(string Resource,ushort StatusId,int Potency,string SpeedStat,int MinimumLevel,double MaximumDuration,string? Trait=null);
public sealed record CombatHealingPayloadCompanion(string Resource,ushort StatusId,double MaximumDuration,ushort[] ConflictingStatuses);
public sealed record CombatHealingPayloadDependency(string Target,int Percent,string Recipient,string Basis,string Overheal,string ReceiverContext,string Rounding);
public sealed record CombatHealingPayloadRule(string Job,string ActionKey,uint ActionId,int MinimumLevel,string Target,int DirectPotency,
    bool PartyOnly,string[] RequiredResources,CombatHealingPayloadCompanion[] Companions,CombatHealingPayloadHot? Hot=null,CombatHealingPayloadDependency? DependentRecovery=null,bool ExplicitOnly=false);
public sealed class CombatHealingPayloadRules
{
    public const string Profile="cn-2026.10.06-source-healing-payloads-v2";
    public const string LegacyProfile="cn-2026.10.06-source-healing-payloads-v1";
    public IReadOnlyList<CombatHealingPayloadRule> Rules{get;}
    public CombatHealingPayloadRules(JsonElement catalog)
    {
        if(catalog.GetProperty("Profile").GetString() is not(Profile or LegacyProfile)||catalog.GetProperty("GameVersion").GetString()!=CombatPeriodicDefinitions.GameVersion||
            catalog.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")throw new InvalidOperationException("Unreviewed source healing-payload profile.");
        var rows=catalog.GetProperty("Rules").Deserialize<CombatHealingPayloadRule[]>()??[];
        if(rows.Length==0||rows.Select(r=>(r.Job,r.ActionId)).Distinct().Count()!=rows.Length||rows.Any(r=>
            !CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.ActionId is 0 or >ushort.MaxValue||r.MinimumLevel is <1 or >100||
            r.DirectPotency is <0 or >100000||r.DirectPotency==0&&r.Hot==null||r.Target is not("self" or "selected" or "party-area")||r.Target=="party-area"&&(!r.PartyOnly||r.Hot!=null&&!(r.ExplicitOnly&&r.Job=="WAR"&&r.ActionId==7388&&r.MinimumLevel==90&&r.Hot.Resource=="SHAKE_IT_OFF_OVER_TIME"&&r.Hot.StatusId==2108&&r.Hot.Potency==100&&r.Hot.MaximumDuration==15))||
            string.IsNullOrWhiteSpace(r.ActionKey)||r.RequiredResources==null||r.Companions==null||
            r.DependentRecovery is{} d&&(r.Target!="selected"||d.Target!="source"||d.Percent is <=0 or >100||d.Recipient!="other-party"||
                d.Basis!="confirmed-nominal-equals-effective"||d.Overheal!="unsupported"||d.ReceiverContext!="neutral-only"||d.Rounding!="floor-reference-unvalidated")||
            r.Companions.Any(c=>string.IsNullOrWhiteSpace(c.Resource)||c.StatusId==0||c.ConflictingStatuses==null||!double.IsFinite(c.MaximumDuration)||c.MaximumDuration is <=0 or >120)||
            r.Hot is{} h&&(h.StatusId==0||h.Potency is <=0 or >100000||h.SpeedStat is not("sks" or "sps")||h.MinimumLevel is <1 or >100||string.IsNullOrWhiteSpace(h.Resource)||!double.IsFinite(h.MaximumDuration)||h.MaximumDuration is <=0 or >120)))
            throw new InvalidOperationException("Invalid source healing payload identity or scope.");
        Rules=Array.AsReadOnly(rows);
    }
}
