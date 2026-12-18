using System;
using System.Buffers.Binary;

namespace AnoMech.Core.Native.Implementations;

using Interfaces;

// Only the single-channel movement subset. Walk declared entries: other tracks and strings
// can contain the same byte sequences. Offsets in TMFC are relative to the body after id/time.
internal static class MovementTimeline
{
    private static int Int(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);
    private static short Short(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt16LittleEndian(bytes[at..]);

    internal static MovementTrack? Read(ReadOnlySpan<byte> file, bool backwards)
    {
        if (file.Length < 12 || !file.StartsWith("TMLB"u8) || Int(file, 4) != file.Length) return null;
        var count = Int(file, 8);
        if (count < 2 || count > (file.Length - 12) / 8) return null;
        var cursor = 12;
        var movement = -1;
        // Hell's Egress contains both tags; never play the two tracks in sequence.
        var tag = backwards ? "C177"u8 : "C117"u8;
        for (var i = 0; i < count; i++)
        {
            if (cursor > file.Length - 8) return null;
            var size = Int(file, cursor + 4);
            if (size < 8 || size > file.Length - cursor) return null;
            if (file[cursor..].StartsWith(tag))
            {
                if (movement >= 0 || size != (backwards ? 36 : 24)) return null;
                movement = cursor;
            }
            cursor += size;
        }
        if (movement < 0) return null;
        var start = Short(file, movement + 10);
        var length = Int(file, movement + 12);
        var id = Int(file, movement + 20);
        if (start < 0 || length <= 0 || id < 0) return null;
        var curve = -1;
        for (var p = 12; p < cursor; p += Int(file, p + 4))
        {
            if (!file[p..].StartsWith("TMFC"u8) || Int(file, p + 4) != 32 || Short(file, p + 8) != id) continue;
            if (curve >= 0) return null;
            curve = p;
        }
        if (curve < 0 || Int(file, curve + 16) != 1) return null;
        var data = curve + 12L + Int(file, curve + 12);
        var end = curve + 12L + Int(file, curve + 24);
        if (data < cursor || end > file.Length || end - data < 16) return null;
        var rows = Int(file, (int)data + 12);
        if (rows < 2 || rows > 256 || end - data != 16 + rows * 24) return null;
        var keys = new MovementKey[rows];
        for (var k = 0; k < rows; k++)
        {
            var row = (int)data + 16 + k * 24;
            var frame = BinaryPrimitives.ReadSingleLittleEndian(file[(row + 4)..]);
            var fraction = BinaryPrimitives.ReadSingleLittleEndian(file[(row + 12)..]);
            // Smudge starts slightly below zero. Never move behind the validated start point.
            if (!float.IsFinite(frame) || frame < 0 || frame > length || !float.IsFinite(fraction) ||
                fraction is < -0.001f or > 1.001f) return null;
            fraction = Math.Clamp(fraction, 0, 1);
            if (k > 0 && (frame <= keys[k - 1].Frame || fraction < keys[k - 1].Fraction)) return null;
            keys[k] = new(frame, fraction);
        }
        return keys[0].Fraction == 0 && keys[^1].Fraction == 1 ? new(start, length, keys) : null;
    }
}
