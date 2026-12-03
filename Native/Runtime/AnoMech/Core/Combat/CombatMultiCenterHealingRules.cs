#nullable enable
using System;using System.Collections.Generic;using System.Linq;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatMultiCenterHealingRule(string Job,string ActionKey,uint ActionId,int MinimumLevel,int Potency,float Radius,string SecondaryCenter);
public sealed class CombatMultiCenterHealingRules
{
 public const string Profile="cn-2026.10.06-source-multicenter-healing-reference-v1";
 public IReadOnlyList<CombatMultiCenterHealingRule> Rules{get;}
 public CombatMultiCenterHealingRules(JsonElement catalog){
  if(catalog.GetProperty("Profile").GetString()!=Profile||catalog.GetProperty("GameVersion").GetString()!=CombatPeriodicDefinitions.GameVersion||catalog.GetProperty("SourceCommit").GetString()!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||catalog.GetProperty("Geometry").GetString()!="application-center-to-recipient-hitbox-reference"||catalog.GetProperty("Snapshot").GetString()!="original-source-confirmation"||catalog.GetProperty("Delivery").GetString()!="primary-original-response-secondary-hp-floating-reference")throw new InvalidOperationException("Unreviewed multi-center healing contract");
  var rows=catalog.GetProperty("Rules").Deserialize<CombatMultiCenterHealingRule[]>()??[];
  if(rows.Length==0||rows.Select(r=>(r.Job,r.ActionId)).Distinct().Count()!=rows.Length||rows.Any(r=>!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||string.IsNullOrWhiteSpace(r.ActionKey)||r.ActionId is 0 or>ushort.MaxValue||r.MinimumLevel is<1 or>100||r.Potency is<1 or>100000||!float.IsFinite(r.Radius)||r.Radius is<=0 or>50||r.SecondaryCenter!="confirmed-dance-partner"))throw new InvalidOperationException("Invalid source-owned multi-center healing rule");Rules=Array.AsReadOnly(rows);
 }
}
