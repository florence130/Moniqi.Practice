#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class NpcControlService
{
    private sealed record Formation(Dictionary<int, byte> Replacements, int Partner);
    private readonly Dictionary<bool, Formation> formations = [];
    private bool Eden => game.Zone == FruZone.Instance;
    internal bool SupportsPartySetup => Eden || game.Zone == Scenarios.Dragonsong.DragonsongZone.Instance;
    internal int ConfiguredDancePartner => SupportsPartySetup && formations.TryGetValue(Eden, out var plan) ? plan.Partner : -1;

    private FruRecordedParty EdenRoster() => FruRecordedParty.Create(EdenRangedPartner, SelectedSeat);
    internal IPartyProvider CreateEncounterParty() => ConfigureRun(EdenRoster(), eden: true);

    private IPartyProvider ConfigureRun(IPartyProvider source, bool eden, bool previewDsr = false)
    {
        if (!SupportsPartySetup || Eden != eden) return source;
        if (formations.TryGetValue(eden, out var plan)) return new ChosenParty(source, plan, eden);
        if (selected.Count != 0 || (!eden && !FixedDpsPractice && !previewDsr)) return source;
        return new ChosenParty(source, null, eden);
    }

    // Store replacements in the original job seats so they follow mechanic-seat swaps.
    private static int JobSeat(int position, IReadOnlyList<PartySlot?> slots)
    {
        for (var i = 0; i < slots.Count; i++)
            if (slots[i] is PlayerSlot { JobSeat: { } home })
                return position == i ? (int)home : position == (int)home ? i : position;
        return position;
    }

    private sealed class ChosenParty(IPartyProvider source, Formation? plan, bool eden) : IPartyProvider
    {
        public int DancePartnerSeat => plan?.Partner ?? source.DancePartnerSeat;
        public byte? ActionLevelCap => source.ActionLevelCap;
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = source.Roster(playerJob);
            var replacements = plan?.Replacements;
            if (replacements == null)
            {
                var seats = slots.Select((slot, i) => slot is BotSlot bot ? new PracticePartySeat
                {
                    job = bot.Preset.ClassJob, choices = Choices(eden, JobSeat(i, slots), bot.Preset.ClassJob)
                } : new PracticePartySeat { job = (int)playerJob, player = true, choices = [(int)playerJob] }).ToArray();
                var recommendation = FormationRecommendation.ForDuty(eden ? "fru" : "dragonsong")!;
                if (!recommendation.TryFill(seats, out var jobs, out _)) return slots;
                replacements = [];
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i] is BotSlot bot && bot.Preset.ClassJob != jobs[i])
                        replacements[JobSeat(i, slots)] = (byte)jobs[i];
            }
            return slots.Select((slot, i) => slot is BotSlot && replacements.TryGetValue(JobSeat(i, slots), out var job)
                ? new BotSlot(eden ? FruRecordedParty.RecordedMember(job) : Presets.Single(p => p.ClassJob == job)) : slot).ToArray();
        }
    }

    private IPartyProvider BaseParty() => Eden ? EdenRoster() : Wrap(LocalRoster(selectedDsr90: true));

    private static int[] Choices(bool eden, int home, byte baseline)
    {
        if (eden) return (PartyRole)home switch
        {
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => [baseline, 22, 34, 41],
            PartyRole.PhysRangedDps => [38, 23, 31],
            PartyRole.CasterDps => [35, 25, 27, 42],
            _ => [baseline]
        };
        var family = AllJobPartyPresets.All.Single(p => p.Member.ClassJob == baseline).Family;
        return AllJobPartyPresets.All.Where(p => p.Family == family &&
            (family != "healer" || PartyPresets.SkipRoleForJob(p.Member.ClassJob) == (PartyRole)home))
            .Select(p => (int)p.Member.ClassJob).ToArray();
    }

    internal PracticePartySeat[] PartySetup()
    {
        var job = Natives.BattleCharas.LocalPlayer.ClassJob;
        var source = BaseParty();
        var baseline = source.Roster(job);
        var roster = ConfigureRun(source, Eden, previewDsr: true).Roster(job);
        return baseline.Select((slot, i) => slot is BotSlot bot && roster[i] is BotSlot selectedBot ? new PracticePartySeat
        {
            job = selectedBot.Preset.ClassJob, choices = Choices(Eden, JobSeat(i, baseline), bot.Preset.ClassJob)
        } : new PracticePartySeat { job = job, player = true, choices = [job] }).ToArray();
    }

    internal void SetPartySetup(ControlCommand command)
    {
        var job = Natives.BattleCharas.LocalPlayer.ClassJob;
        var slots = BaseParty().Roster(job);
        if (!SupportsPartySetup || command.dutyId != (Eden ? "fru" : "dragonsong") || command.playerJob != job ||
            command.partyJobs is not { Length: 8 } jobs || command.role is < 0 or > 7 || slots[command.role] is not PlayerSlot)
            throw new InvalidOperationException("副本或主控位置已改变，请重新选择配队。");
        var replacements = new Dictionary<int, byte>();
        for (int i = 0; i < slots.Count; i++)
        {
            var home = JobSeat(i, slots);
            if (slots[i] is BotSlot bot && Choices(Eden, home, bot.Preset.ClassJob).Contains(jobs[i]))
            {
                if (jobs[i] != bot.Preset.ClassJob) replacements.Add(home, (byte)jobs[i]);
            }
            else if (slots[i] is not PlayerSlot || jobs[i] != job)
                throw new InvalidOperationException("所选职业不适用于这个席位。");
        }
        var partner = command.dancePartnerSeat ?? -1;
        if (partner is < -2 or > 7 || partner >= 0 && slots[partner] is BotSlot && jobs[partner] == 38)
            throw new InvalidOperationException("AI 舞者不能选择自己作为舞伴。");
        formations[Eden] = new(replacements, partner);
    }
}
