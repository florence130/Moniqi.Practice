#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;
using RuntimeGame = AnoMech.Core.Game.Game;

namespace AnoMech.Control;

public sealed partial class NpcControlService
{
    private static readonly ConditionalWeakTable<RuntimeGame, NpcControlService> Services = new();
    private static readonly string[] PresetIds = AllJobPartyPresets.All.Select(p => p.Id).ToArray();
    private static readonly PartyMemberPreset[] Presets = AllJobPartyPresets.All.Select(p => p.Member).ToArray();
    private readonly Dictionary<PartyRole, int> selected = new();
    private readonly RuntimeGame game;
    private readonly Func<bool> onFramework;
    private int requestedRole = -1;
    private uint requestedAsJob;
    private bool IsDragonsong90 => game.Zone == Scenarios.Dragonsong.DragonsongZone.Instance &&
        PracticeJobOverride.Current is { Active: true, EffectiveLevel: 90 };
    internal bool FixedDpsPractice => (IsDragonsong90 || UsesFixedParty) && LocalPartyProvider.IsPracticeDps(Natives.BattleCharas.LocalPlayer.ClassJob);
    public int PlayerRoleOverride => UsesFixedParty
        ? FixedParty.SeatFor(Natives.BattleCharas.LocalPlayer.ClassJob, requestedRole, requestedAsJob)
        : requestedRole is >= 0 and < (int)PartyRole.MeleeDpsA && FixedDpsPractice ? -1 : requestedRole;
    private PartyRole? SelectedSeat => PlayerRoleOverride < 0 ? null : (PartyRole)PlayerRoleOverride;
    public IPartyProvider CreateLocalParty(bool selectedDsr90 = false) => ConfigureRun(LocalPartySource(selectedDsr90), eden: false, previewDsr: selectedDsr90);

    private IPartyProvider LocalPartySource(bool selectedDsr90) => UsesFixedParty
        ? new FixedParty(requestedRole, requestedAsJob)
        : Wrap(LocalRoster(selectedDsr90));

    private LocalPartyProvider LocalRoster(bool selectedDsr90 = false) => new()
        { RoleOverride = SelectedSeat,
            FixedDpsParty = game.Zone == Scenarios.Dragonsong.DragonsongZone.Instance &&
                (selectedDsr90 || IsDragonsong90) };

    public void ConfigurePlayerRole(int role)
    {
        if (!onFramework()) throw new InvalidOperationException("Player seat must be configured on the Framework thread.");
        if (game.Zone == null || game.Mode != Core.Game.SessionMode.Local || !game.World.Map.IsInInstance
            || !Natives.Zone.IsActive || !Natives.BattleCharas.LocalPlayer.Exists || game.ActiveScenario != null)
            throw new InvalidOperationException("Player seat can only be saved in a ready owned local duty, before starting a run.");
        if (role is < -1 or > 7) throw new ArgumentOutOfRangeException(nameof(role));
        if (role >= 0 && !((PartyRole)role).IsDps() && FixedDpsPractice)
            throw new InvalidOperationException("DPS practice seats are D1 through D4.");
        requestedRole = role;
        requestedAsJob = UsesFixedParty ? Natives.BattleCharas.LocalPlayer.ClassJob : 0u;
    }

    private NpcControlService(RuntimeGame game) : this(game, () => Plugin.Framework.IsInFrameworkUpdateThread) { }
    internal NpcControlService(RuntimeGame game, Func<bool> onFramework) { this.game = game; this.onFramework = onFramework; }
    public static NpcControlService For(RuntimeGame game) => Services.GetValue(game, g => new(g));

    internal byte EdenRangedPartner => selected.TryGetValue(PartyRole.PhysRangedDps, out var index) ? Presets[index].ClassJob : (byte)38;

    public NpcPresetInfo[] Describe()
    {
        var fixedParty = FixedDpsPractice || UsesFixedParty ? CreateLocalParty().Roster(Natives.BattleCharas.LocalPlayer.ClassJob) : null;
        return Presets.Select((preset, index) => new NpcPresetInfo
        {
            id = PresetIds[index], name = preset.Name, classJob = preset.ClassJob, roleFamily = AllJobPartyPresets.All[index].Family,
            appearance = AllJobPartyPresets.All[index].Appearance,
            selectedRoles = Enum.GetValues<PartyRole>().Where(role => fixedParty != null
                ? fixedParty[(int)role] is BotSlot bot && bot.Preset == preset
                : game.Zone == Scenarios.Fru.FruZone.Instance && role == PartyRole.PhysRangedDps
                    ? preset.ClassJob == EdenRangedPartner && PartyPresets.SkipRoleForJob(Natives.BattleCharas.LocalPlayer.ClassJob) != role
                    : selected.GetValueOrDefault(role, (int)role) == index).Select(role => (int)role).ToArray(),
        }).ToArray();
    }

    public IPartyProvider Wrap(IPartyProvider provider) => new ConfiguredParty(this, provider);

    internal IReadOnlyList<PartySlot?> Apply(IReadOnlyList<PartySlot?> roster)
    {
        if (roster.Count != 8) throw new InvalidOperationException("A party roster must contain eight seats.");
        if (roster.Any(slot => slot is PlayerSlot { JobSeat: not null })) return roster;
        return roster.Select((slot, index) => slot is BotSlot && selected.TryGetValue((PartyRole)index, out var preset)
            ? new BotSlot(Presets[preset]) : slot).ToArray();
    }

