using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal sealed class FruFatebreakerOpening : IDisposable
{
    private const uint FatebreakerName = 9707;
    private const uint ImageName = 9708;
    private static readonly VulnSpec Physical = VulnerableTo(StatusId.PhysicalVulnerabilityUp);
    private static readonly VulnSpec Magic = VulnerableTo(StatusId.MagicVulnerabilityUp);
    private static readonly EnemyAction FirstCone = new(40145)
    {
        Area = new() { Size = MathF.PI / 16 },
        Effects = [Damage(Physical), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 1.96f)],
        Timing = new() { DamageDelay = .67f }
    };
    private static readonly EnemyAction TurningCone = new(40146)
    {
        Area = FirstCone.Area, Effects = [Damage(Physical), ApplyImpactStatus(2911, 180f)],
        Timing = new() { DamageDelay = .67f }
    };
    private static readonly EnemyAction Powder = new(40168)
    {
        Effects = [Damage(Physical, Severity.TankBuster), ApplyStatus(4166, 16f), ApplyImpactStatus(StatusId.PhysicalVulnerabilityUp, 14f)],
        Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .8f }
    };
    private static readonly EnemyAction Burn = new(40169)
    {
        Effects = [Damage(Severity.TankBuster)],
        Timing = new() { DamageDelay = .66f }
    };
    private static readonly EnemyAction BlastingZone = new(40157) { Effects = [Damage()] };
    private static readonly EnemyAction Sinsmoke = Circle(40147, 2);
    private static readonly EnemyAction Sinsmite = Circle(40149, 1);
    private static readonly EnemyAction SinboundFire = Circle(40159, 4);
    private static readonly EnemyAction SinboundThunder = Circle(40160, 1);

    private static EnemyAction Circle(uint action, int groupSize) => new(action)
    {
        Effects = [groupSize == 1 ? Damage(Magic) : new FruSharedDamage(groupSize),
            ApplyStatus(StatusId.MagicVulnerabilityUp, action is 40147 or 40149 ? 1.96f : .96f)],
        Timing = new() { DamageDelay = .67f }
    };

    private readonly FruPositioning? movement;
    private readonly SimWorld world;
    private readonly SimEnemy boss;
    private readonly Func<SimCharacter?> currentAggro;
    private readonly FruMechanicActors actors;
    private readonly Rng rng;
    private readonly List<SimEnemy> cones = [];
    private readonly List<SimEnemy> images = [];
    private readonly List<float> bearings = [];

    internal FruFatebreakerOpening(SimWorld world, SimEnemy boss, Func<SimCharacter?> currentAggro, FruPositioning? movement = null)
    {
        this.movement = movement;
        this.world = world;
        this.boss = boss;
        this.currentAggro = currentAggro;
        actors = new(world);
        rng = world.Stream("eden.fatebreaker.opening");
    }

    internal void Cyclonic(SimEnemy caster, bool image, bool pairs)
    {
        var supports = !rng.NextBool();
        FruTargets.ResolveSplit(FruTargets.For(world), image ? "fru.cyclone2" : "fru.cyclone1", ref pairs, ref supports);
        caster.Cast(image ? (pairs ? 40329u : 40330u) : (pairs ? 40144u : 40148u));
        float first = (image ? 7f : 6.5f) + .62f;
        bool onDps = !supports;
        world.Teaching.Explain(0, first + 6.2f, "气旋破 · 连续扇形", pairs ? "火属性双人分摊。" : "雷属性八人分散。", role =>
            FruPositioning.CyclonicInstruction(role, pairs, image, onDps));
        float firstSnapshot = world.Events.Elapsed + first;
        void Assign(int wave, float deadline)
        {
            if (movement is not { } positioning || world.Events.Elapsed >= deadline) return;
            positioning.Cyclonic(pairs, wave, deadline, image);
            // A movement lock can drop a one-shot order. Retry only missing routes
            // within this wave, never after the bearing or gap has snapshotted.
            void Retry()
            {
                if (world.Events.Elapsed >= deadline) return;
                positioning.Cyclonic(pairs, wave, deadline, image, retry: true);
                actors.At(.15f, Retry);
            }
            actors.At(.15f, Retry);
        }
        if (image && !pairs)
        {
            // The fog groups are still split. Meet on the assigned bearings for Rapture
            // before the ranged seats leave its radius for the spread.
            actors.At(1.9f, () => movement?.RegroupForImage(firstSnapshot - 3f));
            actors.At(first - 3f, () => Assign(0, firstSnapshot));
        }
        else actors.At(image ? 1.9f : .1f, () => Assign(0, firstSnapshot));
        actors.At(first, () =>
        {
            bearings.Clear();
            // The caster fires eight cones even when there are fewer than eight live baits.
            var live = world.Party.ActiveMembers().ToArray();
            for (int i = 0; live.Length != 0 && i < 8; i++)
            {
                var target = i < live.Length ? live[i] : rng.NextObj(live);
                var aim = new Placement(caster.Position, caster.Rotation).Face(target.Position);
                if (cones.Count <= bearings.Count) cones.Add(actors.Helper(aim, FatebreakerName));
                var cone = cones[bearings.Count];
                bearings.Add(aim.Rotation);
                cone.SetPosition(aim);
                cone.Cast(FirstCone);
            }
        });
        for (int wave = 0; wave < 3; wave++)
        {
            var offset = -wave * MathF.PI / 8;
            int nextGap = wave + 1;
            float deadline = firstSnapshot + nextGap * 2.05f;
            actors.At(first + wave * 2.05f + .12f, () => Assign(nextGap, deadline));
            actors.At(first + (wave + 1) * 2.05f, () =>
            {
                for (int i = 0; i < bearings.Count; i++)
                {
                    cones[i].SetRotation(bearings[i] + offset);
                    cones[i].Cast(TurningCone);
                }
            });
        }
        actors.At(first + 2.1f, () => Circles(pairs ? Sinsmoke : Sinsmite,
            role => !pairs || role.IsDps() == onDps));
    }

    internal void PowderMark()
    {
        var marked = currentAggro();
        if (marked == null) return;
        marked.AttachLockonVfx(218, "导火线死刑");
        boss.Cast(Powder, marked);
        actors.At(21.1f, () =>
        {
            if (!marked.IsAlive()) return;
            var nearest = world.Party.ActiveMembers().Where(m => m != marked)
                .OrderBy(m => Vector3.DistanceSquared(m.Position, marked.Position)).FirstOrDefault();
            CircleOn(Burn, marked);
            if (nearest != null) CircleOn(Burn, nearest);
        });
    }

    internal void UtopianSky(bool stacks)
    {
        int safeAxis = rng.Next(4);
        bool onTanks = rng.NextBool();
        FruTargets.ResolveSplit(FruTargets.For(world), "fru.sky", ref stacks, ref onTanks);
        boss.Cast(stacks ? 40154u : 40155u);
        actors.At(4f, () =>
        {
            // Let 40154/40155's AnimationEnd (4577, m0683_hide_sp005_c0v.avfx 90KB cloud shroud) play uninterrupted
            // while transitioning Territory 1238 into Weather 4 (UtopianFog) so the outer clones are shrouded in mist.
            boss.SetTargetable(false);
            world.Map.SetWeather(FruConstants.WeatherId.UtopianFog, 1.2f);
        });
        actors.At(6.55f, () =>
        {
            if (!boss.Targetable) boss.PlayActionTimeline(ActionTimelineId.WarpStart);
        });
        float start = world.Events.Elapsed;
        // At +33 the reference melee are still hitting the original in its hitbox.
        actors.At(1.5f, () => movement?.GatherForConcitation(actors, start + 5.385f));
        // The job driver determines when the heal actually lands. Hold its recorded formation
        // through the later simulated release, then reach the two separated baits before 40169.
        actors.At(7.05f, () => movement?.BaitFirstBurn(start + 9.48f));
        actors.At(10.4f, () => movement?.ShowFogAxes(safeAxis));
        actors.At(12.3f, () => movement?.Utopian(safeAxis, stacks));
        var blades = new List<SimEnemy>(3);
        actors.At(9.2f, () =>
        {
            var armed = new bool[8];
            for (int axis = 0; axis < 4; axis++)
                if (axis != safeAxis) armed[axis + (rng.NextBool() ? 4 : 0)] = true;
            for (int octant = 0; octant < armed.Length; octant++)
            {
                var inward = new Placement(FruMirrorLayout.Position(octant), 0).Face(Vector3.Zero);
                // Status 1621 (Concealed / 潜伏, param 0x1) natively hides distant clones in the mist until approached.
                var image = actors.Spawn(new(17820, NameId: ImageName, Level: 100,
                    EnemyList: EnemyListMode.Never, Placement: inward,
                    Statuses: [new SpawnStatus(1621, 0x1)],
                    ModelState: (byte)(armed[octant] ? 4 : 0)));
                images.Add(image);
                if (armed[octant])
                {
                    blades.Add(image);
                    actors.Helper(inward, ImageName).Cast(40158);
                }
            }
        });
        actors.At(18.25f, () =>
        {
            foreach (var blade in blades) blade.RemoveStatus(1621);
            foreach (var blade in blades) blade.Cast(BlastingZone);
        });
        actors.At(19.2f, () => world.Map.SetWeather(FruConstants.WeatherId.Fatebreaker, 1.5f));
        actors.At(20.6f, () => { foreach (var image in images) image.FadeOut(); });
        actors.At(22f, () => { foreach (var image in images) image.Despawn(); images.Clear(); });
        actors.At(19.05f, () => Circles(stacks ? SinboundFire : SinboundThunder,
            role => !stacks || !role.IsDps() && role.IsTank() == onTanks));
    }

    private void Circles(EnemyAction action, Func<PartyRole, bool> select)
    {
        foreach (var target in world.Party.ActiveMembers())
            if (target is ISimPartyMember member && select(member.Role)) CircleOn(action, target);
    }

    private void CircleOn(EnemyAction action, SimCharacter target)
    {
        var helper = actors.Helper(new(target.Position, 0), FatebreakerName);
        helper.Cast(action, target);
        actors.At(3f, () => helper.Despawn());
    }

    public void Dispose() => actors.Dispose();
}
