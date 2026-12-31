#nullable enable
using System;
using System.IO;
using System.Text.Json;
namespace AnoMech.Core.Combat;
public sealed record CombatMnkEarthRule(string Profile,string GameVersion,string SourceCommit,string Evidence,uint RiddleAction,ushort RiddleStatus,int RiddleDuration,int ReductionPercent,ushort ResolveStatus,int ResolveDuration,int ResolvePotency,ushort RuminationStatus,int RuminationDuration,uint ReplyAction,float ReplyRadius,int ReplyPotency,int EnhancedReplyPotency,int MinimumLevel,int MaximumNativeLevel);
public static class CombatMnkEarthRules
{
    private static readonly Lazy<CombatMnkEarthRule> embedded=new(Read);
    public static CombatMnkEarthRule Rule=>embedded.Value;
    private static CombatMnkEarthRule Read()
    {
        using var stream=typeof(CombatMnkEarthRules).Assembly.GetManifestResourceStream("Moniqi.Combat.MnkEarth.json")??throw new InvalidDataException("MNK Earth profile missing");
        var rule=JsonSerializer.Deserialize<CombatMnkEarthRule>(stream)??throw new InvalidDataException("MNK Earth profile empty");
        if(rule.Profile!="cn-2026.10.06-mnk-earth-native90-v1"||rule.GameVersion!=CombatPeriodicDefinitions.GameVersion||rule.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||rule.RiddleStatus!=1179||rule.ResolveStatus!=1180||rule.RuminationStatus!=3841||rule.RiddleAction!=7394||rule.ReplyAction!=36944||rule.ReductionPercent!=20||rule.ResolvePotency!=100||rule.ReplyPotency!=300||rule.EnhancedReplyPotency!=500||rule.RiddleDuration!=10||rule.ResolveDuration!=15||rule.RuminationDuration!=30||rule.MinimumLevel!=64||rule.MaximumNativeLevel!=90)throw new InvalidDataException("Unreviewed MNK Earth profile");
        if(rule.ReplyRadius!=5)throw new InvalidDataException("Unreviewed MNK Reply radius");return rule;
    }
}
