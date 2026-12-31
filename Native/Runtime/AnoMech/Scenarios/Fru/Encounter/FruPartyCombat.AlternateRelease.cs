using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private bool SubmitAlternateAction(AlternateTurn turn, CombatJobModelAction action, SimCharacter? healingTarget)
    {
        var actor = turn.Actor;
        var model = turn.Model;
        var now = turn.Now;
        var seat = turn.Seat;
        var row = Metadata(actor, action.ActionId);
        if (actor is SimPlayer fieldOwner && (turn.Painter && action.ActionId == 34675 ||
            model.DsrLeyLinesProfile == CombatDsrLeyLinesRules.Profile100 && model.IsSelectedLeyLines(action, row)))
            return RequestPlayerField?.Invoke(action.ActionId, fieldOwner, fieldOwner.Proxy!.Position, action.CastSeconds) == true;
        if (row == null) return false;
        bool placeField = action.ActionId == 34675 || model.IsSelectedLeyLines(action, row);
        var recipient = healingTarget ?? AlternateRecipient(turn, action, row, placeField);
        if (phase == EdenPhase.Both && recipient is SimEnemy primary && action.DamagePotency > 0 && !action.OverTime.EnumerateArray().Any())
            recipient = AimJointAttack(actor, turn.Enemies, primary, row, action);
        if (recipient == null || HoldAttack(action, recipient)) return false;
        if (actor is SimPlayer player)
        {
            if (!RequestPlayerInput!(action.ActionId, player, recipient, action.CastSeconds)) return false;
            if (player.Proxy?.ClassJob is 25 or 27 or 33 or 34 or 40 or 42 && action.CastSeconds > 0 && player.NeedsCastTravel && !CanCastWhileSteering(player))
                player.TryPauseNavigationForCast(now, action.CastSeconds);
            return true;
        }
        var input = new FruPartyProfile.Input((int)((now - entered) * 1000), seat, action.ActionId,
            recipient is SimEnemy enemy ? (int)enemy.BNpcBaseId : -((int)seat + 1), 0);
        Vector3? ground = placeField ? actor.ClientPosition : null;
        if (placeField && !ground.HasValue) return false;
        return actor is SimPartyNpc npc && SubmitNpc(npc, recipient, model, row, action, input, ground, now);
    }

    private SimCharacter? AlternateRecipient(AlternateTurn turn, CombatJobModelAction action, CombatJobActionMetadata row, bool placeField)
    {
        var cardTarget = action.Key switch
        {
            "THE_BALANCE" => world.Party.Get(PartyRole.MeleeDpsA),
            "THE_SPEAR" => world.Party.Get(PartyRole.CasterDps),
            _ => null
        };
        if (cardTarget is { } ally && ally.IsAlive()) return ally;
        if (placeField) return turn.Actor;
        if (row.CanTargetHostile) return turn.Original != null ? turn.Target : null;
        return row.CanTargetSelf ? turn.Actor : null;
    }

    private bool TryAlternateDefense(AlternateTurn turn, double? weaveTime, Func<CombatJobModelAction, bool> submit)
    {
        var actor = turn.Actor;
        var model = turn.Model;
        var now = turn.Now;
        if (model.JobRotationProfile == CombatJobActionPolicy.Summoner100 &&
            !actor.HasStatus(2702) &&
            (actor.MaxHealth > 0 && (ulong)actor.Health + (ulong)actor.ConfirmedShieldHp < (ulong)actor.MaxHealth * 85UL / 100UL ||
             phase == EdenPhase.Usurper && now - entered is >= 47f and <= 57f) &&
            (turn.Original == null || CombatJobActionPolicy.WeaveFits(weaveTime ?? CombatJobActionPolicy.GcdRemaining(model), .7)) &&
            model.Actions(25799).FirstOrDefault(a => a.ActionId == 25799 && a.Ready) is { } aegis &&
            submit(aegis))
        {
            if (actor is SimPlayer) AcceptedPlayerRequests++;
            return true;
        }
        return false;
    }

    private bool TryAlternateMedicine(AlternateTurn turn, double? weaveTime)
    {
        var actor = turn.Actor;
        var model = turn.Model;
        var seat = turn.Seat;
        var now = turn.Now;
        var seatMedicine = actor is SimPlayer ? PlayerGear?.MedicineItem ?? 0 : EquippedMedicine(actor);
        if (turn.Original != null && seatMedicine > 0 && !ReserveMedicineForIce &&
            (turn.Bard || model.JobRotationProfile is (CombatJobActionPolicy.Viper100 or CombatJobActionPolicy.Machinist100 or
                CombatJobActionPolicy.Samurai100 or CombatJobActionPolicy.Summoner100 or CombatJobActionPolicy.Monk100 or
                CombatJobActionPolicy.Dragoon100 or CombatJobActionPolicy.BlackMage100 or CombatJobActionPolicy.Pictomancer100)) &&
            CombatJobActionPolicy.WeaveFits(weaveTime ?? CombatJobActionPolicy.GcdRemaining(model), 1.1) &&
            model.SecondsToNextCharge("cd_TINCTURE") <= 0 && SeatBurstWindowOpen(seat, seatMedicine, 270, 30, 1.1) &&
            model.TryUseMedicine100(seatMedicine))
        {
            SeatBurstInputAccepted(seat, seatMedicine);
            AnoMech.Core.DiagnosticLog.Info($"[FruMedicine] {seat} item={seatMedicine} phase={phase} time={now - entered:F3}");
            return true;
        }
        return false;
    }
}
