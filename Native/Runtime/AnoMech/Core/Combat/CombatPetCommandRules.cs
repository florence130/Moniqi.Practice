#nullable enable
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatPetCommandStatus(string Resource,ushort StatusId,double MaximumDuration,ushort[] ConflictingStatuses,int MagicReductionPercent,string? HealingMagicModifier=null,string Placement="recipient");
public sealed record CombatPetCommandRule(string Job,uint JobId,string InputKey,uint InputActionId,string EffectKey,uint EffectActionId,int MinimumLevel,string PetResource,uint PetRow,bool PartyArea,string InitialPolicy,string BarrierProfile,string ContractProfile="cn-2026.10.06-source-pet-commands-v1",string EffectKind="barrier",string InputTarget="self",CombatPetCommandStatus[]? Statuses=null,float ContinuousRange=0,string? ChannelResource=null,uint CancelActionId=0);
public sealed record CombatPetCommandDocument(string Profile,string GameVersion,string SourceCommit,string Evidence,CombatPetCommandRule[] Rules);
public sealed class CombatPetCommandRules
{
    public const string Profile="cn-2026.10.06-source-pet-commands-v1";
    private static readonly Lazy<CombatPetCommandRules> embedded=new(ReadEmbedded);
    public static CombatPetCommandRules Embedded=>embedded.Value;
    public IReadOnlyList<CombatPetCommandRule> Rules{get;private set;}
    public CombatPetCommandRules(string json)
    {
        var d=JsonSerializer.Deserialize<CombatPetCommandDocument>(json)??throw new ArgumentException("Missing pet command rules.");
        if(d.Profile!=Profile||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Evidence)||d.Rules is not{Length:>0})throw new ArgumentException("Unreviewed source pet command profile.");
        foreach(var r in d.Rules)if(CombatJobCatalog.Find(r.JobId)?.Key!=r.Job||r.JobId==36||r.InputActionId==0||r.EffectActionId==0||r.PetRow==0||string.IsNullOrWhiteSpace(r.InputKey)||string.IsNullOrWhiteSpace(r.EffectKey)||string.IsNullOrWhiteSpace(r.PetResource)||r.InitialPolicy!="ack-only"||!r.PartyArea||r.MinimumLevel is<1 or>100||r.BarrierProfile!=CombatHealerBarrierRules.PetProfile)throw new ArgumentException("Invalid pet command contract.");
        if(d.Rules.Select(r=>(r.Job,r.InputKey)).Distinct().Count()!=d.Rules.Length)throw new ArgumentException("Duplicate pet command contract.");Rules=d.Rules;
    }
    public CombatPetCommandRule? Find(string job,string key,int level)=>Rules.FirstOrDefault(r=>r.Job==job&&r.InputKey==key&&level>=r.MinimumLevel);
    public CombatPetCommandRule? FindAction(string job,uint actionId,int level)=>Rules.FirstOrDefault(r=>r.Job==job&&r.InputActionId==actionId&&level>=r.MinimumLevel);
    public bool OwnsResource(string job,string key)=>Rules.Any(r=>r.Job==job&&r.Statuses?.Any(s=>s.Resource==key)==true);
    private static CombatPetCommandRules ReadEmbedded()
    {
        using var stream=typeof(CombatPetCommandRules).Assembly.GetManifestResourceStream("Moniqi.Combat.PetCommands.json")??throw new InvalidDataException("Pet command profile missing.");using var reader=new StreamReader(stream);var result=new CombatPetCommandRules(reader.ReadToEnd());
        using var extra=typeof(CombatPetCommandRules).Assembly.GetManifestResourceStream("Moniqi.Combat.PetCommandEffects.json")??throw new InvalidDataException("Pet effect profile missing.");
        var d=JsonSerializer.Deserialize<CombatPetCommandDocument>(extra)??throw new InvalidDataException("Pet effect profile missing.");
        if(d.Profile!="cn-2026.10.06-source-pet-command-effects-v1"||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Evidence)||d.Rules is not{Length:>0}||d.Rules.Any(r=>r.ContractProfile!=d.Profile||r.Job!="SCH"||r.JobId!=28||r.InputActionId==0||r.EffectActionId==0||r.PetRow is not(6 or 15)||r.InitialPolicy!="ack-only"||r.EffectKind is not("hot" or "heal" or "buff" or "channel")||r.InputTarget is not("self" or "selected")||r.Statuses==null||r.Statuses.Any(s=>s.StatusId==0||s.MaximumDuration<0||s.MaximumDuration>30||s.ConflictingStatuses==null||s.MagicReductionPercent is<0 or>100)))throw new InvalidDataException("Unreviewed pet effect profile.");
        if(d.Rules.Select(r=>(r.Job,r.InputKey,r.PetResource)).Distinct().Count()!=d.Rules.Length)throw new InvalidDataException("Duplicate pet effect variant.");
        result.Rules=result.Rules.Concat(d.Rules).ToArray();return result;
    }
}
