using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using LAction = Lumina.Excel.Sheets.Action;

namespace AnoMech.Core.Combat.Player;

// Who an action hits and from where. Positions are scenario-local; rotations are absolute with
// 0 facing +Z (south) and π/2 facing +X (east).
public static class PlayerTargeting
{
    internal static bool IsStarInput(CombatJobModelAction skill) =>
        skill.ActionId == CombatGroundEffectRules.Star.PlacementAction || skill.ActionId == CombatGroundEffectRules.Star.PopInputAction;

    // A replaced Earthly Star button detonates the confirmed placement without a new cursor.
    internal static bool TryResolveStarGround(SimCharacter actor, CombatJobModelAction skill, ref Vector3? ground)
    {
        var star = CombatGroundEffectRules.Star;
        if (skill.ActionId == star.PopInputAction)
        {
            ground = null;
            return true;
        }
        return skill.ActionId == star.PlacementAction && ground is { } point && actor.Proxy is { } caster &&
            CombatPlannedNativeInput.GroundInRange(caster.Position, point, star.PlacementRange + caster.HitboxRadius);
    }

    internal static CombatJobActionMetadata WithWeaponRange(CombatJobActionMetadata row, uint job,
        CombatJobSync contract = CombatJobSync.Standalone)
    {
        // Both level 100 sets use the action's 3y melee reach, independently of weapon damage.
        var range = row.Range >= 0 ? row.Range :
            contract == CombatJobSync.Level80Item475V1 && row.Range == -1 ? CombatGear475.WeaponRange(job) :
            contract == CombatJobSync.Level90Item635V1 && row.Range == -1 ? CombatGear635.WeaponRange(job) :
            contract.IsLevel100() && job is not (23 or 31 or 38)
                ? 3 : CombatAutoAttackProfiles.Find(job)?.Range ?? 3;
        var attackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1;
        return row.Range == range && row.AttackType == attackType ? row : row with { Range = range, AttackType = attackType };
    }

    internal readonly record struct ManualTarget(SimCharacter Actor, bool Offensive, Vector3? Ground = null);

