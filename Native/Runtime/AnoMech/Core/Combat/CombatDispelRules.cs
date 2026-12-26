#nullable enable
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatDispelRule(string[] Jobs,string ActionKey,uint ActionId,int MinimumLevel,int MaximumRemovals,string MultipleCandidates);
public sealed record CombatDispelStatus(ushort Id,bool CanDispel,byte StatusCategory);
public sealed class CombatDispelRules
{
    public const string Profile="cn-2026.10.06-source-dispel-v1";
    private sealed record Document(string Profile,string GameVersion,string SourceCommit,string Source,CombatDispelRule[] Rules);
    private sealed record StatusDocument(string Profile,string GameVersion,string Source,CombatDispelStatus[] Statuses);
    private static readonly Lazy<CombatDispelRules> embedded=new(()=>new(Read("Moniqi.Combat.Dispel.json"),Read("Moniqi.Combat.DispelStatuses.json")));
    public static CombatDispelRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatDispelRule> Rules{get;}
    private readonly IReadOnlyDictionary<ushort,CombatDispelStatus> statuses;
    private static string Read(string resource){using var stream=typeof(CombatDispelRules).Assembly.GetManifestResourceStream(resource)??throw new InvalidDataException("Reviewed dispel metadata is missing.");using var reader=new StreamReader(stream);return reader.ReadToEnd();}
    public CombatDispelRules(string rulesJson,string statusesJson)
    {
        var d=JsonSerializer.Deserialize<Document>(rulesJson)??throw new InvalidDataException("Missing dispel profile.");
        var st=JsonSerializer.Deserialize<StatusDocument>(statusesJson)??throw new InvalidDataException("Missing dispel Status metadata.");
        if(d.Profile!=Profile||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Source)||d.Rules is not{Length:>0}||
            d.Rules.Any(r=>r.Jobs.Length==0||r.Jobs.Any(j=>!CombatJobCatalog.Jobs.Any(x=>x.Key==j))||string.IsNullOrWhiteSpace(r.ActionKey)||r.ActionId==0||r.MinimumLevel is <1 or >100||r.MaximumRemovals!=1||r.MultipleCandidates!="lowest-visible-slot-estimate")||
            st.Profile!="cn-2026.10.06-source-dispel-statuses-v1"||st.GameVersion!=d.GameVersion||string.IsNullOrWhiteSpace(st.Source)||st.Statuses is not{Length:>0}||st.Statuses.Select(s=>s.Id).Distinct().Count()!=st.Statuses.Length)
            throw new InvalidDataException("Unreviewed dispel profile or status eligibility.");
        Rules=Array.AsReadOnly(d.Rules);statuses=st.Statuses.ToDictionary(s=>s.Id);
    }
    public CombatDispelRule? Find(string job,uint action,int level)=>Rules.SingleOrDefault(r=>r.Jobs.Contains(job)&&r.ActionId==action&&level>=r.MinimumLevel);
    public bool Known(ushort status)=>statuses.ContainsKey(status);
    public bool Eligible(ushort status)=>statuses.TryGetValue(status,out var row)&&row.CanDispel&&row.StatusCategory==2;
}
