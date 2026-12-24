#nullable enable
using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed class CombatScholarFairy(SimWorld world, OwnedWorldCombatTransport transport, Func<bool> active,
    Action<SimCharacter, uint, string> report, Action<CombatResolutionResult> observeSettlement, string stream)
{
    private float nextFairyScan, nextFairyCast;
    private bool enteredWithFairy;
    private (SimCharacter Target, SimEnemy Pet, DamageEventContext Context, float Due, uint Amount)? pendingFairyHeal;

    internal ulong ExpectedStackHealth(SimCharacter actor, float snapshot)
    {
        ulong health = actor.Health;
        if (pendingFairyHeal is { } heal && ReferenceEquals(actor, heal.Target) && heal.Due <= snapshot &&
            heal.Context == world.DamageContext && heal.Pet.IsActive && heal.Pet.IsAlive())
            health = Math.Min((ulong)actor.MaxHealth, health + heal.Amount);
        return health + actor.ConfirmedShieldHp;
    }

    internal bool FairyScanDue(float now) => now >= nextFairyScan;

    internal void TickScholarFairy(float now, SimCharacter scholar, CombatJobModelBridge model,
        Action<SimCharacter, CombatJobModelBridge, float>? onMissing = null, Func<bool>? ended = null)
    {
        if (!FairyScanDue(now) || !active() || model.Faulted || scholar.Proxy?.ClassJob != 28 || !scholar.IsAlive()) return;
        nextFairyScan = now + .1f;
        if (!transport.TryGetScholarFairy(model.SourceActor, out var pet, out var action))
        {
            if (!enteredWithFairy) onMissing?.Invoke(scholar, model, now);
            return;
        }
        enteredWithFairy = true;
        if (now < nextFairyCast || model.Resource("FEY_UNION") > 0 || pet!.FindStatus(1222, scholar.GameObjectId) != null) return;
        var target = FairyTarget(world, pet.Position);
        if (target == null || !transport.TryBind(target, out var recipient)) return;
        var context = world.DamageContext;
        try
        {
            var rng = world.Stream(stream);
            var rolls = CombatHealingRolls.Draw(rng.NextDouble);
            var finish = transport.ReleaseScholarFairyHeal(model.SourceActor, pet, recipient!, action, rolls, out var amount, model);
            if (finish == null) return;
            nextFairyCast = now + 3f;
            // 6MaK1w4hXbt3cZvQ/6, cast -> heal median of 152 Embraces and 27 Seraphic Veils.
            var delay = action == OwnedWorldCombatTransport.EmbraceActionId ? .624f : 1.026f;
            pendingFairyHeal = (target, pet, context, now + delay, amount);
            world.Events.AddUnowned(delay, () =>
            {
                pendingFairyHeal = null;
                if (!active() || context != world.DamageContext || ended?.Invoke() == true) return;
                var receipt = finish();
                if (receipt == null) return;
                observeSettlement(receipt);
                if (receipt.State != "applied") report(scholar, action, receipt.Reason);
            });
        }
        catch (InvalidOperationException error)
        {
            nextFairyCast = now + 3f;
            report(scholar, action, error.Message);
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
