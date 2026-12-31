using System.Buffers.Binary;
using System.Text;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;
using Starlit.Hall;

internal static class FramingChecks
{
    public static async Task Run(Action<bool, string> check)
    {
        await CheckEndpoint("control", ControlContract.MaxFrameBytes, ControlFraming.ReadAsync, ControlFraming.WriteAsync, check);
        await CheckEndpoint("hall", HallProtocol.Limit, HallProtocol.Read, HallProtocol.Write, check);
    }

    private static async Task CheckEndpoint(string name, int limit, Func<Stream, CancellationToken, Task<string>> read,
        Func<Stream, string, CancellationToken, Task> write, Action<bool, string> check)
    {
        using var stream = new MemoryStream();
        string boundary = new string('x', limit - 3) + "龙";
        await write(stream, boundary, default);
        await write(stream, "龙诗绝境战", default);
        var bytes = stream.ToArray();
        check(BinaryPrimitives.ReadInt32LittleEndian(bytes) == limit, name + " prefix counts UTF-8 bytes");
        using var fragmented = new FragmentedStream(bytes);
        check(await read(fragmented, default) == boundary, name + " reassembles fragmented maximum frame");
        check(await read(fragmented, default) == "龙诗绝境战", name + " consumes exactly one frame");

        async Task Reject<T>(Func<Task> attempt, string reason) where T : Exception
        {
            try { await attempt(); }
            catch (T) { check(true, name + " rejects " + reason); return; }
            throw new InvalidOperationException(name + " accepted " + reason);
        }

        foreach (int size in new[] { -1, 0, limit + 1, int.MaxValue })
        {
            var header = new byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(header, size);
            await Reject<InvalidDataException>(() => read(new MemoryStream(header), default), "length " + size);
        }
        await Reject<EndOfStreamException>(() => read(new MemoryStream([1, 0]), default), "partial header");
        await Reject<EndOfStreamException>(() => read(new MemoryStream([2, 0, 0, 0, 65]), default), "truncated payload");
        await Reject<DecoderFallbackException>(() => read(new MemoryStream([1, 0, 0, 0, 0xff]), default), "invalid UTF-8");
        await Reject<EncoderFallbackException>(() => write(stream, "\ud800", default), "unpaired surrogate");
        await Reject<InvalidDataException>(() => write(stream, "", default), "empty output");
        await Reject<InvalidDataException>(() => write(stream, boundary + "!", default), "oversize output");
        await Reject<OperationCanceledException>(() => write(stream, "取消", new(true)), "cancelled write");
        await Reject<OperationCanceledException>(() => read(stream, new(true)), "cancelled read");
        check(stream.Length == bytes.Length, name + " rejects invalid output before writing a header");
    }

    private sealed class FragmentedStream(byte[] payload) : MemoryStream(payload)
    {
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token) =>
            base.ReadAsync(buffer, offset, Math.Min(count, Position < 4 ? 1 : 17), token);
    }
}
