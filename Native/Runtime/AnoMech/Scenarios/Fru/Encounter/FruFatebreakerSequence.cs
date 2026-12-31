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
    internal static readonly EnemyAction BoundStack = new(40167)
    {
        Effects = [new FruMortalityStack(4, VulnerableTo(StatusId.MagicVulnerabilityUp)), ApplyStatus(StatusId.MagicVulnerabilityUp, 1.96f)]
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
    private static readonly EnemyAction Enrage = new(40128) { PiercesTankProtection = true, Effects = [Damage(Severity.Lethal)] };
    private readonly SimWorld world;
    private readonly SimEnemy boss;
    private readonly FruEncounterRules rules;
    private readonly FruPositioning? movement;
    private readonly FruFatebreakerOpening opening;
    private readonly FruMechanicActors actors;
    private readonly Rng rng;
    private readonly List<SimTether> tethers = [];
    private readonly List<SimEnemy> images = [];
    private readonly List<SimStatus> fallMarks = [];
    private readonly HashSet<SimCharacter> boundTargets = [];
    private static readonly float[] BleedTickPhase = [.44f, .35f, .44f, .53f, 1.13f, .48f, 1.0f, .44f];
    private const float HideUtopianSkyAt = 35.58f;
    private const float ReturnAfterUtopianSky = 80.9f;
    private readonly float started, returnsAt;
    internal (double TargetableFor, double HiddenFor)? NextIntermission(SimEnemy target)
    {
        if (disposed || !ReferenceEquals(target, boss) || !boss.Targetable) return null;
        float elapsed = world.Events.Elapsed - started;
        return elapsed < HideUtopianSkyAt ? (HideUtopianSkyAt - elapsed, ReturnAfterUtopianSky - HideUtopianSkyAt) : null;
    }
    internal double? TimeUntilReturn => !disposed && !boss.Targetable && returnsAt > world.Events.Elapsed ? returnsAt - world.Events.Elapsed : null;
    private SimEnemy? towerBlastburn;
    internal float? TimeUntilTowerBlastburn => !disposed && towerBlastburn is { IsActive: true, IsCasting: true, CastActionId: 40130 } helper
        ? helper.CastTotalSeconds * (1 - helper.CastProgress) : null;
    private int boundStacksResolved;
    private bool disposed;
    internal FruDamageReceipts Receipts { get; }
    internal SimEnemy Original => boss;

    internal FruFatebreakerSequence(SimWorld world, SimEnemy boss, FruEncounterRules rules, Func<SimCharacter?> currentAggro, bool moveParty = false)
    {
        this.world = world;
        started = world.Events.Elapsed;
        returnsAt = started + ReturnAfterUtopianSky;
        this.boss = boss;
        this.rules = rules;
        Receipts = new(world, rules);
        Receipts.Bind(new(EdenActor.Fatebreaker), boss);
        movement = moveParty ? new(world) : null;
        opening = new(world, boss, currentAggro, movement);
        actors = new(world);
        rng = world.Stream("eden.fatebreaker");
        // ContentDirectorBattleTalk 34, rows 0 to 2. The cue times are provisional.
        actors.At(0f, () => BattleTalk(0));
        actors.At(7.98f, () => opening.Cyclonic(boss, false, rng.NextBool()));
        actors.At(19.96f, opening.PowderMark);
        actors.At(21.45f, () => movement?.RegroupAfterCyclonic(world.Events.Elapsed + 7.59f));
        actors.At(29.04f, Recenter);
        actors.At(31f, () => BattleTalk(1));
        actors.At(31.58f, () => opening.UtopianSky(rng.NextBool()));
        actors.At(49.34f, () => opening.Cyclonic(Image(Vector3.Zero), true, rng.NextBool()));
        actors.At(57.35f, TurnOfTheHeavens);
        actors.At(ReturnAfterUtopianSky, () =>
        {
            RemoveImages();
            boss.PlayActionTimeline(ActionTimelineId.WarpEnd);
            boss.SetTargetable(true);
        });
        actors.At(81.94f, () => boss.Cast(Glory));
        actors.At(91f, () => movement?.LineUpForFall());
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
        actors.At(EnrageCastAt, () =>
        {
            BattleTalk(2);
            boss.Cast(Enrage);
            movement?.CloseOnCastingBoss(boss);
        });
        foreach (float time in new[] { .808f, 3.837f, 6.866f, 27.349f, 30.376f, 81.85f, 89.90f, 92.93f, 116.24f, 124.30f, 133.26f, 146.50f, 149.52f })
            actors.At(time, () => { if (currentAggro() is { } tank) boss.Cast(Auto, tank); });
    }

    internal const float EnrageCastAt = 151.62f;

    // Stop before Cyclonic, Concitation, Fall of Faith and the tower assignments.
    // The Bound stacks must both have snapshotted before leaving their lanes.
    internal static bool CanRecoverMelee(float elapsed, int boundStacks) =>
        elapsed is >= .22f and < 7.98f or >= 21.45f and < 31.58f or >= 117.35f and < 125.86f or >= 151.62f ||
        elapsed is >= ReturnAfterUtopianSky and < 91f && boundStacks >= 2;

    internal void TrackTank(float elapsed, SimCharacter? target)
    {
        if (!disposed && CanRecoverMelee(elapsed, boundStacksResolved)) movement?.RecoverMelee(boss);
        if (target != null && boss.Targetable && !boss.IsCasting &&
            (elapsed < 7.98f || elapsed is >= 24f and < 29.04f or >= 121.4f and < 125.86f))
            boss.Face(target);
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
                bool large = (octant is >= 1 and <= 4) != eastSmall;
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
        if (towersUp && fireSword) towerBlastburn = helper;
    }

    // The fire follow-up pushes sideways. It has no damage event in the tower records.
    private sealed class BlastburnTargets : IEnemyActionEffect
    {
        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var member in hits) ctx.MarkHit(member);
        }
    }

    internal static bool BoundNorth(PartyRole role, PartyRole first, PartyRole second)
    {
        // The earlier seat goes north, irrespective of which clone supplied the line.
        // With both lines in one row, the opposite row's first seat fills the vacated spot.
        if (role == first || role == second) return (int)role == Math.Min((int)first, (int)second);
        if (first.IsDps() && second.IsDps() && role == PartyRole.MainTank) return false;
        if (!first.IsDps() && !second.IsDps() && role == PartyRole.MeleeDpsA) return true;
        return !role.IsDps();
    }

    private void BoundOfFaith(int safeSide)
    {
        var marked = FruTargets.Ordered(world, "fru.bound", rng.Shuffle(world.Party.ActiveMembers()), 2);
        if (marked.Length == 2 && marked[0] is ISimPartyMember first && marked[1] is ISimPartyMember second)
        {
            bool North(PartyRole role) => BoundNorth(role, first.Role, second.Role);
            world.Teaching.Explain(0, 13f, "束缚之囚", "TH 北，DPS 南。连线按 MT 至 D4 优先级分上下。", role =>
            {
                bool north = North(role);
                string why = role == first.Role || role == second.Role
                    ? $"你连到{(role == first.Role ? "西南" : "东南")}分身，按 MT、ST、H1、H2、D1 至 D4 排序，你是第 {(north ? 1 : 2)} 人"
                    : north == role.IsDps() ? "另一组两人连线，你换组补位" : "你没连线，留在原组";
                return $"{why}，去{(north ? "北" : "南")}组。躲开火剑后贴中线偏{(safeSide > 0 ? "东" : "西")}，被击退到小圈之间四人分摊。";
            });
            void Stack(float x) => movement?.Move(role => new(safeSide * x, 0, North(role) ? -5.4f : 5.4f));
            actors.At(1.95f, () => Stack(6));
            actors.At(6.15f, () => Stack(2));
        }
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

    private void BattleTalk(uint line) => world.Map.DirectorUpdate(0x80000027U, line, 2, 9707, boss.EntityId);

    private void FallOfFaith()
    {
        var marked = FruTargets.Ordered(world, "fru.fall", rng.Shuffle(world.Party.ActiveMembers()), 4);
        var fireColors = marked.Select(_ => rng.NextBool()).ToArray();
        int[] imageOctants = [7, 0, 1]; // NW, N, NE after Fatebreaker.
        float[] reveal = [0, 3.11f, 5.61f, 8.15f];
        for (int i = 0; i < marked.Length; i++)
        {
            int index = i;
            var target = marked[i];
            if (ActionActorSnapshot.Capture(target) is not { } recipient) continue;
            actors.At(reveal[i], () =>
            {
                if (!recipient.IsCurrent) return;
                var caster = index == 0 ? boss : Image(FruMirrorLayout.Position(imageOctants[index - 1]));
                bool fire = fireColors[index];
                caster.Cast(fire ? 40137u : 40140u);
                // The original and its three images release their fetters on separate cast clocks.
                float bindAt = index == 0 ? 9.68f : 9.59f;
                tethers.Add(world.Tether(caster, target, fire ? (ushort)249 : (ushort)287, bindAt));
                if (target.GrantFrom(1051, bindAt, 0, default) is { } prey) fallMarks.Add(prey);
                actors.At(bindAt - .09f, () =>
                {
                    if (!recipient.IsCurrent) return;
                    var helper = actors.Helper(target.Placement(), 9708);
                    helper.Cast(40172, target);
                    actors.At(1f, helper.Despawn);
                });
                actors.At(bindAt, () => { if (recipient.IsCurrent) caster.Cast(Fetters, target); });
                actors.At(bindAt + 2.05f, () => { if (recipient.IsCurrent) caster.Cast(fire ? 40138u : 40141u, target); });
                actors.At(13.06f, () => { if (recipient.IsCurrent) ResolveFallOfFaith(target, fire); });
                if (index == 3) movement?.Fall(marked, fireColors);
                else movement?.RevealFallLine(marked, fireColors, index);
                // Each half exchanges its two holders after the first fetters wear off.
                if (index < 2 && marked.Length == 4)
                    actors.At(13.9f, () => movement?.Fall(marked, fireColors, index));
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
        var counts = rng.Shuffle(rng.Next(3) switch { 0 => new[] { 2, 2, 2 }, 1 => new[] { 1, 2, 3 }, _ => new[] { 1, 1, 4 } }).ToArray();
        bool fire = rng.NextBool();
        var assigned = new Vector3[8];
        assigned[0] = new(-side * 12, 0, -7.5f);
        assigned[1] = new(-side * 12, 0, 7.5f);
        var fixedSeats = new[] { PartyRole.RegenHealer, PartyRole.ShieldHealer, PartyRole.CasterDps };
        var flexSeats = new[] { PartyRole.MeleeDpsA, PartyRole.MeleeDpsB, PartyRole.PhysRangedDps };
        var towers = new Vector3[3];
        for (int i = 0; i < 3; i++)
        {
            var location = new Vector3(side * (i == 1 ? 16 : 13.11f), 0, (i - 1) * 9.18f);
            var helper = actors.Helper(new(location, 0), 9707);
            towers[i] = location;
            assigned[(int)fixedSeats[i]] = location;
            CastTower(actors, helper, counts[i], fire);
        }
        for (int i = 0; i < 3; ++i)
            assigned[(int)flexSeats[i]] = towers[counts[i] == 1 ? Array.FindIndex(counts, count => count > 2) : i];
        boss.SetRotation(MathF.PI);
        world.Teaching.Explain(0, 11.8f, "爆印 · 人数塔", "双坦在对面引导，其余人按塔人数补位。", role =>
        {
            if (role.IsTank()) return $"双坦要把爆印引离踩塔人。去塔对侧的{(role == PartyRole.MainTank ? "北" : "南")}点，和另一坦拉开。";
            int tower = Array.IndexOf(towers, assigned[(int)role]);
            int home = Array.IndexOf(flexSeats, role);
            string reason = home < 0 ? "你是固定踩塔位" : home == tower
                ? "本位塔需要多人，你留在本位" : $"本位是单人塔，留给 {SeatName(fixedSeats[home])}，你去补人";
            return $"{reason}。先躲剑，再踩{(tower == 0 ? "北" : tower == 1 ? "中" : "南")}塔，共需 {counts[tower]} 人。";
        });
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
        // Both groups have snapshotted before they leave their lanes to meet the returning boss.
        if (e.Action.ActionId == 40167 && ++boundStacksResolved == 2)
            movement?.RegroupAfterBound(world.Events.Elapsed + 4f);
        if (e.Action.ActionId is 40130 or 40162)
        {
            var origin = e.Origin;
            var side = new Vector3(MathF.Cos(origin.Rotation), 0, -MathF.Sin(origin.Rotation));
            foreach (var target in e.Hits)
            {
                float sign = Vector3.Dot(target.Position - origin.Position, side) >= 0 ? 1f : -1f;
                float heading = origin.Rotation + sign * MathF.PI / 2;
                actors.At(e.ReleaseDelay, () =>
                {
                    if (!target.IsAlive()) return;
                    // Blastburn carries the group from its approach point to its assigned stack.
                    if (target.MoveDestination != null && world.Party.IsBotDriven(target))
                        target.StopMoving();
                    target.Push(heading, 15f, .5f, keepInPractice: true);
                });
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
        for (int tick = 0; tick < 5; ++tick)
        {
            int ordinal = tick;
            actors.At(first + 3 * tick, () =>
            {
                if (context != world.DamageContext || !source.IsCurrent || !target.IsCurrent || !status.IsActive || status.Revision != revision || member.PracticeProtected) return;
                bool exact = world.PrepareEnemyDamageAbsorption != null;
                uint damage = IncomingDamage.Taken(member, hit, DamageKind.Magic, random, world.Party.IsBotDriven(member),
                    includeShields: !exact, numbers: numbers, snapshot: mitigation);
                if (!exact)
                    member.ApplyDamage(damage, 40170, "持续伤害", boss);
                else if (status.DamageOrigin is { } origin)
                    origin.ApplyTick(world, status, ordinal, damage, DamageKind.Magic, "持续伤害");
                else
                    world.ReportUnconfirmedHit(40170, member, "Burnished Glory lost its confirmed status application");
            });
        }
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
        foreach (var prey in fallMarks) prey.Despawn();
        opening.Dispose();
        actors.Dispose();
    }
}
