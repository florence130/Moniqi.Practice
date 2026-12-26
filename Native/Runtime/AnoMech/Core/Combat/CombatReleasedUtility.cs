#nullable enable
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal void ApplyReleasedUtility(CombatActorToken source, CombatActorToken recipient, uint action)
    {
        if (!Ready || !IsFrameworkThread || Plugin.Game?.Mode == SessionMode.Peer) return;
        CombatReleasedUtility.Apply(world, Get(source).Actor, Get(recipient).Actor, action);
    }
}

// The local model or the host applies each release. A guest's simulated status
// list cannot decide which effect is removed on another party member.
internal static class CombatReleasedUtility
{
    internal static SimStatus? FirstRemovable(SimCharacter target) => target.ActiveStatuses
        .Where(s => !s.Hidden && s.Slot >= 0 && CombatDispelRules.Embedded.Eligible(s.StatusId))
        .MinBy(s => s.Slot);

    internal static bool ConsumePaean(SimCharacter target, ushort status)
    {
        if (status == 866 || !target.HasStatusFromAnySource(866) || !CombatDispelRules.Embedded.Eligible(status) ||
            target.ActiveStatuses.FirstOrDefault(s => s.StatusId == 866 && !s.Hidden && !s.RoomObservation) is not { } ward)
            return false;
        ward.Despawn();
        return true;
    }

    internal static void Apply(SimWorld world, SimCharacter source, SimCharacter? target, uint action, bool remote = false)
    {
        if (source is not ISimPartyMember || !source.IsAlive() || source.Proxy is not { Exists: true } caster ||
            Natives.Data?.Action(action) is not { } row || caster.Level < row.ClassJobLevel) return;
        if (action == 7385 && caster.ClassJob == 19)
        {
            if (remote && source.FindStatus(1175, source.GameObjectId) == null)
                source.AddStatus(1175, 18, 1, true, source.GameObjectId);
            world.BeginPassage(source, row.EffectRange);
            return;
        }
        var range = row.Range < 0 ? CombatAutoAttackProfiles.Find(caster.ClassJob)?.Range ?? 0 : row.Range;
        if (target == null || !target.IsAlive() || target.Proxy is not { Exists: true } recipient ||
            Vector3.Distance(caster.Position, recipient.Position) > range + caster.HitboxRadius + recipient.HitboxRadius) return;
        if (target is SimEnemy { Targetable: true } enemy &&
            (action == 7551 && caster.ClassJob is 23 or 31 or 38 || action == 7538 && caster.ClassJob is 19 or 21 or 32 or 37))
        {
            enemy.InterruptCurrentCast();
            return;
        }
        if (target is not ISimPartyMember || !(action == 3561 && caster.ClassJob == 23 ||
            action == 7568 && caster.ClassJob is 24 or 28 or 33 or 40)) return;
        if (FirstRemovable(target) is { } status)
            target.RemoveStatus(status.StatusId, status.SourceObject);
        else if (action == 3561)
            target.AddStatus(866, 30, 1, true, source.GameObjectId);
        target.FlushPendingStatuses();
    }
}
