#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatAbsoluteHealingRule(string Job,string ActionKey,uint ActionId,int MinimumLevel,string Mode);
public sealed record CombatAbsoluteHealingDocument(string Profile,string GameVersion,string SourceCommit,string Source,CombatAbsoluteHealingRule[] Rules);
public sealed class CombatAbsoluteHealingRules
{
    public const string Profile="cn-2026.10.06-source-absolute-healing-v1";
    private static readonly Lazy<CombatAbsoluteHealingRules> embedded=new(ReadEmbedded);
    public static CombatAbsoluteHealingRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatAbsoluteHealingRule> Rules{get;}
    public CombatAbsoluteHealingRules(string json)
    {
        var document=JsonSerializer.Deserialize<CombatAbsoluteHealingDocument>(json)??throw new InvalidDataException("Absolute healing rules missing.");
        if(document.Profile!=Profile||document.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            document.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(document.Source)||document.Rules is not{Length:>0}||
            document.Rules.Any(r=>!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||string.IsNullOrWhiteSpace(r.ActionKey)||r.ActionId is 0 or >65535||
                r.MinimumLevel is <1 or >100||r.Mode!="restore-current-maximum")||
            document.Rules.Select(r=>(r.Job,r.ActionId)).Distinct().Count()!=document.Rules.Length||
            document.Rules.Select(r=>(r.Job,r.ActionKey)).Distinct().Count()!=document.Rules.Length)
            throw new InvalidDataException("Unreviewed absolute healing profile.");
        Rules=Array.AsReadOnly(document.Rules);
    }
    public CombatAbsoluteHealingRule? Find(string job,uint action,int level)=>Rules.FirstOrDefault(r=>r.Job==job&&r.ActionId==action&&level>=r.MinimumLevel);
    private static CombatAbsoluteHealingRules ReadEmbedded()
    {
        using var stream=typeof(CombatAbsoluteHealingRules).Assembly.GetManifestResourceStream("Moniqi.Combat.AbsoluteHealing.json")??throw new InvalidDataException("Absolute healing metadata missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
