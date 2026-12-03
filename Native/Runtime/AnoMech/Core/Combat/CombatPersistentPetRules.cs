#nullable enable
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatPersistentPetAction(string Key,uint ActionId,int MinimumLevel);
public sealed record CombatPersistentPetRule(string Job,uint JobId,string InputKey,uint InputActionId,int MinimumLevel,double Cast,double Recast,uint Mana,string Resource,uint PetRow,uint ModelCharaId,uint BNpcBaseId,uint NameId,string[] SuppressedResources,string? SuppressedCooldown,CombatPersistentPetAction[] ReviewedTemporaryActions,string[] InputBlockedResources)
{
    public CombatTimedSummonRule Summon=>new(Job,JobId,Resource,1,PetRow,ModelCharaId,BNpcBaseId,NameId,false,[]);
}
public sealed record CombatPersistentPetDocument(string Profile,string GameVersion,string SourceCommit,string Evidence,string ApplicationPolicy,CombatPersistentPetRule[] Rules);
public sealed class CombatPersistentPetRules
{
    private static readonly Lazy<CombatPersistentPetRules> embedded=new(ReadEmbedded);
    public static CombatPersistentPetRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatPersistentPetRule> Rules{get;}
    public CombatPersistentPetRules(string json)
    {
        var d=JsonSerializer.Deserialize<CombatPersistentPetDocument>(json)??throw new ArgumentException("Persistent pet profile missing.");
        if(d.Profile!="cn-2026.10.06-source-persistent-pets-v1"||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Evidence)||d.ApplicationPolicy!="source-cast-confirm/no-additional-application-delay-reference"||d.Rules is not{Length:>0})throw new ArgumentException("Unreviewed persistent pet profile.");
        if(d.Rules.Any(r=>r.JobId is 0 or 36||r.InputActionId==0||r.PetRow==0||r.ModelCharaId==0||r.BNpcBaseId==0||r.NameId==0||r.MinimumLevel<=0||r.Cast<=0||r.Recast<=0||r.Mana>10000||string.IsNullOrWhiteSpace(r.InputKey)||string.IsNullOrWhiteSpace(r.Resource)||r.InputBlockedResources==null||r.SuppressedResources==null||r.ReviewedTemporaryActions==null||r.ReviewedTemporaryActions.Any(a=>a.ActionId==0||a.MinimumLevel<=0||string.IsNullOrWhiteSpace(a.Key)))||d.Rules.Select(r=>(r.Job,r.Resource)).Distinct().Count()!=d.Rules.Length)throw new ArgumentException("Invalid persistent pet identity.");
        Rules=d.Rules;
    }
    public CombatPersistentPetRule? Find(string job,uint actionId,int level)=>Rules.SingleOrDefault(r=>r.Job==job&&r.InputActionId==actionId&&level>=r.MinimumLevel);
    public CombatPersistentPetAction? FindTemporary(string job,uint actionId,int level)=>Rules.Where(r=>r.Job==job).SelectMany(r=>r.ReviewedTemporaryActions).SingleOrDefault(a=>a.ActionId==actionId&&level>=a.MinimumLevel);
    private static CombatPersistentPetRules ReadEmbedded()
    {
        using var stream=typeof(CombatPersistentPetRules).Assembly.GetManifestResourceStream("Moniqi.Combat.PersistentPets.json")??throw new InvalidDataException("Persistent pet profile missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
