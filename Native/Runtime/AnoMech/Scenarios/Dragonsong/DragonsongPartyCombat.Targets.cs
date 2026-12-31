#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongPartyCombat
{
    internal static bool CeaseFire(SimWorld world)
        => DragonsongFight.Of(world) is { RoomCeaseFire: true } or { Progression: { HasSurrenderGate: true, Surrendered: true } };

    // The boss the party attacks: of the targetable hostile bosses up, the one with the most HP
    // left, so two bosses fought together (P4's eyes, P6's dragons) go down evenly.
    public static SimEnemy? Target(SimWorld world)
        => CeaseFire(world) ? null : world.Children.OfType<SimEnemy>()
            .Where(e => CombatAttackTarget.Available(e) &&
                DragonsongNumbers.MaxHealth(e.BNpcBaseId) != null)
            .OrderByDescending(e => e.Health / (double)Math.Max(1u, e.MaxHealth))
            .FirstOrDefault();

    internal static bool MeleeOrTank(SimCharacter source)
        => CombatJobCatalog.Find(source is SimPartyNpc bot ? bot.ClassJob : source.Proxy?.ClassJob ?? 0)?.Role is "tank" or "melee";
    internal static bool InMelee(SimCharacter source, SimEnemy enemy)
        => CombatAttackTarget.InRange(source, enemy, 3f);

    internal static bool BuildLightLead(SimEnemy dark, SimEnemy light) =>
        dark.MaxHealth > 0 && light.MaxHealth > 0 &&
        light.Health / (double)light.MaxHealth + .12 > dark.Health / (double)dark.MaxHealth;

    public static SimEnemy? Target(SimWorld world, SimCharacter source, bool requiresMeleeReach = false)
    {
        if (CeaseFire(world)) return null;
        var melee = MeleeOrTank(source) || requiresMeleeReach;
        var candidates = world.Children.OfType<SimEnemy>()
            .Where(e => CombatAttackTarget.Available(e) && DragonsongNumbers.MaxHealth(e.BNpcBaseId) != null)
            .Where(e => DragonsongFight.QuoteOutgoingDamage(world, source, e, CombatDamageCategory.Direct).State
                == CombatDamageAdmissionState.Allowed);
        if (DragonsongFight.Of(world)?.MeteorStrategy is { } strategy)
            return strategy.Target(world, source, candidates.Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle), melee);
        if (DragonsongFight.Of(world) is { RoomMeteors: not null } room)
            return room.SelectRoomMeteor(world, source, candidates.Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle), melee);
        if (DragonsongFight.Of(world)?.Progression?.HasSurrenderGate == true
            && candidates.Where(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.MeteorCircle)
                .OrderBy(e => Vector3.DistanceSquared(source.Position, e.Position)).FirstOrDefault() is { } meteor)
            return meteor;
        if (DragonsongFight.Of(world) is { Phase: "P4", EyeSouls: { } souls })
        {
            if (souls.Elapsed >= P4Eyes.DragonsongP4EyesState.DiveAt[^1] + 1.25f &&
                DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true, Progression.IsCurrent: true })
                return candidates.Where(e => e.BNpcBaseId is DragonsongConstants.BNpcBaseId.LeftEye or DragonsongConstants.BNpcBaseId.RightEye)
                    .OrderBy(e => e.Health).FirstOrDefault();
            var remaining = P4Eyes.DragonsongP4EyesState.DiveAt.Count(at => souls.Elapsed < at) * 10;
            if (souls.Elapsed < P4Eyes.DragonsongP4EyesState.YellowBurstAt) remaining += 16;
            if (souls.Elapsed < P4Eyes.DragonsongP4EyesState.BlueBurstAt) remaining += 16;
            var eyes = candidates.OrderByDescending(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.LeftEye
                    && e.Health > (ulong)e.MaxHealth * (uint)remaining / 100 ? 2
                    : e.BNpcBaseId == DragonsongConstants.BNpcBaseId.RightEye ? 1 : 0)
                .ThenByDescending(e => e.Health / (double)Math.Max(1u, e.MaxHealth)).ToArray();
            // Melee and tanks hit the eye they stand at: the mechanics place them by one eye, and a preferred eye
            // 20 y away left both Dragoons pressing Piercing Talon all phase (23 each, no combo; game run 2026-11-14 18:56).
            if (eyes.FirstOrDefault() is { } first && melee && !InMelee(source, first) &&
                eyes.FirstOrDefault(e => InMelee(source, e)) is { } near)
                return near;
            return eyes.FirstOrDefault();
        }
        var ordered = candidates.OrderByDescending(e => e.Health / (double)Math.Max(1u, e.MaxHealth)).ToArray();
        var preferred = ordered.FirstOrDefault();
        if(preferred!=null&&DragonsongFight.Of(world) is {Phase:"P1",SourceOwnsActions:true,SourceOwnsP1Support:true} p1)
            return p1.SelectP1OutputTarget(world, source, ordered, melee);
        // P6's two dragons stand far apart. The fullest one (Hraesvelgr, 45 y away with a 19 y hitbox) stays fullest
        // because nobody can reach it, so every melee, tank and the BLM declined it all phase: MeleeDpsA/tanks/BLM used
        // 15-25 GCDs against the logs' 60-70 and P6 dealt 2.7M against ~6.9M (game run 2026-11-14 21:35). Anyone who
        // cannot reach the preferred one takes the fullest dragon they can.
        if (preferred != null && DragonsongFight.Of(world) is { Phase: "P6" } dragons)
        {
            // During Wroth the party can spend most of the dive hitting only Nidhogg.
            // Field receipts showed a 777k swing (17 percentage points). Build up to a 12-point
            // lead on Hraesvelgr between the first Akh Afah and takeoff, then balance normally.
            if (dragons is { SourceOwnsActions: true, SourceOwnsP6Healing: true } &&
                dragons.LogTime(world) is >= P6Dragons.DragonsongP6State.AkhAfah1At and < P6Dragons.DragonsongP6State.HraesvelgrTakesOffAt &&
                preferred.BNpcBaseId == DragonsongConstants.BNpcBaseId.NidhoggP6 &&
                ordered.FirstOrDefault(e => e.BNpcBaseId == DragonsongConstants.BNpcBaseId.HraesvelgrP6) is { MaxHealth: > 0 } light &&
                BuildLightLead(preferred, light))
                preferred = light;
            var reach = melee ? 3f : 22f;
            return CombatAttackTarget.FirstReachable(source, ordered, reach, preferred) ?? preferred;
        }
        if (preferred != null && DragonsongFight.Of(world)?.Phase == "P1" && melee)
        {
            bool Reachable(SimEnemy enemy) => CombatAttackTarget.InRange(source, enemy, 3f);
            var highest = preferred.Health / (double)Math.Max(1u, preferred.MaxHealth);
            var selected = DragonsongFight.Of(world) is { SourceOwnsActions: true, SourceOwnsP1Support: true };
            if (!Reachable(preferred) && ordered.FirstOrDefault(e => Reachable(e) &&
                    e.Health / (double)Math.Max(1u, e.MaxHealth) > (selected ? .15 : .10) &&
                    highest - e.Health / (double)Math.Max(1u, e.MaxHealth) <= (selected ? .25 : .05)) is { } nearby)
                return nearby;
        }
        return preferred;
    }
}
