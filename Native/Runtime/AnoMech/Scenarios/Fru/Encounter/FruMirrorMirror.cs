using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal readonly record struct FruMirrorLayout(int Blue, int RedA, int RedB)
{
    // RedA is the ranged mirror. At equal distances look from center away from white.
    internal bool Equidistant => (RedA - Blue + 8) % 8 == 3 && (RedB - Blue + 8) % 8 == 5;
    internal static FruMirrorLayout Roll(Rng rng) => Relative(rng.Next(8), rng.NextObj(1, 2, 3), rng.NextSign());

    internal static FruMirrorLayout Relative(int blue, int near, int direction) =>
        near == 3 ? new(blue, (blue + 3) % 8, (blue + 5) % 8) :
            new(blue, (blue + direction * near + 8) % 8, (blue + direction * (near + 2) + 8) % 8);

    // Far red and near red are perpendicular axes through the arena center.
    internal Vector3 FromRedAxes(Vector2 point) => (Position(RedB) * point.X + Position(RedA) * point.Y) / 20f;

    internal static Vector3 Position(int octant)
    {
        float angle = octant * MathF.PI / 4;
        return new(20 * MathF.Sin(angle), 0, -20 * MathF.Cos(angle));
    }
}

// Schedule at Mirror, Mirror cast start on the current Usurper. The tank controls the
// boss position for the first donut. Only the three mirrors have fixed arena positions.
internal sealed class FruMirrorMirror : IDisposable
{
    private readonly SimWorld world;
    private readonly SimEnemy usurper;
    private readonly FruMechanicActors actors;
    private readonly FruMirrorLayout layout;
    private readonly FruPositioning? movement;
    private readonly Func<SimCharacter?>? aggro;
    private readonly bool pairs, supportPairs;
    private SimEnemy? blue, redA, redB;
    private readonly List<(SimEnemy Source, SimCharacter Target)> banishMarks = [];

    // MMW/Moogle 17:03–17:19, ranged on the left. Healers and melee move in,
    // ranged and tanks spread out or join their numbered partners on the inside.
    // Coordinates are measured along the melee and ranged red axes respectively.
    private static readonly Vector2[] Spread = [new(17.55f, -1.75f), new(12, -6.65f), new(0, 5.6f), new(5.2f, 11.4f),
        new(11.8f, 6.3f), new(6.75f, -1.45f), new(-10.25f, 8.4f), new(.3f, 16.9f)];
    // 6MaK/6, the last position sample of each seat at +122.132–122.311 before the center warp.
    private static readonly Vector2[] Return = [new(5.98f, .05f), new(8.54f, -.69f), new(.33f, 5.09f), new(-4.50f, 7.91f),
        new(6.25f, -3.35f), new(5.99f, 1.36f), new(-1.98f, -.21f), new(.31f, 8.27f)];

    internal FruMirrorMirror(SimWorld world, SimEnemy usurper, FruPositioning? movement = null, Func<SimCharacter?>? aggro = null)
    {
        this.movement = movement;
        this.aggro = aggro;
        this.world = world;
        this.usurper = usurper;
        layout = FruMirrorLayout.Roll(world.Rng);
        pairs = world.Rng.NextBool();
        supportPairs = world.Rng.NextBool();
        FruTargets.ResolveSplit(FruTargets.For(world), "fru.mirror", ref pairs, ref supportPairs);
        actors = new(world);
        Schedule();
    }

