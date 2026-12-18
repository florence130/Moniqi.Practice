#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatShieldTransferRule(uint Job,uint Action,string ActionKey,int MinimumLevel,ushort Status,string Resource,double Duration,float Range,string AmountMode,string Reason);
public sealed record CombatComboHealingRule(uint Job,string JobKey,string ActionKey,uint Action,int HealingMinimumLevel,int HealingPotency,int MinimumLevel,uint Status,string Resource,
    string Trigger="combo",string? HealingTrait=null,bool RequireAllowedApplication=false);
public sealed class CombatComboHealingRules
{
    public const string Profile="cn-2026.10.06-combo-barriers-v1";
    private static readonly Lazy<CombatComboHealingRules> embedded=new(Read);
    public static CombatComboHealingRules Embedded=>embedded.Value;
    public CombatShieldTransferRule[] Transfers{get;}
    public CombatComboHealingRule[] Rules{get;}
    private CombatComboHealingRules(string json)
    {
        using var document=JsonDocument.Parse(json);var root=document.RootElement;
        if(root.GetProperty("Profile").GetString()!=Profile||root.GetProperty("GameVersion").GetString()!=CombatPeriodicDefinitions.GameVersion||
            root.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7")throw new InvalidDataException("Unreviewed combo healing contract.");
        Transfers=JsonSerializer.Deserialize<CombatShieldTransferRule[]>(root.GetProperty("Transfers"))??[];
        Rules=JsonSerializer.Deserialize<CombatComboHealingRule[]>(root.GetProperty("Rules"))??[];
        if(Rules.Length==0||Rules.Select(r=>(r.Job,r.Action)).Distinct().Count()!=Rules.Length||Rules.Any(r=>CombatJobCatalog.Find(r.Job)?.Key!=r.JobKey||
            r.Action==0||r.HealingPotency is <=0 or >100000||r.HealingMinimumLevel is <1 or >100||r.MinimumLevel<r.HealingMinimumLevel||
            string.IsNullOrWhiteSpace(r.ActionKey)||(r.Status==0)!=string.IsNullOrWhiteSpace(r.Resource)||r.Trigger is not("combo" or "source-confirm")||
            r.Trigger=="source-confirm"&&(!r.RequireAllowedApplication||r.Status!=0)))throw new InvalidDataException("Invalid source combo recovery identity.");
        if(Transfers.Length!=2||Transfers.Select(r=>r.Action).Distinct().Count()!=2||Transfers.Any(r=>
            (r.Action,r.ActionKey,r.MinimumLevel) is not ((16161,"HEART_OF_STONE",68) or (25758,"HEART_OF_CORUNDUM",82))||
            r.Job!=37||r.Status!=1898||r.Resource!="BRUTAL_SHELL"||r.Duration!=30||r.Range!=30||string.IsNullOrWhiteSpace(r.Reason)||
            r.AmountMode!="simulated-remaining-hp"))throw new InvalidDataException("Unreviewed shield copy amount contract.");
    }
    public CombatComboHealingRule? Find(string job,uint action,int level)=>Rules.SingleOrDefault(r=>r.JobKey==job&&r.Action==action&&level>=r.HealingMinimumLevel);
    public bool Owns(string job,string key)=>Rules.Any(r=>r.JobKey==job&&r.Resource==key);
    private static CombatComboHealingRules Read()
    {
        using var stream=typeof(CombatComboHealingRules).Assembly.GetManifestResourceStream("Moniqi.Combat.ComboBarriers.json")??throw new InvalidDataException("Combo barrier profile missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
