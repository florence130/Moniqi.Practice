using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Umad.P1TeleTrouncing;

public sealed class UmadP1TeleTrouncingAi : IScenarioAi<UmadP1TeleTrouncingState>
{
    public string Name => "Tele-trouncing";

    private static readonly Vector2 ConfettiStackSupportSpot = new(-6f, -6f);
    private static readonly Vector2 ConfettiSpreadSupportSpot = new(-4f, -4f);
    private static readonly Vector2 ConfettiStackDpsSpot = new(6f, 6f);
    private static readonly Vector2 ConfettiSpreadDpsSpot = new(4f, 4f);

    private const float RingRadius = 9f;
    private const float OutsideRadius = 15f;

    public void Run(UmadP1TeleTrouncingState state, SimWorld world)
    {
        var ai = new AiManager(world);

        ai.Move(7.5f, () => Spots(state, first: true), jitter: 0.5f, arrivalTime: 14.3f);
        ai.Move(14.4f, () => Spots(state, first: false), jitter: 0.5f, arrivalTime: 17.3f);
        ai.Move(17.5f, () => ConfettiSpots(state), jitter: 0.5f);
        ai.Move(23.6f, () => TetherSpots(state), jitter: 0.5f, arrivalTime: 27.5f);

        ai.Move(34.6f, () => MysteryFormation(state), jitter: 0.4f, arrivalTime: 39.5f);
        world.Events.Add(40.9f, () => FaceGaze(state, world));
    }

    private static readonly Vector2 Marker1 = new(-6f, -6f);
    private static readonly Vector2 Marker2 = new(6f, -6f);
    private static readonly Vector2 Marker3 = new(6f, 6f);
    private static readonly Vector2 Marker4 = new(-6f, 6f);
    private const float SpreadWallRadius = 18f;
    private static readonly Vector2 NorthSpot = new(0f, -SpreadWallRadius);
    private static readonly Vector2 WestSpot = new(-SpreadWallRadius, 0f);
    private static readonly Vector2 SouthSpot = new(0f, SpreadWallRadius);
    private static readonly Vector2 EastSpot = new(SpreadWallRadius, 0f);

    private static readonly (PartyRole Role, Vector2 Spot)[] RangedSpread =
    [
        (PartyRole.PhysRangedDps, NorthSpot), (PartyRole.CasterDps, WestSpot),
        (PartyRole.RegenHealer, SouthSpot), (PartyRole.ShieldHealer, EastSpot),
    ];
    private static readonly (PartyRole Role, Vector2 Marker)[] MeleeSpread =
    [
        (PartyRole.MeleeDpsA, Marker1), (PartyRole.MainTank, Marker2),
        (PartyRole.OffTank, Marker3), (PartyRole.MeleeDpsB, Marker4),
    ];
    private static readonly float[] BothWays = [1f, -1f];

    private const float SpreadLineMargin = 1.5f;
    private const float SpreadSeparation = 6f;
    private const float MarkerNudgeMax = 2f;

    private static IAiMove MysteryFormation(UmadP1TeleTrouncingState state)
        => state.FireIsStack ? StackFormation(state) : SpreadFormation(state);

    private static readonly Vector2 NwCorner = Vector2.Normalize(new Vector2(-1f, -1f));
    private static readonly Vector2 SeCorner = Vector2.Normalize(new Vector2(1f, 1f));
    private const float StackCornerRadius = 8.485f;

    private static IAiMove StackFormation(UmadP1TeleTrouncingState state)
    {
        var off = state.ThunderRealOffset;
        var o = state.ThunderOrientation;
        var dpsSpot = StackCorner(NwCorner, off, o);
        var supportsSpot = StackCorner(SeCorner, off, o);

        var coords = new Vector2?[8];
        foreach (var role in state.Debuffs.Keys)
            coords[(int)role] = UmadP1TeleTrouncingState.IsDps(role) ? dpsSpot : supportsSpot;
        return AiMove.Create(coords).NaturalOrder();
    }

