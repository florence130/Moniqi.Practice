using System;
using System.Numerics;
using static AnoMech.Scenarios.Tea.TeaArena;

namespace AnoMech.Scenarios.Tea.P2BruteJustice;

internal sealed partial class BruteJustice
{
    private static readonly Vector2 JusticePull = new(11.4f, -9.2f), ChaserPull = new(-7.6f, 16);
    private static readonly Vector2[] Center =
    [
        new(0, -3.4f), new(0, 3.4f), new(-3.4f, 0), new(3.4f, 0),
        new(2.4f, -2.4f), new(-2.4f, 2.4f), new(-2.4f, -2.4f), new(2.4f, 2.4f)
    ];

    private void PlanRoute()
    {
        Move(0, i => Center[i]);
        Move(22.6f, i => ChakramLane(i, false));
        Move(30.2f, i => ChakramLane(i, true), true);
        Move(31.6f, i => Vector2.Normalize(Center[i]) * 7, true);
        Move(32.85f, i => Center[i], true);
        Move(36.5f, i => i is 4 or 6 or 7 ? Center[i % 4] : null);
        Move(38, i => i switch { 0 => new(-11, -10), 1 => new(0, 15), 5 => null, _ => Center[i] });
        Move(39.9f, i => i == 5 ? new(0, 5.5f) : null);
        Move(43.85f, i => i == 1 ? new(0, 5.5f) : null, true);
        Move(46.15f, i => i switch { 1 => new(-4, 10), 5 => new(3, 7), _ => null }, true);
        Move(47.9f, FirstCompression, true);
        Move(51.5f, LeaveFirstCompression, true);
        PlanMissileRoute();
        Move(75, SecondCompression, true);
        Move(77.35f, i => i == 1 ? ChaserPull : null, true);
        PlanShieldRoute();
        Move(102, SeparateCompressions, true);
        Move(104.5f, ThirdCompression, true);
        Move(110.5f, i => i == 1 ? IceOrigin + new Vector2(0, 4.4f) : null, true);
        PlanGavelRoute();
        Move(131.5f, i => i < 2 ? new(-14, -9) : new(-12, -8), true);
        Move(135.6f, i => i < 2 ? new(-15, 2) : null, true);
        Move(145, i => i == 6 ? new(15.5f, 2) : null, true);
        Move(149, i => i != 6 ? new(-18, 0) : null, true);
        Move(156.2f, i => i == 6 ? new(18, 5) : null, true);
        Move(163.5f, _ => Vector2.Zero, true);
    }

    private Vector2 ChakramLane(int seat, bool returning)
    {
        ReadOnlySpan<int> octants = [0, 4, 6, 2, 1, 5, 7, 3];
        var offset = (octants[seat] - (int)(safeAxis / 45) + 9) % 8;
        var axis = safeAxis + (offset >= 4 ? 180 : 0);
        var lane = offset % 4;
        return returning ? Clock(axis + lane * 26 - 28, 10) : Clock(axis + (lane - 1.5f) * 20, 18);
    }

    private Vector2? FirstCompression(int i)
    {
        if (i == 0) return new(-11, -10);
        if (i == 1) return new(-4, 10);
        if (i == lightningSeat) return new(7, 0);
        if (i == waterSeat) return new(-13.75f, 0);
        return i switch
        {
            2 or 3 => new(3, 0),
            4 => new(-9, -3), 5 => new(4, 11),
            6 => new(-9, 0), _ => new(-9, 3)
        };
    }

    private Vector2? SecondCompression(int i) => i switch
    {
        0 => JusticePull, 1 => new(-4, 15.5f),
        2 => new(0, -2), 3 => new(0, 2), 5 => new(2, 11),
        _ when Seat(i) == water => new(17.1f, 0),
        4 => new(13, -3.5f), _ => new(13, NorthCounter(i) ? 0 : 3.5f)
    };