    private void Schedule()
    {
        usurper.Cast(40179);
        actors.At(3f, () =>
        {
            world.Teaching.Explain(0, 15.1f, "镜中奇遇", "首领和白镜各朝最近四人放扇形。", role =>
                $"白镜在{OctantName(layout.Blue)}，两侧各点最近四人。" + (Melee(role)
                    ? "面向白镜对面，在首领脚下 MT 左前、ST 右前、D1 左后、D2 右后。"
                    : "场中面向白镜，贴白镜从左到右 H1 D3 D4 H2，治疗靠场边。"));
            blue = Mirror(layout.Blue);
            redA = Mirror(layout.RedA);
            redB = Mirror(layout.RedB);
            if (aggro?.Invoke() is { } tank)
            {
                movement?.Move(role => FirstSpot(role, usurper.Position), role => !Melee(role) && (role != PartyRole.PhysRangedDps || !DanceAtBoss));
                usurper.SetTarget(tank, follow: false);
            }
            world.Announce($"白镜在{OctantName(layout.Blue)}，红镜在{OctantName(layout.RedA)}和{OctantName(layout.RedB)}。");
        });
        // In 6MaK/6 the current tank walks 17.6y opposite blue before the cast.
        // The boss follows to 9y; only then does the tank join the four melee baits.
        actors.At(6.2f, () =>
        {
            if (blue == null || aggro?.Invoke() is not ISimPartyMember seat) return;
            movement?.Move(_ => -blue.Position * .898f, role => role == seat.Role);
        });
        actors.At(7.0f, () =>
        {
            if (blue == null) return;
            var holder = aggro?.Invoke() as ISimPartyMember;
            movement?.Move(role => FirstSpot(role, -blue.Position * .45f), role => Melee(role) && role != holder?.Role,
                arriveBy: world.Events.Elapsed + 4.15f);
        });
        // DNC stays in its burst until +96.2, then crosses from the boss to blue after Tillana.
        actors.At(7.3f, () =>
        {
            if (blue != null && DanceAtBoss) movement?.Move(_ => -blue.Position * .30f, role => role == PartyRole.PhysRangedDps);
        });
        // At +94.388 the original still swings from center while its tank is 10y out.
        actors.At(8.52f, () => { if (aggro?.Invoke() is { } tank) usurper.Follow(tank); });
        // The holder keeps walking out after Shiva has covered nine yalms. Hold the
        // original there for the first kick while the baits take their places.
        actors.At(10.04f, () => { if (aggro != null) usurper.Follow(null); });
        actors.At(11.15f, () =>
        {
            movement?.Move(role => FirstSpot(role, usurper.Position), role => role != PartyRole.PhysRangedDps,
                arriveBy: world.Events.Elapsed + 5.7f);
            usurper.Cast(FruActions.ScytheKick);
        });
        actors.At(12.85f, () => movement?.Move(role => FirstSpot(role, usurper.Position), role => role == PartyRole.PhysRangedDps,
            arriveBy: world.Events.Elapsed + 4.1f));
        actors.At(17.21f, () =>
        {
            blue?.Cast(FruActions.ScytheKick with { ActionId = 40204 });
            redA?.Cast(FruActions.ScytheKick with { ActionId = 40205 });
            redB?.Cast(FruActions.ScytheKick with { ActionId = 40205 });
        });
        actors.At(17.88f, () => { Proteans(usurper); Proteans(blue); });
        // The recorded WHM crosses the arena between the two groups for Rapture and
        // Medica III, then joins the near red mirror before the reflected kick.
        actors.At(18.1f, () =>
        {
            world.Teaching.Explain(0, 10.16f, "镜中奇遇 · 双红镜", "两面红镜各朝最近四人放扇形。", role =>
                (layout.Equidistant
                    ? $"两镜等距，背对白镜，远程左、近战右。去{OctantName(Melee(role) ? layout.RedB : layout.RedA)}侧红镜。"
                    : Melee(role) ? $"近战组去离白镜较远的{OctantName(layout.RedB)}侧红镜。" : $"远程组去离白镜较近的{OctantName(layout.RedA)}侧红镜。")
                + (Melee(role) ? "面向本镜从左到右 MT D1 D2 ST。" : "面向本镜从左到右 H1 D3 D4 H2。")
                + "靠另一面镜的 DPS 朝场中引扇形。");
            movement?.Move(role => role == PartyRole.RegenHealer ? Vector3.Zero : RedSpot(role),
                role => role is not (PartyRole.MeleeDpsA or PartyRole.MeleeDpsB));
            // The 6MaK/6 aggro holder leads the original around the far red before joining
            // the baits (+107.307 and +109.577). The boss walks to its target's hitbox.
            if (aggro?.Invoke() is { } tank)
            {
                usurper.Follow(tank);
                MoveTankThroughRed(tank, new(15.63f, -9.23f));
            }
        });
        // RPR was still striking the original at 1.74y at +106.013.
        actors.At(20.15f, () => movement?.Move(RedSpot, role => role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB,
            arriveBy: world.Events.Elapsed + 6.8f));
        actors.At(21.45f, () => { if (aggro?.Invoke() is { } tank) MoveTankThroughRed(tank, new(18.27f, 6.11f)); });
        actors.At(23.25f, () => movement?.Move(RedSpot, role => role == PartyRole.RegenHealer,
            arriveBy: world.Events.Elapsed + 3.8f));
        actors.At(23.8f, () => movement?.Move(RedSpot, role => role.IsTank()));
        actors.At(25.6f, () => movement?.Move(RedSpot, role => world.Party.Get(role) is { } m &&
            Vector3.Distance(m.Position, RedSpot(role)) > .75f));
        actors.At(27.81f, () => { Proteans(redA); Proteans(redB); });
        actors.At(28.26f, () =>
        {
            if (aggro != null) usurper.Follow(null);
            world.Teaching.Explain(0, 5.5f, "镜中奇遇 · 强放逐", "两人分摊或八人分散。", role => !pairs
                ? "八人分散，治疗和近战往场中靠，坦克和远程留外侧，别与他人重叠。"
                : (role.IsDps() != supportPairs ? "你有分摊点名，" : "搭档有分摊点名，") +
                  $"和 {SeatName((PartyRole)((int)role ^ 4))} 两人分摊，坦克找近战，远程找治疗。");
            movement?.Move(role => BanishSpot(layout, role, pairs), arriveBy: world.Events.Elapsed + 5f);
            foreach (var (role, member) in world.Party.FilledSlots())
                if (!pairs || role.IsDps() != supportPairs)
                    banishMarks.Add((actors.Helper(usurper.Placement(), BNpcNameId.Usurper), member));
            usurper.Cast(pairs ? ActionId.BanishPairsCast : ActionId.BanishSpreadCast);
            usurper.VoiceLine(VoiceLineId.Banish);
            world.Announce(pairs ? "强放逐，两人分摊" : "强放逐，八人分散");
        });
        actors.At(33.31f, Banish);
        actors.At(36f, Dispose);
    }

