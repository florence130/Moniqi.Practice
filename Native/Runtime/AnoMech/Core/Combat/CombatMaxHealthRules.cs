#nullable enable
using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatMaxHealthRule(string Job,string ActionKey,uint ActionId,string Resource,ushort StatusId,int MinimumLevel,int Percent,bool SelfOnly,string? ReceivedHealingModifier,int ReceivedHealingMinimumLevel,int ReceivedHealingPercent);
public sealed class CombatMaxHealthRules
{
 public const string Profile="cn-2026.10.06-source-maxhp-reference-v1";
 private sealed record Document(string Profile,string GameVersion,string SourceCommit,string Source,string StackPolicy,string SameStatusPolicy,string ExpiryHealthPolicy,CombatMaxHealthRule[] Rules);
 private static readonly Lazy<CombatMaxHealthRules> embedded=new(()=>{using var stream=typeof(CombatMaxHealthRules).Assembly.GetManifestResourceStream("Moniqi.Combat.MaxHealth.json")??throw new InvalidDataException("Missing maximum HP profile");using var reader=new StreamReader(stream);return new(reader.ReadToEnd());});
 public static CombatMaxHealthRules Embedded=>embedded.Value;public IReadOnlyList<CombatMaxHealthRule> Rules{get;}
 public CombatMaxHealthRules(string json){var d=JsonSerializer.Deserialize<Document>(json)??throw new InvalidDataException("Missing maximum HP rules");if(d.Profile!=Profile||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||string.IsNullOrWhiteSpace(d.Source)||d.StackPolicy!="distinct-status-product-final-floor-reference"||d.SameStatusPolicy!="latest-confirmed-source-replaces-reference"||d.ExpiryHealthPolicy!="clamp-to-new-maximum"||d.Rules is not{Length:>0}||d.Rules.Any(r=>!CombatJobCatalog.Jobs.Any(j=>j.Key==r.Job)||r.ActionId==0||r.StatusId==0||string.IsNullOrWhiteSpace(r.ActionKey)||string.IsNullOrWhiteSpace(r.Resource)||r.MinimumLevel is<1 or>100||r.Percent is<1 or>100||r.ReceivedHealingPercent is<0 or>100)||d.Rules.Select(r=>r.StatusId).Distinct().Count()!=d.Rules.Length)throw new InvalidDataException("Unreviewed maximum HP rules");Rules=Array.AsReadOnly(d.Rules);}
 public CombatMaxHealthRule? Find(string job,uint action,int level)=>Rules.SingleOrDefault(r=>r.Job==job&&r.ActionId==action&&level>=r.MinimumLevel);
 public bool Owns(string job,string resource)=>Rules.Any(r=>r.Job==job&&r.Resource==resource);
}
