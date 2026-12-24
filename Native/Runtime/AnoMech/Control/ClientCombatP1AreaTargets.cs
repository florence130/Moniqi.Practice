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
    private (CombatJobModelAction Action, SimEnemy Target)? SecondHealerDot(
        SimCharacter source, SimEnemy primary, CombatJobModelBridge model, CombatJobModelAction? filler,
        Func<uint, CombatJobActionMetadata?> metadata)
    {
        var id = filler?.ActionId switch
        {
            16539 or 16541 or 25865 or 17870 => 16540u,
            16533 or 25859 => 16532u,
            _ => 0u
        };
        if (id == 0 || LocalEncounter90 is not { } encounter || transport == null ||
            encounter.SecondTargetIn(source) != 0 || encounter.PreferAreaFor(source) > 0 ||
            encounter.TargetsFor(source) is not [var first, var second] || first != primary && second != primary ||
            metadata(id) is not { CanTargetHostile: true } row) return null;
        var other = first == primary ? second : first;
        var window = Math.Min(encounter.TargetWindowRemaining(other),
            other.EstimatedTargetableSeconds(game.World.DamageContext, game.World.Events.Elapsed) ?? double.MaxValue);
        if (window <= 15 || !CombatAttackTarget.InRange(source, other, row.EffectiveRange) ||
            encounter.QuoteDamage(source, other).State != CombatDamageAdmissionState.Allowed ||
            !transport.TryBind(other, out var token) ||
            model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.ComboReady) is not { } dot ||
            model.HostileEffectRemaining(dot.Key, token!) > 3) return null;
        return (dot, other);
    }

    private static bool P6AreaShape(CombatJobActionMetadata metadata) => metadata.EffectRange > 0 &&
        (metadata.CastType is 2 or 4 || metadata.CastType == 3 && metadata.ActionId is 25781 or 25782);

    private static bool UsesP6Area(Fight? fight, int level) => level == 90 &&
        fight is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP1Support: true };

    private static bool DsrSelfCenteredCircle(Fight? fight, CombatJobActionMetadata metadata) =>
        fight is { SourceOwnsActions: true, SourceOwnsP1Support: true } && CombatJobModelBridge.SelectedDsrPhase(fight.Phase) &&
        metadata.IsSelfCenteredCircle;

    internal CombatJobModelAction? EncounterAreaGcd(SimCharacter source, SimEnemy primary, CombatJobModelBridge model,
        CombatJobModelAction? chosen, Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> held)
    {
        if (chosen is not { Kind: "weaponskill" or "spell", DamagePotency: > 0 } ||
            LocalEncounter90 is not { } encounter) return chosen;
        var remaining = encounter.PreferAreaFor(source);
        if (remaining <= 0 || encounter.TargetsFor(source) is not { Count: 2 } pair || !pair.Contains(primary)) return chosen;

        bool HitsBoth(CombatJobModelAction skill)
        {
            if (metadata(skill.ActionId) is not { CastType: 2 or 3 or 4 or 8 or 12 or 13, EffectRange: > 0 } row ||
                !row.CanTargetHostile && !row.IsSelfCenteredCircle) return false;
            var aim = AimEncounterArea(encounter, source, primary, row);
            return CombatAttackTarget.CanSubmit(skill, row, source.Position, source.HitboxRadius, aim.Position,
                       aim.HitboxRadius, source.NeedsCastTravel && !CombatCastMovement.CanWalkDuringCast(source)) &&
                   PlayerTargeting.Hostile(PlayerTargeting.EffectArea(row), source, aim, pair, manualSeat: true).Count() == 2;
        }

        // Keep an existing cleave, including the job-specific resource choices.
        // Only a ready offensive GCD may be replaced during this short window.
        if (HitsBoth(chosen)) return chosen;
        // A short two-target window does not justify restarting a melee
        // combo or switching elements. The equivalent resource spenders
        // (Foul, Confiteor, etc.) are selected by P6TwoTargetAction.
        if (source.Proxy?.ClassJob is 19 or 21 or 22 or 25) return chosen;
        var combo = CombatJobActionPolicy.AreaComboFor(model, chosen);
        var meikyo = combo != null && model.Resource("MEIKYO_SHISUI") > 0;
        // Preserve the buff and Sen route selected by the job policy. If the
        // equivalent area finisher cannot connect, keep the original action.
        return model.Actions().Where(a => a.Ready && CombatJobActionPolicy.ComboAvailable(a, meikyo) &&
                (combo == null || a.Key == combo) && a.Kind is "spell" or "weaponskill" &&
                (a.Key != "APEX_ARROW" || model.Resource("SOUL_VOICE") >= 80) &&
                (combo != null || a.DamagePotency * 2 > chosen.DamagePotency) &&
                a.HotbarEntry && a.UnlockLevel <= 90 && (a.ResolvedKey == null || a.ResolvedKey == a.Key) &&
                a.DamagePotency > 0 && a.PetCommandEffectActionId == 0 &&
                a.CastSeconds + .55f < remaining && (a.CastSeconds == 0 || model.BossModWindow?.CastFits(a.CastSeconds) != false) &&
                !CombatNavigationActions.IsTargetedGapCloser(a.ActionId) && a.ActionId != chosen.ActionId)
            .OrderByDescending(a => a.HasCombo && a.ComboReady)
            .ThenByDescending(a => a.DamagePotency)
            .FirstOrDefault(a => HitsBoth(a) && !held(a)) ?? chosen;
    }

    internal CombatJobModelAction? P6TwoTargetAction(SimCharacter source, SimEnemy primary, CombatJobModelBridge model,
        CombatJobModelAction? chosen, Func<uint, CombatJobActionMetadata?> metadata, Func<CombatJobModelAction, bool> held)
    {
        if (LocalEncounter90 is { } twoTargets && chosen?.ActionId == 3538 &&
            model.Resource("REQUIESCAT") > 0 && model.Resource("CONFITEOR_READY") > 0 &&
            metadata(16459) is { CastType: 2, EffectRange: > 0 } confiteorArea &&
            twoTargets.TargetsFor(source) is { Count: 2 } enemies && enemies.Contains(primary) &&
            PlayerTargeting.Hostile(PlayerTargeting.EffectArea(confiteorArea), source, primary, enemies).Count() == 2 &&
            model.Actions(16459).FirstOrDefault(a => a.ActionId == 16459 && a.Ready && a.ComboReady &&
                a.CastSeconds == 0 && !held(a)) is { } confiteor)
            return confiteor;
        if (LocalEncounter90 is { } local && chosen?.ActionId is 7489 or 16481 or 16495 &&
            local.TargetsFor(source) is { Count: 2 } pair && pair.Contains(primary))
        {
            var ogi = chosen.ActionId == 7489;
            var id = chosen.ActionId switch { 7489 => 25781u, 16495 => 25783u, _ => 7496u };
            if (metadata(id) is not { CastType: 3 or 4, EffectRange: > 0 } row ||
                model.Actions(id).FirstOrDefault(a => a.ActionId == id && a.Ready && a.ComboReady) is not { } cleave ||
                held(cleave) || ogi && (model.Resource("FUGETSU") <= 0 ||
                    model.BossModWindow?.CastFits(cleave.CastSeconds) != true || source.NeedsCastTravel) ||
                !ogi && cleave.DamagePotency * 2 < chosen.DamagePotency) return chosen;
            var aim = AimEncounterArea(local, source, primary, row);
            return CombatAttackTarget.InRange(source, aim, row.EffectiveRange) &&
                PlayerTargeting.Hostile(PlayerTargeting.EffectArea(row), source, aim, pair).Count() == 2
                ? cleave : chosen;
        }
        var alternate = chosen?.ActionId switch
        {
            16507 when LocalEncounter90 != null => 7422u, // Foul spends the same Polyglot as Xenoglossy.
            16541 or 17870 when LocalEncounter90 != null && model.BaseNumericProfile.Level == 80 => 16539u,
            25865 or 17870 => 25866u, // Art of War II
            110 => 117u, // Bloodletter and Rain of Death share charges.
            7409 when model.Resource("BARRAGE") == 0 => 16494u, // Shadowbite spends the same Hawk's Eye.
            _ => 0u,
        };
        if (alternate == 0 || metadata(alternate) is not { CastType: 2 } area) return chosen;
        if (LocalEncounter90 is { } encounter)
        {
            var allowed = encounter.TargetsFor(source);
            if (allowed.Count != 2 || !allowed.Contains(primary) ||
                PlayerTargeting.Hostile(PlayerTargeting.EffectArea(area), source, primary, allowed).Count() != 2 ||
                area.IsSelfCenteredCircle && Vector3.Distance(source.Position, primary.Position) > area.EffectRange + primary.HitboxRadius)
                return chosen;
        }
        else if (SelectEncounterAreaTargets(game.World, source, primary, area, 0).Count != 2) return chosen;
        var instant = model.Actions(alternate).FirstOrDefault(a => a.ActionId == alternate && a.Ready && a.CastSeconds == 0);
        var combined = alternate == 7422 ? 1.75m : 2m;
        if (instant == null || alternate == 7422 && !instant.ComboReady ||
            instant.DamagePotency * combined <= chosen!.DamagePotency || held(instant)) return chosen;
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
        => ManualCombatInput.AreaTargets(transport, model, caster, requested, row, area, ManualEnemies(world, caster, area.Active),
            manualSeat: transport.Encounter90 != null);

    internal static IEnumerable<SimEnemy> ManualEnemies(SimWorld world, SimCharacter caster, bool area = false)
    {
        if (world.SimEvents.Listener is ICombatEncounter90 encounter && encounter.Sync.IsSynchronized())
            return area ? encounter.AreaTargetsFor(caster) : encounter.TargetsFor(caster);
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
