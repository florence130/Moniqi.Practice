using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;

namespace Moniqi.Control.Transport
{
    public static class ControlFraming
    {
        private static readonly LengthPrefixedFrame Frame = new LengthPrefixedFrame(ControlContract.MaxFrameBytes);

        public static Task WriteAsync(Stream stream, string json, CancellationToken token) =>
            Frame.WriteTextAsync(stream, json, token);

        public static Task<string> ReadAsync(Stream stream, CancellationToken token) =>
            Frame.ReadTextAsync(stream, token);

        public static Task WriteBytesAsync(Stream stream, byte[] bytes, CancellationToken token) =>
            Frame.WriteAsync(stream, bytes, token);

        public static Task<byte[]> ReadBytesAsync(Stream stream, CancellationToken token) =>
            Frame.ReadAsync(stream, token);
    }
}
