#nullable enable
using System;using System.Collections.Generic;using System.IO;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatResurrectionRule(string[] Jobs,string ActionKey,uint ActionId,int MinimumLevel,byte DeadTargetBehaviour);
public sealed record CombatResurrectionProfile(string Profile,string GameVersion,string SourceCommit,string Source,string Acceptance,float OfferSeconds,float RiseSeconds,int HealthPercent,int ManaPercent,ushort WeaknessStatus,ushort BrinkStatus,float WeaknessSeconds,int WeaknessReductionPercent,int BrinkReductionPercent,ushort TranscendentStatus,float TranscendentSeconds,string Escalation,CombatResurrectionRule[] Rules);
public sealed class CombatResurrectionRules
{
 public const string Profile="cn-2026.10.06-party-resurrection-v2";
 private static readonly Lazy<CombatResurrectionRules> embedded=new(()=>{using var stream=typeof(CombatResurrectionRules).Assembly.GetManifestResourceStream("Moniqi.Combat.Resurrection.json")??throw new InvalidDataException("Resurrection reference profile is absent");using var reader=new StreamReader(stream);return new(reader.ReadToEnd());});
 public static CombatResurrectionRules Embedded=>embedded.Value;
 public CombatResurrectionProfile Data{get;}
 public CombatResurrectionRules(string json){Data=JsonSerializer.Deserialize<CombatResurrectionProfile>(json)??throw new InvalidDataException("Resurrection profile is absent");var d=Data;
  if(d.Profile!=Profile||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Source)||d.Acceptance!="player-confirm-npc-auto"||d.OfferSeconds!=60||d.RiseSeconds!=2.5f||d.HealthPercent is<1 or>100||d.ManaPercent is<0 or>100||d.WeaknessStatus==0||d.BrinkStatus==d.WeaknessStatus||d.TranscendentStatus==0||d.WeaknessSeconds<=0||d.TranscendentSeconds<=0||d.WeaknessReductionPercent is<1 or>99||d.BrinkReductionPercent<d.WeaknessReductionPercent||d.BrinkReductionPercent>=100||d.Escalation!="penalty-present-at-death-reference"||d.Rules.Length!=5||d.Rules.Any(r=>r.Jobs.Length==0||r.Jobs.Any(j=>!CombatJobCatalog.Jobs.Any(x=>x.Key==j))||r.ActionId==0||r.MinimumLevel is<1 or>100||r.DeadTargetBehaviour!=1))throw new InvalidDataException("Unreviewed resurrection reference profile");}
 public CombatResurrectionRule? Find(string job,uint action,int level)=>Data.Rules.SingleOrDefault(r=>r.Jobs.Contains(job)&&r.ActionId==action&&level>=r.MinimumLevel);
 internal int PrimaryPercent(ushort penalty) => 100 - (penalty == Data.BrinkStatus ? Data.BrinkReductionPercent :
  penalty == Data.WeaknessStatus ? Data.WeaknessReductionPercent : throw new ArgumentOutOfRangeException(nameof(penalty)));
 public IReadOnlyList<ushort> Statuses=>[Data.WeaknessStatus,Data.BrinkStatus,Data.TranscendentStatus];
}
