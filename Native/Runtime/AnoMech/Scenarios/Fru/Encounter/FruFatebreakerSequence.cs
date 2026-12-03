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

internal sealed class FruFatebreakerSequence : IWorldEventListener, IDisposable
{
    private static readonly EnemyAction Auto = new(40116) { Effects = [Damage()], Timing = new() { DamageDelay = .8f } };
    private static readonly EnemyAction Glory = new(40170)
    {
        Effects = [Damage(), ApplyImpactStatus(2951, 15f)], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .8f }
    };
    private static readonly EnemyAction Fetters = new(40171) { Effects = [ApplyStatus(2304, 4f, entryParam: 200)] };
    private static readonly EnemyAction FailedMark = new(40331) { Effects = [Damage(Severity.Lethal)] };
    private static readonly EnemyAction BoundStack = new(40167)
    {
        Effects = [Damage(VulnerableTo(StatusId.MagicVulnerabilityUp), split: Distribution.Stack(4)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)]
    };
    private static readonly EnemyAction FireCone = new(40156)
    {
        Area = new() { Size = MathF.PI / 4 }, Effects = [Damage(split: Distribution.Stack(4))], Timing = new() { DamageDelay = .65f }
    };
    private static readonly EnemyAction LightningHit = new(40142) { Effects = [Damage()], Timing = new() { DamageDelay = .54f } };
    private static readonly EnemyAction LightningCone = new(40143)
    {
        Area = new() { Size = MathF.PI / 3 },
        Effects = [Damage(VulnerableTo(StatusId.MagicVulnerabilityUp)), ApplyStatus(StatusId.MagicVulnerabilityUp, .96f)],
        Timing = new() { DamageDelay = .67f }
    };
    private static readonly EnemyAction Enrage = new(40128) { Effects = [Damage(Severity.Lethal)] };
    private readonly SimWorld world;
    private readonly SimEnemy boss;
    private readonly FruEncounterRules rules;
    private readonly FruPositioning? movement;
    private readonly FruFatebreakerOpening opening;
    private readonly FruMechanicActors actors;
    private readonly Rng rng;
    private readonly List<SimTether> tethers = [];
    private readonly List<SimEnemy> images = [];
    private readonly HashSet<SimCharacter> boundTargets = [];
    private static readonly float[] BleedTickPhase = [.44f, .35f, .44f, .53f, 1.13f, .48f, 1.0f, .44f];
    private bool disposed;
    internal FruDamageReceipts Receipts { get; }

    internal FruFatebreakerSequence(SimWorld world, SimEnemy boss, FruEncounterRules rules, Func<SimCharacter?> currentAggro, bool moveParty = false)
    {
        this.world = world;
        this.boss = boss;
        this.rules = rules;
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Fatebreaker), boss);
        movement = moveParty ? new(world) : null;
        opening = new(world, boss, currentAggro, movement);
        actors = new(world);
        rng = world.Stream("eden.fatebreaker");
        actors.At(7.98f, () => opening.Cyclonic(boss, false, rng.NextBool()));
        actors.At(19.96f, opening.PowderMark);
        actors.At(21.45f, () => movement?.RegroupAfterCyclonic(world.Events.Elapsed + 7.59f));
        actors.At(29.04f, Recenter);
        actors.At(31.58f, () => opening.UtopianSky(rng.NextBool()));
        actors.At(49.34f, () => opening.Cyclonic(Image(Vector3.Zero), true, rng.NextBool()));
        actors.At(57.35f, TurnOfTheHeavens);
        actors.At(80.9f, () =>
        {
            RemoveImages();
            boss.SetTargetable(true);
            movement?.RegroupAfterBound(world.Events.Elapsed + 3.6f);
        });
        actors.At(81.94f, () => boss.Cast(Glory));
        actors.At(93.47f, FallOfFaith);
        actors.At(117.35f, () =>
        {
            RemoveImages();
            // All four Fall of Faith baits have resolved. The recording regroups for the raidwide.
            movement?.RegroupAfterBound(world.Events.Elapsed + 4f);
            boss.Cast(Glory);
        });
        actors.At(125.86f, opening.PowderMark);
        actors.At(133.35f, Recenter);
        actors.At(135.98f, Explosions);
        actors.At(151.62f, () =>
        {
            boss.Cast(Enrage);
            movement?.CloseOnCastingBoss(boss);
        });
        foreach (float time in new[] { .808f, 3.837f, 6.866f, 27.349f, 30.376f, 81.85f, 89.90f, 92.93f, 116.24f, 124.30f, 133.26f, 146.50f, 149.52f })
            actors.At(time, () => { if (currentAggro() is { } tank) boss.Cast(Auto, tank); });
    }

    private void Recenter()
    {
        boss.Cast(40173, Vector3.Zero);
        boss.SetPosition(new Placement(Vector3.Zero, boss.Rotation));
    }

    private SimEnemy Image(Vector3 position)
    {
        var actor = actors.Spawn(new(17820, NameId: 9708, Level: 100, EnemyList: EnemyListMode.Never,
            Placement: new Placement(position, 0).Face(Vector3.Zero), ModelState: 4));
        images.Add(actor);
        return actor;
    }

    private void RemoveImages() { foreach (var image in images) image.Despawn(); images.Clear(); }

    private void TurnOfTheHeavens()
    {
        // The lightning sword sweeps across the platform before the perpendicular fire sword.
        var lightning = Image(new(-20, 0, 0));
        var fire = Image(new(0, 0, -20));
        bool largeFire = rng.NextBool();
        Image(new(0, 0, -7.5f)).Cast(largeFire ? 40150u : 40151u);
        Sword(lightning, fireSword: false, towersUp: false);
        actors.At(6.01f, () => Sword(fire, fireSword: true, towersUp: false));
        bool eastSmall = rng.NextBool();
        int safeSide = eastSmall ? 1 : -1;
        // Leave after the final 40146 has taken its bearings. Keep the nearer Z lane until the tethers appear.
        actors.At(5.85f, () => movement?.Move(role => new(safeSide * 7, 0, world.Party.Get(role)!.Position.Z < 0 ? -11.5f : 11.5f)));
        actors.At(8.01f, () => BoundOfFaith(safeSide));
        actors.At(10.10f, () =>
        {
            for (int octant = 0; octant < 8; octant++)
            {
                bool large = (octant < 4) != eastSmall;
                var position = FruMirrorLayout.Position(octant) * .75f;
                var halo = actors.Spawn(new(large == largeFire ? 17821u : 17822u, Level: 100,
                    EnemyList: EnemyListMode.Never, Placement: new Placement(position, 0).Face(Vector3.Zero)));
                images.Add(halo);
                halo.Cast(new EnemyAction(large ? 40153u : 40152u) { Effects = [Damage()] });
            }
        });
    }

    private void Sword(SimEnemy caster, bool fireSword, bool towersUp)
    {
        uint strike = towersUp ? (fireSword ? 40129u : 40133u) : (fireSword ? 40161u : 40163u);
        uint follow = towersUp ? (fireSword ? 40130u : 40134u) : (fireSword ? 40162u : 40164u);
        // The tower sword crosses both halves of the arena while the boss remains in its centre.
        AreaSpec Lane(float halfWidth) => towersUp ? new() { AdjustTargets = (_, _) =>
            world.Party.ActiveMembers().Where(p => MathF.Abs(p.Position.X - caster.Position.X) <= halfWidth).ToArray() } : new();
        caster.Cast(new EnemyAction(strike) { Area = Lane(5), Effects = [Damage()] });
        var helper = actors.Helper(caster.Placement(), towersUp ? 9707u : 9708u);
        helper.Cast(new EnemyAction(follow) { Area = Lane(fireSword ? 25 : 10), Effects = fireSword ? [new BlastburnTargets()] : [Damage()] });
    }

    // The fire follow-up pushes sideways. It has no damage event in the tower records.
    private sealed class BlastburnTargets : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var member in hits) ctx.MarkHit(member);
        }
    }

    private void BoundOfFaith(int safeSide)
    {
        var marked = rng.Shuffle(world.Party.ActiveMembers()).Take(2).ToArray();
        actors.At(1.95f, () => movement?.Bound(marked, safeSide, 6, 5.4f));
        actors.At(6.15f, () => movement?.Bound(marked, safeSide, 2, 5.4f));
        for (int i = 0; i < marked.Length; i++)
        {
            var target = marked[i];
            var image = Image(new(i == 0 ? -14.14f : 14.14f, 0, 14.14f));
            image.Cast(40165);
            tethers.Add(world.Tether(image, target, 249, 10.6f));
            boundTargets.Add(target);
            target.AddStatus(4165, 15f);
            actors.At(10.61f, () => { if (target.IsAlive()) image.Cast(Fetters, target); });
            actors.At(12.66f, () => { if (target.IsAlive()) image.Cast(40166, target); });
            actors.At(13.99f, () =>
            {
                if (target.IsAlive()) actors.Helper(target.Placement(), 9708).Cast(BoundStack, target);
            });
        }
    }

    private void FallOfFaith()
    {
        var marked = rng.Shuffle(world.Party.ActiveMembers()).Take(4).ToArray();
        var fireColors = marked.Select(_ => rng.NextBool()).ToArray();
        float[] reveal = [0, 3.11f, 5.61f, 8.15f];
        for (int i = 0; i < marked.Length; i++)
        {
            int index = i;
            var target = marked[i];
            actors.At(reveal[i], () =>
            {
                var caster = index == 0 ? boss : Image(FruMirrorLayout.Position(index * 2 - 1));
                bool fire = fireColors[index];
                caster.Cast(fire ? 40137u : 40140u);
                tethers.Add(world.Tether(caster, target, fire ? (ushort)249 : (ushort)287, 9.65f));
                actors.At(9.65f, () => { if (target.IsAlive()) caster.Cast(Fetters, target); });
                actors.At(11.71f, () => { if (target.IsAlive()) caster.Cast(fire ? 40138u : 40141u, target); });
                actors.At(13.06f, () => ResolveFallOfFaith(target, fire));
                if (index == 3) movement?.Fall(marked, 0, fireColors[0]);
                if (index < 3) actors.At(13.5f, () => movement?.Fall(marked, index + 1, fireColors[index + 1]));
            });
        }
    }

    private void ResolveFallOfFaith(SimCharacter marked, bool fire)
    {
        if (!marked.IsAlive()) return;
        var baiters = world.Party.ActiveMembers().Where(p => p != marked)
            .OrderBy(p => Vector3.DistanceSquared(marked.Position, p.Position)).Take(fire ? 1 : 3).ToArray();
        if (!fire) actors.Helper(marked.Placement(), 9708).Cast(LightningHit, marked);
        foreach (var bait in baiters)
        {
            var helper = actors.Helper(marked.Placement().Face(bait.Position), 9708);
            if (fire) helper.Cast(FireCone with { Area = FireCone.Area with { AdjustTargets = (_, hits) => hits.Append(marked).Distinct().ToArray() } });
            else actors.At(.32f, () => helper.Cast(LightningCone with
            {
                Area = LightningCone.Area with { AdjustTargets = (_, hits) => hits.Where(p => p != marked).ToArray() }
            }));
        }
    }

    private void Explosions()
    {
        int side = rng.NextBool() ? 1 : -1;
        var counts = rng.Shuffle(rng.Next(3) switch { 0 => new[] { 2, 2, 2 }, 1 => new[] { 1, 2, 3 }, _ => new[] { 1, 1, 4 } });
        bool fire = rng.NextBool();
        var assigned = new Vector3[8];
        assigned[0] = new(-side * 12, 0, -7.5f);
        assigned[1] = new(-side * 12, 0, 7.5f);
        int slot = 2;
        for (int i = 0; i < 3; i++)
        {
            var location = new Vector3(side * (i == 1 ? 16 : 13.11f), 0, (i - 1) * 9.18f);
            var helper = actors.Helper(new(location, 0), 9707);
            for (int person = 0; person < counts[i]; ++person) assigned[slot++] = location;
            CastTower(actors, helper, counts[i], fire);
        }
        boss.SetRotation(MathF.PI);
        // Both first sword lanes are 5y wide on each side. Stay at the inner safe edge
        // until the first snapshot, then take the knockback or move out for lightning.
        float start = world.Events.Elapsed;
        movement?.Move(role => new((role.IsTank() ? -side : side) * 6.2f, 0,
            role.IsTank() ? 0 : assigned[(int)role].Z * .25f), arriveBy: start + 6.1f);
        if (fire)
        {
            actors.At(6.6f, () => movement?.Move(role => new((role.IsTank() ? -side : side) * 1.3f, 0, role.IsTank() ? 0 : assigned[(int)role].Z * .75f),
                arriveBy: start + 8.1f));
            actors.At(9f, () => movement?.Move(role => assigned[(int)role], arriveBy: start + 10.1f));
        }
        else actors.At(6.6f, () => movement?.Move(role => assigned[(int)role], arriveBy: start + 8.1f));
        Sword(boss, fire, towersUp: true);
        // Keep the two real Burn Mark baits separated until both impacts, then return for enrage uptime.
        actors.At(11.9f, () => movement?.RegroupAfterTowers(side, world.Events.Elapsed + 3.7f));
    }

    public void OnActionResolved(ActionResolved e)
    {
        if (disposed) return;
        if (e.Action.ActionId is 40130 or 40162)
        {
            var origin = e.Origin;
            var side = new Vector3(MathF.Cos(origin.Rotation), 0, -MathF.Sin(origin.Rotation));
            foreach (var target in e.Hits)
            {
                float sign = Vector3.Dot(target.Position - origin.Position, side) >= 0 ? 1f : -1f;
                float heading = origin.Rotation + sign * MathF.PI / 2;
                actors.At(e.ReleaseDelay, () => { if (target.IsAlive()) target.Push(heading, 15f, .5f); });
            }
        }
    }

    private sealed class TowerSoak(int required) : IEnemyActionEffect
    {
        internal bool Underfilled { get; private set; }
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            Underfilled = hits.Count < required;
            Damage().Apply(ctx, hits);
        }
    }

    internal static void CastTower(FruMechanicActors actors, SimEnemy tower, int required, bool fire)
    {
        uint[] actions = fire ? [40131, 40122, 40123, 40124] : [40135, 40125, 40126, 40127];
        var soak = new TowerSoak(required);
        tower.Cast(new EnemyAction(actions[required - 1])
        {
            Effects = [soak], Timing = new() { DamageDelay = CastSpec.ActionEffectOffset + .62f },
            OnNativeRelease = _ =>
            {
                if (soak.Underfilled) actors.At(2.095f, () => tower.Cast(new EnemyAction(fire ? 40132u : 40136u)
                {
                    Effects = [Damage()], Timing = new() { DamageDelay = fire ? .624f : .224f }
                }));
            }
        });
    }

    private void Bleed(StatusAdded e)
    {
        var source = ActionActorSnapshot.Capture(boss);
        if (source == null) return;
        var context = world.DamageContext;
        var hit = new IncomingHit(56_031, 85_149, 56_031, 85_149);
        var random = world.Stream("eden.fatebreaker.bleed");
        if (e.Holder is not ISimPartyMember seat || !world.Party.AllMembers().Contains(e.Holder)) return;
        var member = e.Holder;
        if (ActionActorSnapshot.Capture(member) is not { } target || member.FindStatus(2951, boss.GameObjectId) is not { } status) return;
        long revision = status.Revision;
        // All five 2951 ticks keep the recipient's application multiplier in the source pull,
        // while shields acquired during the bleed can absorb a later tick.
        var numbers = world.Numbers;
        var mitigation = member.ActiveStatusSnapshot.Select(s => s.StatusId)
            .Concat(numbers?.EnemyDebuffs(boss) ?? []).Distinct().ToArray();
        // Periodic damage follows the recipient's three-second clock, independent of cast time.
        float first = (BleedTickPhase[(int)seat.Role] - world.Events.Elapsed % 3 + 3) % 3;
        for (int tick = 0; tick < 5; ++tick) actors.At(first + 3 * tick, () =>
        {
            if (context != world.DamageContext || !source.IsCurrent || !target.IsCurrent || !status.IsActive || status.Revision != revision) return;
            if (member.PracticeProtected) return;
            bool exact = world.PrepareEnemyDamageAbsorption != null;
            uint damage = IncomingDamage.Taken(member, hit, DamageKind.Magic, random, world.Party.IsBotDriven(member),
                includeShields: !exact, numbers: numbers, snapshot: mitigation);
            if (!exact || damage == 0)
            {
                member.ApplyDamage(damage, 40170, "Burnished Glory bleed", boss);
                return;
            }
            var absorption = world.PrepareEnemyDamageAbsorption!(member, damage);
            var execution = Guid.NewGuid();
            if (absorption == null || !absorption.IsCurrent() || !absorption.Commit(execution))
            {
                world.Fail("Burnished Glory could not confirm the recipient's shield layers.", freeze: true);
                return;
            }
            var before = member.Health;
            var taken = member.ApplyDamage(absorption.HealthDamage, 40170, "Burnished Glory bleed", boss, execution);
            if (taken == Math.Min(before, absorption.HealthDamage) && member.Health == before - taken)
                absorption.Confirm(execution);
            else
            {
                absorption.Uncertain(execution);
                world.Fail("Burnished Glory could not confirm the recipient's health change.", freeze: true);
            }
        });
    }

    public void OnStatusAdded(StatusAdded e)
    {
        if (!disposed && e.StatusId == 2951 && e.Caster == boss && e.Action == Glory) Bleed(e);
    }

    public void OnStatusLost(StatusLost e)
    {
        if (!disposed && e.StatusId == 4165 && boundTargets.Remove(e.Holder) && e.Reason == StatusLossReason.Died)
            actors.Helper(e.Holder.Placement(), 9708).Cast(FailedMark);
    }

    public void OnActionReleased(ActionReleased e)
    {
        if (disposed || !ReferenceEquals(e.Caster, boss) || e.Sequence == 0) return;
        if (e.Action.ActionId == 40128) rules.Resolve(40128);
    }

    public void OnDamageApplied(DamageApplied e) { if (!disposed) Receipts.Accept(e); }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        boss.CancelCast(CastCancelReason.Cancelled);
        foreach (var tether in tethers) tether.Despawn();
        opening.Dispose();
        actors.Dispose();
    }
}