    internal static SimCharacter? FindSelected(IEnumerable<SimCharacter> candidates, ulong id)
    {
        if (MissingSelection(id)) return null;
        var matches = candidates.Where(a => a.GameObjectId.Id == id).Distinct().Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool MissingSelection(ulong id) => id is 0 or CombatPlannedNativeInput.GroundTarget or ulong.MaxValue;

    internal static bool IsResurrectionCandidate(SimCharacter actor, SimCharacter target) =>
        actor is ISimPartyMember && !actor.ResurrectionActionLocked && target is (SimPartyNpc or SimPlayer or SimNetworkPuppet) &&
        !ReferenceEquals(actor, target) && actor.GameObjectId.Id != target.GameObjectId.Id &&
        target.GameObjectId.Id is not (0 or CombatPlannedNativeInput.GroundTarget) &&
        target is { IsActive: true, Dead: true, Health: 0, ResurrectionPending: false, LifeRevision: > 0, Proxy: { Exists: true, Health: 0 } };

    // A missing selection and a stale object id are different. Only the former permits self fallback.
    internal static ManualTarget? ResolveManual(SimCharacter actor, CombatJobModelAction skill, CombatJobActionMetadata row,
        SimCharacter? selected, bool noSelection, Vector3? requested, SimEnemy? precast = null)
    {
        if (!row.HasTargetPermissions || !actor.IsAlive() || actor.Proxy is not { Exists: true, Health: > 0 } caster) return null;
        // The local hotbar forwards the current hard target even for self-only tactics.
        // A peer message must already name its actual recipient.
        if (skill.ActionId is CombatJobModelBridge.EmergencyTactics or CombatJobModelBridge.SeraphismTactics &&
            (requested.HasValue || !noSelection && !ReferenceEquals(actor, selected) &&
                (actor is not SimPlayer || skill.ActionId == CombatJobModelBridge.SeraphismTactics))) return null;
        if (IsStarInput(skill))
            return TryResolveStarGround(actor, skill, ref requested) ? new ManualTarget(actor, false, requested) : null;
        if (IsDotonInput(skill)) return IsDotonCircle(skill, row) ? new ManualTarget(actor, true) : null;
        if (IsSaltInput(skill)) return new ManualTarget(actor, IsSaltCircle(skill, row));

        // Regress and Between the Lines return to a field owned by the caster. The bridge resolves its position.
        if (skill.ActionId is 24403 or 7419) return new ManualTarget(actor, false);

        // CastType describes the effect shape. Doton and Passage are caster actions, while
        // Starry Muse uses a location request despite its circular (type 2) effect.
        if (!row.CanTargetSelf && !row.CanTargetParty && !row.CanTargetAlly && !row.CanTargetHostile)
        {
            if (requested is not { } point || !(Natives.Data?.Action(row.ActionId)?.TargetArea ??
                (row.CastType == 7 || row.ActionId == 34675))) return null;
            var field = CombatGroundEffectRules.Embedded.Placement(CombatJobCatalog.Find(caster.ClassJob)?.Key ?? "", row.ActionId, caster.Level);
            var range = field != null ? field.PlacementRange + caster.HitboxRadius : row.Range == 0 ? .01f : row.Range;
            return CombatPlannedNativeInput.GroundInRange(caster.Position, point, range) ? new ManualTarget(actor, false, point) : null;
        }
        bool InReach(SimCharacter recipient) => recipient.Proxy is { Exists: true } proxy &&
            CombatPlannedNativeInput.GroundInRange(caster.Position, proxy.Position, row.EffectiveRange + caster.HitboxRadius + proxy.HitboxRadius);
        if (skill.Resurrection || row.DeadTargetBehaviour != 0)
        {
            if (!skill.Resurrection || skill.ActionId != row.ActionId || noSelection || !row.CanTargetParty || CombatJobCatalog.Find(caster.ClassJob) is not { } job ||
                CombatResurrectionRules.Embedded.Find(job.Key, row.ActionId, caster.Level) is not { } rule ||
                row.DeadTargetBehaviour != rule.DeadTargetBehaviour) return null;
            return selected != null && IsResurrectionCandidate(actor, selected) && InReach(selected)
                ? new ManualTarget(selected, false) : null;
        }
        if (row.CanTargetSelf && !row.CanTargetParty && !row.CanTargetAlly && !row.CanTargetHostile)
        {
            return new ManualTarget(actor, AllowsEmptyAttack(skill, row));
        }
        if (selected == null) return noSelection && row.CanTargetSelf ? new ManualTarget(actor, false) : null;
        if (ReferenceEquals(actor, selected)) return row.CanTargetSelf ? new ManualTarget(actor, false) : null;
        if (!selected.IsAlive() || selected.Proxy is not { Exists: true, Health: > 0 }) return null;
        if (selected is SimEnemy enemy)
        {
            if (!enemy.SpawnConfig.IsHostile)
                return row.CanTargetAlly && !skill.FriendlyLink && enemy.Targetable && InReach(enemy) ? new ManualTarget(enemy, false) : null;
            if (!row.CanTargetHostile) return row.CanTargetSelf ? new ManualTarget(actor, false) : null;
            return CombatAttackTarget.Available(enemy) || ReferenceEquals(enemy, precast) ? new ManualTarget(enemy, true) : null;
        }
        return row.CanTargetParty && selected is ISimPartyMember && InReach(selected) ? new ManualTarget(selected, false) : null;
    }

    internal static bool IsDotonInput(CombatJobModelAction skill) => skill.ActionId is 2270 or 18880;

    // Doton is a type 7 field centred on the caster, even with no enemies in range.
    private static bool IsDotonCircle(CombatJobModelAction skill, CombatJobActionMetadata row) =>
        IsDotonInput(skill) && row is { CanTargetSelf: true, Range: 0, EffectRange: > 0, CastType: 2 or 7 };

    internal static bool AllowsEmptyCircle(CombatJobModelAction skill, CombatJobActionMetadata row) =>
        IsDotonCircle(skill, row) || IsSaltCircle(skill, row) || IsDualEffectCircle(skill, row) || AllowsEmptyAttack(skill, row);

    // A caster-only area consumes its cast even when its effect intersects no enemy.
    // Hostile-targeted actions still require a living primary.
    internal static bool AllowsEmptyAttack(CombatJobModelAction skill, CombatJobActionMetadata row) =>
        row is { Range: 0, CanTargetSelf: true, CanTargetHostile: false, CanTargetParty: false, CanTargetAlly: false } &&
        EffectArea(row).Active && !IsDotonInput(skill) && !IsSaltInput(skill) && !IsStarInput(skill) &&
        (skill.DamagePotency > 0 || skill.OverTime.ValueKind == System.Text.Json.JsonValueKind.Array &&
            skill.OverTime.EnumerateArray().Any(e => !e.GetProperty("healing").GetBoolean()));

    // Both buttons target the caster. Only placement can collect nearby enemies at input.
    internal static bool IsSaltInput(CombatJobModelAction skill) =>
        skill.ActionId == CombatGroundEffectRules.Salt.PlacementAction || skill.ActionId == CombatGroundEffectRules.Salt.PopInputAction;

    internal static bool IsSaltCircle(CombatJobModelAction skill, CombatJobActionMetadata row) =>
        skill.ActionId == CombatGroundEffectRules.Salt.PlacementAction && row.IsSelfCenteredCircle;

    // Assize has both potencies even when the source omits aoeHeal. Stellar Detonation
    // uses the placed star, and hit recovery is not an independent party heal.
    internal static bool IsDualEffectCircle(CombatJobModelAction skill, CombatJobActionMetadata row) =>
        row.IsSelfCenteredCircle && !IsStarInput(skill) && skill is { DamagePotency: > 0, HealingPotency: > 0, HitRecovery: false,
            PetCommandEffectActionId: 0, MultiCenterHealing: false, DynamicAuraHealing: false };

    // Pneuma requires a hostile primary for its line, but heals around the caster.
    internal const int PneumaHealRadius = 20;

    internal static int DualEffectHealRadius(CombatJobModelAction skill, CombatJobActionMetadata row) =>
        IsDualEffectCircle(skill, row) ? row.EffectRange :
        skill is { ActionId: 24318, DamagePotency: > 0, HealingPotency: > 0 } ? PneumaHealRadius : 0;

    internal static CombatActorToken[] DualEffectFriends(OwnedWorldCombatTransport transport,
        IEnumerable<CombatActorToken> party, CombatActorToken source, int radius)
    {
        if (!transport.TryRead(source, out var caster, out _) || caster is not { Alive: true }) return [];
        return party.Append(source).Distinct().Where(token => token == source ||
            transport.TryRead(token, out var member, out _) && member is { Alive: true, PartyMember: true, Hostile: false } &&
            Vector3.Distance(caster.Position, member.Position) <= radius + member.HitboxRadius).ToArray();
    }

    // The input target and the people affected by its effects are independent. A pet,
    // partner or moving aura determines its own centre when the effect resolves.
    internal static (CombatActorToken[] Targets, CombatActorToken[] Friends) PartyEffects(
        OwnedWorldCombatTransport transport, IEnumerable<SimCharacter> party, SimCharacter actor, SimCharacter target,
        CombatActorToken chosen, CombatJobModelAction skill, CombatJobActionMetadata row, bool hostile, bool ground, bool manual = true)
    {
        CombatActorToken[] Tokens(IEnumerable<SimCharacter> members) => members.Where(a => a.IsAlive())
            .Select(a => transport.TryBind(a, out var token) ? token : null).OfType<CombatActorToken>().ToArray();
        CombatActorToken[] primary = [chosen];
        // A resurrection bypasses the living party filter only for the original, owned corpse.
        if (skill.Resurrection)
        {
            if (hostile || ground || !IsResurrectionCandidate(actor, target) ||
                !transport.TryBind(target, out var current) || current != chosen ||
                transport.ReadResurrectionDeathRevision(chosen) != target.LifeRevision) return ([], []);
            return (primary, primary);
        }
        if (manual && IsDotonInput(skill)) return (primary, primary);
        // Holmgang binds one enemy but protects only its caster.
        if (manual && skill.DeathProtection)
            return transport.TryBind(actor, out var owner) ? (primary, [owner!]) : ([], []);
        // Both manual and timed detonations resolve around the confirmed star, even far from the caster.
        if (IsStarInput(skill)) return (primary, Tokens(party).Append(chosen).Distinct().ToArray());
        var radius = DualEffectHealRadius(skill, row);
        if (radius > 0)
        {
            if ((!row.IsSelfCenteredCircle && target is not SimEnemy) || !transport.TryBind(actor, out var source))
                return ([], []);
            return (primary, DualEffectFriends(transport, Tokens(party), source!, radius));
        }
        if (hostile || skill.PetCommandEffectActionId != 0 || skill.MultiCenterHealing || skill.DynamicAuraHealing)
            return (primary, Tokens(party));
        if (ground || !skill.AoeHeal || row.EffectRange == 0) return (primary, primary);
        // A cast can start outside a moving ally's range. Keep stable indices
        // until release selects the living party members inside the shield.
        if (transport.JobSync.IsSynchronized() && row.IsSelfCenteredCircle &&
            (skill.LayeredBarrier || transport.UsesLevel90Rules && skill.ActionId is (3540 or 7388) ||
                actor.Proxy is { } caster && CombatHealerBarrierRules.LoadEmbedded().ContainsAction(caster.ClassJob, skill.ActionId)))
            return (primary, Tokens(party));
        var centre = row.Range == 0 ? actor : target;
        if (manual)
        {
            var origin = Position(centre);
            var nearby = Tokens(party.Where(a => a.Proxy is { Exists: true, Health: > 0 } member &&
                Vector3.Distance(member.Position, origin) <= row.EffectRange + member.HitboxRadius));
            // The native target is the caster or the selected centre (Cure III), even for a party-wide heal.
            return (primary, nearby);
        }
        var friends = Tokens(party.Where(a => Vector3.Distance(a.Position, centre.Position) <= row.EffectRange + a.HitboxRadius));
        return (skill.LayeredBarrier ? primary : friends, friends);
    }

    // The primary target first, then every other enemy inside the action's sheet shape, each
    // counted by its hitbox edge.
    public static List<SimEnemy> Hostile(LAction row, SimCharacter caster, SimEnemy primary, IEnumerable<SimEnemy> enemies)
    {
        var area = new Area((byte)row.CastType, row.EffectRange, row.XAxisModifier, row.Range == 0, row.RowId);
        return Hostile(area, caster, primary, enemies).ToList();
    }

    // The selected enemy must be in cast range. Secondary targets intersect the effect shape.
    internal readonly record struct Area(byte Type, byte Radius, byte Width, bool SelfCentred, uint ActionId = 0)
    {
        internal bool Active => Radius > 0 && Type is 2 or 3 or 4 or 5 or 7 or 8 or 12 or 13;
        internal bool Hits(Vector3 caster, float rotation, Vector3 primary, Vector3 other, float reach, float casterRadius)
        {
            var origin = Flat(caster);
            var point = Flat(other);
            var length = Radius + (((CastType)Type).AddsCasterHitbox() ? casterRadius : 0);
            if (Type is 2 or 5 or 7)
                return Vector2.Distance(SelfCentred ? origin : Flat(primary), point) <= length + reach;
            var direction = Flat(primary) - origin;
            var axis = direction.LengthSquared() < 1e-6f ? Facing(rotation) : Vector2.Normalize(direction);
            var delta = point - origin;
            var along = Vector2.Dot(delta, axis);
            var across = MathF.Abs(delta.X * axis.Y - delta.Y * axis.X);
            if (Type is 3 or 13)
            {
                // Fold the sector across its axis and measure to the arc or nearest radial edge.
                var cosine = ActionId is 25781 or 25782 ? .5f : MathF.Sqrt(.5f);
                var sine = MathF.Sqrt(1f - cosine * cosine);
                if (across * cosine <= along * sine) return delta.Length() <= length + reach;
                var projection = Math.Clamp(along * cosine + across * sine, 0, length);
                along -= projection * cosine;
                across -= projection * sine;
            }
            else if (Type is 4 or 8 or 12)
            {
                along -= Math.Clamp(along, 0, length);
                across = MathF.Max(0, across - Math.Max((int)Width, 1) / 2f);
            }
            else return false;
            return along * along + across * across <= reach * reach;
        }
    }

    internal static Area EffectArea(CombatJobActionMetadata row)
    {
        // Phantom Kamaitachi's single-target command uses the shadow's splash geometry.
        if (row.ActionId == 25774 && Natives.Data?.Action(25775) is { } shadow)
            return new((byte)shadow.CastType, shadow.EffectRange, shadow.XAxisModifier, false);
        if (row.EffectRange == 0) return default;
        var width = row.CastType is 4 or 8 or 12 ? Natives.Data?.Action(row.ActionId)?.XAxisModifier ?? (byte)0 : (byte)0;
        return new(row.CastType, row.EffectRange, width, row.Range == 0, row.ActionId);
    }

    internal static IEnumerable<SimEnemy> Hostile(Area area, SimCharacter caster, SimEnemy primary, IEnumerable<SimEnemy> enemies, bool manualSeat = false)
    {
        yield return primary;
        if (!area.Active) yield break;
        // A moving actor can be ahead of the simulation position. Use the same coordinates as the transport.
        var manual = manualSeat || caster is SimPlayer or SimNetworkPuppet;
        foreach (var other in enemies)
        {
            if (ReferenceEquals(other, primary)) continue;
            if (manual ? area.Hits(Position(caster), caster.Proxy?.Rotation ?? caster.Rotation, Position(primary), Position(other),
                    other.Proxy?.HitboxRadius ?? other.HitboxRadius, caster.Proxy?.HitboxRadius ?? caster.HitboxRadius)
                : SecondaryHit(area.Type, area.Radius, area.Width, area.SelfCentred, caster.Position, caster.Rotation,
                    primary.Position, other.Position, other.HitboxRadius)) yield return other;
        }
    }

    private static Vector3 Position(SimCharacter actor) => actor.Proxy is { Exists: true } proxy ? proxy.Position : actor.Position;

    internal static SimEnemy? NearestInCircle(SimCharacter caster, float radius, IEnumerable<SimEnemy> enemies, bool manualSeat = false)
    {
        var manual = manualSeat || caster is SimPlayer or SimNetworkPuppet;
        var origin = manual ? Position(caster) : caster.Position;
        float Distance(SimEnemy e) => Vector3.Distance(origin, manual ? Position(e) : e.Position);
        return enemies.Where(e => Distance(e) <= radius + (manual ? e.Proxy?.HitboxRadius ?? e.HitboxRadius : e.HitboxRadius)).MinBy(Distance);
    }

    internal static bool SecondaryHit(byte castType, byte effectRange, byte width, bool selfCentred,
        Vector3 caster, float rotation, Vector3 primary, Vector3 candidate, float reach)
    {
        var origin = Flat(caster);
        var point = Flat(candidate);
        if (castType is 2 or 5 or 7)
            return Vector2.Distance(selfCentred ? origin : Flat(primary), point) <= effectRange + reach;
        var toward = Flat(primary) - origin;
        var forward = toward.LengthSquared() > 1e-6f ? Vector2.Normalize(toward) : Facing(rotation);
        return castType switch
        {
            3 or 13 => InCone(origin, forward, point, effectRange + reach, MathF.PI / 4),
            4 or 8 or 12 => InRect(origin, forward, point, effectRange + reach, Math.Max((int)width, 1) / 2f + reach),
            _ => false
        };
    }

    public static IEnumerable<SimCharacter> PartyAround(SimWorld world, SimCharacter caster, float radius)
        => world.Party.AllMembers().Where(m => !m.Dead && m.IsActive && Vector2.Distance(Flat(m.Position), Flat(caster.Position)) <= radius);

    private static bool InCone(Vector2 origin, Vector2 forward, Vector2 point, float range, float halfAngle)
    {
        var d = point - origin;
        if (d.Length() > range) return false;
        return d.LengthSquared() < 1e-6f || Vector2.Dot(Vector2.Normalize(d), forward) >= MathF.Cos(halfAngle);
    }

    private static bool InRect(Vector2 origin, Vector2 forward, Vector2 point, float length, float halfWidth)
    {
        var d = point - origin;
        var along = Vector2.Dot(d, forward);
        var across = MathF.Abs(d.X * forward.Y - d.Y * forward.X);
        return along >= 0 && along <= length && across <= halfWidth;
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
    private static Vector2 Facing(float rotation) => new(MathF.Sin(rotation), MathF.Cos(rotation));
}