    public NpcPresetChange Configure(int role, string presetId, int classJob = 0)
    {
        if (!onFramework()) throw new InvalidOperationException("NPC presets must be configured on the Framework thread.");
        if (game.Zone == null || game.Mode != Core.Game.SessionMode.Local || !game.World.Map.IsInInstance
            || !Natives.Zone.IsActive || !Natives.BattleCharas.LocalPlayer.Exists)
            throw new InvalidOperationException("An owned local duty is required.");
        if (FixedDpsPractice) throw new InvalidOperationException("DPS practice uses fixed party members.");
        if (game.ActiveScenario != null) throw new InvalidOperationException("Change the opening roster only before a run starts; an active run retains its NPC identities.");
        if (role is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(role));
        var seat = (PartyRole)role;
        var index = Array.IndexOf(PresetIds, presetId);
        if (string.IsNullOrEmpty(presetId) && classJob != 0) index = Array.FindIndex(Presets, p => p.ClassJob == classJob);
        if (index < 0 || (classJob != 0 && classJob != Presets[index].ClassJob))
            throw new InvalidOperationException("Select a supported standard job and appearance preset.");
        if (Family(seat) != AllJobPartyPresets.All[index].Family) throw new InvalidOperationException("The preset must retain this seat's tank, healer, melee, ranged, or caster role family.");
        var members = game.World.Party.AllMembers().ToArray();
        var playerSeat = game.World.Party.Player?.Role;
        var nextPlayerSeat = PlayerRoleOverride < 0 ? PartyPresets.SkipRoleForJob(Natives.BattleCharas.LocalPlayer.ClassJob) : (PartyRole)PlayerRoleOverride;
        if (seat == playerSeat || seat == nextPlayerSeat) throw new InvalidOperationException("The current or next local player's seat cannot be replaced by a bot preset.");
        if (UsesFixedParty) return ConfigureFixedPreset(role, Presets[index].ClassJob);
        if (members.Length == 0)
        {
            selected[seat] = index;
            return new("Opening roster preset saved; its native NPC will be created when the run starts.");
        }
        if (members.Length != 8) throw new InvalidOperationException("Wait for the complete prepared party before changing a spawned preset.");
        var roster = new PartySlot?[8];
        foreach (var (memberRole, member) in game.World.Party.FilledSlots())
        {
            if (member is SimPlayer) roster[(int)memberRole] = new PlayerSlot();
            else if (member is SimPartyNpc bot && Presets.SingleOrDefault(p => p.ClassJob == bot.ClassJob && p.Name == bot.DisplayName) is { } current)
                roster[(int)memberRole] = new BotSlot(current);
            else throw new InvalidOperationException("Only the standard owned local bot roster supports preset regeneration.");
        }
        var previous = game.World.Party.Get(seat) as SimPartyNpc ?? throw new InvalidOperationException("This seat is not an owned party bot.");
        if (previous.PacketSpawnPending || previous.Proxy is not { Exists: true }) throw new InvalidOperationException("Wait for the existing NPC to finish spawning.");
        var poses = members.Select(member => (Member: member, member.Position, member.Rotation)).ToArray();
        var ai = previous.AiEnabled;
        roster[role] = new BotSlot(Presets[index]);
        selected[seat] = index;
        game.World.SeatParty(roster);
        foreach (var pose in poses)
        {
            var current = pose.Member is SimPartyNpc partyMember ? game.World.Party.Get(partyMember.Role) : null;
            if (current == null) continue;
            current.SetPosition(pose.Position);
            current.SetRotation(pose.Rotation);
        }
        var replacement = game.World.Party.Get(seat) as SimPartyNpc;
        if (replacement == null) throw new InvalidOperationException("The native NPC regeneration failed; the selected opening preset is retained for the next start.");
        replacement.AiEnabled = ai;
        return new("NPC regenerated from its standard job and appearance preset; native identity and model readiness observed.",
            game, game.Zone, seat, replacement, Presets[index]);
    }

    private static string Family(PartyRole role) => role switch
    {
        PartyRole.MainTank or PartyRole.OffTank => "tank",
        PartyRole.RegenHealer or PartyRole.ShieldHealer => "healer",
        PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => "melee",
        PartyRole.PhysRangedDps => "ranged",
        _ => "caster",
    };

    private sealed class ConfiguredParty(NpcControlService owner, IPartyProvider source) : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob) => owner.Apply(source.Roster(playerJob));
    }
}

public sealed class NpcPresetChange
{
    private readonly RuntimeGame? game;
    private readonly object? zone;
    private readonly PartyRole role;
    private readonly SimPartyNpc? expected;
    private readonly PartyMemberPreset? preset;
    public string Message { get; }
    public bool RequiresNativeReadback => expected != null;
    internal NpcPresetChange(string message, RuntimeGame? game = null, object? zone = null, PartyRole role = default,
        SimPartyNpc? expected = null, PartyMemberPreset? preset = null)
    { Message = message; this.game = game; this.zone = zone; this.role = role; this.expected = expected; this.preset = preset; }
    public bool IsObserved => expected == null || (game!.Zone == zone && game.ActiveScenario == null
        && game.World.Map.IsInInstance && Natives.Zone.IsActive
        && ReferenceEquals(game.World.Party.Get(role), expected) && !expected.PacketSpawnPending && !expected.PacketSpawnFailed
        && expected.Proxy is { Exists: true, HasDrawObject: true, IsModelReady: true } proxy
        && proxy.ClassJob == preset!.ClassJob && proxy.Name == preset.Name);
}
