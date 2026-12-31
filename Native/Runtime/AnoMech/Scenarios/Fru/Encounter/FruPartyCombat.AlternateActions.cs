using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed partial class FruPartyCombat
{
    private readonly record struct AlternateHolds(bool ClosingJoint, bool HoldBard, bool SaveIre,
        (double TargetableFor, double HiddenFor)? Intermission, float UntilAddle, string[]? DragoonPriority, bool AlignDragoon);

    private AlternateHolds PlanAlternateHolds(AlternateTurn turn, AlternateTiming timing)
    {
        var actor = turn.Actor;
        var target = turn.Target;
        var model = turn.Model;
        var seat = turn.Seat;
        var now = turn.Now;
        bool closingJoint = turn.Bard && phase == EdenPhase.Both && now - entered >= 140f;
        bool holdBard = closingJoint && ReserveForPandora || turn.Bard && phase == EdenPhase.Pandora &&
            timing.LiveBurstLeft <= 0 && !PandoraWeaveOpen(partyBurstWindows, now - entered);
        bool saveIre = model.JobRotationProfile == CombatJobActionPolicy.Viper100 &&
            encounter is IFruCombatTimeline { SaveForPandora: true };
        var nextIntermission = target != null && encounter.DamageTargets.Count == 1 ? encounter.NextIntermission(target) : null;
        float untilAddle = actor is SimPartyNpc && Rotation(seat) == PartyRole.CasterDps && phase is EdenPhase.Oracle or EdenPhase.Both
            ? UntilAssignedAddle(phase, seat, (now - entered) * 1000, CombatInputs(), cursor) : 0;
        var dragoonPriority = model.JobRotationProfile == CombatJobActionPolicy.Dragoon100 && target != null
            ? DragoonPriority(actor, target, model, now) : null;
        // On the P1 pull the first dive already overlaps the opening buffs.
        // The return after Diamond Dust can put the entire dive sequence ahead of them.
        bool alignDragoon = phase == EdenPhase.Usurper && model.JobRotationProfile == CombatJobActionPolicy.Dragoon100 &&
            FruDragoonPlayer.WaitForPartyBurst(timing.Burst, nextIntermission);
        return new(closingJoint, holdBard, saveIre, nextIntermission, untilAddle, dragoonPriority, alignDragoon);
    }

    private CombatJobModelAction? ChooseAlternateHeal(AlternateTurn turn, AlternateTiming timing,
        Func<CombatJobModelAction, bool> held, out SimCharacter? recipient)
    {
        recipient = null;
        var actor = turn.Actor;
        var injured = world.Party.ActiveMembers().Where(member => member.MaxHealth > 0 && member.Health > 0 &&
            (ulong)member.Health * 4 < (ulong)member.MaxHealth * 3 && CombatAttackTarget.InRange(actor, member, 30))
            .OrderBy(member => (double)member.Health / member.MaxHealth).ToArray();
        if (injured.Length == 0) return null;
        // A spread can put every injured member outside a self-centred heal.
        bool missesGroup = false;
        bool Unusable(CombatJobModelAction candidate)
        {
            if (held(candidate) || CastNeedsMovement(turn, timing, candidate)) return true;
            if (!candidate.AoeHeal || Metadata(actor, candidate.ActionId) is not { EffectRange: > 0 } area ||
                injured.Any(member => CombatAttackTarget.InRange(actor, member, area.EffectRange))) return false;
            missesGroup = true;
            return true;
        }
        var heal = CombatJobActionPolicy.HealInjury(turn.Model, injured.Length, Unusable);
        if (heal == null && missesGroup) heal = CombatJobActionPolicy.HealInjury(turn.Model, 1, Unusable);
        if (heal != null) recipient = heal.AoeHeal ? actor : injured[0];
        return heal;
    }

    private bool HitsTwoOriginals(AlternateTurn turn, uint action)
    {
        var actor = turn.Actor;
        if (turn.Target is not { } target || turn.Enemies.Count < 2 || Metadata(actor, action) is not { } row ||
            Natives.Data.Action(action) is not { EffectRange: > 0 } shape) return false;
        return turn.Enemies.Any(other => !ReferenceEquals(other, target) && CombatAttackTarget.Available(other) &&
            encounter.CanApplyPartyDamage(world, actor, other, action, world.DamageContext) &&
            PlayerTargeting.SecondaryHit((byte)shape.CastType, shape.EffectRange, shape.XAxisModifier, row.Range == 0,
                actor.Position, actor.Rotation, target.Position, other.Position, other.HitboxRadius));
    }

    private CombatJobModelAction? ChooseAlternateAttack(AlternateTurn turn, AlternateTiming timing, AlternateHolds holds,
        Func<CombatJobModelAction, bool> held)
    {
        var actor = turn.Actor;
        var model = turn.Model;
        if (turn.Painter && turn.Original == null)
            return CombatJobActionPolicy.PreparePictomancerCanvas(model, candidate => held(candidate) || CastNeedsMovement(turn, timing, candidate));
        if (turn.ReturnsIn is { } remaining)
            return CombatJobActionPolicy.PrepareTargetReturn(model, remaining, a => holds.SaveIre && a.ActionId == 34647 || held(a));
        bool HitsBoth(uint action) => HitsTwoOriginals(turn, action);
        if (turn.Bard)
            return CombatBardSongPolicy.Select(CombatBardSongPolicy.Level100, model, turn.Original, id => Metadata(actor, id),
                candidate => held(candidate) || holds.HoldBard && PandoraBardBurst(candidate.ActionId),
                spendBeforeDowntime: holds.Intermission is { TargetableFor: > .8 and <= 3.2 },
                hitsTwoTargets: phase == EdenPhase.Both ? HitsBoth : null,
                partyBurst: holds.ClosingJoint || phase == EdenPhase.Pandora ? null : timing.Burst,
                intermission: holds.Intermission,
                spendBeforeEnrage: holds.ClosingJoint && !holds.HoldBard ||
                    turn.Target?.Casting.ActionId is 40128 or 40224 or 40259 or 40300 or 40245 or 40305 or 40327 ||
                    encounter is IFruCombatTimeline { TimeUntilPandoraRelease: > 0 });
        return CombatJobActionPolicy.Select(model.Snapshot.GetProperty("job").GetString()!, model, turn.Original!, id => Metadata(actor, id),
            candidate => held(candidate) || CastNeedsMovement(turn, timing, candidate) || ReserveAlternateAction(turn, holds, candidate),
            priorityOverride: holds.DragoonPriority,
            actionQueryProfile: model.JobRotationProfile == CombatJobActionPolicy.Machinist100
                ? CombatJobModelBridge.RangedPriority100 : model.EnrageQueryProfile100,
            gcdAware: true, moving: actor.IsForcedMoving || !turn.Samurai && !timing.MobileCast && actor.NeedsCastTravel,
            targetLifetime: timing.Lifetime, secondTargetIn: (encounter as IFruCombatTimeline)?.TimeUntilSecondOriginal,
            partyBurst: timing.Burst, enrageReleaseIn: timing.TerminalEnrage,
            hitsTwoOriginals: phase == EdenPhase.Both ? HitsBoth : null, stationaryCastWindow: timing.StationaryCastWindow);
    }

    private bool ReserveAlternateAction(AlternateTurn turn, AlternateHolds holds, CombatJobModelAction candidate)
    {
        var id = candidate.ActionId;
        var actor = turn.Actor;
        var target = turn.Target;
        var now = turn.Now;
        if (CrowdsAddle(holds.UntilAddle, candidate) || holds.AlignDragoon && id is 85 or 3555 ||
            HoldIceGeirskogul(phase, now - entered, id) || holds.SaveIre && id == 34647 || HoldSummonerDash(actor, candidate.Key))
            return true;
        if (target != null && CombatNavigationActions.BlocksTargetedGapCloser(id, turn.MeleeRole,
            actor.Position, actor.HitboxRadius, target.Position, target.HitboxRadius, actor.MoveDestination,
            actor.IsForcedMoving || actor.NeedsCastTravel || FruPositioning.MechanicOwnsMovement(actor) || HoldIceMovement(turn, target, id),
            actor.PlannedDepartureAt, now, holdRangedPosition: true)) return true;
        var profile = turn.Model.JobRotationProfile;
        if (profile == CombatJobActionPolicy.Dragoon100 && candidate.Key is "HIGH_JUMP" or "DRAGONFIRE_DIVE" or "STARDIVER" &&
            (actor.IsForcedMoving || actor.NeedsCastTravel || CombatNavigationActions.DragoonJumpCrossesDeparture(candidate.Key, actor.PlannedDepartureAt, now)))
            return true;
        if (profile == CombatRedMageActionPolicy.Level100 && id == 7527 && target != null)
            return actor.MoveDestination is { } destination && Vector3.Distance(destination, target.Position) - actor.HitboxRadius - target.HitboxRadius > 2.92f ||
                actor.PlannedDepartureAt is { } departure && departure - now < 4.4f;
        return profile is CombatJobActionPolicy.Dragoon100 or CombatJobActionPolicy.Summoner100 &&
            Metadata(actor, id) is { CanTargetHostile: true } attack && target != null && !CombatAttackTarget.InRange(actor, target, attack.EffectiveRange);
    }

    // After the rays, a stationary dragoon at the exposed Veil can spend the earned dive.
    private bool HoldIceMovement(AlternateTurn turn, SimEnemy target, uint action) => phase == EdenPhase.Ice &&
        (action != 16480 || target.BNpcBaseId != (uint)EdenActor.Veil || HoldDragoonDive("STARDIVER") ||
         !DragoonWindow(target, turn.Actor).CanWeave(16480, CombatJobActionPolicy.GcdRemaining(turn.Model)));
}
