#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Combat.Player;
using AnoMech.Scenarios.Dragonsong;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private static bool P6AreaShape(CombatJobActionMetadata metadata) => metadata.EffectRange > 0 &&
        (metadata.CastType is 2 or 4 || metadata.CastType == 3 && metadata.ActionId is 25781 or 25782);

    private static bool UsesP6Area(Fight? fight, int level) => level == 90 &&
        fight is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP1Support: true };

    private static bool DsrSelfCenteredCircle(Fight? fight, CombatJobActionMetadata metadata) =>
        fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } && CombatJobModelBridge.SelectedDsrPhase(fight.Phase) &&
        metadata.IsSelfCenteredCircle;

    internal CombatJobModelAction? P6TwoTargetAction(SimCharacter source, SimEnemy primary, CombatJobModelBridge model,
        CombatJobModelAction? chosen, Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> held)
    {
        var alternate = chosen?.ActionId switch
        {
            25865 or 17870 => 25866u, // Art of War II
            110 => 117u, // Bloodletter and Rain of Death share charges.
            7409 when model.Resource("BARRAGE") == 0 => 16494u, // Shadowbite spends the same Hawk's Eye.
            _ => 0u,
        };
        if (alternate == 0 || metadata(alternate) is not { CastType: 2 } area ||
            SelectEncounterAreaTargets(game.World, source, primary, area, 0).Count != 2) return chosen;
        var instant = model.Actions(alternate).FirstOrDefault(a => a.ActionId == alternate && a.Ready && a.CastSeconds == 0);
        if (instant == null || instant.DamagePotency * 2 <= chosen!.DamagePotency || held(instant)) return chosen;
        if (instant.Kind == "ability" && !CombatDragonsongP1Offense.OriginalAbilityFits("BRD", instant.Key,
                CombatDragonsongP1Offense.GcdRemaining(model))) return chosen;
        return instant;
    }

    internal static IReadOnlyList<SimEnemy> SelectEncounterAreaTargets(SimWorld world, SimCharacter source,
        SimCharacter requested, CombatJobActionMetadata metadata, float width, bool liveHostileCircle = false)
    {
        var fight = Fight.Of(world);
        if (fight is not { SourceOwnsActions: true, SourceOwnsP1Support: true } ||
            fight.Phase != "P1" && fight.MeteorStrategy == null && !DsrSelfCenteredCircle(fight, metadata) && !(fight.Phase == "P6" && P6AreaShape(metadata))) return [];
        var primary = requested as SimEnemy ?? DragonsongPartyCombat.Target(world, source);
        if (primary == null) return [];
        var result = new List<SimEnemy>();
        bool Eligible(SimEnemy enemy) => enemy.IsAlive() && enemy.Targetable && enemy.SpawnConfig.IsHostile &&
            (fight.Phase != "P6" || enemy.BNpcBaseId is DragonsongConstants.BNpcBaseId.NidhoggP6 or DragonsongConstants.BNpcBaseId.HraesvelgrP6) &&
            (fight.MeteorStrategy == null || enemy.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle) &&
            enemy.Health > enemy.HealthFloor && DragonsongNumbers.MaxHealth(enemy.BNpcBaseId) != null &&
            Fight.QuoteOutgoingDamage(world, source, enemy, CombatDamageCategory.Direct).State == CombatDamageAdmissionState.Allowed;
        var targetedCircle = liveHostileCircle && fight.Phase == "P1" && metadata is { CastType: 2, CanTargetHostile: true, CanTargetSelf: false, EffectRange: > 0 };
        if ((fight.Phase == "P6" || targetedCircle) && requested is SimEnemy && !Eligible(primary)) return [];
        var centre = metadata.Range == 0 && metadata.CanTargetSelf ? source.Position : primary.Position;
        var direction = new Vector2(primary.Position.X - source.Position.X, primary.Position.Z - source.Position.Z);
        bool Inside(SimEnemy enemy)
        {
            if (targetedCircle)
                return primary.Proxy is { Exists: true } center && enemy.Proxy is { Exists: true } member &&
                    Vector3.Distance(center.Position, member.Position) <= metadata.EffectRange + member.HitboxRadius;
            if (metadata.CastType == 2 && metadata.EffectRange > 0)
                return Vector3.Distance(enemy.Position, centre) <= metadata.EffectRange + enemy.HitboxRadius;
            if (metadata.CastType == 3 && metadata.ActionId is 25781 or 25782)
            {
                if (direction.LengthSquared() < .0001f) return ReferenceEquals(enemy, primary);
                var offset = new Vector2(enemy.Position.X - source.Position.X, enemy.Position.Z - source.Position.Z);
                var axis = Vector2.Normalize(direction);
                var axial = Vector2.Dot(offset, axis);
                var lateral = MathF.Abs(offset.X * axis.Y - offset.Y * axis.X);
                // Fold the 120-degree sector across its axis; test the hitbox against the arc or the nearest edge.
                const float cosine = .5f;
                var sine = MathF.Sqrt(.75f);
                if (lateral * cosine <= axial * sine)
                    return offset.Length() <= metadata.EffectRange + enemy.HitboxRadius;
                var projection = Math.Clamp(axial * cosine + lateral * sine, 0f, metadata.EffectRange);
                return Vector2.DistanceSquared(new(axial, lateral), new(projection * cosine, projection * sine))
                    <= enemy.HitboxRadius * enemy.HitboxRadius;
            }
            if (metadata.CastType != 4 || metadata.EffectRange == 0 || !float.IsFinite(width) || width <= 0 || direction.LengthSquared() < .0001f)
                return ReferenceEquals(enemy, primary);
            var forward = Vector2.Normalize(direction);
            var delta = new Vector2(enemy.Position.X - source.Position.X, enemy.Position.Z - source.Position.Z);
            var along = Vector2.Dot(delta, forward);
            var across = MathF.Abs(delta.X * forward.Y - delta.Y * forward.X);
            if (fight.Phase == "P6")
            {
                var endDistance = along - Math.Clamp(along, 0f, metadata.EffectRange);
                var sideDistance = MathF.Max(0f, across - width / 2);
                return endDistance * endDistance + sideDistance * sideDistance <= enemy.HitboxRadius * enemy.HitboxRadius;
            }
            return along >= -enemy.HitboxRadius && along <= metadata.EffectRange + enemy.HitboxRadius && across <= width / 2 + enemy.HitboxRadius;
        }
        if (Eligible(primary) && Inside(primary)) result.Add(primary);
        foreach (var enemy in world.Children.OfType<SimEnemy>().Where(e => e != primary && Eligible(e) && Inside(e)))
            if (result.Count < 16) result.Add(enemy);
        return result;
    }

    // Both local and network requests keep their original input identity. Only the damage
    // list substitutes the nearest eligible enemy for a self-centred attack.
    internal static IReadOnlyList<CombatActorToken> ManualAreaTokens(SimWorld world, OwnedWorldCombatTransport transport,
        CombatJobModelBridge model, SimCharacter caster, SimCharacter requested, CombatJobActionMetadata row, PlayerTargeting.Area area)
        => ManualCombatInput.AreaTargets(transport, model, caster, requested, row, area, ManualEnemies(world, caster), manualSeat: false);

    internal static IEnumerable<SimEnemy> ManualEnemies(SimWorld world, SimCharacter caster)
    {
        var fight = Fight.Of(world);
        bool Eligible(SimEnemy enemy)
        {
            if (!CombatAttackTarget.Available(enemy)) return false;
            if (fight is not { SourceOwnsActions: true, SourceOwnsP1Support: true }) return true;
            if (fight.Phase == "P6" && enemy.BNpcBaseId is not (DragonsongConstants.BNpcBaseId.NidhoggP6 or DragonsongConstants.BNpcBaseId.HraesvelgrP6)) return false;
            if (fight.MeteorStrategy != null && enemy.BNpcBaseId != DragonsongConstants.BNpcBaseId.MeteorCircle) return false;
            return DragonsongNumbers.MaxHealth(enemy.BNpcBaseId) != null &&
                Fight.QuoteOutgoingDamage(world, caster, enemy, CombatDamageCategory.Direct).State == CombatDamageAdmissionState.Allowed;
        }
        return world.Children.OfType<SimEnemy>().Where(Eligible);
    }

    private IReadOnlyList<CombatActorToken> EncounterAreaTokens(SimCharacter source, SimCharacter target,
        CombatJobActionMetadata metadata, bool liveHostileCircle = false)
    {
        var row = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRow(metadata.ActionId);
        var result = new List<CombatActorToken>();
        foreach (var enemy in SelectEncounterAreaTargets(game.World, source, target, metadata, row.XAxisModifier, liveHostileCircle))
            if (transport!.TryBind(enemy, out var bound)) result.Add(bound!);
        return result;
    }
}
