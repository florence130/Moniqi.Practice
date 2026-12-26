#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class NpcControlService
{
    private sealed record Formation(Dictionary<int, byte> Replacements, int Partner);
    private readonly Dictionary<string, Formation> formations = new(StringComparer.Ordinal);
    private bool Umad => game.Zone == Scenarios.Umad.UmadZone.Instance;
    private bool Eden => game.Zone == FruZone.Instance || Umad;
    private bool Omega => game.Zone == Scenarios.Top.TopZone.Instance && game.Mode == Core.Game.SessionMode.Local;
    private bool Alexander => game.Zone == Scenarios.Tea.TeaZone.Instance && game.Mode == Core.Game.SessionMode.Local;
    private bool UsesFixedParty => Omega || Alexander;
    private string FormationDuty => Umad ? "umad" : Eden ? "fru" : Omega ? "top" : Alexander ? "tea" :
        game.Zone == Scenarios.Dragonsong.DragonsongZone.Instance ? "dragonsong" : "";
    internal bool SupportsPartySetup => FormationDuty.Length != 0;
    internal int ConfiguredDancePartner => formations.TryGetValue(FormationDuty, out var plan) ? plan.Partner : -1;

    // Equipment preparation asks for the next job before the live player changes.
    // Use that requested job here, just as the eventual party creation will.
    private sealed class FixedParty(int requested, uint selectedAs) : IPartyProvider
    {
        internal static int SeatFor(uint job, int preference, uint selectedAs)
        {
            if (preference < 0) return -1;
            var seat = (PartyRole)preference;
            if (LocalPartyProvider.IsPracticeDps(job)) return seat.IsDps() ? preference : -1;
            // Preserve a deliberate manual choice. Do not carry an incompatible
            // seat across a job change (e.g. D4 from a caster to a healer).
            if (job == selectedAs) return preference;
            var home = PartyPresets.SkipRoleForJob(job);
            return !seat.IsDps() && seat.IsTank() == home.IsTank() ? preference : -1;
        }

        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var seat = SeatFor(playerJob, requested, selectedAs);
            return new LocalPartyProvider
            {
                RoleOverride = seat < 0 ? null : (PartyRole)seat, FixedDpsParty = true
            }.Roster(playerJob);
        }
    }

    private NpcPresetChange ConfigureFixedPreset(int role, byte job)
    {
        var seats = PartySetup();
        var jobs = seats.Select(s => s.job).ToArray();
        jobs[role] = job;
        SetPartySetup(new()
        {
            dutyId = FormationDuty, playerJob = Natives.BattleCharas.LocalPlayer.ClassJob,
            role = Array.FindIndex(seats, s => s.player), partyJobs = jobs, dancePartnerSeat = ConfiguredDancePartner
        });
        return new($"已更新{(Alexander ? "绝亚" : "绝欧")}队伍配置，下一次准备开场时使用。");
    }

    private static CombatJobSync Equipment100(string duty) => duty == "umad"
        ? Scenarios.Umad.UmadRun.Equipment : CombatJobSync.Level100Item735V1;
    private FruRecordedParty EdenRoster() => new(EdenRangedPartner, SelectedSeat, Equipment100(FormationDuty));
    internal IPartyProvider CreateEncounterParty() => ConfigureRun(EdenRoster(), eden: true);

    private IPartyProvider ConfigureRun(IPartyProvider source, bool eden, bool previewDsr = false)
    {
        if (!SupportsPartySetup || Eden != eden) return source;
        if (formations.TryGetValue(FormationDuty, out var plan)) return new ChosenParty(source, plan, FormationDuty);
        if (!UsesFixedParty && (selected.Count != 0 || (!eden && !FixedDpsPractice && !previewDsr))) return source;
        return new ChosenParty(source, null, FormationDuty);
    }

    // Store replacements in the original job seats so they follow mechanic-seat swaps.
    private static int JobSeat(int position, IReadOnlyList<PartySlot?> slots)
    {
        for (var i = 0; i < slots.Count; i++)
            if (slots[i] is PlayerSlot { JobSeat: { } home })
                return position == i ? (int)home : position == (int)home ? i : position;
        return position;
    }

    private sealed class ChosenParty(IPartyProvider source, Formation? plan, string duty) : IPartyProvider
    {
        public int DancePartnerSeat => plan?.Partner ?? source.DancePartnerSeat;
        public byte? ActionLevelCap => source.ActionLevelCap;
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var eden = duty is "fru" or "umad";
            var slots = source.Roster(playerJob);
            var replacements = plan?.Replacements;
            if (replacements == null)
            {
                var seats = slots.Select((slot, i) => slot is BotSlot bot ? new PracticePartySeat
                {
                    job = bot.Preset.ClassJob, choices = Choices(duty == "fru", JobSeat(i, slots), bot.Preset.ClassJob)
                } : new PracticePartySeat { job = (int)playerJob, player = true, choices = [(int)playerJob] }).ToArray();
                var recommendation = FormationRecommendation.ForDuty(duty)!;
                if (!recommendation.TryFill(seats, out var jobs, out _)) return slots;
                replacements = [];
                for (int i = 0; i < slots.Count; i++)
                    if (slots[i] is BotSlot bot && bot.Preset.ClassJob != jobs[i])
                        replacements[JobSeat(i, slots)] = (byte)jobs[i];
            }
            return slots.Select((slot, i) => slot is BotSlot && replacements.TryGetValue(JobSeat(i, slots), out var job)
                ? new BotSlot(eden ? FruRecordedParty.RecordedMember(job, Equipment100(duty)) : Presets.Single(p => p.ClassJob == job)) : slot).ToArray();
        }
    }

    private IPartyProvider BaseParty() => Eden ? EdenRoster() : LocalPartySource(selectedDsr90: true);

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
            job = selectedBot.Preset.ClassJob, choices = Choices(Eden && !Umad, JobSeat(i, baseline), bot.Preset.ClassJob)
        } : new PracticePartySeat { job = job, player = true, choices = [job] }).ToArray();
    }

    internal void SetPartySetup(ControlCommand command)
    {
        var job = Natives.BattleCharas.LocalPlayer.ClassJob;
        var slots = BaseParty().Roster(job);
        if (!SupportsPartySetup || command.dutyId != FormationDuty || command.playerJob != job ||
            command.partyJobs is not { Length: 8 } jobs || command.role is < 0 or > 7 || slots[command.role] is not PlayerSlot)
            throw new InvalidOperationException("副本或主控位置已改变，请重新选择配队。");
        var replacements = new Dictionary<int, byte>();
        for (int i = 0; i < slots.Count; i++)
        {
            var home = JobSeat(i, slots);
            if (slots[i] is BotSlot bot && Choices(Eden && !Umad, home, bot.Preset.ClassJob).Contains(jobs[i]))
            {
                if (jobs[i] != bot.Preset.ClassJob) replacements.Add(home, (byte)jobs[i]);
            }
            else if (slots[i] is not PlayerSlot || jobs[i] != job)
                throw new InvalidOperationException("所选职业不适用于这个席位。");
        }
        var partner = command.dancePartnerSeat ?? -1;
        if (partner is < -2 or > 7 || partner >= 0 && slots[partner] is BotSlot && jobs[partner] == 38)
            throw new InvalidOperationException("AI 舞者不能选择自己作为舞伴。");
        formations[FormationDuty] = new(replacements, partner);
    }
}
