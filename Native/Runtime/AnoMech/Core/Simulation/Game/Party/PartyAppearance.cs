using System;

namespace AnoMech.Core.Game.Party;

// A lobby snapshot of the rendered character. Never send a character name, world,
// account, inventory, or a pointer. Keeping both blobs immutable also makes two
// identical lobby snapshots compare equal when the next pull reuses its actors.
public sealed record PartyAppearance(byte Job, string Customize, string Equipment, ulong MainHand, ulong OffHand)
{
    internal const int FaceBytes = 26;
    internal const int Slots = 10;
    internal const int SlotBytes = 5;
    internal const int EquipmentBytes = Slots * SlotBytes;

    internal bool TryRead(Span<byte> face, Span<byte> gear)
    {
        if (Customize is not { Length: 36 } || Equipment is not { Length: 68 } ||
            !Convert.TryFromBase64String(Customize, face, out var count) || count != FaceBytes ||
            !Convert.TryFromBase64String(Equipment, gear, out count) || count != EquipmentBytes)
            return false;
        return face[0] is >= 1 and <= 8 && face[1] <= 1 && face[2] == 1 && face[3] <= 100 &&
            (face[4] + 1) / 2 == face[0] && face[5] is >= 1 and <= 8 && face[6] != 0 &&
            face[21] <= 100 && face[23] <= 100;
    }

    internal bool Valid => TryRead(stackalloc byte[FaceBytes], stackalloc byte[EquipmentBytes]);
}
