using AnoMech.Core.Combat;
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Multiplayer;

// The host keeps a single simulated actor for each switchable seat. Peers mirror all other
// seats as puppets, including the host's bots in the unclaimed slots.
internal sealed class LobbyPartyProvider(MultiplayerManager lobby, bool isPeer) : IPartyProvider
{
    private static readonly byte[] FruTankPool = [32, 19, 21, 37];
    private static readonly byte[] FruHealerPool = [24, 28, 33, 40];
    private static readonly byte[] FruMeleePool = [30, 39, 22, 34, 41, 20];
    private static readonly byte[] FruRangedPool = [38, 23, 31];
    private static readonly byte[] FruCasterPool = [35, 42, 27, 25];

    private static readonly byte[] DsrTankPool = [21, 19, 32, 37];
    private static readonly byte[] DsrHealerPool = [24, 28, 33, 40];
    private static readonly byte[] DsrMeleePool = [22, 20, 30, 34, 39];
    private static readonly byte[] DsrRangedPool = [23, 31, 38];
    private static readonly byte[] DsrCasterPool = [25, 27, 35];

    public IReadOnlyList<PartySlot?> Roster(uint playerJob)
    {
        var seats = lobby.ClaimedRoleSeats();
        var scenario = lobby.TryResolveScenario();
        bool isFru = scenario?.Phase.Zone == FruZone.Instance || scenario is IFruPartyCombatEncounter;
        var usedJobs = new HashSet<byte>();
        if (playerJob > 0 && playerJob <= byte.MaxValue) usedJobs.Add((byte)playerJob);
        foreach (var claimed in seats.Values)
            if (claimed.ClassJob > 0) usedJobs.Add(claimed.ClassJob);

        var result = new List<PartySlot?>(8);
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            result.Add(Slot(role, seats, usedJobs, isFru));
        }
        return result;
    }

    private PartySlot Slot(PartyRole role, IReadOnlyDictionary<PartyRole, NetworkSeat> seats, HashSet<byte> usedJobs, bool isFru)
    {
        if (role == lobby.MyClaimedRole) return new PlayerSlot();
        if (seats.GetValueOrDefault(role) is { } seat)
        {
            var basePreset = PartyPresets.Standard[(int)role];
            var dressed = seat.Dress(basePreset);
            if (isFru)
            {
                uint hp = FruPeerMaxHealth(dressed.ClassJob, role);
                dressed = dressed with { EncounterMaximumHealth = hp };
            }
            // Switchable seats retain one actor and job model. TagBotSeats applies their current consent.
            if (!isPeer && lobby.Session.ClaimedBy.TryGetValue(role, out var owner) &&
                (lobby.UsesLiveSeat(owner) || lobby.DelegatedSeat(owner)))
                return new BotSlot(dressed, PreserveAppearance: true);
            return new PuppetSlot(dressed);
        }
        var botPreset = isFru ? ChooseFruBotPreset(role, usedJobs) : ChooseDsrBotPreset(role, usedJobs);
        return isPeer ? new PuppetSlot(botPreset, MirrorsBot: true) : new BotSlot(botPreset);
    }

    internal static uint FruPeerMaxHealth(byte job, PartyRole role)
    {
        if (CombatGear100.Find(job, 100) is { } gear) return gear.Hp;
        return FruRecordedParty.RecordedMember(FruRecordedParty.JobFor(role)).EncounterMaximumHealth ?? 149_131u;
    }

    private static PartyMemberPreset ChooseFruBotPreset(PartyRole role, HashSet<byte> usedJobs)
    {
        byte preferred = FruRecordedParty.JobFor(role);
        byte[] pool = role switch
        {
            PartyRole.MainTank or PartyRole.OffTank => FruTankPool,
            PartyRole.RegenHealer or PartyRole.ShieldHealer => FruHealerPool,
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => FruMeleePool,
            PartyRole.PhysRangedDps => FruRangedPool,
            _ => FruCasterPool,
        };
        byte chosen = !usedJobs.Contains(preferred) ? preferred : pool.FirstOrDefault(j => !usedJobs.Contains(j));
        if (chosen == 0) chosen = preferred;
        usedJobs.Add(chosen);
        uint hp = FruPeerMaxHealth(chosen, role);
        var template = AllJobPartyPresets.All.FirstOrDefault(p => p.Member.ClassJob == chosen)?.Member ?? PartyPresets.Standard[(int)role];
        return template with { ClassJob = chosen, EncounterMaximumHealth = hp };
    }

    private static PartyMemberPreset ChooseDsrBotPreset(PartyRole role, HashSet<byte> usedJobs)
    {
        var standard = PartyPresets.Standard[(int)role];
        if (!usedJobs.Contains(standard.ClassJob))
        {
            usedJobs.Add(standard.ClassJob);
            return standard;
        }
        byte[] pool = role switch
        {
            PartyRole.MainTank or PartyRole.OffTank => DsrTankPool,
            PartyRole.RegenHealer or PartyRole.ShieldHealer => DsrHealerPool,
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => DsrMeleePool,
            PartyRole.PhysRangedDps => DsrRangedPool,
            _ => DsrCasterPool,
        };
        byte chosen = pool.FirstOrDefault(j => !usedJobs.Contains(j));
        if (chosen == 0) return standard;
        usedJobs.Add(chosen);
        return AllJobPartyPresets.All.FirstOrDefault(p => p.Member.ClassJob == chosen)?.Member ?? standard;
    }
}
