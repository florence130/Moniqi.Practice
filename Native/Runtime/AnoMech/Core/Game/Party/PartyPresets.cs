using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.Game.Party;

// Hardcoded preset for the standard 8-job party of female Lalafell stand-ins
// dressed in their respective level-50 artifact (AF1) gear.
//
// Standard is laid out in PartyRole order — index N == (PartyRole)N.
public static class PartyPresets
{
    // Tanks default to skipping Warrior (PLD player swaps to skipping Paladin).
    // Melee defaults to skipping Monk (MNK player skips Dragoon instead).
    // Casters and unknown jobs fall through to skipping Black Mage.
    public static PartyRole SkipRoleForJob(uint job) => (JobId)job switch
    {
        JobId.Paladin => PartyRole.OffTank,
        JobId.Warrior or JobId.DarkKnight or JobId.Gunbreaker => PartyRole.MainTank,
        JobId.WhiteMage or JobId.Astrologian => PartyRole.RegenHealer,
        JobId.Scholar or JobId.Sage => PartyRole.ShieldHealer,
        JobId.Monk => PartyRole.MeleeDpsA,
        JobId.Dragoon or JobId.Ninja or JobId.Samurai or JobId.Reaper or JobId.Viper => PartyRole.MeleeDpsB,
        JobId.Bard or JobId.Machinist or JobId.Dancer => PartyRole.PhysRangedDps,
        _ => PartyRole.CasterDps,
    };

    public static readonly PartyMemberPreset[] Standard =
    [
        new("战士", ClassJob: (byte)JobId.Warrior,
            Head: 2899, Body: 3222, Hands: 3684, Legs: 3460, Feet: 3891, MainHand: 35247), // Fighter's
        new("骑士", ClassJob: (byte)JobId.Paladin,
            Head: 2897, Body: 3220, Hands: 3682, Legs: 3458, Feet: 3889, MainHand: 35245, OffHand: 35264), // Gallant
        new("白魔", ClassJob: (byte)JobId.WhiteMage,
            Head: 2902, Body: 3225, Hands: 3687, Legs: 3463, Feet: 3894, MainHand: 35253), // Healer's
        new("学者", ClassJob: (byte)JobId.Scholar,
            Head: 2905, Body: 3228, Hands: 3689, Legs: 3466, Feet: 3897, MainHand: 35256), // Scholar's
        new("龙骑", ClassJob: (byte)JobId.Dragoon,
            Head: 2900, Body: 3223, Hands: 3685, Legs: 3461, Feet: 3892, MainHand: 35248), // Drachen
        new("武僧", ClassJob: (byte)JobId.Monk,
            Head: 2898, Body: 3221, Hands: 3683, Legs: 3459, Feet: 3890, MainHand: 35246), // Temple
        new("诗人", ClassJob: (byte)JobId.Bard,
            Head: 2901, Body: 3224, Hands: 3686, Legs: 3462, Feet: 3893, MainHand: 35249), // Choral
        new("黑魔", ClassJob: (byte)JobId.BlackMage,
            Head: 2903, Body: 3226, Hands: 3690, Legs: 3464, Feet: 3895, MainHand: 35254), // Wizard's
    ];
}

// A seat a real player holds over the network; both override the role preset's, and ClassJob 0
// leaves the preset's job.
public sealed record NetworkSeat(string Name, byte ClassJob)
{
    internal PartyAppearance? Appearance { get; init; }

    public PartyMemberPreset Dress(PartyMemberPreset preset)
    {
        var job = ClassJob != 0 ? ClassJob : preset.ClassJob;
        var gear = AllJobPartyPresets.All.FirstOrDefault(p => p.Member.ClassJob == job)?.Member ?? preset;
        return gear with
        {
            Name = Name.Length > 0 ? Name : gear.Name,
            ClassJob = job,
            EncounterMaximumHealth = preset.EncounterMaximumHealth,
            Appearance = Appearance is { Valid: true } ? Appearance : null,
        };
    }
}

public sealed record PartyMemberPreset(
    string Name,
    byte ClassJob,
    uint Head,
    uint Body,
    uint Hands,
    uint Legs,
    uint Feet,
    uint MainHand = 0,
    uint OffHand = 0)
{
    internal bool UseTataruAppearance { get; init; }
    internal PartyAppearance? Appearance { get; init; }
    internal int BotModel { get; init; }

    internal const uint DefaultMaximumHealth = 100_000;
    // Set only by a duty-specific roster when it constructs a local NPC.
    internal uint? EncounterMaximumHealth { get; init; }
    // Runtime-only repair of a practice doppel. Never populated by a remote appearance.
    internal RoomSeatRestore? Restore { get; init; }
}

internal readonly record struct RoomSeatRestore(int Slot, uint Health, uint Maximum, uint Mana, bool Dead, bool RequireSlot);