    private static Vector2 StackCorner(Vector2 dir, int off, float o)
    {
        var spot = dir * StackCornerRadius;
        if (ThrummingThunder.Clearance(spot, off, o) >= 2f) return spot;
        var perp = new Vector2(-dir.Y, dir.X);
        foreach (var sign in BothWays)
            for (var n = 1f; n <= 4f; n += 1f)
            {
                var q = spot + perp * (n * sign);
                if (ThrummingThunder.Clearance(q, off, o) >= 2f) return q;
            }
        for (var r = StackCornerRadius + 1f; r <= 17f; r += 0.5f)
            if (ThrummingThunder.Clearance(dir * r, off, o) >= 2f) return dir * r;
        return spot;
    }

    private static IAiMove SpreadFormation(UmadP1TeleTrouncingState state)
    {
        var off = state.ThunderRealOffset;
        var o = state.ThunderOrientation;
        var crossNorth = CrossAxisNorth(o);
        var coords = new Vector2?[8];
        var taken = new List<Vector2>();

        foreach (var (role, cardinal) in RangedSpread)
        {
            var spot = SlideAlongWall(cardinal, off, o);
            coords[(int)role] = spot;
            taken.Add(spot);
        }

        var displaced = new List<PartyRole>();
        foreach (var (role, marker) in MeleeSpread)
        {
            if (ClearNearMarker(marker, off, o, crossNorth, taken) is { } spot)
            {
                coords[(int)role] = spot;
                taken.Add(spot);
            }
            else
            {
                displaced.Add(role);
            }
        }
        foreach (var role in displaced)
        {
            var spot = NearestSafeSpread(off, o, taken);
            coords[(int)role] = spot;
            taken.Add(spot);
        }

        return AiMove.Create(coords).NaturalOrder();
    }

    private static Vector2? ClearNearMarker(Vector2 marker, int off, float o, Vector2 crossNorth, List<Vector2> taken)
    {
        for (var step = 0f; step <= MarkerNudgeMax; step += 1f)
            foreach (var sign in BothWays)
            {
                var q = marker + crossNorth * (step * sign);
                if (ThrummingThunder.Clearance(q, off, o) < SpreadLineMargin) continue;
                if (taken.Exists(t => Vector2.Distance(t, q) < SpreadSeparation)) continue;
                return q;
            }
        return null;
    }

    private static void FaceGaze(UmadP1TeleTrouncingState state, SimWorld world)
    {
        var source3 = state.GazeInverted
            ? UmadP1TeleTrouncingScenario.GazeSourceInverted
            : UmadP1TeleTrouncingScenario.GazeSourceNormal;
        var source = new Vector2(source3.X, source3.Z);

        for (var i = 0; i < 8; i++)
        {
            if (world.Party.Get(i) is not { } member || !member.IsAlive()) continue;
            if (member is SimPlayer && !DebugBotControl.Enabled) continue;
            var p = new Vector2(member.Position.X, member.Position.Z);
            var faceToward = state.GazeInverted ? source : 2f * p - source;
            member.Face(new Vector3(faceToward.X, 0f, faceToward.Y));
        }
    }

    private static Vector2 CrossAxisNorth(float orientation)
    {
        var rot = ThrummingThunder.BaseRotation * orientation;
        var right = new Vector2(MathF.Cos(rot), -MathF.Sin(rot));
        return right.Y < 0f ? right : -right;
    }

    private static Vector2 NearestSafeSpread(int realOffset, float orientation, List<Vector2> taken)
    {
        for (var r = 0f; r <= 16f; r += 1f)
            for (var deg = 0; deg < 360; deg += 15)
            {
                var th = deg * MathF.PI / 180f;
                var q = new Vector2(MathF.Sin(th) * r, MathF.Cos(th) * r);
                if (ThrummingThunder.Clearance(q, realOffset, orientation) < SpreadLineMargin) continue;
                if (taken.Exists(t => Vector2.Distance(t, q) < SpreadSeparation)) continue;
                return q;
            }
        return Vector2.Zero;
    }

