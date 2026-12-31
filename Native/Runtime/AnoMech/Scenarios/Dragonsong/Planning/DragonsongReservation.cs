#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using TwinTiming = AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;
using Boss = AnoMech.Scenarios.Dragonsong.DragonsongConstants.BNpcBaseId;
using static AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Scenarios.Dragonsong;

internal readonly record struct DragonsongReservation(DragonsongFight Fight, SimWorld World, SimCharacter Actor,
    byte Job, CombatJobModelAction Action, ICombatPlanningSource Model, float? Clock)
{
    private bool Managed => Fight.SourceOwnsActions && Fight.SourceOwnsP1Support;
    private bool AtLevel90 => Model.Level == 90;
    private float? Recovery => AtLevel90 && Action.Ready && Action.Kind == "ability" && Action.RecastSeconds > 0 &&
        Model.Cooldowns.Find(Action.CooldownKey) is { MaxCharges: 1 } ? Action.RecastSeconds : null;

    // null delegates to the job. An explicit false releases a reserved action immediately.
    internal bool? Decide(float[]? towers, float[]? raidWindows, float? deadline)
    {
        var phase = Fight.Phase;
        if (Job == 32 && Fight.SourceOwnsActions && (phase == "P7" ? Fight.HasFinalRaidPlan90 : Fight.SourceOwnsP1Support) &&
            Action.ActionId is 16470 or 16469 && AtLevel90 && Clock is { } shieldClock &&
            ReserveDarkKnightShield(phase, shieldClock, Model.Readiness.Mana, Model.Readiness.DarkArts, towers)) return true;

        var name = PartyPlanSeatForJob(World, Actor, Job);
        var seat = PartyPlanSeats.TryGetValue(name, out var candidate) && candidate.Job == Job ? candidate : null;
        var decision = phase switch
        {
            "P2" => Thordan(seat),
            "P3" => Nidhogg(seat),
            "P4" when Managed && Job == 35 && Action.ActionId == 7506 && AtLevel90 &&
                Clock < P4Eyes.DragonsongP4EyesState.DiveAt[^1] + 1.25f => true,
            "P4.5" when Fight.SourceOwnsP1Support && AtLevel90 && Fight.RescueRecipient is { IsCurrent: true } &&
                Action.Key is "FIGHT_OR_FLIGHT" or "REQUIESCAT" or "INNER_RELEASE" =>
                !World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == Boss.SpearOfTheFury && e.Targetable && e.IsAlive()),
            "P6" when TwinBurstAvailable() => false,
            "P7" when Job == 23 && AtLevel90 && Action.Ready &&
                Action.Key is "WANDERERS_MINUET" or "MAGES_BALLAD" or "ARMYS_PAEON" && Model.Readiness.NoActiveSong => false,
            _ => (bool?)null
        };
        if (decision.HasValue) return decision;
        if (phase is "P2" or "P3" or "P5" && Managed && seat?.Actions.Contains(Action.ActionId) != true) return null;
        if (phase == "P3" && ReleaseLateNidhogg(seat)) return false;
        if (phase == "P2" && Job == 22 && Action.ActionId == 16478 && Action.Ready && AtLevel90 &&
            Fight.ThordanBurnRemaining(World) is > .8f and <= 12f) return false;

        var recovery = Recovery;
        if (phase == "P2" && Managed && recovery is { } recast && Clock is { } now && seat != null &&
            CanRecoverThordan(seat, now, recast)) return false;
        if (phase == "P7" && recovery is { } cooldown && deadline is { } end && Clock is { } time && time < end &&
            FinalBurst(raidWindows, time, cooldown, end) is { } final) return final;
        var swordCast = Fight.SourceOwnsActions && Fight.HasFinalRaidPlan90 && Actor is SimPartyNpc && Job == 24 &&
            Action.ActionId == 3571 && recovery.HasValue && DragonsongPartyCombat.Target(World, Actor) is
            { BNpcBaseId: Boss.DragonKingThordan, Casting: { IsCasting: true, ActionId: DragonsongConstants.ActionId.MornAfahsEdge } };
        return PartyPlanHold(phase, Clock, name, Job, Action.ActionId, recovery, swordCast ? deadline : null);
    }

    private bool? Thordan(PartyPlanSeat? seat)
    {
        if (Job == 34 && Action.Key == "MIDARE_SETSUGEKKA" && Managed && AtLevel90 && Fight.UltimateEndSupportPlanned &&
            Fight.ThordanBurnRemaining(World) is { } seconds && World.Children.OfType<SimEnemy>().Any(e =>
                e.BNpcBaseId == Boss.KingThordan && e.IsAlive() && e.Targetable && CanCarrySenToNidhogg(e.Health, e.MaxHealth, seconds)) &&
            World.Party.ActiveMembers().Count(m => m.IsAlive()) == 8) return true;
        if (Job == 25 && Managed && Model.Readiness.UsesLeyLines90)
        {
            if (Action.Key == "MANAFONT" && Fight.ThordanBurnRemaining(World) is > 0 and < 15 &&
                World.Children.OfType<SimEnemy>().Any(e => e.BNpcBaseId == Boss.KingThordan && e.IsAlive() &&
                    e.Targetable && e.Health <= .10m * e.MaxHealth)) return true;
            if (Action.ActionId == CombatDsrLeyLinesRules.Action && Clock >= 148.64f &&
                Model.Cooldowns.Require(Action.CooldownKey).Charges <= 1) return true;
        }
        if (!AtLevel90 || Clock is not { } now) return null;
        if (Fight.UltimateEndSupportPlanned && Fight.ThordanBurnRemaining(World) is > 0 and var remaining)
        {
            if (Managed && (Job == 24 && Action.Key == "AFFLATUS_MISERY" && Model.Readiness.Lilies <= 1 ||
                Job == 23 && Action.Key == "APEX_ARROW") && remaining > 3 && now is >= 148.64f and < 169f) return true;
            var id = Action.ActionId;
            if (P2FinalBurstOpens(Action.Key) is { } opens && (Job == 34 ||
                seat?.Slots.Any(s => s.Phase == "P2" && s.Action == id && s.At >= 148.64f) == true)) return now < opens;
        }
        if (!Managed || now is < 0 or >= 32.1f) return null;
        return (Job, Action.Key) switch
        {
            (34, "IKISHOTEN") or (24, "AFFLATUS_MISERY") => now < 10.5f,
            (34, "HISSATSU_SENEI" or "SHOHA") => now < 12f,
            _ => null
        };
    }

    private bool CanRecoverThordan(PartyPlanSeat seat, float clock, float recast)
    {
        if (Action.ActionId is 16478 or 7387 && clock >= 0 && clock + recast + .8f < PartyPlanDowntime["P2"][0].From)
            return true;
        return Action.ActionId is 85 or 3557 or 7387 && Fight.ThordanBurnRemaining(World) is > 1f and var remaining &&
            RecoverFinalP2Weave(seat, Action.ActionId, clock, remaining, recast);
    }

    private bool? Nidhogg(PartyPlanSeat? seat)
    {
        if (!Managed) return null;
        var id = Action.ActionId;
        if (id == CombatDsrLeyLinesRules.Action && Job == 25 && Model.Readiness.UsesLeyLines90 &&
            Clock is >= 30f and < 86.5f && Model.Cooldowns.Find(Action.CooldownKey) is { Charges: <= 1 }) return true;
        if (!Action.Ready || (Job, Action.Key) is not ((20, "BROTHERHOOD") or (33, "DIVINATION") or (35, "EMBOLDEN")) ||
            !AtLevel90 || Clock is not (>= 69f and < 101f) || seat?.Slots.Any(s => s.Phase == "P3" && s.Action == id) == true)
            return null;
        var window = Fight.BurstWindowState(World);
        return window.Left == 0 && window.UntilNext <= 20f;
    }

    private bool ReleaseLateNidhogg(PartyPlanSeat? seat)
    {
        if (!Managed || !Action.Ready || !AtLevel90 || Clock is not { } now ||
            Fight.NidhoggBurnRemaining(World) is not (> 1.5f and var left)) return false;
        var id = Action.ActionId;
        if (left > 15 && NidhoggPersonalBurstOpen(Job, id, Action.RecastSeconds, now)) return true;
        if (Job != 22) return false;
        if (id == 96) return now > 112.7f;
        if (id is not (3555 or 16480) || seat?.Slots.LastOrDefault(s => s.Phase == "P3" && s.Action == id) is not { } last ||
            now <= last.ClosesAt) return false;
        var world = World;
        return world.Children.OfType<SimEnemy>().Any(e => e.Targetable && e.IsAlive() && e.BNpcBaseId == Boss.Nidhogg &&
            DragonsongPhaseActors.Owns(world, e) && (id == 16480 || left > 5f && e.Health >= 750_000));
    }

    private bool TwinBurstAvailable()
    {
        if (!Managed || !Action.Ready || (Job, Action.ActionId) is not ((21, 7389) or (19, 20 or 7383)) || !AtLevel90 ||
            Fight.Progression is not { IsCurrent: true } twins || Clock is not { } time) return false;
        if (time is not (>= TwinTiming.AkhMornPoolsEndAt and < TwinTiming.Wings2CastAt or
                >= TwinTiming.TouchdownTargetableAt and < TwinTiming.RevengeCastAt) && twins.TwinEnrageRemaining() is not > 8f)
            return false;
        var world = World;
        return world.Children.OfType<SimEnemy>().Where(e => e.IsAlive() && e.Targetable && DragonsongPhaseActors.Owns(world, e) &&
            e.BNpcBaseId is Boss.NidhoggP6 or Boss.HraesvelgrP6).Sum(e => (long)e.Health) >= 800_000;
    }

    private bool? FinalBurst(float[]? windows, float now, float recast, float end)
    {
        var raidBuff = FinalRaidBuff(Action.Key, Fight.SourceOwnsActions && Fight.HasFinalRaidPlan90);
        if (!raidBuff && Action.Key is not ("INNER_RELEASE" or "FIGHT_OR_FLIGHT" or "REQUIESCAT" or "LANCE_CHARGE" or
            "UPHEAVAL" or "ASSIZE" or "RAGING_STRIKES" or "PRESENCE_OF_MIND" or "DRAGONFIRE_DIVE" or "GEIRSKOGUL" or
            "AMPLIFIER" or "BARRAGE" or "SIDEWINDER" or "IKISHOTEN" or "HISSATSU_SENEI")) return null;
        if (raidBuff && windows == null) return true;
        var duration = raidBuff ? 20d : Action.Key switch
        {
            "INNER_RELEASE" or "PRESENCE_OF_MIND" => 15d,
            "FIGHT_OR_FLIGHT" or "LANCE_CHARGE" or "RAGING_STRIKES" => 20d,
            "REQUIESCAT" or "BARRAGE" => 10d,
            _ => 0d
        };
        var actor = Actor;
        var duplicate = Action.Key == "BATTLE_LITANY" && actor is SimPlayer &&
            World.Party.AllMembers().OfType<SimPartyNpc>().Any(member => member.ClassJob == 22);
        if (duplicate && actor.ActiveStatuses.Any(s => s.StatusId == 786 && s.IsActive && s.RemainingTime > 0 &&
            s.SourceObject != actor.GameObjectId)) return true;
        var offset = duplicate ? 20f : 0f;
        var buffs = (windows ?? PlannedBurstWindows("P7")).Select(at => new CombatCooldownPlanner.Window(
            at + offset, at + offset + (windows != null ? 20 : WindowOpen))).ToList();
        if (!raidBuff && Model.BossModWindow?.RaidBuffsLeft is > 0 and var active) buffs.Add(new(now, now + active));
        var plan = CombatCooldownPlanner.Solve(now, recast, end, .7, duration, [new(now, end)], buffs);
        return plan.Uses > 0 && plan.First > now + .05;
    }

    // At most four percent of Thordan remains. Leave two seconds for applications and
    // budget only half a percent per second from the other seven surviving party members.
    internal static bool CanCarrySenToNidhogg(uint hp, uint maxHp, float seconds)
        => hp > 0 && maxHp > 0 && seconds is > 3f and < 16f && hp <= .04 * maxHp && hp <= .005 * maxHp * (seconds - 2f);

    // Preserve one Blackest Night for Heel, Plume and the planned Akh Morn defense.
    // A free Edge consumes Dark Arts instead of the reserved MP.
    internal static bool ReserveDarkKnightShield(string phase, float time, decimal mana, decimal darkArts,
        float[]? towerCasts = null) =>
        mana < 6000 && darkArts <= 0 && (phase switch
        {
            "P2" => time is >= 24f and < 59f or >= 65f and < 84f,
            "P5" => time is >= 123f and < 157f,
            "P6" => time is >= 22f and < 51f or >= 90f and < 118.5f,
            "P7" => towerCasts != null && towerCasts.Any(at => time >= at - 15f && time < at + 9.4f),
            _ => false
        });

    private static class NidhoggBurst
    {
        internal static readonly float ChainAt = PartyPlanSeats["ShieldHealer"].Slots
            .Single(slot => slot.Phase == "P3" && slot.Action == 7436).At;
    }

    internal static bool NidhoggPersonalBurstOpen(byte job, uint action, float recast, float clock)
    {
        // A legal first use one recast before Chain gives the return its full damage
        // sequence in the party buffs. Both uses still need a real available weave.
        if ((job, action) is not ((21, 7389) or (19, 20) or (19, 7383) or (22, 85) or (22, 3555)) || recast != 60f)
            return false;
        var untilChain = NidhoggBurst.ChainAt - clock;
        return untilChain <= recast && untilChain >= recast - 10f || untilChain is <= 0f and >= -10f;
    }

    private static float? P2FinalBurstOpens(string key) => key switch
    {
        "CHAIN_STRATAGEM" or "BATTLE_VOICE" or "PRESENCE_OF_MIND" => 165f,
        "RADIANT_FINALE" or "BATTLE_LITANY" or "FIGHT_OR_FLIGHT" or "INNER_RELEASE" or "LANCE_CHARGE" or "IKISHOTEN" => 166f,
        "RAGING_STRIKES" or "REQUIESCAT" or "GEIRSKOGUL" or "HISSATSU_SENEI" => 167f,
        "BARRAGE" or "SIDEWINDER" or "DRAGONFIRE_DIVE" or "STARDIVER" => 168.5f,
        _ => null,
    };

    private static bool RecoverFinalP2Weave(PartyPlanSeat seat, uint action, float clock, float remaining, float recast)
    {
        var final = seat.Slots.LastOrDefault(slot => slot.Phase == "P2" && slot.Action == action);
        var next = seat.Slots.FirstOrDefault(slot => slot.Phase == "P3" && slot.Action == action);
        return final != null && next != null && clock > final.ClosesAt && recast + .7f <= remaining + next.ClosesAt;
    }
}
