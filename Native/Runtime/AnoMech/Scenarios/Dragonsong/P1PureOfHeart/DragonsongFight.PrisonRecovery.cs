using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    private bool thordanPartyRecovered;

    internal bool NeedsTransitionRecovery(SimWorld world)
    {
        if (Phase == "P1.5")
            return LogTime(world) >= DragonsongP1PureOfHeartState.ReleaseAt &&
                !world.Children.OfType<SimEnemy>().Any(e => e.IsAlive() && e.IsCasting && e.Casting.ActionId == ActionId.PureOfHeart);
        // Only the continuous opening has the 8.6s lead-in. Stop once the party
        // is topped off so new tank swings use the ordinary opening plan.
        if (Phase != "P2" || !crossedThordan || thordanPartyRecovered || LogTime(world) is not (>= 0 and < 8.6f)) return false;
        thordanPartyRecovered = !world.Party.ActiveMembers().Any(m => m.Health > 0 && m.Health < m.MaxHealth);
        return !thordanPartyRecovered;
    }

    internal void PlanPrisonRecovery(SimWorld world, SimEnemy? boss)
    {
        if (Phase != "P1.5" || !SourceOwnsActions || !SourceOwnsP1Support ||
            boss is not { IsCasting: true, Casting.ActionId: ActionId.PureOfHeart }) return;
        var remaining = boss.Casting.Total * (1f - boss.Casting.Progress);
        if (!float.IsFinite(remaining) || remaining < 20f) return;

        void BeforeRelease(float lead, PartyRole role, Move move, float patience = 2f)
            => Plan(world, remaining - lead, role, move, () => boss, patience: patience);

        // When Heart of Light and Kerachole are planned for melee, use Feint for healers and ranged.
        // Even a full-health caster can die to the upper end of an unmitigated Brightwing.
        var gunbreaker = world.Party.GetByJobSeat(PartyRole.OffTank) is SimPartyNpc { ClassJob: 37 };
        var shieldHealer = world.Party.GetByJobSeat(PartyRole.ShieldHealer) as SimPartyNpc;
        var earlyFeint = gunbreaker && shieldHealer?.ClassJob == 40;
        BeforeRelease(earlyFeint ? 22.9f : 17.6f, PartyRole.MeleeDpsB, Move.Feint);
        BeforeRelease(11f, PartyRole.RegenHealer, Move.Plenary);
        BeforeRelease(7.2f, PartyRole.CasterDps, Move.Addle, 5f);
        if (world.Party.GetByJobSeat(PartyRole.CasterDps) is SimPartyNpc { ClassJob: 35 })
            BeforeRelease(5f, PartyRole.CasterDps, Move.MagickBarrier, 3.5f);
        if (gunbreaker)
            BeforeRelease(12.5f, PartyRole.OffTank, Move.TankParty);
        if (shieldHealer?.ClassJob == 28)
        {
            // On 2411 Aetherflow returned only 3.5s before release.
            ReserveSoil(world, remaining - 1f);
            BeforeRelease(8.1f, PartyRole.ShieldHealer, Move.HealerField, 7f);
        }
        else if (shieldHealer?.ClassJob == 40)
            BeforeRelease(12.5f, PartyRole.ShieldHealer, Move.HealerField, 4f);
    }

    internal bool NeedsBrightwingRecovery(SimWorld world, SimCharacter source, float radius)
    {
        if (Phase != "P1.5" || DragonsongNumbers.Unmitigated(Phase, ActionId.Brightwing) is not { } wing) return false;
        // A bait can be above the ordinary healing threshold and still die to a high roll.
        var numbers = (IDutyNumbers)this;
        return world.Party.ActiveMembers().Any(member => member.Health < member.MaxHealth &&
            Vector3.Distance(member.Position, source.Position) <= radius &&
            member.Health + (long)member.ConfirmedShieldHp <=
                MathF.Round(wing.LostFor(member) * ((1f + IncomingDamage.Variance) * numbers.HpScale(member))));
    }

    private float? PrisonHealSlot(SimWorld world, SimCharacter source, uint action, float now, float castSeconds, float radius)
    {
        if (Phase != "P1.5" || !SourceOwnsActions || !SourceOwnsP1Support || radius <= 0 ||
            source is not SimPartyNpc healer ||
            castSeconds > 0 && (source.MoveDestination != null || !source.CastFitsBeforeDeparture(world.Events.Elapsed, castSeconds))) return null;

        // The opening HoT can miss its slot, and instant heals before Planar Prison cannot repair it.
        // Finish Medica before the healers leave for their bait. Recheck actual HP on each GCD.
        const float recoveryStart = 7f;
        var beforeWings = now >= recoveryStart && now + castSeconds < DragonsongP1PureOfHeartState.BrightwingAt(0) - 3.5f;
        if (now < 27.8f && !beforeWings) return null;

        // TH9p6FDMGnZ3Q87h-8 used Plenary, Medica II and Succor before Pure of Heart.
        // Keep room for direct heals after the melee cones when the party is still wounded.
        float? slot = (healer.ClassJob, action) switch
        {
            (24, 124) when beforeWings => recoveryStart + 2f * MathF.Floor((now - recoveryStart) / 2f),
            (24, 133) when now is >= 27.8f and < 32f => 27.8f,
            (24, 124) when now >= 30f => now < 32.4f ? 30f : now < 34.8f ? 32.4f : 34.8f,
            (28, 186) when now >= 30f => now < 34f ? 30f : 34f,
            _ => null,
        };
        if (slot is not { } at || completedGroupHeals.Contains((source, Phase, action, at))) return null;
        var boss = world.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.BNpcBaseId == BNpcBaseId.SerCharibert &&
            enemy.IsCasting && enemy.Casting.ActionId == ActionId.PureOfHeart);
        if (boss == null || !(boss.Casting.Total * (1f - boss.Casting.Progress) > castSeconds + 1f)) return null;
        if (beforeWings) return NeedsBrightwingRecovery(world, source, radius) ? at : null;
        return world.Party.ActiveMembers().Count(member => member.IsAlive() && member.MaxHealth > 0 &&
            member.Health + (long)member.ConfirmedShieldHp < .9m * member.MaxHealth &&
            Vector3.Distance(member.Position, source.Position) <= radius) >= 2 ? at : null;
    }
}
