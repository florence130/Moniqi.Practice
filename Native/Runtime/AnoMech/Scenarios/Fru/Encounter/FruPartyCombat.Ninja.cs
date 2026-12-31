using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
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
        internal const int BunshinReserveMs = 10_000;
        internal static float ReserveThrough(EdenPhase? phase, float elapsedMs)
        {
            if (phase != EdenPhase.Usurper) return elapsedMs + BunshinReserveMs;
            float until = elapsedMs + BunshinReserveMs;
            if (elapsedMs >= FruUsurperSequence.LightHide * 1000 - 15_000 && elapsedMs < FruUsurperSequence.LightReturn * 1000)
                until = Math.Max(until, FruUsurperSequence.LightReturn * 1000);
            return until;
        }

        internal static IEnumerable<FruPartyProfile.Input> AlignUsurperReturns(IReadOnlyList<FruPartyProfile.Input> carried)
        {
            var ninja = carried.Where(r => r.Seat == Ninja).ToArray();
            var moved = new Dictionary<FruPartyProfile.Input, int>();
            var replaced = new HashSet<FruPartyProfile.Input>();
            foreach (var (hide, reveal) in new[] { (FruUsurperSequence.DustHide, FruUsurperSequence.DustReturn),
                                                  (FruUsurperSequence.LightHide, FruUsurperSequence.LightReturn) })
            {
                var phantom = ninja.FirstOrDefault(r => r.Action == 25774 && r.TimeMs / 1000f + 1.57f >= hide && r.TimeMs / 1000f < reveal);
                if (phantom == null) continue;
                var slots = ninja.Where(r => r.TimeMs / 1000f >= reveal && r.Action is 2240 or 2242 or 2255 or 3563).Take(3).ToArray();
                if (slots.Length == 0) continue;
                moved[phantom] = slots[0].TimeMs;
                replaced.Add(slots[0]);
                if (hide != FruUsurperSequence.DustHide || slots.Length < 3) continue;

                var raiton = Array.FindIndex(ninja, r => r.Action == 2267 && r.TimeMs / 1000f >= hide && r.TimeMs / 1000f < reveal);
                if (raiton < 2 || raiton + 1 >= ninja.Length || ninja[raiton - 2].Action != 2259 ||
                    ninja[raiton - 1].Action != 18806 || ninja[raiton + 1].Action != 25778) continue;
                int shift = slots[1].TimeMs - ninja[raiton - 2].TimeMs;
                for (int i = raiton - 2; i <= raiton + 1; ++i) moved[ninja[i]] = ninja[i].TimeMs + shift;
                replaced.Add(slots[1]);
                replaced.Add(slots[2]);
            }
            foreach (var input in carried)
                if (!replaced.Contains(input))
                    yield return moved.TryGetValue(input, out int time) ? input with { TimeMs = time } : input;
        }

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

        // Extra melee hits can fund Bhavacakra just before an overdue combo GCD.
        // Weave after that GCD so the last mudras still fit before Crystallize Time.
        internal static bool CrowdsJointWeaponskill(FruPartyProfile.Input spender, IReadOnlyList<FruPartyProfile.Input> pending, double gcd) =>
            !CombatJobActionPolicy.WeaveFits(gcd, .7) && pending.Any(prior => prior.Seat == spender.Seat &&
                prior.TimeMs < spender.TimeMs && prior.Action is 2240 or 2242 or 2255 or 3563 or 25778);

        private static readonly int LastRaitonMs = Joint.Last(r => r.Seat == Ninja && r.Action == 2267 && r.TimeMs < ReturnMs).TimeMs;
        private static readonly int LastComboMs = Joint.Last(r => r.Seat == Ninja && r.Action == 2240 && r.TimeMs < LastRaitonMs).TimeMs;

        // A late return from Somber Dance can push the final signs beyond both hides.
        // Only yield the combo starter before the empowered signs. The pending Raiton
        // has no availability row yet, so use NIN's 0.71s application delay.
        internal static bool CrowdsFinalRaiton(int plannedMs, double elapsed) =>
            plannedMs == LastComboMs && FruJointSequence.JointTargetableFor(EdenActor.JointOracle, elapsed) is { } left &&
            left <= (LastRaitonMs - LastComboMs) / 1000d + .71 + CombatAutomaticInput.ModelBatchSeconds;

        // The first weave can slip past its planned recast. Its actual release
        // also moves the next Bunshin and the proc earned from that release.
        internal static int BunshinRetry(uint action, int ordinaryMs) => action switch
        {
            16493 => Math.Max(ordinaryMs, 5500),
            25774 => Math.Max(ordinaryMs, 6500),
            _ => ordinaryMs
        };
    }
}
