using Dalamud.Configuration;
using System;
using AnoMech.Multiplayer;
using AnoMech.Network;
using Moniqi.Control.Protocol;

namespace AnoMech;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;
    public bool EnableEdenDevelopmentPractice { get; set; }
    public string EdenPracticeCheckpoint { get; set; } = "";
    public int EdenPracticeCheckpointSeed { get; set; }

    
    public bool OpenSimMenuOnInn { get; set; } = true;
    public bool OpenSimMenuOnSupportedInstanceSolo { get; set; } = false;
    public bool EnableEventLogging { get; set; } = false;
    public bool SuppressBgm { get; set; } = false;
    public bool ReturnAfterVictory { get; set; }
    public int PracticeCountdownSeconds { get; set; } = Core.Game.PullCountdown.Seconds;
    public bool TopP5Mlm { get; set; }
    public bool EnableMechanicResultMarks { get; set; } = false;
    public bool AutoCollapseWhileRunning { get; set; } = false;
    // Debug: the strat's AI walks the local character too, from load (the "Bot controls player" box).
    public bool BotControlsPlayer { get; set; } = false;
    // Debug: the camera keeps looking at the arena centre during a sim (SpectatorCamera), at this pitch.
    public bool SpectatorCamera { get; set; } = false;
    public float SpectatorPitch { get; set; } = -0.6f;
    // The camera's own distance limit is lifted to this (0 = leave the client's) so a recording sees the
    // whole arena, and the field of view to SpectatorFov (0 = leave it).
    public float SpectatorDistance { get; set; } = 0f;
    public float SpectatorFov { get; set; } = 0f;
    public string LastSelectedScenario { get; set; } = "";

    // The player's own multiplayer server (see AnoMech.Relay.Host/README.md), used instead of
    // DefaultRelay while UseCustomRelay is on. Kept while the default is picked, so switching
    // back doesn't mean typing it again.
    public string RelayServerUrl { get; set; } = "";
    public bool UseCustomRelay { get; set; }

    public string ActiveRelayUrl() => UseCustomRelay ? RelayServerUrl.Trim() : DefaultRelay.Url;

    // The servers the active one is grouped with (RelayGroups), as its /info last listed them, so
    // the others stay reachable while it's down. RelayGroupOrigin: the server that listed them.
    public string RelayGroupJson { get; set; } = "";
    public string RelayGroupOrigin { get; set; } = "";

    // Where to host when the active server is in a group, by address; empty for the closest.
    public string HostRelayUrl { get; set; } = "";

    // Optional shared secret some relays require to connect. Bound to the relay it was entered
    // for (RelayTokenOrigin) and only ever sent there, so pointing the plugin at another relay
    // can't hand it over; never logged.
    public string RelayAccessToken { get; set; } = "";
    public string RelayTokenOrigin { get; set; } = "";

    public int EmbeddedRelayPort { get; set; } = 7890;

    public string TokenForRelay(string url)
    {
        // A password saved before it was tied to a relay belongs to the one saved alongside it.
        if (RelayTokenOrigin.Length == 0 && RelayAccessToken.Length != 0) RelayTokenOrigin = OriginOf(RelayServerUrl);
        var origin = OriginOf(url);
        return origin.Length != 0 && origin == RelayTokenOrigin ? RelayAccessToken : "";
    }

    public static string OriginOf(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        try { return RelayWire.Origin(url); }
        catch (Exception) { return ""; }
    }

    // Stable per-install multiplayer identity. Each relay gets a credential derived from it
    // (RelayWire.RelayCredential); the relay turns that into the public id it stamps on
    // everything we send, so nobody else can act as us. Reused across Host/Join so a peer who
    // drops and rejoins the same session is the same player and keeps their role.
    public string PeerSecret { get; set; } = "";

    public string EnsurePeerSecret()
    {
        if (RelayWire.IsValidSecret(PeerSecret)) return PeerSecret;
        PeerSecret = RelayWire.NewSecret();
        Save();
        return PeerSecret;
    }
    // Resolve the player's own actions client-side, since the sim firewall blocks
    // the server responses that normally grant them. Sprint is always resolved;
    // this gates everything else (shared actions + per-job kits).
    public bool EnableUserActions { get; set; } = true;

    // Seconds before a player cast finishes during which it can no longer be
    // interrupted by move/jump/cancel — the slidecast window the server's
    // ActionEffect ack opens (measured ~0.5s from replay data). Gated by
    // EnableUserActions.
    private float castInterruptThreshold = Core.Combat.CombatCastMovement.MaximumSlideSeconds;
    public float CastInterruptThreshold
    {
        get => castInterruptThreshold;
        set => castInterruptThreshold = float.IsFinite(value) ? System.Math.Clamp(value, 0f, Core.Combat.CombatCastMovement.MaximumSlideSeconds) : Core.Combat.CombatCastMovement.MaximumSlideSeconds;
    }

    // Survivable hits kill a human player whose mitigation is below the hit's threshold; off, they always survive. Gated by EnableUserActions.
    public bool EnableTankMitigation { get; set; } = true;

    public bool AutomaticMarks { get; set; } = true;
    public bool CasterAiMobileCast { get; set; } = true;
    public string SavedRoomAlias { get; set; } = "";
    public string SavedTableAlias { get; set; } = "";
    public bool AiAutoStop { get; set; }
    public bool MuteAiVoices { get; set; }
    private int aiHealingPriority, aiModel;
    public int AiHealingPriority
    {
        get => aiHealingPriority;
        set => aiHealingPriority = value is >= 0 and <= AiBonusSettings.MaxPriority ? value : 0;
    }
    public int AiModel
    {
        get => aiModel;
        set => aiModel = value is >= 0 and <= AiBonusSettings.MaxModel || AiBonusSettings.IsNpc(value) ? value : 0;
    }

    private int aiDamageBonusPercent = AiBonusSettings.DefaultDamage;
    private int aiHealingBonusPercent = AiBonusSettings.DefaultHealing;
    private int aiTankReductionPercent = AiBonusSettings.DefaultTankReduction;
    public int AiTankReductionPercent
    {
        get => aiTankReductionPercent;
        set => aiTankReductionPercent = AiBonusSettings.InRange(value) ? value : AiBonusSettings.DefaultTankReduction;
    }
    public int AiDamageBonusPercent
    {
        get => aiDamageBonusPercent;
        set => aiDamageBonusPercent = AiBonusSettings.InRange(value) ? value : AiBonusSettings.DefaultDamage;
    }
    public int AiHealingBonusPercent
    {
        get => aiHealingBonusPercent;
        set => aiHealingBonusPercent = AiBonusSettings.InRange(value) ? value : AiBonusSettings.DefaultHealing;
    }

    internal AiBonusSettings ReadAiBonuses() => new()
    {
        damagePercent = AiDamageBonusPercent, healingPercent = AiHealingBonusPercent,
        tankReductionPercent = AiTankReductionPercent,
        healingPriority = AiHealingPriority, autoStop = AiAutoStop, model = AiModel, muteVoices = MuteAiVoices
    };

    private void ApplyAiSettings(AiBonusSettings settings)
    {
        AiDamageBonusPercent = settings.damagePercent;
        AiHealingBonusPercent = settings.healingPercent;
        if (settings.tankReductionPercent is int reduction) AiTankReductionPercent = reduction;
        AiHealingPriority = settings.healingPriority;
        AiAutoStop = settings.autoStop;
        AiModel = settings.model;
        MuteAiVoices = settings.muteVoices;
    }

    internal void SaveAiBonuses(AiBonusSettings settings)
    {
        if (settings?.IsValid() != true)
            throw new InvalidOperationException($"AI 增益范围为 0% 到 {AiBonusSettings.Maximum}%，治疗优先级为 0 至 4 档，请检查模型选项。");
        if (settings.model == AiBonusSettings.NpcLookup || AiBonusSettings.IsNpc(settings.model))
        {
            settings = settings.Copy();
            settings.model = Core.Native.Implementations.PracticeNpcLook.Resolve(
                settings.model == AiBonusSettings.NpcLookup ? settings.npc : settings.model.ToString());
        }
        var previous = ReadAiBonuses();
        ApplyAiSettings(settings);
        try { Save(); }
        catch
        {
            ApplyAiSettings(previous);
            throw;
        }
    }

    // Dragonsong boss hits take their FFLogs amounts from HP (Scenarios/Dragonsong/DragonsongNumbers).
    // Off until the bots heal: a raidwide without mitigation and healing kills.
    public bool DragonsongRealDamage { get; set; } = false;

    // Firewall opcode config — updated automatically by OpcodeUpdater on game version change.
    public uint[] ZoneDownOpcodes { get; set; } = [];
    public string ZoneFirewallGameVersion { get; set; } = "";

    // Safe mode (incoming packet firewall):
    //   true  — only ZoneDownOpcodes pass; cuts you off from server traffic
    //           (no party join/leave updates, no ready checks, no duty pops).
    //   false — all incoming packets pass to the engine. You'll see popups
    //           and party updates, but it's easier to break the sim zone.
    // The send-side firewall stays on either way: nothing the client does in
    // the sim zone leaks back to the server.
    public bool SafeMode { get; set; } = true;

    // The below exists just to make saving less cumbersome
    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }
}
