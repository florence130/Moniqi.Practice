using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Fru.FruConstants;

namespace AnoMech.Scenarios.Fru.Encounter;

internal readonly record struct FruMirrorLayout(int Blue, int RedA, int RedB)
{
    // Red mirrors span two octants. The blue mirror lies one or two octants beyond the nearer red.
    internal static FruMirrorLayout Roll(Rng rng) => Relative(rng.Next(8), rng.NextObj(1, 2), rng.NextSign());

    internal static FruMirrorLayout Relative(int blue, int near, int direction) =>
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

    // Coordinates along the far and near red axes, in the original eight-seat order.
    // 6MaK/6 P2 +119.804, 40223. myfV/8 +119.958–120.002, four separate 40222 pairs.
    private static readonly Vector2[] Spread = [new(5.98f, .05f), new(18.43f, -1.39f), new(.23f, 5.81f), new(-5.19f, 11.85f),
        new(11.14f, -7.43f), new(14.46f, 6.81f), new(-9.52f, 1.87f), new(6.87f, 13.50f)];
    private static readonly Vector2[] Pairs = [new(7.27f, 2.62f), new(14.14f, -7.09f), new(-6.77f, 11.35f), new(1.63f, 19.04f),
        new(7.39f, 2.40f), new(14.02f, -7.24f), new(-7.19f, 11.10f), new(1.68f, 18.33f)];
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
        actors = new(world);
        Schedule();
    }

    private void Schedule()
    {
        usurper.Cast(40179);
        actors.At(3f, () =>
        {
            blue = Mirror(layout.Blue);
            redA = Mirror(layout.RedA);
            redB = Mirror(layout.RedB);
            if (aggro?.Invoke() is { } tank)
            {
                movement?.Move(role => FirstSpot(role, usurper.Position), role => !Melee(role) && role != PartyRole.PhysRangedDps);
                usurper.SetTarget(tank, follow: false);
            }
            world.Announce($"Blue mirror {Clock(layout.Blue)}. Red mirrors {Clock(layout.RedA)} and {Clock(layout.RedB)}.");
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
            if (blue != null) movement?.Move(_ => -blue.Position * .30f, role => role == PartyRole.PhysRangedDps);
        });
        // At +94.388 the original still swings from center while its tank is 10y out.
        actors.At(8.52f, () => { if (aggro?.Invoke() is { } tank) usurper.Follow(tank); });
        actors.At(11.15f, () =>
        {
            if (aggro != null) usurper.Follow(null);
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
        actors.At(27.81f, () => { Proteans(redA); Proteans(redB); });
        actors.At(28.26f, () =>
        {
            if (aggro != null) usurper.Follow(null);
            movement?.Move(role => layout.FromRedAxes((pairs ? Pairs : Spread)[(int)role]), arriveBy: world.Events.Elapsed + 5f);
            usurper.Cast(pairs ? ActionId.BanishPairsCast : ActionId.BanishSpreadCast);
            world.Announce(pairs ? "Banish III: pairs" : "Banish III: spread");
        });
        actors.At(33.31f, Banish);
        actors.At(36f, Dispose);
    }

    private static bool Melee(PartyRole role) => role.IsTank() || role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB;

    private Vector3 FirstSpot(PartyRole role, Vector3 bossSpot) => BaitSpot(Melee(role) ? bossSpot : blue!.Position, role);

    private Vector3 RedSpot(PartyRole role)
    {
        // 6MaK/6 +113.681, the four actual 40206 targets at the far red mirror.
        return role switch
        {
            PartyRole.MainTank => layout.FromRedAxes(new(18.65f, -1.31f)),
            PartyRole.OffTank => layout.FromRedAxes(new(18.00f, -.14f)),
            PartyRole.MeleeDpsA => layout.FromRedAxes(new(19.33f, -1.95f)),
            PartyRole.MeleeDpsB => layout.FromRedAxes(new(19.49f, 2.43f)),
            _ => BaitSpot(redA!.Position, role, red: true)
        };
    }

    private void MoveTankThroughRed(SimCharacter tank, Vector2 point)
    {
        if (tank is ISimPartyMember seat && seat.Role.IsTank())
            movement?.Move(_ => layout.FromRedAxes(point), role => role == seat.Role);
    }

    private static Vector3 BaitSpot(Vector3 origin, PartyRole role, bool red = false)
    {
        // Leave the line to the other four players between the cone baits. With red
        // mirrors two octants apart that line is 45 degrees from the inward radius.
        int slot = ((int)role % 2) + (role.IsDps() ? 2 : 0);
        float degrees = slot switch { 0 => -79, 1 => red ? -16 : -36, 2 => red ? 16 : 36, _ => 79 };
        float angle = MathF.Atan2(-origin.X, -origin.Z) + degrees * MathF.PI / 180f;
        return origin + 2.7f * new Vector3(MathF.Sin(angle), 0, MathF.Cos(angle));
    }

    private static string Clock(int octant) => octant switch
    {
        0 => "N", 1 => "NE", 2 => "E", 3 => "SE", 4 => "S", 5 => "SW", 6 => "W", _ => "NW"
    };

    private SimEnemy Mirror(int octant)
    {
        var position = FruMirrorLayout.Position(octant);
        return actors.Spawn(new(17825, NameId: 9317, Level: 100,
            EnemyList: EnemyListMode.Never, Placement: new Placement(position, 0).Face(Vector3.Zero)));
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
        foreach (var member in world.Party.ActiveMembers())
        {
            if (pairs && member is ISimPartyMember seat && seat.Role.IsDps() == supportPairs) continue;
            actors.Helper(new(usurper.Position, 0), BNpcNameId.Usurper).Cast(pairs ? FruActions.BanishPairs : FruActions.BanishSpread, member);
        }
        // All marked helpers have snapshotted their actual hits on this frame.
        movement?.Move(role => layout.FromRedAxes(Return[(int)role]), arriveBy: world.Events.Elapsed + 3.13f);
    }

    public void Dispose() => actors.Dispose();
}
