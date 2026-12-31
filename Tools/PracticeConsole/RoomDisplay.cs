#nullable enable
using System;
using System.Linq;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    // The host meter's player flag identifies the host. A room seat identifies this viewer.
    internal static class RoomDisplay
    {
        internal static bool InRoom(RuntimeSnapshot? snapshot) => snapshot?.room != null && snapshot.room.state != "idle";
        internal static int Seat(RuntimeSnapshot snapshot) => InRoom(snapshot) ? snapshot.room.mySeat : snapshot?.playerRoleOverride ?? -1;
        internal static bool IsSelf(RuntimeSnapshot snapshot, int role, bool local) =>
            InRoom(snapshot) ? role >= 0 && role < 8 && role == snapshot.room.mySeat : local;

        internal static ActorSnapshot? SelfActor(RuntimeSnapshot snapshot) => snapshot?.actors?.FirstOrDefault(a =>
            a != null && a.kind != "enemy" && IsSelf(snapshot, a.role, a.kind == "player"));

        internal static int Job(RuntimeSnapshot snapshot)
        {
            if (InRoom(snapshot))
            {
                var actor = SelfActor(snapshot);
                if (actor?.classJob > 0) return actor.classJob;
                var self = snapshot.room.roster?.FirstOrDefault(m => m?.self == true);
                if (self?.job > 0) return self.job;
            }
            return snapshot?.practiceJob?.effectiveJob ?? 0;
        }

        internal static RoomMemberSnapshot? Member(RoomSnapshot? room, int seat) =>
            room?.roster?.FirstOrDefault(m => m != null && m.seat == seat);

        internal static string Alias(RoomMemberSnapshot? member, string fallback = "冒险者")
        {
            var name = member?.alias?.Trim();
            return name is null || name.Length is 0 or > 31 || Guid.TryParse(name, out _) ||
                name.Contains("|") || name.Any(char.IsControl) ? fallback : name;
        }

        // Never use actor names, local presentation settings or legacy members as room aliases.
        internal static string Name(RuntimeSnapshot snapshot, int role, string localName, string seat) =>
            InRoom(snapshot) ? Alias(Member(snapshot.room, role), seat) : localName;
    }
}
