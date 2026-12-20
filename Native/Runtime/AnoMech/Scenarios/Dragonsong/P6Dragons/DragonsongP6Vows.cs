using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;
using static AnoMech.Scenarios.Dragonsong.P6Dragons.DragonsongP6State;

namespace AnoMech.Scenarios.Dragonsong.P6Dragons;

// Mortal Vow survives the two drill boundaries. A new pull always has a new state.
internal sealed class DragonsongP6Vows
{
    private const ushort VowParam = 0xFFA1;
    internal const float TickSeconds = 3f;
    internal const double TickFraction = .05;
    internal const double TickVariance = .05;
    private sealed record Application(SimCharacter Holder, long Life, SimStatus Status, float FirstTick, float PassAtTime)
    {
        internal int Ticks;
        internal bool Attempted;
        internal bool SameLife => Holder.IsAlive() && Holder.LifeRevision == Life;
    }

    internal sealed class VowEffect : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            // The application is targeted. A pass rolls once among eligible
            // receivers in the actual splash, without preferring the AI's plan.
            var eligible = hits.Where(m => m.IsAlive() && !ctx.IsKilled(m) && !m.HasStatus(StatusId.MortalAtonement)).ToArray();
            var receiver = ctx.Action.ActionId == ActionId.MortalVowApply ? ctx.Target :
                eligible.Length > 1 ? eligible[ctx.World!.Rng.Next(eligible.Length)] : eligible.FirstOrDefault();
            if (receiver != null && eligible.Contains(receiver))
                ctx.AddImpactStatus(receiver, StatusId.MortalVow, VowSeconds, VowParam);
        }
    }

    private Application? active;
    private ActionResolved? pending;
    private float phaseOrigin;
    private bool earlyPass;
    private bool ended;
    internal bool DarkEnraged { get; private set; }
    internal bool LightEnraged { get; private set; }

    internal static SimStatus? VowOn(SimCharacter member) =>
        member.ActiveStatuses.FirstOrDefault(s => s.StatusId == StatusId.MortalVow);

    // A late block transition moves the choreography clock, but never extends
    // the status. Expose that same deadline to the movement plan on entry.
    internal float? CarriedPassAt => !earlyPass && active is { SameLife: true, Status.IsActive: true } vow
        ? vow.PassAtTime - phaseOrigin : null;

    internal void EnterBlock(SimWorld world, float clock)
    {
        phaseOrigin = world.Events.Elapsed - clock;
        pending = null;
        if (!ended && DragonsongFight.Of(world) is { Phase: "P6" } &&
            active is { SameLife: true, Status: { IsActive: true, DamageOrigin: { } origin } } vow)
            origin.ContinueInto(world, vow.Status);
    }

    internal void Restore(SimCharacter? holder, float remaining, float nextPass)
    {
        if (holder?.AddStatusParam(StatusId.MortalVow, VowParam, remaining) is { } status)
            active = new(holder, holder.LifeRevision, status, float.PositiveInfinity, phaseOrigin + nextPass);
    }

    internal void Resolved(ActionResolved hit)
    {
        if (!ended && hit.Action.ActionId is ActionId.MortalVowApply or ActionId.MortalVowPass)
            pending = hit;
    }

    internal void Released(SimWorld world, ActionReleased release)
    {
        if (ended || release.Sequence == 0 || pending is not { } hit || hit.ExecutionId != release.ExecutionId ||
            !ReferenceEquals(hit.Caster, release.Caster)) return;
        pending = null;
        if (release.Action.ActionId == ActionId.MortalVowPass && !hit.Hits.Any(m =>
            m.IsAlive() && !hit.Killed.Contains(m) && !m.HasStatus(StatusId.MortalAtonement)))
        {
            LoseVow(world);
            return;
        }
        foreach (var member in hit.Hits)
        {
            if (member.FindStatus(StatusId.MortalVow, release.Caster.GameObjectId) is not { } status) continue;
            // Mistaken extra soakers are penalised only for an actual release.
            foreach (var extra in hit.TargetSnapshots ?? [])
                if (extra.Actor != member && extra.IsCurrent && !hit.Killed.Contains(extra.Actor))
                    extra.Actor.AddStatus(StatusId.Suppuration, 120f)?.ShownAsFrom(release.Caster);
            var first = TickSeconds * (MathF.Floor(release.WorldTime / TickSeconds) + 1);
            var next = release.WorldTime + VowSeconds;
            if (!earlyPass)
                foreach (var at in PassAt)
                    if (MathF.Abs(phaseOrigin + at - next) < .25f) next = phaseOrigin + at;
            active = new(member, member.LifeRevision, status, first, next);
            return;
        }
        // Missing status readback is a transport diagnostic, not a missed handoff.
        world.ReportUnconfirmedHit(release.Action.ActionId, release.Caster, "Mortal Vow grant was not confirmed");
    }

    private void Pass(SimWorld world, Application vow, SimEnemy? helper)
    {
        if (vow.Attempted || helper is not { IsActive: true } || !world.Party.AllMembers().Contains(vow.Holder)) return;
        vow.Attempted = true;
        helper.SetPosition(new Placement(DragonsongHelpers.Flat(vow.Holder.Position), 0));
        helper.Cast(DragonsongActions.PassMortalVow(vow.Holder) with
        {
            OnNativeRelease = _ =>
            {
                active = null;
                vow.Status.Despawn();
                if (vow.SameLife) vow.Holder.AddStatus(StatusId.MortalAtonement, AtonementSeconds);
            },
        });
    }

    internal void Tick(SimWorld world, SimEnemy? helper)
    {
        if (ended || active is not { } vow) return;
        // A death detonates at the holder's last position. Subsequent handoffs
        // follow the new application instead of the original planned timeline.
        if (vow.Holder.Dead && vow.Holder.LifeRevision == vow.Life + 1 &&
            vow.Status.LastLossReason == StatusLossReason.Died)
        {
            earlyPass = true;
            Pass(world, vow, helper);
            return;
        }
        if (!vow.SameLife || !vow.Status.IsActive && vow.Status.LastLossReason != StatusLossReason.Expired)
        {
            LoseVow(world);
            return;
        }
        if (world.Events.Elapsed >= vow.PassAtTime)
        {
            Pass(world, vow, helper);
            return;
        }
        if (!vow.Status.IsActive || world.Numbers?.ConfirmsIncomingDamage != true ||
            vow.Status.DamageOrigin is not { } origin) return;
        // The three clears show a three-second clock and a median close to
        // five percent of max HP including absorbed damage. Tick phase is estimated.
        while (vow.SameLife && vow.Status.IsActive && world.Events.Elapsed >= vow.FirstTick + TickSeconds * vow.Ticks)
        {
            var roll = 1 + TickVariance * (2 * world.Stream("dsr-mortal-vow-damage").NextDouble() - 1);
            var amount = (uint)Math.Round(vow.Holder.MaxHealth * TickFraction * roll);
            origin.ApplyTick(world, vow.Status, vow.Ticks++, amount, DamageKind.Magic, "灭杀的誓言持续伤害");
        }
    }

    private void LoseVow(SimWorld world)
    {
        active = null;
        if (DarkEnraged || ended) return;
        DarkEnraged = true;
        world.Announce("灭杀的誓言消失，尼德霍格狂暴。");
    }

    internal void BreakSolemnVow(SimWorld world, SimEnemy? light)
    {
        if (LightEnraged || ended) return;
        LightEnraged = true;
        light?.RemoveStatus(StatusId.SolemnVow);
        world.Announce("圣龙杀死了队员，不杀的誓言解除。");
    }

    internal void End(SimWorld world)
    {
        ended = true;
        active = null;
        pending = null;
        foreach (var member in world.Party.AllMembers())
        {
            VowOn(member)?.Despawn();
            member.RemoveStatus(StatusId.MortalAtonement);
            member.RemoveStatus(StatusId.Suppuration);
        }
    }
}
