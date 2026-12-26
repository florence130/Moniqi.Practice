using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Top.P3;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Top;

internal partial class TopRun
{
    private readonly Queue<(float Time, uint Health)> femaleHealth = new();
    private float nextSampleAt;
    private float? shortfallSince;
    private double? heldDamagePerSecond;
    private bool resumedOffense;

    private void ResetOffense()
    {
        femaleHealth.Clear();
        nextSampleAt = 0;
        shortfallSince = null;
        heldDamagePerSecond = null;
        resumedOffense = false;
    }

    bool ICombatEncounter90.HoldsOffense(SimCharacter source) =>
        moveParty && openingHealth is > 0 && !enraged && Member(source) == source &&
        currentWorld?.Party.IsBotDriven(source) == true &&
        (CombatAutoStop.Enabled && (heldDamagePerSecond.HasValue || currentWorld.Party.AutoStop.Holding(currentWorld)) ||
         P4?.BelowThreshold == true ||
         P5 is { BelowBlindFaithThreshold: true, FinalRaysComplete: true });

    private void UpdateOffense(SimWorld world)
    {
        if (!moveParty || openingHealth is not > 0 || enraged) return;
        if (P6 != null)
        {
            world.Party.AutoStop.Update(world, P6.Targets() is [var targetBoss] && targetBoss == Boss ? Boss : null,
                TopP6.EnrageAt - P6.Elapsed);
            return;
        }
        var target = (Phase == TopZone.P1 && route != null || Phase == TopZone.P3) ? Boss : null;
        if (Twins is { FirstF.Targetable: false, Limitless: { PassageStarted: true, Enraged: false } } twins)
            target = twins.FirstM;
        if (target == null || !CombatAttackTarget.Available(target)) return;
        var now = world.Events.Elapsed;
        var remaining = Twins?.EnrageIn ?? targetWindowEnd - now;
        var health = target.Health - target.HealthFloor;
        // The first query subscribes this life to confirmed damage. Start
        // observing while it is attackable, before the low-HP decision.
        var estimate = target.EstimatedTargetableSeconds(world.DamageContext, now);
        if (Twins != null && !spentDuringTwins)
            UpdateFemaleForecast(now, remaining, health);

        if (!CombatAutoStop.Enabled) { heldDamagePerSecond = null; return; }
        if (resumedOffense || spentDuringTwins && Twins != null) return;
        if (heldDamagePerSecond is { } rate)
        {
            if (remaining <= 2.5 + 1.3 * health / rate || world.Party.ActiveMembers().Count() < 8)
            {
                heldDamagePerSecond = null;
                resumedOffense = true;
            }
            return;
        }
        if (health > target.MaxHealth * .04 || estimate is not > 0 || world.Party.ActiveMembers().Count() != 8) return;
        var killTime = estimate.Value;
        if (Phase == TopZone.P3 && checkpoint != TopCheckpoint.Monitors)
        {
            var elapsed = TopMonitors.CastAt + TopMonitors.EnrageAt - remaining;
            var damage = target.MaxHealth - target.Health;
            killTime = System.Math.Max(killTime, health * (double)elapsed / damage);
        }
        if (remaining <= 4 + 1.3 * killTime) return;
        heldDamagePerSecond = health / killTime;
        shortfallSince = null;
        femaleHealth.Clear();
    }

    private void UpdateFemaleForecast(float now, float remaining, uint health)
    {
        if (heldDamagePerSecond.HasValue || now < nextSampleAt) return;
        nextSampleAt = now + .25f;
        femaleHealth.Enqueue((now, health));
        while (now - femaleHealth.Peek().Time > 8) femaleHealth.Dequeue();
        var first = femaleHealth.Peek();
        var duration = now - first.Time;
        var behind = Twins?.Limitless?.MemoryResolved == true && duration >= 4 &&
            health * duration > (first.Health - (double)health) * (remaining - .5);
        shortfallSince = behind ? shortfallSince ?? now : null;
    }

    private LimitBreakAim? FemaleLimitBreak(SimWorld world, SimCharacter actor)
    {
        var bars = world.Party.LimitBreak.FilledBars;
        if (bars == 0 || spentDuringTwins || shortfallSince is not { } since || world.Events.Elapsed - since < 1 ||
            Twins is not { FirstM: { Targetable: true } female, FirstF.Targetable: false,
                Limitless: { MemoryResolved: true, Enraged: false }, EnrageIn: <= 11.5f } twins ||
            world.Party.AllMembers().Any(world.Party.IsUsingLimitBreak)) return null;
        // A burst can make the rescue unnecessary between samples. Recheck
        // at submission without restarting the long observation on each hit.
        if (female.EstimatedTargetableSeconds(world.DamageContext, world.Events.Elapsed) is { } quick &&
            quick <= twins.EnrageIn - 1) return null;
        bool CanReach(SimCharacter? member)
        {
            if (member?.Proxy is not { } proxy || !member.IsAlive() || member.ActionsLocked ||
                member.HasTravelToDestination || member is SimPartyNpc { AiEnabled: false } ||
                !world.Party.IsBotDriven(member) || !CombatAttackTarget.InRange(member, female, LimitBreakHandler.MeleeThreeRange))
                return false;
            var action = LimitBreakHandler.ActionId(proxy.ClassJob, bars);
            return LimitBreakHandler.IsMeleeDamage(action) && Natives.Data.Action(action) is { } row &&
                twins.EnrageIn > row.CastSeconds + SimParty.MeleeLimitBreakDelay + .5f;
        }
        var first = world.Party.GetByJobSeat(MeleeDpsA);
        if (CanReach(first)) return actor == first ? new(female, RequiredBars: bars) : null;
        return actor == world.Party.GetByJobSeat(MeleeDpsB) && CanReach(actor)
            ? new(female, RequiredBars: bars) : null;
    }
}
