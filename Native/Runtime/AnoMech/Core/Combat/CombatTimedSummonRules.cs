#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatSummonHelper(string Key,uint ActionId);
public sealed record CombatTimedSummonRule(string Job,uint JobId,string Resource,int Value,uint PetRow,uint ModelCharaId,uint BNpcBaseId,uint NameId,bool FollowTarget,CombatSummonHelper[] Helpers);
public sealed record CombatTimedSummonDocument(string Profile,string GameVersion,string SourceCommit,string Evidence,CombatTimedSummonRule[] Rules);
public sealed class CombatTimedSummonRules
{
    private static readonly Lazy<CombatTimedSummonRules> embedded=new(ReadEmbedded);
    public static CombatTimedSummonRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatTimedSummonRule> Rules{get;}
    public CombatTimedSummonRules(string json)
    {
        var d=JsonSerializer.Deserialize<CombatTimedSummonDocument>(json)??throw new ArgumentException("Missing timed summons.");
        if(d.Profile!="cn-2026.10.06-source-timed-summons-v1"||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Evidence)||d.Rules is not{Length:>0})throw new ArgumentException("Unreviewed timed summons.");
        foreach(var r in d.Rules)
            if(string.IsNullOrWhiteSpace(r.Job)||r.JobId is 0 or 36||string.IsNullOrWhiteSpace(r.Resource)||r.Value<0||r.PetRow==0||r.ModelCharaId==0||r.BNpcBaseId==0||r.NameId==0||r.Helpers==null||r.Helpers.Any(h=>string.IsNullOrWhiteSpace(h.Key)||h.ActionId==0))
                throw new ArgumentException("Invalid timed summon identity.");
        Rules=d.Rules;
    }
    public CombatTimedSummonRule? Find(string job,string resource,int value)=>Rules.SingleOrDefault(r=>r.Job==job&&r.Resource==resource&&(r.Value==0?value>0:value==r.Value));
    public bool Helper(string job,string key)=>Rules.Any(r=>r.Job==job&&r.Helpers.Any(h=>h.Key==key));
    private static CombatTimedSummonRules ReadEmbedded()
    {
        using var stream=typeof(CombatTimedSummonRules).Assembly.GetManifestResourceStream("Moniqi.Combat.TimedSummons.json")??throw new InvalidDataException("Timed summons profile missing.");
        using var reader=new StreamReader(stream);var existing=new CombatTimedSummonRules(reader.ReadToEnd());
        return new(JsonSerializer.Serialize(new CombatTimedSummonDocument("cn-2026.10.06-source-timed-summons-v1",CombatPeriodicDefinitions.GameVersion,"a880ff8721bc1f159bbadb1b8276b428f72a6fd7","Original timed profiles plus reviewed additive persistent-pets profile",existing.Rules.Concat(CombatPersistentPetRules.Embedded.Rules.Select(r=>r.Summon)).Select(r=>r with{Helpers=r.Helpers.Concat(CombatPetCommandRules.Embedded.Rules.Where(c=>c.Job==r.Job&&c.PetRow==r.PetRow&&c.EffectKind!="barrier").Select(c=>new CombatSummonHelper(c.InputKey,c.EffectActionId))).Distinct().ToArray()}).ToArray())));
    }
}