    private bool DanceAtBoss => world.Party.Get(PartyRole.PhysRangedDps)?.Proxy?.ClassJob == 38;

    private static bool Melee(PartyRole role) => role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;

    private Vector3 FirstSpot(PartyRole role, Vector3 bossSpot) => FirstSpot(layout, role, bossSpot);

    internal static Vector3 FirstSpot(FruMirrorLayout mirrors, PartyRole role, Vector3 bossSpot)
    {
        var white = FruMirrorLayout.Position(mirrors.Blue);
        return Melee(role) ? BaitSpot(bossSpot, -white, role, 145, -62, 62)
            : BaitSpot(white, white, role, 76, -32, 32);
    }

    private Vector3 RedSpot(PartyRole role) => RedSpot(layout, role);

    internal static Vector3 BanishSpot(FruMirrorLayout mirrors, PartyRole role, bool paired)
    {
        int seat = (int)role;
        if (paired && (role.IsTank() || role is PartyRole.PhysRangedDps or PartyRole.CasterDps)) seat ^= 4;
        if ((mirrors.RedB - mirrors.RedA + 8) % 8 != 2) seat ^= 1;
        return mirrors.FromRedAxes(Spread[seat]);
    }

    internal static Vector3 RedSpot(FruMirrorLayout mirrors, PartyRole role)
    {
        var (self, other) = Melee(role) ? (mirrors.RedB, mirrors.RedA) : (mirrors.RedA, mirrors.RedB);
        var origin = FruMirrorLayout.Position(self);
        bool otherOnRight = (other - self + 8) % 8 == 2;
        return BaitSpot(origin, origin, role, 68, otherOnRight ? -31 : 0, otherOnRight ? 0 : 31);
    }

