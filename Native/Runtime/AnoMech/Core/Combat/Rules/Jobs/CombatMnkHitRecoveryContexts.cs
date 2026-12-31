#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatMnkHitRecoveryStatus(ushort StatusId,string Resource,string Effect,string Description);
public sealed record CombatMnkHitRecoveryContextDocument(string Profile,string GameVersion,string SourceCommit,uint Job,
    ushort OriginatingStatus,int MinimumLevel,int MaximumLevel,string Basis,string Evidence,CombatMnkHitRecoveryStatus[] Statuses);

public sealed class CombatMnkHitRecoveryContexts
{
    private readonly HashSet<ushort> statuses=[];
    private static readonly Lazy<CombatMnkHitRecoveryContexts> embedded=new(ReadEmbedded);
    public static CombatMnkHitRecoveryContexts Embedded=>embedded.Value;
    public CombatMnkHitRecoveryContexts(string json)
    {
        var d=JsonSerializer.Deserialize<CombatMnkHitRecoveryContextDocument>(json)??throw new ArgumentException("Missing MNK hit-recovery context.");
        if(d.Profile!="cn-2026.10.06-mnk-hit-recovery-context-v1"||d.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            d.SourceCommit!="a880ff8721bc1f159bbadb1b8276b428f72a6fd7"||d.Job!=20||d.OriginatingStatus!=84||
            d.MinimumLevel!=70||d.MaximumLevel!=90||d.Basis!="confirmed-parent-amount-no-second-modifier"||
            string.IsNullOrWhiteSpace(d.Evidence)||d.Statuses is not{Length:>0})
            throw new ArgumentException("Unreviewed MNK hit-recovery context.");
        foreach(var s in d.Statuses)
            if(s.StatusId==0||!statuses.Add(s.StatusId)||string.IsNullOrWhiteSpace(s.Resource)||string.IsNullOrWhiteSpace(s.Description)||
                s.Effect is not("action-availability" or "outgoing-damage" or "outgoing-resource-gain" or "auto-attack-interval"))
                throw new ArgumentException("Unreviewed MNK hit-recovery status effect.");
    }
    public bool Allows(ushort status)=>statuses.Contains(status);
    private static CombatMnkHitRecoveryContexts ReadEmbedded()
    {
        using var stream=typeof(CombatMnkHitRecoveryContexts).Assembly.GetManifestResourceStream("Moniqi.Combat.MnkHitRecoveryContext.json")
            ??throw new InvalidDataException("MNK hit-recovery context is missing.");
        using var reader=new StreamReader(stream);return new(reader.ReadToEnd());
    }
}