    private static Vector2 SlideAlongWall(Vector2 cardinal, int realOffset, float orientation)
    {
        if (ThrummingThunder.Clearance(cardinal, realOffset, orientation) >= SpreadLineMargin) return cardinal;
        var outward = Vector2.Normalize(cardinal);
        var tangent = new Vector2(-outward.Y, outward.X);
        for (var t = 1.5f; t <= 16f; t += 1.5f)
            foreach (var sign in BothWays)
            {
                var q = cardinal + tangent * (t * sign);
                if (q.Length() <= 19.5f && ThrummingThunder.Clearance(q, realOffset, orientation) >= SpreadLineMargin)
                    return q;
            }
        for (var pull = 2f; pull <= 12f; pull += 2f)
        {
            var q = cardinal - outward * pull;
            if (ThrummingThunder.Clearance(q, realOffset, orientation) >= SpreadLineMargin) return q;
        }
        return cardinal;
    }

    private static IAiMove Spots(UmadP1TeleTrouncingState state, bool first)
    {
        var coords = new Vector2?[8];
        foreach (var role in state.Debuffs.Keys)
        {
            var (at7, at10) = state.SpotsInExpiryOrder(role);
            coords[(int)role] = first ? at7 : at10;
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static IAiMove ConfettiSpots(UmadP1TeleTrouncingState state)
    {
        var coords = new Vector2?[8];
        foreach (var role in state.Debuffs.Keys)
        {
            var isDps = UmadP1TeleTrouncingState.IsDps(role);
            var isStack = role == (isDps ? state.ConfettiStackDps : state.ConfettiStackSupport);
            coords[(int)role] = (isDps, isStack) switch
            {
                (false, true) => ConfettiStackSupportSpot,
                (false, false) => ConfettiSpreadSupportSpot,
                (true, true) => ConfettiStackDpsSpot,
                (true, false) => ConfettiSpreadDpsSpot,
            };
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static readonly Vector2 PhysRangedDpsSpot = CardinalVec(TelePortentDirection.Up) * OutsideRadius;
    private static readonly Vector2 MainTankSpot = CardinalVec(TelePortentDirection.Up) * RingRadius;
    private static readonly Vector2 ShieldHealerSpot = CardinalVec(TelePortentDirection.Right) * OutsideRadius;
    private static readonly Vector2 MeleeDpsBSpot = CardinalVec(TelePortentDirection.Right) * RingRadius;
    private static readonly Vector2 RegenHealerSpot = CardinalVec(TelePortentDirection.Down) * OutsideRadius;
    private static readonly Vector2 MeleeDpsASpot = CardinalVec(TelePortentDirection.Down) * RingRadius;
    private static readonly Vector2 CasterDpsSpot = CardinalVec(TelePortentDirection.Left) * OutsideRadius;
    private static readonly Vector2 OffTankSpot = CardinalVec(TelePortentDirection.Left) * RingRadius;

    private static IAiMove TetherSpots(UmadP1TeleTrouncingState state)
    {
        var coords = new Vector2?[8];
        foreach (var role in state.Debuffs.Keys)
        {
            coords[(int)role] = role switch
            {
                PartyRole.PhysRangedDps => PhysRangedDpsSpot,
                PartyRole.MainTank => MainTankSpot,
                PartyRole.ShieldHealer => ShieldHealerSpot,
                PartyRole.MeleeDpsB => MeleeDpsBSpot,
                PartyRole.RegenHealer => RegenHealerSpot,
                PartyRole.MeleeDpsA => MeleeDpsASpot,
                PartyRole.CasterDps => CasterDpsSpot,
                PartyRole.OffTank => OffTankSpot,
                _ => Vector2.Zero,
            };
        }
        return AiMove.Create(coords).NaturalOrder();
    }

    private static Vector2 CardinalVec(TelePortentDirection cardinal) => cardinal switch
    {
        TelePortentDirection.Up => new Vector2(0f, -1f),
        TelePortentDirection.Down => new Vector2(0f, 1f),
        TelePortentDirection.Right => new Vector2(1f, 0f),
        TelePortentDirection.Left => new Vector2(-1f, 0f),
        _ => Vector2.Zero,
    };
}
