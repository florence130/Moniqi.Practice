#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.Player;

// Local and network buttons keep the requested actor even when damage is centred on the caster.
// Encounters supply eligible enemies. The job model owns resources and applies the same release rules.
internal sealed record ManualCombatInput(CombatJobModelAction Skill, CombatJobActionMetadata Row, SimCharacter Target,
    IReadOnlyList<CombatActorToken> Targets, IReadOnlyList<CombatActorToken> Friends, bool Friendly,
    Vector3? Ground, uint? Mudra, bool EmptyDance, ManualActionOrigin Origin, uint? Tactics = null, bool Precast = false)
{
    // Continuation signs and Seraphism use a base cooldown but emit their own
    // native action ID. A regular proc uses the model's selected replacement.
    internal uint ReleaseAction => Mudra ?? Tactics ?? Skill.ActionId;

    internal bool Press(CombatJobModelBridge model, string key, ushort nativeSequence = 0) =>
        model.PressManual(this, key, nativeSequence);

    internal static PlayerTargeting.ManualTarget? ResolveTarget(CombatJobModelBridge model, SimCharacter actor,
        CombatJobModelAction skill, CombatJobActionMetadata row, SimCharacter? selected, bool noSelection,
        Vector3? point, SimEnemy? precast, ManualActionQueue.Retry? retry)
    {
        if (!model.IsSelectedLeyLines(skill, row))
            return PlayerTargeting.ResolveManual(actor, skill, row, selected, noSelection, point, precast);
        // Validate the first button at the caster's feet. Only an already admitted
        // queue entry can carry that same point across movement during animation lock.
        if (!noSelection || point is not { } ground || actor.Proxy is not { Exists: true } caster) return null;
        if (retry is { } held)
        {
            if (held.Ground != ground || held.ActionId != skill.ActionId || !ReferenceEquals(held.Target, actor)) return null;
        }
        else if (!CombatPlannedNativeInput.GroundInRange(caster.Position, ground, .01f)) return null;
        return new(actor, false, ground);
    }

    internal static ManualCombatInput? Prepare(OwnedWorldCombatTransport transport, CombatJobModelBridge model,
        SimCharacter actor, PlayerTargeting.ManualTarget input, CombatJobModelAction skill, CombatJobActionMetadata row,
        uint issued, IEnumerable<SimCharacter> members, IEnumerable<SimEnemy> enemies, bool precast = false,
        ManualActionQueue.Retry? retry = null)
    {
        if (actor.Proxy is not { } caster || !transport.TryBind(input.Actor, out var chosen) || chosen == null ||
            transport.CaptureManualOrigin(actor, input.Actor, skill.Resurrection) is not { } origin) return null;
        if (retry is { Ground: { } point } && model.IsSelectedLeyLines(skill, row))
            origin = origin with { QueuedGround = point };
        if (transport.UsesLevel100Rules && !precast && input.Offensive && input.Actor is SimEnemy enemy &&
            !enemies.Contains(enemy)) return null;
        if (transport.UsesLevel100Rules && issued is CombatJobModelBridge.EmergencyTactics or CombatJobModelBridge.SeraphismTactics)
            return ReferenceEquals(actor, input.Actor) && !input.Ground.HasValue
                ? new(skill, row, actor, [chosen], [chosen], true, null, null, false, origin, issued) : null;
        var party = members.ToArray();
        model.SetFriendlyParty(party.Where(member => member.IsAlive()).Select(member =>
            transport.TryBind(member, out var token) ? token : null).OfType<CombatActorToken>().ToArray());
        var hostile = input.Offensive;
        var (primary, friends) = PlayerTargeting.PartyEffects(transport, party, actor, input.Actor, chosen, skill, row, hostile, input.Ground.HasValue);
        if (primary.Length == 0 || friends.Length == 0) return null;
        IReadOnlyList<CombatActorToken> targets = primary;
        var emptyDance = false;
        if (hostile && PlayerTargeting.EffectArea(row) is { Active: true } area)
        {
            targets = AreaTargets(transport, model, actor, input.Actor, row, area, enemies, precast);
            if (targets.Count == 0 && ReferenceEquals(input.Actor, actor))
            {
                emptyDance = row.IsSelfCenteredCircle && caster.ClassJob == 38 && skill.ActionId is 16192 or 16196;
                if (!emptyDance && !PlayerTargeting.AllowsEmptyCircle(skill, row)) return null;
                hostile = false;
                targets = primary;
                if (emptyDance) friends = primary;
            }
        }
        else if (hostile && !precast) targets = model.ReachableHostileTargets(chosen, targets, row);
        if (targets.Count == 0) return null;
        return new(skill, row, input.Actor, targets, friends, !hostile, input.Ground,
            caster.ClassJob == 30 && model.ManualButton(issued) != issued ? issued : null, emptyDance, origin, Precast: precast);
    }

    internal static IReadOnlyList<CombatActorToken> AreaTargets(OwnedWorldCombatTransport transport, CombatJobModelBridge model,
        SimCharacter actor, SimCharacter requested, CombatJobActionMetadata row, PlayerTargeting.Area area,
        IEnumerable<SimEnemy> eligible, bool precast = false, bool manualSeat = true)
    {
        // Doton keeps its type 7 field for application but checks reach as a caster circle.
        var reach = area is { Type: 7, SelfCentred: true } && row.CanTargetSelf ? row with { CastType = 2 } : row;
        var enemies = eligible.ToArray();
        // A self-centered action has no client-selected enemy. Prefer an
        // admissible hit for full potency, keeping immune contacts in the area.
        var primary = requested as SimEnemy;
        if (ReferenceEquals(requested, actor) && area.SelfCentred && !reach.IsSelfCenteredCircle && actor.Proxy is { } caster)
        {
            // A cone/line issued on the caster follows its facing, never a nearby enemy's bearing.
            var contacts = enemies.Where(e => e.Proxy is { Exists: true } other &&
                area.Hits(caster.Position, caster.Rotation, caster.Position, other.Position, other.HitboxRadius, caster.HitboxRadius))
                .Select(e => transport.TryBind(e, out var token) ? token : null).OfType<CombatActorToken>().Take(16).ToArray();
            return contacts.Length == 0 || precast ? contacts : model.ReachableHostileTargets(contacts[0], contacts, reach);
        }
        if (reach.IsSelfCenteredCircle)
        {
            primary = transport.Encounter90 is { } encounter
                ? PlayerTargeting.NearestInCircle(actor, area.Radius, encounter.TargetsFor(actor).Where(enemies.Contains), manualSeat)
                : null;
            primary ??= PlayerTargeting.NearestInCircle(actor, area.Radius, enemies, manualSeat);
        }
        if (primary == null || !precast && !enemies.Contains(primary) || !transport.TryBind(primary, out var chosen) || chosen == null) return [];
        var hits = new List<CombatActorToken> { chosen };
        foreach (var other in PlayerTargeting.Hostile(area, actor, primary, enemies, manualSeat).Skip(1))
        {
            if (transport.TryBind(other, out var token)) hits.Add(token!);
            if (hits.Count == 16) break;
        }
        return precast ? hits : model.ReachableHostileTargets(chosen, hits, reach);
    }
}
