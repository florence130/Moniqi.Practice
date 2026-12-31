#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P6Dragons;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    // Admission only. The event slot is consumed by Confirm after a successful
    // release. Cancellation, an invalid target or an interrupted cast leave it open.
    internal readonly record struct GroupHealReservation(DragonsongFight Fight, SimPartyNpc Source,
        string Phase, uint ActionId, float At, bool CheckRecovery)
    {
        internal void Confirm() => Fight.ConfirmGroupHealSlot(Source, Phase, ActionId, At);
    }

    internal bool AllowsSupport(SimWorld world, SimPartyNpc source, SimCharacter target,
        CombatJobModelBridge model, OwnedWorldCombatTransport? transport, CombatJobModelAction action,
        CombatJobActionMetadata row, bool reservedP1Support, bool observedRecovery,
        out GroupHealReservation? reservation)
    {
        reservation = null;
        if (!SourceOwnsActions) return true;
        if (Phase == "P1")
            return action.ActionId != 3552 || reservedP1Support || !SourceOwnsP1Support;
        if (Phase == "P6" && SourceOwnsP6Healing)
        {
            if (source.ClassJob == 28 && action.ActionId is 189 or 190 &&
                CanDeferOpeningTankHeal(world, target, model, transport, action.ActionId)) return false;
            if (source.ClassJob == 24 && action.ActionId is 16534 or 16531 &&
                SaveLastLily(world, target, model, action.ActionId)) return false;
        }
        if (!UsesGroupHealSlots(source.ClassJob, action.ActionId)) return true;
        var slot = Phase == "P2" && SourceOwnsP1Support && action.ActionId is 133 or 186 &&
            LogTime(world) is >= 27f and < 64f
            ? StrengthGroupHealSlot(world, source, source.ClassJob, action.ActionId, action.CastSeconds, row.EffectRange)
            : NextGroupHealSlot(world, source, action.ActionId, action.CastSeconds, row.EffectRange);
        if (slot is not { } at) return observedRecovery || action.ActionId == 16534;
        if (SourceOwnsP1Support && Phase == "P2" && action.ActionId == 186 && at == 150.482f &&
            !UltimateEndSupportPlanned) return false;
        reservation = new(this, source, Phase, action.ActionId, at, SourceOwnsP1Support && !observedRecovery);
        return true;
    }

    private bool SaveLastLily(SimWorld world, SimCharacter target, CombatJobModelBridge model, uint action)
    {
        var firstStack = DragonsongP6State.AkhMornAt[0];
        if (LogTime(world) is not { } now || now < firstStack - 20 || now >= firstStack ||
            model.Resource("LILLIES") != 1) return false;
        if (action == 16531) return target.Health > .45m * target.MaxHealth;
        var wounded = 0;
        foreach (var member in world.Party.ActiveMembers())
        {
            if (member.Health <= .35m * member.MaxHealth) return false;
            if (member.Health <= .65m * member.MaxHealth && ++wounded == 2) return false;
        }
        return true;
    }

    private bool CanDeferOpeningTankHeal(SimWorld world, SimCharacter target, CombatJobModelBridge model,
        OwnedWorldCombatTransport? transport, uint action)
    {
        if (target is not SimPartyNpc tank || !DamageCheck.IsTank(tank) ||
            LogTime(world) is not { } now || now <= DragonsongP6State.Breaths1At ||
            now >= DragonsongP6State.AkhAfah1At || world.Numbers is not { } numbers) return false;
        var offTank = tank.Role == PartyRole.OffTank;
        var claw = offTank ? DragonsongAutoAttack.Id.HraesvelgrP6 : DragonsongAutoAttack.Id.NidhoggP6;
        var swings = offTank ? DragonsongAutoAttack.Times.P6Hraesvelgr : DragonsongAutoAttack.Times.P6Nidhogg;
        var lastClaw = swings.Last(t => t < DragonsongP6State.AkhAfah1CastAt) + DragonsongAutoAttack.Swing(claw).Timing.DamageDelay;
        var damageScale = numbers.HpScale(tank) * (1 + IncomingDamage.Variance);
        if (action == 189)
            return now >= lastClaw - 2.5f && now < lastClaw &&
                tank.Health > DragonsongNumbers.Unmitigated("P6", claw)!.Value.For(tank) * damageScale &&
                transport != null && transport.TryBind(tank, out var token) && model.AwaitingExcogitation(token!);

        // After this tank's last claw the only upcoming tank hit is its four-person Akh Afah.
        var first = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.AkhAfahNidhoggAoe)!.Value.For(tank);
        var second = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.AkhAfahHraesvelgrAoe)!.Value.For(tank);
        return now > lastClaw + .4f && tank.Health > Math.Ceiling(Math.Max(first, second) * damageScale);
    }
}
