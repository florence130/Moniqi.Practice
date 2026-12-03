using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal const string EdenCaress = "fru-100-divine-caress-v1";

    internal bool BeginEdenCaress(CombatActorToken source, int level, float radius, uint amount, Action<SimCharacter, SimStatus> onAura)
    {
        if (!EdenPartyBarriers || !ShieldReady(out _) || !TryRead(source, out var caster, out _) || caster is not { Alive: true } ||
            level != 100 || Get(source).Proxy.ClassJob != 24 || !float.IsFinite(radius) || radius <= 0 || amount == 0) return false;
        var healer = Get(source).Actor;
        var targets = new Dictionary<CombatActorToken, ActionActorSnapshot>();
        foreach (var member in world.Party.ActiveMembers())
        {
            if (Vector3.Distance(healer.Position, member.Position) > radius + member.HitboxRadius) continue;
            if (ActionActorSnapshot.Capture(member) is not { } life || !TryBind(member, out var target) || target == null ||
                !Census(target, shieldOwners.GetValueOrDefault(target), out _)) return false;
            targets.Add(target, life);
        }
        var execution = Guid.NewGuid();
        var expiry = world.Events.Elapsed + 10;
        if (targets.Count == 0 || !RegisterPartyShield(source, targets.Keys.ToArray(), 3903, amount, expiry, execution, EdenCaress)) return false;

        // Breaks start the HoT only after the damage receipt. Simply removing a status
        // (death, teardown, dispel) must not manufacture the follow-up heal.
        void StartAura(CombatActorToken target)
        {
            if (!targets.Remove(target, out var life) || !Ready || !life.IsCurrent || !TryRead(source, out _, out _)) return;
            var aura = life.Actor.AddStatus(3904, 15, 1, true, healer.GameObjectId);
            if (aura != null) onAura(life.Actor, aura);
        }
        void Broken(CombatConfirmedShieldBreak receipt)
        {
            if (receipt.StatusId == 3903 && receipt.OriginalBarrierExecution == execution && receipt.Source == source) StartAura(receipt.Target);
        }
        ShieldBroken += Broken;
        foreach (var target in targets.Keys.ToArray())
        {
            var barrier = shieldOwners[target].Single(s => s.OriginalBarrierExecution == execution).Status;
            barrier.Ended += status =>
            {
                // Expiry can fire while the character is iterating its statuses. Attach the
                // follow-up after that update rather than mutating the list inside its iterator.
                if (status.LastLossReason == StatusLossReason.Expired)
                    world.Events.AddUnowned(0, () => StartAura(target));
            };
        }
        world.Events.AddUnowned(11, () => ShieldBroken -= Broken);
        return true;
    }
}
