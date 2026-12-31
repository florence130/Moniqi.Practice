#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatLayeredBarrierRule(string Job,uint JobId,string ActionKey,uint ActionId,int MinimumLevel,
    string Resource,string Counter,ushort Status,ushort CounterStatus,int BarrierPotency,bool PartyArea);
public sealed record CombatLayeredBarrierDocument(string Profile,string GameVersion,string SourceCommit,string Source,string ShieldSnapshot,CombatLayeredBarrierRule[] Rules);
public sealed class CombatLayeredBarrierRules
{
    public const string Profile="cn-2026.10.06-source-layered-barriers-v1";
    private static readonly Lazy<CombatLayeredBarrierRules> embedded=new(ReadEmbedded);
    public static CombatLayeredBarrierRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatLayeredBarrierRule> Rules{get;}
    public CombatLayeredBarrierRules(string json)
    {
        var doc=JsonSerializer.Deserialize<CombatLayeredBarrierDocument>(json)??throw new InvalidDataException("Layered barrier rules missing.");
        if(doc.Profile!=Profile||doc.GameVersion!=CombatPeriodicDefinitions.GameVersion||doc.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||
            string.IsNullOrWhiteSpace(doc.Source)||doc.ShieldSnapshot!="initial-source-seeded-critical-reference"||doc.Rules is not{Length:>0}||
            doc.Rules.Any(r=>CombatJobCatalog.Find(r.JobId)?.Key!=r.Job||r.ActionId is 0 or >65535||r.Status==0||r.CounterStatus==0||
                r.Status==r.CounterStatus||r.BarrierPotency is <1 or >100000||r.MinimumLevel is <1 or >100||string.IsNullOrWhiteSpace(r.Resource)||string.IsNullOrWhiteSpace(r.Counter))||
            doc.Rules.Select(r=>(r.JobId,r.ActionId)).Distinct().Count()!=doc.Rules.Length)throw new InvalidDataException("Unreviewed layered barrier contract.");
        Rules=Array.AsReadOnly(doc.Rules);
    }
    public CombatLayeredBarrierRule? Find(string job,uint action,int level)=>Rules.FirstOrDefault(r=>r.Job==job&&r.ActionId==action&&level>=r.MinimumLevel);
    public bool Owns(string job,string resource)=>Rules.Any(r=>r.Job==job&&(r.Resource==resource||r.Counter==resource));
    public bool IsShield(ushort status)=>Rules.Any(r=>r.Status==status);
    private static CombatLayeredBarrierRules ReadEmbedded()
    {
        using var stream=typeof(CombatLayeredBarrierRules).Assembly.GetManifestResourceStream("Moniqi.Combat.LayeredBarriers.json")??throw new InvalidDataException("Layered barrier rules not embedded.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
