using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed record CombatRescueHealingRule(ushort StatusId, int Percent, string Modifier);
public sealed class CombatDsrRescueRules
{
    public const string Profile = "cn-2026.10.06-dsr-rescue90-v1";
    private sealed record Document(string Profile, string GameVersion, uint AllyBaseId, uint MaximumHealth,
        uint ShockwaveTargetNominal, uint PureOfHeartTargetNominal, string Source, CombatRescueHealingRule[] ReceivedHealing);
    private static readonly Lazy<CombatDsrRescueRules> embedded = new(Read);
    public static CombatDsrRescueRules Embedded => embedded.Value;
    private readonly Document document;
    public uint MaximumHealth => document.MaximumHealth;
    public uint ShockwaveTargetNominal => document.ShockwaveTargetNominal;
    public uint PureOfHeartTargetNominal => document.PureOfHeartTargetNominal;
    public CombatRescueHealingRule[] ReceivedHealing => document.ReceivedHealing;
    private CombatDsrRescueRules(string json)
    {
        document = JsonSerializer.Deserialize<Document>(json) ?? throw new InvalidDataException("Missing rescue contract.");
        if (document.Profile != Profile || document.GameVersion != CombatPeriodicDefinitions.GameVersion ||
            document.AllyBaseId != 13117 || document.MaximumHealth != 103800 || document.ShockwaveTargetNominal != 6500 ||
            document.PureOfHeartTargetNominal != 64000 || string.IsNullOrWhiteSpace(document.Source) ||
            document.ReceivedHealing is not { Length: 2 } ||
            !document.ReceivedHealing.Select(r => (r.StatusId, r.Percent)).SequenceEqual(new[] { ((ushort)2977, 80), ((ushort)2978, 0) }))
            throw new InvalidDataException("Unreviewed rescue contract.");
    }
    private static CombatDsrRescueRules Read()
    {
        using var stream = typeof(CombatDsrRescueRules).Assembly.GetManifestResourceStream("Moniqi.Combat.DsrRescue.json")
            ?? throw new InvalidDataException("Missing rescue resource.");
        using var reader = new StreamReader(stream);
        return new(reader.ReadToEnd());
    }
}
