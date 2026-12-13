using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private float nextFairyScan, nextFairyCast, nextEosRequest;
    private bool enteredWithFairy;
    private (SimCharacter Target, SimEnemy Pet, DamageEventContext Context, float Due, uint Amount)? pendingFairyHeal;

    private ulong ExpectedStackHealth(SimCharacter actor, float snapshot)
    {
        ulong health = actor.Health;
        if (pendingFairyHeal is { } heal && ReferenceEquals(actor, heal.Target) && heal.Due <= snapshot &&
            heal.Context == world.DamageContext && heal.Pet.IsActive && heal.Pet.IsAlive())
            health = Math.Min((ulong)actor.MaxHealth, health + heal.Amount);
        return health + actor.ConfirmedShieldHp;
    }

    private void TickScholarFairy(float now)
    {
        if (now < nextFairyScan || phase is null or EdenPhase.Clear or EdenPhase.Wipe or EdenPhase.StagePracticeComplete ||
            world.Party.Get(PartyRole.ShieldHealer) is not { Proxy: { ClassJob: 28 } } scholar || !scholar.IsAlive()) return;
        nextFairyScan = now + .1f;
        if (Model(scholar) is not { Faulted: false } model) return;
        if (!transport.TryGetEdenFairy(model.SourceActor, out var pet, out var action))
        {
            // A direct entry skips P1 preparation. Submit the normal spell, including its cast, MP and GCD.
            // A cancelled request may retry. A suppressed, pending or replaced fairy never authorizes a new one.
            if (!enteredWithFairy && encounter is FruEncounterScenario entry && entry.StartingPhase != EdenPhase.Fatebreaker &&
                entry.StartingPhase == phase && now >= nextEosRequest && model.MissingPersistentPetSpell() is { ActionId: 17215 } &&
                TryInput(new(0, PartyRole.ShieldHealer, 17215, -(int)PartyRole.ShieldHealer - 1, 0), now))
                nextEosRequest = now + 2.5f;
            return;
        }
        enteredWithFairy = true;
        if (now < nextFairyCast || model.Resource("FEY_UNION") > 0 || pet!.HasStatus(1222)) return;
        var target = FairyTarget(world, pet.Position);
        if (target == null || !transport.TryBind(target, out var recipient)) return;
        var context = world.DamageContext;
        try
        {
            var rng = world.Stream("fru100.scholar.fairy.healing");
            var rolls = CombatHealingRolls.Draw(rng.NextDouble);
            var finish = transport.ReleaseEdenFairyHeal(model.SourceActor, pet, recipient!, action, rolls, out var amount);
            if (finish == null) return;
            nextFairyCast = now + 3f;
            // 6MaK1w4hXbt3cZvQ/6, cast -> heal median of 152 Embraces and 27 Seraphic Veils.
            var delay = action == 802 ? .624f : 1.026f;
            pendingFairyHeal = (target, pet, context, now + delay, amount);
            world.Events.AddUnowned(delay, () =>
            {
                pendingFairyHeal = null;
                if (disposed || !current() || context != world.DamageContext ||
                    encounter.CombatPhase is EdenPhase.Clear or EdenPhase.Wipe or EdenPhase.StagePracticeComplete) return;
                var receipt = finish();
                if (receipt == null) return;
                ObserveSettlement?.Invoke(receipt);
                if (receipt.State != "applied") Report(scholar, action, receipt.Reason);
            });
        }
        catch (InvalidOperationException error)
        {
            nextFairyCast = now + 3f;
            Report(scholar, action, error.Message);
        }
    }

    // The log establishes injured, in-range recipients, but not a unique priority when several qualify.
    // Ties in HP fraction use the party's fixed seat order. The distance is measured from the actual pet.
    internal static SimCharacter? FairyTarget(SimWorld world, Vector3 petPosition) => world.Party.FilledSlots()
        .Where(slot => slot.member.IsAlive() && slot.member.Health > 0 && slot.member.Health < slot.member.MaxHealth &&
            Vector3.DistanceSquared(slot.member.Position, petPosition) <= 30 * 30)
        .OrderBy(slot => (double)slot.member.Health / slot.member.MaxHealth)
        .ThenBy(slot => slot.role).Select(slot => slot.member).FirstOrDefault();
}
