using System.Numerics;
using Starlit.Online;

namespace Starlit.World;

// Chair zero faces north. The board is private to its viewer, but actors,
// furniture and reported floor positions share one physical coordinate system.
internal sealed class TableLayout
{
    internal readonly float Yaw;
    private readonly Quaternion rotation;
    internal readonly RoomSpec Room;
    internal readonly bool Online;
    internal TableLayout(TableView? view)
    {
        var room = CardRoomDesign.Room;
        Online = view != null;
        Yaw = view?.MyChair switch { 1 => MathF.Tau / 3, 2 => -MathF.Tau / 3, _ => 0 };
        rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw);
        Seat At(Seat seat) => seat with
        {
            Position = Rotate(ChairPoint(seat.Position)),
            Yaw = MathF.IEEERemainder(seat.Yaw + Yaw, MathF.Tau)
        };
        Room = !Online ? room : room with
        {
            Arrival = Rotate(room.Arrival), Player = At(room.Player), Left = At(room.Left), Right = At(room.Right)
        };
    }
    internal Vector3 Rotate(Vector3 point) => Vector3.Transform(point, rotation);
    private static Vector3 ChairPoint(Vector3 point)
    {
        var radial = Vector3.Normalize(new Vector3(point.X, 0, point.Z));
        return radial * CardRoomDesign.PlayerDistance + Vector3.UnitY * point.Y;
    }
    internal ModelPose WorldPose(string key, ModelPose pose)
    {
        if (!Online) return pose;
        if (key.StartsWith("chair.", StringComparison.Ordinal) || key.StartsWith("cushion.", StringComparison.Ordinal))
            pose = pose with { Position = ChairPoint(pose.Position) };
        else if (key is "floor.rug" or "table" or "table.felt" or "backdrop" ||
            key.StartsWith("screen.", StringComparison.Ordinal) || key.StartsWith("bamboo.", StringComparison.Ordinal) ||
            key.StartsWith("lantern.", StringComparison.Ordinal) || key.StartsWith("welcome.", StringComparison.Ordinal))
            return pose;
        return pose with { Position = Rotate(pose.Position), Rotation = rotation * pose.Rotation };
    }

    // The original set was dressed for only the south camera. Keep the near
    // screen and bamboo out of each side camera's line of sight.
    internal bool Visible(string key, bool leftBot, bool rightBot) => key switch
    {
        "cushion.left" => leftBot,
        "cushion.right" => rightBot,
        "screen.1" or "bamboo.1" => Yaw <= 0,
        "screen.-1" or "bamboo.-1" => Yaw >= 0,
        _ => true
    };
}
