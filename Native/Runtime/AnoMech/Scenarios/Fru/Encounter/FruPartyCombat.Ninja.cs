using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    internal static class NinjaPlans
    {
        private const PartyRole Ninja = PartyRole.MeleeDpsA;
        private const int Self = -(int)Ninja - 1;
        private const int Original = (int)EdenActor.JointUsurper;
        internal const int ReturnMs = 148_650;
        private const int FirstBunshinMs = 25_116;

        // Tincture locks the caster and cannot be woven between a mudra and Suiton.
        internal static readonly IReadOnlyList<FruPartyProfile.Input> Opening = MachinistPreparation
            .Select(r => r is { Seat: Ninja, MedicineItem: 49235 } ? r with { TimeMs = 9700 } : r)
            .OrderBy(r => r.TimeMs).ToArray();

        // Trade one combo slot with the full Suiton chain so Return can only interrupt the filler.
        internal static readonly IReadOnlyList<FruPartyProfile.Input> Oracle = FruPartyProfile.Instance.Inputs(EdenPhase.Oracle)
            .Select(r => r switch
            {
                { Seat: Ninja, TimeMs: 54895, Action: 2240 } => r with { TimeMs = 57900 },
                { Seat: Ninja, TimeMs: >= 57027 and <= 58541, Action: 2259 or 18806 or 18807 or 2271 } =>
                    r with { TimeMs = r.TimeMs - 2132 },
                _ => r
            }).OrderBy(r => r.TimeMs).ToArray();

        // Fusion covers sixty-second recasts. Keep Dokumori, TCJ and Bunshin for Pandora.
        // The next ordinary slot consumes Fleeting Raiju only if Raiton actually landed.
        internal static readonly IReadOnlyList<FruPartyProfile.Input> Joint = JointInputs
            .Where(r => r is not { Seat: Ninja, TimeMs: >= ReturnMs and <= 156342,
                Action: 2240 or 2242 or 3563 or 2259 or 18806 or 18807 or 2271 })
            .Concat(new FruPartyProfile.Input[]
            {
                new(ReturnMs, Ninja, 2259, Self, 0),
                new(149150, Ninja, 18806, Self, 0),
                new(149650, Ninja, 18807, Self, 0),
                new(150150, Ninja, 2271, Original, 0),
                new(150900, Ninja, 36958, Original, 0),
                new(151700, Ninja, 2240, Original, 0),
                new(152450, Ninja, 2264, Self, 0),
                new(153850, Ninja, 18805, Self, 0),
                new(154350, Ninja, 18807, Self, 0),
                new(154850, Ninja, 16492, Original, 0),
                new(155600, Ninja, 3566, Original, 0),
                new(156400, Ninja, 2259, Self, 0),
                new(156900, Ninja, 18806, Self, 0),
                new(157400, Ninja, 2267, Original, 0)
            }).OrderBy(r => r.TimeMs).ToArray();

        // Both planned and opportunistic spenders pass here below 100 Ninki.
        internal static bool ReserveForBunshin(EdenPhase? phase, float elapsedMs) =>
            phase == EdenPhase.Oracle && elapsedMs < FirstBunshinMs || phase == EdenPhase.Both && elapsedMs >= ReturnMs;

        internal static int OracleRetry(uint action, int ordinaryMs) => action switch
        {
            16493 => 5500,
            25774 => 6500,
            _ => ordinaryMs
        };
    }
}
