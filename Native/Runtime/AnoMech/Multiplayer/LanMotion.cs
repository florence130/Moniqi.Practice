using System;
using System.Collections.Generic;

namespace AnoMech.Multiplayer;

// Consecutive movement samples can supersede each other. A discrete change
// starts a new group even when it is followed by another change in the same tick.
internal readonly record struct LanMotion(Guid Pull, long Group, long Frame, bool Roster)
{
    internal const int IntervalMs = 25;

    internal static LanMotion Of(MpMessage message) => message switch
    {
        SelfPoseMessage { Seq: 0 } p => new(p.Pull, p.MotionGroup, p.Frame, false),
        RolesSnapshotMessage { Seq: 0 } r => new(r.Pull, r.MotionGroup, r.Frame, true),
        _ => default
    };

    internal bool SupersededBy(LanMotion next) =>
        Group > 0 && Group <= Frame && Pull != Guid.Empty && Pull == next.Pull &&
        Roster == next.Roster && Group == next.Group && Frame < next.Frame;

    private static bool Continuous(float x, float y, float z, float vx, float vz, float nextVx, float nextVz)
    {
        if (x * x + y * y + z * z >= 9) return false;
        if (vx == 0 && vz == 0) return nextVx == 0 && nextVz == 0 && x == 0 && y == 0 && z == 0;
        return vx * nextVx + vz * nextVz > 0;
    }

    internal static bool Continuous(SelfPoseMessage a, SelfPoseMessage b) =>
        a.Pull == b.Pull && a.PeerId == b.PeerId && a.Life == b.Life && a.AppliedMove == b.AppliedMove &&
        a.SeatRevision == b.SeatRevision && a.Preparing == b.Preparing && a.AutoTarget == b.AutoTarget &&
        a.SteeringManually == b.SteeringManually && a.Acting == b.Acting && a.Jumping == b.Jumping &&
        Continuous(b.X - a.X, b.Y - a.Y, b.Z - a.Z, a.VX, a.VZ, b.VX, b.VZ);

    internal static bool Continuous(List<RoleState> previous, List<RoleState> current)
    {
        if (previous.Count != current.Count) return false;
        for (var i = 0; i < current.Count; ++i)
        {
            var a = previous[i];
            var b = current[i];
            if (a.Role != b.Role || a.Life != b.Life || a.Teleport != b.Teleport || a.Jumping != b.Jumping ||
                a.SeatRevision != b.SeatRevision || a.Navigation != b.Navigation ||
                !Continuous(b.X - a.X, b.Y - a.Y, b.Z - a.Z, a.VX, a.VZ, b.VX, b.VZ)) return false;
        }
        return true;
    }
}
