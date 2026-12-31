using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private readonly record struct AlternateTurn(SimCharacter Actor, PartyRole Seat, CombatJobModelBridge Model, float Now,
        IReadOnlyList<SimEnemy> Enemies, SimEnemy? Target, CombatActorToken? Original, double? ReturnsIn, bool MeleeRole, uint BasicAttack)
    {
        internal bool Bard => Actor.Proxy!.ClassJob == 23;
        internal bool Painter => Model.JobRotationProfile == CombatJobActionPolicy.Pictomancer100;
        internal bool Samurai => Model.JobRotationProfile == CombatJobActionPolicy.Samurai100;
        internal bool Healing => Model.JobRotationProfile is CombatJobActionPolicy.Astrologian100 or CombatJobActionPolicy.Sage100;
        internal bool CanPlan => Bard || Painter || Healing || Original != null || ReturnsIn != null;
    }

    private readonly record struct AlternateTiming((float Left, float UntilNext) Burst, float LiveBurstLeft, float? PandoraRelease,
        double? TerminalEnrage, double? Lifetime, float? Blastburn, bool MobileCast, double? StationaryCastWindow);

    private AlternateTurn AlternateTarget(SimCharacter actor, PartyRole seat, CombatJobModelBridge model, float now)
    {
        var enemies = encounter.DamageTargets;
        var role = Rotation(seat);
        bool meleeRole = role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;
        bool preferMelee = meleeRole || CombatJobActionPolicy.RequiresMeleeTarget(model);
        var preferred = phase == EdenPhase.Ice ? null : enemies.MaxBy(enemy => enemy.Health);
        var target = phase == EdenPhase.Ice ? FruIceSequence.AttackTarget(seat, actor, enemies) :
            (preferMelee ? CombatAttackTarget.FirstReachable(actor, enemies, 3, preferred) : null) ??
            CombatAttackTarget.FirstReachable(actor, enemies, meleeRole ? 20 : 25, preferred);
        uint basicAttack = actor.Proxy!.ClassJob switch
        {
            20 => 36945, 21 => 31, 33 => 25871, 37 => 16137, 40 => 24312, 22 => 75, 23 => 16495,
            25 => 3577, 27 => 3579, 31 => 7411, 34 => 36963, 35 => 37004, 41 => 34606, 42 => 34650, _ => 0
        };
        CombatActorToken? original = null;
        if (target != null && CombatAttackTarget.Available(target) &&
            encounter.CanApplyPartyDamage(world, actor, target, basicAttack, world.DamageContext))
            transport.TryBind(target, out original);
        var returnsIn = original == null ? AlternateReturnTime(model.JobRotationProfile, meleeRole) : null;
        return new(actor, seat, model, now, enemies, target, original, returnsIn, meleeRole, basicAttack);
    }

    private double? AlternateReturnTime(string? profile, bool meleeRole)
    {
        if (encounter is not IFruCombatTimeline timeline) return null;
        // The last free input precedes the fusion stun. Pandora cannot be attacked during it.
        if (profile == CombatJobActionPolicy.BlackMage100)
            return timeline.JointVictoryBeforeStun ? FruJointSequence.FusionStunDuration :
                timeline.TimeUntilOriginalsReturn ?? timeline.TimeUntilSingleOriginalReturn;
        if (!meleeRole && profile != CombatJobActionPolicy.Machinist100) return null;
        return timeline.TimeUntilOriginalsReturn ?? (profile is CombatJobActionPolicy.Samurai100 or
            CombatJobActionPolicy.Machinist100 or CombatJobActionPolicy.Viper100 ? timeline.TimeUntilSingleOriginalReturn : null);
    }

    private static float LiveBurstRemaining(SimCharacter actor, SimEnemy? target)
    {
        float liveBurstLeft = 0f;
        foreach (var status in actor.ActiveStatuses)
            if (status.IsActive && status.RemainingTime > 4f &&
                status.StatusId is 1822 or 2599 or 1297 or 141 or 2964 or 786 or 3685 or 2703 or 1185 or 1878)
                liveBurstLeft = Math.Max(liveBurstLeft, status.RemainingTime);
        if (target?.ActiveStatuses.FirstOrDefault(s => s.IsActive && s.StatusId is 1221 or 3849 && s.RemainingTime > 4f) is { } bossRaidDebuff)
            liveBurstLeft = Math.Max(liveBurstLeft, bossRaidDebuff.RemainingTime);
        return liveBurstLeft;
    }

    private AlternateTiming PlanAlternateWindow(AlternateTurn turn)
    {
        var actor = turn.Actor;
        var target = turn.Target;
        var now = turn.Now;
        var model = turn.Model;
        var burst = CombatRaidBurstPlanner.WindowState(partyBurstWindows, now - entered);
        var liveBurstLeft = LiveBurstRemaining(actor, target);
        if (liveBurstLeft > burst.Left) burst = (liveBurstLeft, 0f);
        var enrageReleaseIn = (encounter as IFruCombatTimeline)?.TimeUntilPandoraRelease;
        var castLeft = target == null ? (float?)null : target.Casting.Total * (1 - target.Casting.Progress);
        double? terminalEnrageIn = enrageReleaseIn ?? (target?.Casting.ActionId is 40128 or 40224 or 40259 or 40300 or 40245 or 40305
            ? castLeft : null);
        bool raidBuffProvider = turn.Painter || model.JobRotationProfile is CombatJobActionPolicy.Summoner100 or
            CombatJobActionPolicy.Monk100 or CombatJobActionPolicy.Astrologian100 or CombatJobActionPolicy.Dragoon100;
        var lifetime = AlternateLifetime(turn, raidBuffProvider, enrageReleaseIn, castLeft);
        // Arriving at the tower approach ends navigation, but the fire sword still forces movement.
        var blastburnIn = actor is SimPartyNpc && model.JobRotationProfile == CombatJobActionPolicy.BlackMage100
            ? (encounter as IFruCombatTimeline)?.TimeUntilTowerBlastburn : null;
        var mobileCast = CanCastWhileSteering(actor);
        double? stationaryCastWindow = null;
        if (model.JobRotationProfile == CombatJobActionPolicy.BlackMage100 && !mobileCast)
        {
            if (actor.PlannedDepartureAt is { } departure)
                stationaryCastWindow = Math.Max(0, departure - now) + Plugin.Config.CastInterruptThreshold;
            if (blastburnIn is { } knockback)
                stationaryCastWindow = Math.Min(stationaryCastWindow ?? double.PositiveInfinity,
                    knockback + Plugin.Config.CastInterruptThreshold);
            if (actor.NeedsCastTravel || actor.IsForcedMoving)
                stationaryCastWindow = Math.Min(stationaryCastWindow ?? double.PositiveInfinity,
                    actor.CastMoveBudget(now) + Plugin.Config.CastInterruptThreshold);
        }
        var horizon = target != null ? encounter.TargetableFor(target) ?? lifetime ?? enrageReleaseIn : enrageReleaseIn ?? lifetime;
        if (target?.Casting.ActionId is 40128 or 40224 or 40245 or 40305)
            horizon = Math.Min(horizon ?? double.PositiveInfinity, target.Casting.Total * (1 - target.Casting.Progress));
        var policyLifetime = raidBuffProvider && phase == EdenPhase.Both && target?.Casting.ActionId is 40245 or 40305 &&
            encounter is IFruCombatTimeline { NeedsJointEnrageBurst: false } ? null : lifetime ?? horizon;
        var castBudget = mobileCast ? float.MaxValue : stationaryCastWindow is { } window
            ? (float)Math.Max(0, window - Plugin.Config.CastInterruptThreshold)
            : actor.IsForcedMoving || !turn.Samurai && actor.NeedsCastTravel ? 0f : float.MaxValue;
        model.BossModWindow = new(
            DowntimeIn: horizon is { } d && double.IsFinite(d) ? (float)Math.Max(0, d) : float.MaxValue,
            MaxCastTime: castBudget,
            Phase: phase.ToString(),
            Now: now,
            PhaseElapsed: now - entered,
            RaidBuffsLeft: burst.Left,
            RaidBuffsIn: burst.UntilNext);
        return new(burst, liveBurstLeft, enrageReleaseIn, terminalEnrageIn, policyLifetime, blastburnIn, mobileCast, stationaryCastWindow);
    }

    // Joint enemies are fought to zero. The earlier Usurper and Oracle end at an HP check.
    private double? AlternateLifetime(AlternateTurn turn, bool raidBuffProvider, float? release, float? castLeft)
    {
        var target = turn.Target;
        if (raidBuffProvider)
            return encounter is IFruCombatTimeline { NeedsJointEnrageBurst: true } && target?.Casting.ActionId is 40245 or 40305
                ? castLeft : release;
        return turn.Model.JobRotationProfile switch
        {
            CombatJobActionPolicy.Samurai100 when phase is EdenPhase.Both or EdenPhase.Pandora =>
                release ?? target?.EstimatedTargetableSeconds(world.DamageContext, turn.Now),
            CombatJobActionPolicy.Viper100 when phase == EdenPhase.Pandora =>
                release ?? target?.EstimatedTargetableSeconds(world.DamageContext, turn.Now),
            CombatJobActionPolicy.Viper100 when target?.Casting.ActionId is 40245 or 40305 => castLeft,
            CombatJobActionPolicy.BlackMage100 when target != null =>
                target.Casting.ActionId == 40224 ? castLeft : encounter.TargetableFor(target) ?? release,
            CombatJobActionPolicy.Machinist100 => release ?? (target == null ? null : encounter.TargetableFor(target)) ??
                (phase == EdenPhase.Both ? target?.EstimatedTargetableSeconds(world.DamageContext, turn.Now) : null),
            _ => null
        };
    }

    private bool CastNeedsMovement(AlternateTurn turn, AlternateTiming timing, CombatJobModelAction candidate)
    {
        if (!turn.Healing && !turn.Painter && !turn.Samurai && turn.Model.JobRotationProfile is not
            (CombatJobActionPolicy.BlackMage100 or CombatJobActionPolicy.Summoner100)) return false;
        var actor = turn.Actor;
        var seconds = candidate.CastSeconds;
        if (seconds > 0 && !CanCastWhileSteering(actor) && (actor.IsForcedMoving || !actor.CastFitsBeforeDeparture(turn.Now, seconds) ||
            timing.Blastburn is { } push && seconds > push + Plugin.Config.CastInterruptThreshold ||
            actor.NeedsCastTravel && !CanPauseForCast(actor, turn.Now, seconds))) return true;
        return candidate.ActionId switch
        {
            34675 => actor.IsForcedMoving || actor.MoveDestination is { } destination &&
                !CombatJobActionPolicy.InsidePictomancerLandscape(destination, actor.Position),
            CombatDsrLeyLinesRules.Action or CombatDsrLeyLinesRules.Retrace => !actor.ReadyForLeyLines(turn.Now),
            _ => false
        };
    }
}
