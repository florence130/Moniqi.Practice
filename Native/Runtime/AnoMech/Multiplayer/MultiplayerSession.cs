using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

// Lobby roster, mirrored on every client from the host's LobbyStateMessage; the host's copy
// is the authoritative one.
public sealed class MultiplayerSession
{
    public Guid HostId { get; set; }
    public Dictionary<PartyRole, Guid> ClaimedBy { get; private set; } = new();
    public Dictionary<Guid, string> Names { get; private set; } = new();
    public Dictionary<Guid, PeerBuildInfo> Builds { get; private set; } = new();
    // Each player's real job; their puppet carries it instead of the seat preset's.
    public Dictionary<Guid, byte> Jobs { get; private set; } = new();
    // The players whose own debug bot plays their seat.
    public HashSet<Guid> DebugBots { get; private set; } = new();
    // A room override belongs to the session, never to a joining player's saved configuration.
    internal AiBonusSettings? AiBonuses { get; set; }
    public bool Started { get; set; }

    // Indices into Game.Catalog.Scenarios and that scenario's AiStrats/WaymarkPresets; -1 = the host
    // hasn't picked a scenario yet.
    public int ScenarioIndex { get; set; } = -1;
    public Guid PullId { get; set; }
    public string? RoomPhase { get; set; }
    public int SelectedAi { get; set; }
    public int SelectedWaymark { get; set; }

    // Display lines from ScenarioSettingsSummary.
    public List<string> ScenarioSettings { get; set; } = new();
    private const int MaxScenarioSettingLines = 64;

    // The same overrides as JSON, for a peer to apply (see ScenarioSettingsSync). Length-capped
    // rather than Cleaned: stripping characters would only produce unparsable JSON.
    public string? ScenarioSettingsJson { get; set; }
    private const int MaxScenarioSettingsJson = 4096;

    // Sanitised once here. Indices stay as sent and are validated where used
    // (TryResolveScenario): clamping would silently run the wrong scenario.
    public void ApplyLobbyState(LobbyStateMessage msg)
    {
        HostId = msg.HostId;
        ClaimedBy = new Dictionary<PartyRole, Guid>(msg.ClaimedBy.Where(kv => Enum.IsDefined(kv.Key)));
        Builds = (msg.Builds ?? new()).Take(NetGuard.MaxSessionPeers).ToDictionary(kv => kv.Key,
            kv => RoomAlias.ReadBuild(kv.Value?.Version, kv.Value?.Checksum));
        // Hostless snapshots are local only. Dispatch rejects them on the wire.
        var localPreview = msg.LocalPreview && HostId == Guid.Empty && msg.Builds is { Count: 0 };
        var trustedHost = HostId != Guid.Empty && RoomAlias.Verified(Builds.GetValueOrDefault(HostId));
        Names = msg.Names.Take(NetGuard.MaxSessionPeers).ToDictionary(kv => kv.Key, kv => localPreview
            ? RoomAlias.FromPeer(kv.Value)
            : RoomAlias.FromPeer(kv.Value, trustedHost ? Builds.GetValueOrDefault(kv.Key) : null));
        Jobs = (msg.Jobs ?? new()).Take(NetGuard.MaxSessionPeers).ToDictionary(kv => kv.Key, kv => NetGuard.ClassJob(kv.Value));
        DebugBots = NetGuard.Cap(msg.DebugBots, NetGuard.MaxSessionPeers).ToHashSet();
        AiBonuses = msg.AiDamageBonusPercent is int damage && msg.AiHealingBonusPercent is int healing &&
            AiBonusSettings.InRange(damage) && AiBonusSettings.InRange(healing)
            ? new AiBonusSettings { damagePercent = damage, healingPercent = healing } : null;
        PullId = msg.PullId;
        Started = msg.Started;
        RoomPhase = msg.Started && msg.RoomPhase != null ? NetGuard.Clean(msg.RoomPhase) : null;
        ScenarioIndex = msg.ScenarioIndex;
        SelectedAi = msg.SelectedAi;
        SelectedWaymark = msg.SelectedWaymark;
        ScenarioSettings = NetGuard.Cap(msg.ScenarioSettings, MaxScenarioSettingLines).Select(NetGuard.Clean).ToList();
        ScenarioSettingsJson = msg.ScenarioSettingsJson is { Length: > 0 and <= MaxScenarioSettingsJson } json ? json : null;
    }

    public LobbyStateMessage ToMessage() => new(
        HostId, new Dictionary<PartyRole, Guid>(ClaimedBy),
        Names.ToDictionary(kv => kv.Key, kv => RoomAlias.FromPeer(kv.Value, Builds.GetValueOrDefault(kv.Key))),
        new Dictionary<Guid, PeerBuildInfo>(Builds), new Dictionary<Guid, byte>(Jobs), Started, ScenarioIndex, SelectedAi, SelectedWaymark,
        new List<string>(ScenarioSettings), ScenarioSettingsJson, DebugBots: DebugBots.ToList(), RoomPhase: RoomPhase, PullId: PullId)
        {
            LocalPreview = HostId == Guid.Empty,
            AiDamageBonusPercent = AiBonuses?.damagePercent,
            AiHealingBonusPercent = AiBonuses?.healingPercent,
        };

    public PartyRole? RoleOf(Guid peerId) =>
        ClaimedBy.Where(kv => kv.Value == peerId).Select(kv => (PartyRole?)kv.Key).FirstOrDefault();

    // 0 = unknown, leaving the seat preset's job.
    public byte JobOf(Guid peerId) => Jobs.GetValueOrDefault(peerId);

    public string NameOf(Guid peerId) => Names.GetValueOrDefault(peerId, "Player") is { Length: > 0 } name ? name : "Player";
}
