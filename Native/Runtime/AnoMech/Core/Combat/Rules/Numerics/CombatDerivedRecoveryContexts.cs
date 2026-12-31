#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public enum CombatDerivedRecoveryChannel { Strict, ConfirmedPhysicalHit, ConfirmedMnkPhysicalHit, ConfirmedMnk100PhysicalHit }
public sealed record CombatDerivedRecoveryStatus(ushort StatusId,string[] SourceBuffs,string[] Effects,string Description);
public sealed record CombatDerivedRecoveryContextDocument(string Profile,string PreviousProfile,string GameVersion,string SourceCommit,
    string Channel,string Basis,string Scaling,string Evidence,CombatDerivedRecoveryStatus[] Statuses);

public sealed class CombatDerivedRecoveryContexts
{
    public const string CurrentProfile="cn-2026.10.06-derived-recovery-context-v1";
    private static readonly Lazy<CombatDerivedRecoveryContexts> embedded=new(ReadEmbedded);
    private readonly HashSet<ushort> statuses=[];
    public static CombatDerivedRecoveryContexts Embedded=>embedded.Value;
    public CombatDerivedRecoveryContexts(string json)
    {
        var d=JsonSerializer.Deserialize<CombatDerivedRecoveryContextDocument>(json)??throw new ArgumentException("Missing derived recovery context.");
        if(d.Profile!=CurrentProfile||d.PreviousProfile!="neutral-only"||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||d.Channel!=nameof(CombatDerivedRecoveryChannel.ConfirmedPhysicalHit)||
            d.Basis!="confirmed-parent-amount"||d.Scaling!="already-accounted-in-parent-no-second-modifier"||string.IsNullOrWhiteSpace(d.Evidence)||d.Statuses is not{Length:>0})
            throw new ArgumentException("Unreviewed derived recovery context profile.");
        foreach(var s in d.Statuses)
            if(s.StatusId==0||!statuses.Add(s.StatusId)||string.IsNullOrWhiteSpace(s.Description)||s.SourceBuffs is not{Length:>0}||
                s.SourceBuffs.Any(string.IsNullOrWhiteSpace)||s.SourceBuffs.Distinct().Count()!=s.SourceBuffs.Length||s.Effects is not{Length:>0}||
                s.Effects.Distinct().Count()!=s.Effects.Length||s.Effects.Any(e=>e is not("outgoing-damage" or "outgoing-critical-rate" or "outgoing-direct-hit-rate")))
                throw new ArgumentException("Unreviewed modifier in derived recovery context.");
    }
    public bool Allows(CombatDerivedRecoveryChannel channel,ushort status)=>channel==CombatDerivedRecoveryChannel.ConfirmedPhysicalHit&&statuses.Contains(status);
    private static CombatDerivedRecoveryContexts ReadEmbedded()
    {
        using var stream=typeof(CombatDerivedRecoveryContexts).Assembly.GetManifestResourceStream("Moniqi.Combat.DerivedRecoveryContext.json")
            ??throw new InvalidDataException("Derived recovery context profile is missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
