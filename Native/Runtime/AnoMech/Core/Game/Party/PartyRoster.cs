using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;

namespace AnoMech.Core.Game.Party;

// Who sits in one party seat. SimParty respawns a seat only when its slot changes between runs, so
// equal slots must compare equal (records).
public abstract record PartySlot;

public sealed record PlayerSlot(PartyRole? JobSeat = null) : PartySlot;

public sealed record BotSlot(PartyMemberPreset Preset, bool PreserveAppearance = false) : PartySlot;

// A seat a real player holds over the network.
public sealed record PuppetSlot(PartyMemberPreset Preset, bool MirrorsBot = false) : PartySlot;

// The party one run plays with, asked when the run starts.
public interface IPartyProvider
{
    byte? ActionLevelCap => null;
    int DancePartnerSeat => -1;

    // Indexed by PartyRole; null leaves the seat empty.
    IReadOnlyList<PartySlot?> Roster(uint playerJob);
}

// Single player: bots in every other seat, or nobody for Solo.
public sealed record LocalPartyProvider : IPartyProvider
{
    public PartyRole? RoleOverride { get; init; }
    public bool Solo { get; init; }
    public bool FixedDpsParty { get; init; }

    internal static bool IsPracticeDps(uint job) => CombatJobCatalog.Find(job)?.Role is "melee" or "ranged" or "caster";

    public IReadOnlyList<PartySlot?> Roster(uint playerJob)
    {
        if (!Solo && FixedDpsParty && IsPracticeDps(playerJob))
        {
            var standard = PartyPresets.Standard;
            var index = Array.FindIndex(standard, preset => preset.ClassJob == playerJob);
            var home = index >= 0 ? (PartyRole)index : PartyPresets.SkipRoleForJob(playerJob);
            var seat = RoleOverride is { } requested && requested.IsDps() ? requested : home;
            var slots = standard.Select(preset => (PartySlot?)new BotSlot(preset)).ToArray();
            slots[(int)home] = slots[(int)seat];
            slots[(int)seat] = new PlayerSlot(home);
            return slots;
        }
        var playerRole = RoleOverride ?? PartyPresets.SkipRoleForJob(playerJob);
        return Enum.GetValues<PartyRole>()
            .Select(role => role == playerRole ? new PlayerSlot()
                : Solo ? null
                : (PartySlot?)new BotSlot(PartyPresets.Standard[(int)role]))
            .ToList();
    }
}
