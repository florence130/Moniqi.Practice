#nullable enable
using System.Linq;
using AnoMech.Core.SimObjects;
using Role = AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    internal bool ClosingDamageWindow(SimWorld world) => MeteorStrategy != null ||
        Phase == "P2" && ThordanBurnRemaining(world) is <= 12f ||
        Phase == "P3" && SourceOwnsActions && SourceOwnsP1Support && NidhoggBurnRemaining(world) is > 0 &&
            LogTime(world) > DragonsongAutoAttack.Times.P3Nidhogg[^1] + 1.5f;

    internal bool ReserveBenediction(SimWorld world, SimCharacter patient)
    {
        if (!SourceOwnsActions) return false;
        if (Phase == "P6" && SourceOwnsP6Healing)
            return LogTime(world) is >= 90f and < P6Dragons.DragonsongP6State.PyreticEndAt &&
                patient.Health > .15m * patient.MaxHealth;
        if (Phase != "P7" || !HasFinalRaidPlan90) return false;
        if (!Core.EnemyActions.DamageCheck.IsTank(patient)) return true;
        var now = world.Events.Elapsed;
        if (AkhMornTankWindow is { } akh && now >= akh.Start && now <= akh.End - 1.45f) return false;
        return TrinityTankImpactAt - now is not (> .62f and <= 2.4f);
    }

    internal bool ReserveRoutineLily(SimWorld world, SimPartyNpc source, decimal lilies, decimal blood,
        bool noInjuries, bool raidwideSoon)
    {
        if (UsesNidhoggHealerPair && NextGroupHealSlot(world, source, 16534, 0) == null) return true;
        var time = LogTime(world);
        if (noInjuries)
        {
            if (lilies <= 2 && (UntilSecondGigaflare(world) is > -9f and <= 39f ||
                Phase == "P7" && HasFinalRaidPlan90 && time is >= 0f and < 67f)) return true;
            if (Phase == "P2" && UltimateEndSupportPlanned && lilies == 1 && time is >= 148.64f and < 164f) return true;
            if (Phase == "P5" && ThordanBurnRemaining(world) is <= 12f) return true;
            if (Phase == "P3" && SourceOwnsActions && SourceOwnsP1Support && !raidwideSoon &&
                source.MoveDestination == null && lilies == 1 && NidhoggCasterMovementIn(time) is > 1.2f and <= 9f) return true;
        }
        // On chip damage, keep a full Blood Lily or recharge during targetless time.
        if (Phase is not ("P2" or "P5") || !SourceOwnsActions || !SourceOwnsP1Support || raidwideSoon ||
            !world.Party.AllMembers().All(m => m.IsAlive() && m.Health > .90m * m.MaxHealth)) return false;
        return blood == 3 || lilies == 1 && time >= 0 && time < (Phase == "P2" ? 100.3f : 92f) &&
            PartyPlanDowntimeIn(world) is > 0 and <= 20f && DragonsongPartyCombat.Target(world, source) != null;
    }

    internal bool ReserveRoutineSoil(SimWorld world) =>
        Phase == "P2" && SourceOwnsActions && LogTime(world) is >= 0f and < 58.175f ||
        (Phase == "P2" && UltimateEndSupportPlanned || Phase == "P7" && SourceOwnsActions && HasFinalRaidPlan90) && SoilReserved(world);

    internal bool DeferOpeningCure(SimWorld world, SimCharacter patient, bool raidwideSoon)
    {
        if (!SourceOwnsActions || !SourceOwnsP1Support || patient is not SimPartyNpc { Role: Role.MainTank }) return false;
        if (Phase == "P3") return NidhoggRecovery.OpeningCanWait(LogTime(world), patient.Health / (decimal)patient.MaxHealth, raidwideSoon);
        return Phase == "P2" && !raidwideSoon && LogTime(world) is >= 20f and < 32f && patient.Health >= .50m * patient.MaxHealth &&
            world.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.KingThordan && e.IsAlive() && e.Targetable);
    }
}
