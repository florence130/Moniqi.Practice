using System.Collections.Generic;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    private const ushort LuminousAetheroplasm = 706;
    private const float DollSpeed = 4.5f;

    private sealed class Doll(SimEnemy actor)
    {
        internal SimEnemy Actor => actor;
        internal SimCharacter? Owner { get; private set; }
        private uint pendingAction;
        private float waitUntil;

        // A projectile can still be travelling when the next GCD opens. Below
        // half health, wait briefly for the handler's actual hit before committing
        // another attack. A miss or cancelled target must never stall the rotation.
        internal void Released(uint action, float now)
        {
            if (actor.Health * 2UL >= actor.MaxHealth) return;
            pendingAction = action;
            waitUntil = now + 1.5f;
        }

        internal bool WaitForHit(float now) => pendingAction != 0 && now < waitUntil;
        internal void Landed(uint action)
        {
            if (pendingAction == action) pendingAction = 0;
        }

        internal void Bind(SimCharacter? owner)
        {
            Owner = owner;
            pendingAction = 0;
            actor.SetTarget(owner, follow: false);
        }
    }

    private Doll? FindDoll(SimEnemy enemy)
    {
        foreach (var doll in dolls)
            if (doll?.Actor == enemy) return doll;
        return null;
    }

    internal override void AttackCommitted(SimCharacter actor, SimEnemy target, uint action)
    {
        if (Numerical && Routing && FindDoll(target) is { } doll && doll.Owner == actor && Party.IsBotDriven(actor))
            doll.Released(action, Time);
    }

    internal override void Damaged(DamageApplied damage)
    {
        if (damage.Target.Actor is not SimEnemy { BNpcBaseId: BNpcBaseId.JagdDoll } actor || damage.HealthAfter == 1)
        {
            base.Damaged(damage);
            return;
        }
        if (FindDoll(actor) is not { } doll) return;
        var attacker = TeaCombatRoster.Attacker(World, damage);
        if (!attacker.IsAlive()) return;
        if (!doll.Owner.IsAlive()) doll.Bind(attacker);
        else if (doll.Owner == attacker) doll.Landed(damage.ActionId);
    }

    // Two mirrored sets of four, indexed by quadrant in D1/D2/D3/D4 order.
    private float dollOffset;
    private float DollAngle(int slot) => 315 + slot * 90 + dollOffset;

    private void SummonDolls()
    {
        for (var i = 0; i < dolls.Length; i++)
        {
            if (Spawn(BNpcBaseId.JagdDoll, BNpcNameId.JagdDoll, Relative(DollAngle(i), 7.8f), true) is not { } actor) return;
            var doll = dolls[i] = new(actor);
            // Drills have no damage owner. Numerical play binds the first confirmed hit, including a pet's owner.
            if (!Numerical && Routing) doll.Bind(Seat(4 + i));
            AutoAttacks(actor, TeaSkill.DollAttack, 40.8f, EnrageAt, 3.5f);
        }
    }

    private readonly Dictionary<SimCharacter, float> lastExhaust = [];

    internal override void Resolved(ActionResolved action)
    {
        if (action.Action.ActionId != (uint)TeaSkill.Exhaust || action.Caster is not SimEnemy { BNpcBaseId: BNpcBaseId.JagdDoll }) return;
        foreach (var member in action.Hits)
        {
            if (lastExhaust.TryGetValue(member, out var previous) && Time - previous < 6)
            {
                Fail("六秒内重复受到人偶排气，发生连锁爆炸。");
                return;
            }
            lastExhaust[member] = Time;
        }
    }

    private void Exhaust()
    {
        foreach (var doll in dolls)
        {
            if (doll == null) continue;
            doll.Actor.Cast(TeaHits.Hit(TeaSkill.Exhaust) with
            {
                Effects = [Damage(VulnerableTo(LuminousAetheroplasm)), ApplyStatus(LuminousAetheroplasm, 6)],
                DeathExplanation = "六秒内重复受到人偶排气。"
            });
        }
    }

    internal static bool CanFeed(uint health, uint maximum) => health > 0 && (ulong)health * 4 < maximum;

    private void Feed(int slot, SimEnemy doll)
    {
        var failed = Numerical && !CanFeed(doll.Health, doll.MaxHealth);
        dolls[slot] = null;
        if (feeding == slot) feeding = -1;
        doll.SetTargetable(false);
        var skill = failed ? TeaSkill.FeedFailure : TeaSkill.Feed;
        Helper(Flat(doll))?.Cast(TeaHits.Hit(skill, failed ? Severity.Lethal : null) with
            { DeathExplanation = "狩猎人偶被吸收时血量需低于 25%。" });
        doll.Despawn();
        if (!Routing || failed) return;
        nextFeed = Time + .5f;
        Move(Time, seat => seat == slot + 4 ? AfterFeed(seat) : null, true);
    }

    private void FollowDolls()
    {
        for (var i = 0; i < dolls.Length; i++)
        {
            if (dolls[i] is not { } doll) continue;
            var actor = doll.Actor;
            if (Within(Flat(actor), Flat(liquid), 4) || hand != null && Within(Flat(actor), Flat(hand), 3))
            {
                Feed(i, actor);
                continue;
            }
            if (doll.Owner is not { } owner) continue;
            if (!owner.IsAlive())
            {
                doll.Bind(null);
                actor.Follow(null);
                continue;
            }
            if (Time >= 39.7f && !actor.AnimationLock && !Within(Flat(actor), Flat(owner), 1.8f))
                actor.MoveTo(owner.Position, DollSpeed);
        }
    }
}
