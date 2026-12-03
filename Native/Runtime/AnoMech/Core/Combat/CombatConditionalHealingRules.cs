#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatConditionalCompanion(string Resource,ushort StatusId,double? MaximumNativeDuration=null);
public sealed record CombatConditionalHealingRule(string Job,string ActionKey,uint ActionId,string Resource,ushort StatusId,
    int HealthNumerator,int HealthDenominator,bool HealthInclusive,int? AddedHealingPotency,int MinLevel=1,bool SelfOnly=false,CombatConditionalCompanion[]? Companions=null);
public sealed record CombatConditionalHealingDocument(string Profile,string GameVersion,string SourceCommit,string Source,CombatConditionalHealingRule[] Rules);
public sealed class CombatConditionalHealingRules
{
    private static readonly Lazy<CombatConditionalHealingRules> embedded=new(ReadEmbedded);
    public static CombatConditionalHealingRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatConditionalHealingRule> Rules{get;}
    public CombatConditionalHealingRules(string json)
    {
        var document=JsonSerializer.Deserialize<CombatConditionalHealingDocument>(json)??throw new InvalidDataException("Conditional healing data missing.");
        if(document.Profile!="cn-2026.10.06-source-conditional-healing-v1"||document.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            document.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(document.Source)||document.Rules is not{Length:>0})
            throw new InvalidDataException("Unreviewed conditional healing profile.");
        if(document.Rules.Select(r=>(r.Job,r.ActionId)).Distinct().Count()!=document.Rules.Length||document.Rules.Any(r=>
            !CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||string.IsNullOrWhiteSpace(r.ActionKey)||string.IsNullOrWhiteSpace(r.Resource)||
            r.ActionId==0||r.StatusId==0||r.HealthDenominator<=0||r.HealthNumerator<0||r.HealthNumerator>r.HealthDenominator||
            r.AddedHealingPotency is <=0 or >100000||r.MinLevel is <1 or >100||r.Companions?.Any(c=>string.IsNullOrWhiteSpace(c.Resource)||c.StatusId==0||c.MaximumNativeDuration is <=0 or >120)==true))throw new InvalidDataException("Invalid conditional healing identity.");
        Rules=Array.AsReadOnly(document.Rules);
    }
    public CombatConditionalHealingRule? Find(string job,uint action,int level=100)=>Rules.FirstOrDefault(r=>r.Job==job&&r.ActionId==action&&level>=r.MinLevel);
    public bool Owns(string job,string resource)=>Rules.Any(r=>r.Job==job&&(r.Resource==resource||r.Companions?.Any(c=>c.Resource==resource)==true));
    private static CombatConditionalHealingRules ReadEmbedded()
    {
        using var stream=typeof(CombatConditionalHealingRules).Assembly.GetManifestResourceStream("Moniqi.Combat.ConditionalHealing.json")??throw new InvalidDataException("Conditional healing metadata missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
