using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Fru.Encounter;

// Eight different jobs from the encounter 1079 reference party, in mechanic seat order.
public sealed class FruRecordedParty : IPartyProvider
{
    private static readonly byte[] Jobs = [32, 19, 24, 28, 30, 39, 38, 35];
    internal static bool Matches(PartyRole seat, byte? job) => Jobs[(int)seat] == job;
    public static FruRecordedParty Create() => new();

    private static PartyMemberPreset RecordedMember(byte job)
    {
        if (!FruPartyProfile.Instance.TryStats(job, out var member)) throw new InvalidOperationException($"Missing Eden job {job}.");
        return AllJobPartyPresets.All.Single(preset => preset.Member.ClassJob == job).Member with { EncounterMaximumHealth = member.Hp };
    }

    public IReadOnlyList<PartySlot?> Roster(uint playerJob)
    {
        var selected = Array.FindIndex(Jobs, job => job == playerJob);
        var home = selected >= 0 ? (PartyRole)selected : PartyPresets.SkipRoleForJob(playerJob);
        return Jobs.Select((job, index) => index == (int)home ? (PartySlot?)new PlayerSlot(home) :
            new BotSlot(RecordedMember(job))).ToArray();
    }
}
