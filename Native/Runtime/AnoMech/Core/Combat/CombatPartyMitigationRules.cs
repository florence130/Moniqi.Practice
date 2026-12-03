#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatPartyMitigationRule(string Job,uint JobId,uint ActionId,string Resource,ushort StatusId,int UnlockLevel,
    int EnhancedLevel,int ReductionPercent,int EnhancedReductionPercent,string ConflictGroup)
{
    public int ReductionAt(int level)=>level>=EnhancedLevel?EnhancedReductionPercent:ReductionPercent;
}
public sealed record CombatPartyMitigationDocument(string Profile,string GameVersion,string SourceCommit,string Evidence,CombatPartyMitigationRule[] Rules);
public sealed class CombatPartyMitigationRules
{
    public const string CurrentProfile="cn-2026.10.06-party-mitigation-v1";
    private static readonly Lazy<CombatPartyMitigationRules> embedded=new(ReadEmbedded);
    private readonly CombatPartyMitigationDocument document;
    public static CombatPartyMitigationRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatPartyMitigationRule> Rules=>document.Rules;
    public CombatPartyMitigationRules(string json)
    {
        document=JsonSerializer.Deserialize<CombatPartyMitigationDocument>(json)??throw new ArgumentException("Missing party mitigation profile.");
        if(document.Profile!=CurrentProfile||document.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            document.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(document.Evidence)||document.Rules is not{Length:>0}||
            document.Rules.Select(r=>r.StatusId).Distinct().Count()!=document.Rules.Length||document.Rules.Select(r=>r.ActionId).Distinct().Count()!=document.Rules.Length)
            throw new ArgumentException("Unreviewed party mitigation profile.");
        foreach(var r in document.Rules)
            if(string.IsNullOrWhiteSpace(r.Job)||r.JobId==0||r.JobId==36||r.ActionId==0||string.IsNullOrWhiteSpace(r.Resource)||r.StatusId==0||
                r.UnlockLevel is <1 or >100||r.EnhancedLevel<=r.UnlockLevel||r.EnhancedLevel>100||r.ReductionPercent is <=0 or >=100||
                r.EnhancedReductionPercent<r.ReductionPercent||r.EnhancedReductionPercent>=100||string.IsNullOrWhiteSpace(r.ConflictGroup))
                throw new ArgumentException("Invalid party mitigation rule.");
    }
    public CombatPartyMitigationRule? Find(string job,uint action,string resource,int level)=>document.Rules.SingleOrDefault(r=>
        r.Job==job&&r.ActionId==action&&r.Resource==resource&&level>=r.UnlockLevel);
    public CombatPartyMitigationRule? ByStatus(ushort status)=>document.Rules.SingleOrDefault(r=>r.StatusId==status);
    public bool Conflicts(uint left,uint right)=>left!=right&&document.Rules.FirstOrDefault(r=>r.StatusId==left) is{} a&&
        document.Rules.FirstOrDefault(r=>r.StatusId==right) is{} b&&a.ConflictGroup==b.ConflictGroup;
    public IncomingDamageStage Stage(CombatPartyMitigationRule rule,int level)=>new(IncomingDamageStageKind.Mitigation,
        100-rule.ReductionAt(level),100,document.Profile+"; "+document.Evidence+"; "+rule.Resource+" actual provider level");
    private static CombatPartyMitigationRules ReadEmbedded()
    {
        using var stream=typeof(CombatPartyMitigationRules).Assembly.GetManifestResourceStream("Moniqi.Combat.PartyMitigation.json")
            ??throw new InvalidDataException("Party mitigation profile is missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
