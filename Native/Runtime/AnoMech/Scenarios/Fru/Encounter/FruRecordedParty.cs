using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Fru.Encounter;

// Eight different jobs from the encounter 1079 reference party, in mechanic seat order.
public sealed class FruRecordedParty : IPartyProvider
{
    private static readonly byte[] Jobs = [32, 19, 24, 28, 30, 39, 38, 35];
    internal static byte JobFor(PartyRole seat) => Jobs[(int)seat];
    internal static bool Matches(PartyRole seat, byte? job) => JobFor(seat) == job;
    private readonly byte rangedJob;
    private FruRecordedParty(byte rangedJob) => this.rangedJob = rangedJob is 23 or 31 or 38 ? rangedJob :
        throw new ArgumentOutOfRangeException(nameof(rangedJob));
    public static FruRecordedParty Create(byte rangedJob = 38) => new(rangedJob);

    internal static PartyMemberPreset RecordedMember(byte job)
    {
        var profile = FruPartyProfile.Instance;
        var member = profile.TryStats(job, out var recorded) ? recorded : profile.AlternateStats(job) ??
            throw new InvalidOperationException($"Missing Eden job {job}.");
        return AllJobPartyPresets.All.Single(preset => preset.Member.ClassJob == job).Member with { EncounterMaximumHealth = member.Hp };
    }

    public IReadOnlyList<PartySlot?> Roster(uint playerJob)
    {
        var selected = Array.FindIndex(Jobs, job => job == playerJob);
        var home = selected >= 0 ? (PartyRole)selected : PartyPresets.SkipRoleForJob(playerJob);
        return Jobs.Select((job, index) => index == (int)home ? (PartySlot?)new PlayerSlot(home) :
            new BotSlot(RecordedMember(index == (int)PartyRole.PhysRangedDps ? rangedJob : job))).ToArray();
    }
}
