using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private const int JointPresenceMs = 154_647;

    // Shared by BRD, WHM and the player DRG. Never latch the decision across a KO,
    // a change in damage pace or the handoff to Pandora.
    internal bool ReserveForPandora
    {
        get
        {
            if (phase != EdenPhase.Both || preparing || encounter.CombatPhase != EdenPhase.Both || encounter.PartyPreparation ||
                encounter is FruEncounterScenario { NeedsJointEnrageBurst: true }) return false;
            float elapsed = world.Events.Elapsed - entered;
            if (elapsed < 140f) return false;
            int alive = 0;
            foreach (var (_, member) in world.Party.FilledSlots())
            {
                if (!member.IsAlive()) return false;
                ++alive;
            }
            if (alive != 8) return false;

            uint? usurper = null, oracle = null;
            foreach (var enemy in encounter.DamageTargets)
            {
                if (!CombatAttackTarget.Available(enemy)) continue;
                if (enemy.BNpcBaseId == (uint)EdenActor.JointUsurper) usurper = enemy.Health;
                if (enemy.BNpcBaseId == (uint)EdenActor.JointOracle) oracle = enemy.Health;
            }
            // DamageTargets drops a defeated body immediately. Only the sequence can
            // confirm the margin on both originals when one is no longer visible.
            if (usurper == null && oracle == null) return false;
            if ((usurper == null || oracle == null) && encounter is not FruEncounterScenario { SaveForPandora: true }) return false;
            return JointKillMargin(elapsed, usurper ?? 0, oracle ?? 0);
        }
    }

    internal static bool JointKillMargin(float elapsed, uint first, uint second)
    {
        var maximum = FruEncounterRules.Maximum(EdenActor.JointUsurper);
        if (elapsed < 149f) return FruJointSequence.CanCarryBurst(elapsed, first, second, maximum, false);
        // P4 enrage starts at 165.68 and casts for 9.70s. Leave two seconds for
        // settlement. Pull 2411 closed at ~300k/s with burst. Budget only 225k/s
        // without it, with a separate ceiling for the slower original.
        float budget = 165.68f + 9.70f - 2f - elapsed;
        return budget > 0 && (long)first + second <= Math.Min(.45f * maximum, budget * 225_000f) &&
            Math.Max(first, second) <= Math.Min(.23f * maximum, budget * 120_000f);
    }

    internal static bool PandoraBardBurst(uint action) => action is 101 or 118 or 25785 or 107;

    internal static float[] PandoraChainWindows() => PandoraInputs
        .Where(r => r.Seat == PartyRole.ShieldHealer && r.Action == 7436)
        .Select(r => r.TimeMs / 1000f).ToArray();

    // Start the weave sequence one GCD before Chain. A carried cooldown that
    // misses the opener must not wait another two minutes for the next anchor.
    internal static bool PandoraWeaveOpen(IReadOnlyList<float> windows, float elapsed)
    {
        var window = CombatRaidBurstPlanner.WindowState(windows, elapsed);
        return window.Left > 0 || window.UntilNext <= 2.5f || window.UntilNext > 20f;
    }
}
