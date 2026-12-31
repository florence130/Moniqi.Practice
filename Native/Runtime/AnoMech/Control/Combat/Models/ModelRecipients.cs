#nullable enable
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.SimObjects;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private readonly record struct ModelAim(SimCharacter Target, bool Healing, bool SelfCentered,
        bool Star, int DualRadius, Vector3? Ground);

    private readonly record struct ModelRecipients(bool Offensive, bool Healing, IReadOnlyList<CombatActorToken> Targets,
        IReadOnlyList<CombatActorToken> Friends, CombatJobActionMetadata? HostileInput = null);

    private ModelAim? ResolveModelAim(SimPartyNpc source, SimCharacter target, CombatJobModelBridge model,
        CombatJobModelAction action, CombatJobActionMetadata row, bool healing, Vector3? ground, int level)
    {
        if (model.IsSelectedLeyLines(action, row))
        {
            if (source.Proxy is not { Exists: true } owner) return null;
            target = source;
            healing = true;
            ground ??= owner.Position;
        }
        var star = PlayerTargeting.IsStarInput(action);
        var dualRadius = PlayerTargeting.DualEffectHealRadius(action, row);
        if ((star || dualRadius > 0) && !UsesSynchronized90(level, directHitsEnabled))
        {
            star = false;
            dualRadius = 0;
        }
        if (star)
        {
            if (!PlayerTargeting.TryResolveStarGround(source, action, ref ground)) return null;
            target = source;
            healing = true;
        }
        if (dualRadius > 0 && row.IsSelfCenteredCircle) target = source;
        var geometry = SelectModelCastGeometry(source, target, action, row, healing);
        return new(geometry.Target, healing, geometry.SelfCentered, star, dualRadius, ground);
    }

    private ModelRecipients? SelectModelRecipients(SimPartyNpc source, CombatJobModelBridge model,
        CombatJobModelAction action, CombatJobActionMetadata row, ModelAim aim, CombatActorToken from,
        CombatActorToken to, IReadOnlyList<CombatActorToken> party, Fight? fight, int level)
    {
        var offensive = CombatAttackTarget.IsOffensive(action, row);
        if (aim.Star) return new(offensive, true, [from], party);
        if (aim.DualRadius > 0)
        {
            var nearby = PlayerTargeting.DualEffectFriends(transport!, party, from, aim.DualRadius);
            if (nearby.Length == 0) return null;
            var enemies = ManualAreaTokens(game.World, transport!, model, source, aim.Target, row, PlayerTargeting.EffectArea(row));
            if (enemies.Count > 0) return new(offensive, !offensive, enemies, nearby);
            return row.IsSelfCenteredCircle ? new(offensive, true, [from], nearby) : null;
        }

        IReadOnlyList<CombatActorToken> friends = action.AoeHeal ? party : [aim.Healing ? to : from];
        if (aim.Healing || !offensive)
        {
            IReadOnlyList<CombatActorToken> targets = aim.SelfCentered || !aim.Healing ? [from] : friends;
            return new(offensive, true, targets, friends);
        }
        if (LocalEncounter90 != null)
        {
            var enemies = ManualAreaTokens(game.World, transport!, model, source, aim.Target, row, PlayerTargeting.EffectArea(row));
            return enemies.Count == 0 ? null : new(true, false, enemies, friends);
        }
        if (!UsesEncounterArea(fight, level, row)) return new(true, false, [to], friends);
        var liveCircle = fight!.Phase == "P1" && level == 90 && aim.Target is SimEnemy &&
            row is { CanTargetHostile: true, CanTargetSelf: false, CastType: 1 or 2 };
        var area = EncounterAreaTokens(source, aim.Target, row, liveCircle);
        return area.Count == 0 ? null : new(true, false, area, friends, liveCircle ? row : null);
    }

    private static bool UsesEncounterArea(Fight? fight, int level, CombatJobActionMetadata row) =>
        fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } &&
        (fight.Phase == "P1" || level == 90 && (fight.MeteorStrategy != null || DsrSelfCenteredCircle(fight, row) ||
            fight.Phase == "P6" && P6AreaShape(row)));
}
