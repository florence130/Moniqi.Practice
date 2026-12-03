using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Game.Party;
using AnoMech.Core.UserActions;

namespace AnoMech.Scenarios.Uwu;

internal sealed class UwuPracticeParty(PartyRole? requestedSeat = null) : IPartyProvider
{
    public byte? ActionLevelCap => 70;
    private static readonly JobId[] Slots = [JobId.DarkKnight, JobId.Gunbreaker, JobId.WhiteMage,
        JobId.Scholar, JobId.Dragoon, JobId.Monk, JobId.Dancer, JobId.RedMage];
    private static readonly PartyMemberPreset[] Members = ReadParty();

    private static PartyMemberPreset[] ReadParty()
    {
        using var stream = typeof(UwuPracticeParty).Assembly.GetManifestResourceStream("Moniqi.Uwu.Party70.json")
            ?? throw new InvalidOperationException("Missing synchronized Weapon's Refrain party");
        using var document = JsonDocument.Parse(stream);
        var profile = document.RootElement;
        if (profile.GetProperty("territory").GetUInt32() != UwuZone.Instance.TerritoryId ||
            profile.GetProperty("levelSync").GetInt32() != 70 || profile.GetProperty("itemLevelSync").GetInt32() != 375)
            throw new InvalidOperationException("Unexpected Weapon's Refrain duty profile");
        return Slots.Select(job =>
        {
            var member = profile.GetProperty("party").GetProperty(job.ToString());
            var hp = member.GetProperty("maximumHp").GetUInt32();
            if (member.GetProperty("level").GetInt32() != 70 || hp == 0)
                throw new InvalidOperationException($"Invalid synchronized HP for {job}");
            return AllJobPartyPresets.All.Single(p => p.Member.ClassJob == (byte)job).Member with { EncounterMaximumHealth = hp };
        }).ToArray();
    }

    public IReadOnlyList<PartySlot?> Roster(uint playerJob)
    {
        int index = Array.IndexOf(Slots, (JobId)playerJob);
        var home = index >= 0 ? (PartyRole)index : PartyPresets.SkipRoleForJob(playerJob);
        var seat = home.IsDps() && requestedSeat is { } requested && requested.IsDps() ? requested : home;
        var slots = Members.Select(p => (PartySlot?)new BotSlot(p)).ToArray();
        slots[(int)home] = slots[(int)seat];
        slots[(int)seat] = new PlayerSlot(home);
        return slots;
    }
}
