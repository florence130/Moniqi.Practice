using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Moniqi.Control.Transport
{
    internal sealed class LengthPrefixedFrame
    {
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly int maxBytes;

        internal LengthPrefixedFrame(int maxBytes) => this.maxBytes = maxBytes;

        internal async Task<string> ReadTextAsync(Stream stream, CancellationToken token) =>
            Utf8.GetString(await ReadAsync(stream, token).ConfigureAwait(false));

        internal async Task WriteTextAsync(Stream stream, string text, CancellationToken token)
        {
            Validate(Utf8.GetByteCount(text));
            await WriteAsync(stream, Utf8.GetBytes(text), token).ConfigureAwait(false);
        }

        internal async Task<byte[]> ReadAsync(Stream stream, CancellationToken token)
        {
            var header = new byte[4];
            await ReadExactly(stream, header, token).ConfigureAwait(false);
            int length = header[0] | header[1] << 8 | header[2] << 16 | header[3] << 24;
            Validate(length);
            var body = new byte[length];
            await ReadExactly(stream, body, token).ConfigureAwait(false);
            return body;
        }

        internal async Task WriteAsync(Stream stream, byte[] body, CancellationToken token)
        {
            int length = body.Length;
            Validate(length);
            var header = new[] { (byte)length, (byte)(length >> 8), (byte)(length >> 16), (byte)(length >> 24) };
            await stream.WriteAsync(header, 0, header.Length, token).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, length, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
        }

        private void Validate(int length)
        {
            if (length <= 0 || length > maxBytes) throw new InvalidDataException("控制消息长度无效");
        }

        private static async Task ReadExactly(Stream stream, byte[] bytes, CancellationToken token)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = await stream.ReadAsync(bytes, offset, bytes.Length - offset, token).ConfigureAwait(false);
                if (read == 0) throw new EndOfStreamException("客户端连接已关闭");
                offset += read;
            }
        }
    }
}
