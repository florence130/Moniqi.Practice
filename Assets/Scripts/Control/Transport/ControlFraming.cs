using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;

namespace Moniqi.Control.Transport
{
    public static class ControlFraming
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        public static async Task WriteAsync(Stream stream, string json, CancellationToken token)
        {
            var body = Utf8.GetBytes(json);
            if (body.Length == 0 || body.Length > ControlContract.MaxFrameBytes) throw new InvalidDataException("控制消息长度无效");
            var n = body.Length;
            var header = new[] { (byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24) };
            await stream.WriteAsync(header, 0, 4, token).ConfigureAwait(false);
            await stream.WriteAsync(body, 0, body.Length, token).ConfigureAwait(false);
            await stream.FlushAsync(token).ConfigureAwait(false);
        }
        public static async Task<string> ReadAsync(Stream stream, CancellationToken token)
        {
            var header = new byte[4];
            await ReadExactly(stream, header, token).ConfigureAwait(false);
            var n = header[0] | header[1] << 8 | header[2] << 16 | header[3] << 24;
            if (n <= 0 || n > ControlContract.MaxFrameBytes) throw new InvalidDataException("控制消息长度无效");
            var body = new byte[n];
            await ReadExactly(stream, body, token).ConfigureAwait(false);
            return Utf8.GetString(body);
        }
        static async Task ReadExactly(Stream stream, byte[] bytes, CancellationToken token)
        {
            var offset = 0;
            while (offset < bytes.Length)
            {
                var n = await stream.ReadAsync(bytes, offset, bytes.Length - offset, token).ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException("客户端连接已关闭");
                offset += n;
            }
        }
    }
}
