using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using Actions = AnoMech.Scenarios.Dragonsong.P1Knights.DragonsongP1Actions;

namespace AnoMech.Scenarios.Dragonsong.P1Knights;

public sealed partial class DragonsongP1KnightsScenario
{
    private EventScheduler.Scope? mechanics, ending;
    private bool healthGated, steelStarted, cleared, failed;
    private readonly HashSet<SimEnemy> subdued = [];
    // BossMod DSW1: the first defeated knight starts the survivor's three-second enrage.
    private static readonly EnemyAction BrightbladesSteel = new(25292)
    {
        Cast = new() { ListSelf = true },
    };
    private static readonly EnemyAction BullsSteel = BrightbladesSteel with { ActionId = 25293 };

    public bool CanComplete => !PreparationPending && !PreparationFailed &&
        (healthGated ? cleared && !failed : mechanics?.IsEmpty != false);
    public bool FreezeOnPartyDeath => !healthGated || !failed;

    private void ResetProgression()
    {
        mechanics?.Dispose();
        ending?.Dispose();
        ending = world.Events.CreateScope();
        subdued.Clear();
        healthGated = DragonsongFight.Of(world)?.Phase == "P1";
        steelStarted = cleared = failed = false;
    }

    public void OnDamageApplied(DamageApplied damage)
    {
        if (!healthGated || failed || cleared || damage.Context != world.DamageContext
            || damage.Target.Actor is not SimEnemy knight
            || (knight != adelphel && knight != grinnaux) || subdued.Contains(knight)
            || !knight.IsActive || !knight.IsAlive() || knight.Health != 1
            || damage.HealthAfter != 1 || damage.HealthBefore <= 1
            || damage.ActualDelta != damage.HealthBefore - 1
            || knight.Proxy is not { Exists: true } target
            || target.EntityId != damage.Target.EntityId || target.GameObjectId.Id != damage.Target.GameObjectId
            || damage.Source is not { } source
            || !world.Party.AllMembers().Any(member => ReferenceEquals(member, source.Actor)
                && member.Proxy is { Exists: true } proxy && proxy.EntityId == source.EntityId
                && proxy.GameObjectId.Id == source.GameObjectId)) return;

        subdued.Add(knight);
        knight.CancelCast(CastCancelReason.Cancelled);
        knight.Follow(null);
        knight.StopMoving();
        knight.SetTargetable(false);
        if (subdued.Count == 1) BeginSteel();
        else
        {
            ending?.Dispose();
            ending = world.Events.CreateScope();
            foreach (var actor in new[] { adelphel, grinnaux, charibert })
            {
                actor?.CancelCast(CastCancelReason.Cancelled);
                actor?.FadeOut();
            }
            // DSW1's Pure of Heart opens 4s after both knights are subdued, then casts at +4.1s.
            ending.Run(() => world.Events.Add(4f, () => cleared = true));
        }
    }

    private void BeginSteel()
    {
        if (steelStarted || failed || cleared) return;
        steelStarted = true;
        mechanics?.Dispose();
        foreach (var actor in new[] { adelphel, grinnaux, charibert })
        {
            actor?.CancelCast(CastCancelReason.Cancelled);
            actor?.Follow(null);
            actor?.StopMoving();
        }
        ending?.Run(() =>
        {
            if (adelphel is { } sword && !subdued.Contains(sword)) sword.Cast(BrightbladesSteel);
            if (grinnaux is { } axe && !subdued.Contains(axe)) axe.Cast(BullsSteel);
        });
    }

    public void OnActionReleased(ActionReleased release)
    {
        if (release.Sequence != 0 && release.Caster == adelphel && release.Action.ActionId == ActionId.ShiningBlade)
            state.FirstChargeReleased = true;
        if (healthGated && !failed && !cleared && release.Sequence != 0 && release.Caster == adelphel &&
            release.Action.ActionId == ActionId.Execution)
            state.ExecutionReleased = true;
        if (!healthGated || cleared || release.Sequence == 0
            || release.Action.ActionId is not (25292 or 25293)
            || release.Caster is not SimEnemy knight || (knight != adelphel && knight != grinnaux)
            || subdued.Contains(knight) || knight.Casting.ActionExecutionId != release.ExecutionId
            || DragonsongFight.Of(world)?.GrantP1Steel(world, knight) is not { } current) return;
        if (!failed)
        {
            failed = true;
            world.Fail("P1: both knights were not subdued before Steel; the survivors recover and continue their enrage attacks.");
        }
        ending?.Run(() =>
        {
            world.Events.Add(.534f, () =>
            {
                if (!current()) return;
                DragonsongFight.Of(world)?.ApplyP1SteelRecovery(world, knight);
            });
            // The retained retail Grinnaux auto snapshots before the +.534 boost, while
            // Steel's presentation lock is still active. This exception is only that first auto.
            var firstAxeAuto = knight == grinnaux;
            world.Events.Add(firstAxeAuto ? .134f : .847f, () => EnrageAutoAttack(knight, current, firstAxeAuto));
            world.Events.Add(2.14f, () => EnrageRaidwide(knight, current));
        });
    }

    private void EnrageAutoAttack(SimEnemy knight, System.Func<bool> current, bool firstAxeAuto = false)
    {
        if (!current() || !world.Party.AllMembers().Any(m => m.IsAlive())) return;
        if (!knight.IsCasting && (firstAxeAuto || !knight.AnimationLock))
        {
            var role = knight == adelphel ? Core.Game.Party.PartyRole.OffTank : Core.Game.Party.PartyRole.MainTank;
            var target = world.Party.Get(role);
            if (!target.IsAlive()) target = world.Party.AllMembers().FirstOrDefault(m => m.IsAlive());
            if (target != null)
            {
                knight.SetTarget(target, follow: true);
                knight.TryResolveAndReleaseNow(knight == adelphel ? Actions.AdelphelAttack : Actions.GrinnauxAttack, target);
            }
        }
        world.Events.Add(3.03f, () => EnrageAutoAttack(knight, current));
    }

    private void EnrageRaidwide(SimEnemy knight, System.Func<bool> current)
    {
        if (!current() || !world.Party.AllMembers().Any(m => m.IsAlive())) return;
        knight.Cast(knight == adelphel ? Actions.HoliestOfHoly : Actions.FaithUnmoving);
        world.Events.Add(6.1f, () => EnrageRaidwide(knight, current));
    }
}
