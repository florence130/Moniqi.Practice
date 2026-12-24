using System;
using System.IO;
using System.Media;

namespace Moniqi.Desktop
{
    internal sealed class ChairTone : IDisposable
    {
        private SoundPlayer player;
        private MemoryStream stream;
        internal void Play(int hz, int ms)
        {
            if (hz is < 40 or > 6000 || ms is < 40 or > 400) return;
            Dispose();
            const int rate = 22050;
            int count = rate * ms / 1000;
            stream = new MemoryStream(44 + count * 2);
            using (var w = new BinaryWriter(stream, System.Text.Encoding.ASCII, true))
            {
                w.Write(0x46464952); w.Write(36 + count * 2); w.Write(0x45564157); w.Write(0x20746D66);
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2);
                w.Write((short)2); w.Write((short)16); w.Write(0x61746164); w.Write(count * 2);
                for (int i = 0; i < count; ++i)
                {
                    double gain = Math.Min(1, Math.Min(i, count - 1 - i) / 100d);
                    w.Write((short)(2600 * gain * Math.Sin(2 * Math.PI * hz * i / rate)));
                }
            }
            stream.Position = 0;
            try { player = new SoundPlayer(stream); player.Play(); }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or IOException) { Dispose(); }
        }
        public void Dispose()
        {
            player?.Stop(); player?.Dispose(); player = null; stream?.Dispose(); stream = null;
        }
    }
}