    private Vector2? SeparateCompressions(int i)
    {
        if (i == 1) return new(-8, 15.5f);
        if (i == 0 || Seat(i) == lightning || Seat(i) == secondWater) return ThirdCompression(i);
        return i switch { 2 or 3 => new(3, 7), 5 => new(3, 11), _ => new(8, Meeting(i, true).Y) };
    }

    private Vector2? ThirdCompression(int i) => i switch
    {
        0 => new(1, -12), 1 => IceOrigin + new Vector2(0, 11), 5 => new(3, 11),
        _ when Seat(i) == lightning => new(-9, 0),
        _ when Seat(i) == secondWater => new(-6, -3),
        _ when Seat(i) == water => new(17.1f, 0),
        2 or 3 => new(13, 4), 4 => new(13, -4),
        _ => new(13, NorthCounter(i) ? -1.25f : 1.25f)
    };

    private void PlanShieldRoute()
    {
        Move(81, i => i switch
        {
            0 => JusticePull, 4 => new(0, -12), 1 => Flat(chaser) + new Vector2(-1.35f, -5.1f),
            2 => new(1, -5.2f), 3 => new(1, 5.2f),
            6 or 7 => new(8, NorthCounter(i) ? -2 : 1.5f),
            _ => ShieldLine(i)
        }, true);
        Move(82.3f, i => i >= 6 ? ShieldLine(i) : null, true);
        Move(84, i => i is 2 or 3 ? ShieldLine(i) : null, true);
        Move(85.7f, i => i == 0 ? FlameBait() : null, true);
        Move(89.75f, i => i is 0 or 1 or 4 ? ShieldLine(i) : null, true);
        Move(94.5f, i => InitialCarrier(i) ? null : Meeting(i, false), true);
        Move(98, i => InitialCarrier(i) ? null : Meeting(i, true), true);
        Move(100.2f, i => new Vector2(i < 4 ? -1 : -6, Meeting(i, true).Y), true);
    }

    private Vector2 FlameBait()
    {
        var from = Flat(justice);
        var to = tornado is { IsActive: true } ? Flat(tornado) : new Vector2(17.1f, 0);
        return Within(from, to, .1f) ? from : from + Vector2.Normalize(to - from) * 2.5f;
    }

    private Vector2 ShieldLine(int i)
    {
        var row = i switch { 0 or 4 => 0, 1 or 5 => 3, 2 => 1, 3 => 2, _ => NorthCounter(i) ? 1 : 2 };
        return new(i < 4 ? -1.5f : -5.5f, -5.5f + row * 3.5f);
    }

    private Vector2 Meeting(int i, bool touch)
    {
        if (InitialCarrier(i) || thirdDonor[i] < 0) return ShieldLine(i);
        var partner = ShieldLine(thirdDonor[i]);
        return touch ? partner : new(ShieldLine(i).X, partner.Y);
    }

    private void PlanGavelRoute()
    {
        Move(110.5f, i => ThirdCompression(i) is { X: > 8 } point ? point - new Vector2(8, 0) : null, true);
        for (var color = 0; color < 4; ++color)
        {
            var lane = color;
            Move(111.7f + .85f * lane, i => i != 1 && !InitialCarrier(i) && Color(Seat(i)) == lane ? IceLane(lane) : null, true);
        }
        Move(116.6f, i => i != 1 && !InitialCarrier(i) ? IceRow(i) : null, true);
        Move(118.1f, i => i != 1 && InitialCarrier(i) ? IceLane(required[i]) : null, true);
        Move(121.3f, i => i != 1 && InitialCarrier(i) ? IceRow(i) : null, true);
        Move(122.65f, i => i == 1 ? IceLane(required[i]) : null, true);
        Move(125.9f, i => i == 1 ? IceRow(i) : null, true);
    }

    private Vector2 IceOrigin => ice is { IsActive: true } ? Flat(ice) : new(-13.75f, 0);
    private Vector2 IceLane(int color) => IceOrigin + new Vector2(6, -3.6f - color * 2.2f);
    private Vector2 IceRow(int i) => IceLane(required[i]) - new Vector2(6, 0);
}