    private void MoveTankThroughRed(SimCharacter tank, Vector2 point)
    {
        if (tank is ISimPartyMember seat && seat.Role.IsTank())
            movement?.Move(_ => layout.FromRedAxes(point), role => role == seat.Role);
    }

    private static Vector3 BaitSpot(Vector3 origin, Vector3 facing, PartyRole role, float outer, float left, float right)
    {
        // MMW/Moogle, Mirror, Mirror. Look out from center at each source independently.
        float degrees = role switch
        {
            PartyRole.MainTank or PartyRole.RegenHealer => -outer,
            PartyRole.OffTank or PartyRole.ShieldHealer => outer,
            PartyRole.MeleeDpsA or PartyRole.PhysRangedDps => left,
            _ => right
        };
        float angle = MathF.Atan2(-facing.X, -facing.Z) + degrees * MathF.PI / 180f;
        return origin + 2.7f * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
    }

    private readonly Dictionary<byte, uint> activeMirrorSlots = [];

    private SimEnemy Mirror(int octant)
    {
        // ContentDirectorManagedSG 181: slot 0 is a leftover E8S south mirror; slots 1..8 map octants 0..7 (N..NW).
        byte slot = (byte)(MapEffect.MirrorFirstSlot + (octant & 7));
        bool isBlue = octant == layout.Blue;
        activeMirrorSlots.Add(slot, isBlue ? MapEffect.BlueMirrorHide : MapEffect.RedMirrorHide);
        world.Map.AddEffect(isBlue ? MapEffect.BlueMirrorShow : MapEffect.RedMirrorShow, slot);
        var position = FruMirrorLayout.Position(octant);
        var mirror = actors.Spawn(new(17825, NameId: 9317, Level: 100,
            EnemyList: EnemyListMode.Never, Placement: new Placement(position, 0).Face(Vector3.Zero)));
        mirror.WhenSpawned(() => mirror.PlayActionTimeline(TimelineId.MirrorShow));
        actors.At(29.5f, () =>
        {
            mirror.PlayActionTimeline(TimelineId.MirrorHide);
            if (activeMirrorSlots.Remove(slot, out var hide)) world.Map.AddEffect(hide, slot);
        });
        return mirror;
    }

    private void Proteans(SimEnemy? caster)
    {
        if (caster == null) return;
        Vector3 origin = caster.Position;
        foreach (var bait in world.Party.ActiveMembers().OrderBy(m => Vector3.DistanceSquared(m.Position, origin)).Take(4))
            actors.Helper(new Placement(origin, 0).Face(bait.Position), BNpcNameId.Usurper).Cast(FruActions.HouseOfLightDiamondDust);
    }

    private void Banish()
    {
        // One pattern snapshots every marked position together, even if the actors arrived on different frames.
        if (banishMarks.Any(mark => mark.Target.IsAlive() && mark.Source.PacketSpawnPending))
        {
            actors.At(.01f, Banish);
            return;
        }
        var action = pairs ? FruActions.BanishPairs : FruActions.BanishSpread;
        foreach (var (source, target) in banishMarks)
        {
            if (!target.IsAlive()) continue;
            if (!source.TryResolveAndReleaseNow(action, target))
            {
                world.Fail("Mirror Banish could not resolve its marked source.", freeze: true);
                return;
            }
        }
        movement?.Move(role => layout.FromRedAxes(Return[(int)role]), arriveBy: world.Events.Elapsed + 3.13f);
    }

    public void Dispose()
    {
        foreach (var (slot, hide) in activeMirrorSlots) world.Map.AddEffect(hide, slot);
        activeMirrorSlots.Clear();
        actors.Dispose();
    }
}
