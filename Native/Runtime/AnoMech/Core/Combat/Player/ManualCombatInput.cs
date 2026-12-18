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
    Vector3? Ground, uint? Mudra, bool EmptyDance, uint? Tactics = null)
{
    internal bool Press(CombatJobModelBridge model, string key, ushort nativeSequence = 0) =>
        Tactics is { } tactics ? model.PressManualEmergencyTactics(tactics, key, nativeSequence) :
        model.Press(Skill.Key, key, Targets, Friendly, deferNative: true, friendlyTargets: Friends,
            nativeSequence: nativeSequence, groundPosition: Ground, acceptedMudraId: Mudra,
            redMageSwordId: Skill.ActionId is >= 45960 and <= 45962 ? Skill.ActionId : null, finishWithoutTarget: EmptyDance, manualRequest: true);

    internal static ManualCombatInput? Prepare(OwnedWorldCombatTransport transport, CombatJobModelBridge model,
        SimCharacter actor, PlayerTargeting.ManualTarget input, CombatJobModelAction skill, CombatJobActionMetadata row,
        uint issued, IEnumerable<SimCharacter> members, IEnumerable<SimEnemy> enemies, bool precast = false)
    {
        if (actor.Proxy is not { } caster || !transport.TryBind(input.Actor, out var chosen) || chosen == null) return null;
        if (transport.UsesLevel100Rules && issued is CombatJobModelBridge.EmergencyTactics or CombatJobModelBridge.SeraphismTactics)
            return ReferenceEquals(actor, input.Actor) && !input.Ground.HasValue
                ? new(skill, row, actor, [chosen], [chosen], true, null, null, false, issued) : null;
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
            caster.ClassJob == 30 && model.ManualButton(issued) != issued ? issued : null, emptyDance);
    }

    internal static IReadOnlyList<CombatActorToken> AreaTargets(OwnedWorldCombatTransport transport, CombatJobModelBridge model,
        SimCharacter actor, SimCharacter requested, CombatJobActionMetadata row, PlayerTargeting.Area area,
        IEnumerable<SimEnemy> eligible, bool precast = false, bool manualSeat = true)
    {
        // Doton keeps its type 7 field for application but checks reach as a caster circle.
        var reach = area is { Type: 7, SelfCentred: true } && row.CanTargetSelf ? row with { CastType = 2 } : row;
        var enemies = eligible.ToArray();
        var primary = reach.IsSelfCenteredCircle ? PlayerTargeting.NearestInCircle(actor, area.Radius, enemies, manualSeat) : requested as SimEnemy;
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
