namespace AnoMech.Core.Native.Interfaces;

// Emote sheet rows and weapon stance only. The target is mapped to a party seat before transmission.
internal readonly record struct RoomEmotes(ushort Loop, ushort Pose, ushort Expression, ushort Gesture,
    bool WeaponDrawn = false)
{
    internal RoomEmotes Held => this with { Gesture = 0 };
}

internal readonly record struct RoomEmoteSample(RoomEmotes Emotes, ulong Target, float GestureTime);

internal interface IRoomEmotes
{
    bool TryReadLocalEmotes(out RoomEmoteSample sample);
    bool SupportsEmotes(RoomEmotes emotes);
    bool TryShowEmotes(int slot, uint entity, RoomEmotes previous, RoomEmotes next, ulong target);
}
