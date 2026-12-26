using AnoMech.Core;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Sound;
using Lumina.Excel.Sheets;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Host = AnoMech.Plugin;

namespace Starlit.Stage;

internal sealed class TableAudio
{
    private const string Bank = "sound/system/se_ui.scd";
    private readonly TableSoundTiming timing = new();
    private TableTrack requested;
    private IBgm? owner;
    private LocalTableWave? local;
    private bool? bankAvailable;

    internal void Observe(TableChange change, TableSession table)
    {
        timing.Observe(change, table.Time);
        if (change.Cue != TableCue.None) Effect(change.Cue);
    }

    internal void Tick(TableSession table)
    {
        var track = timing.Advance(table, out var result);
        try
        {
            if (Host.Config.SuppressBgm || (track is TableTrack.Win or TableTrack.Loss &&
                result != TableTrack.None && Bgm.BusVolume(SoundBus.Music) <= 0))
            {
                if (track is TableTrack.Win or TableTrack.Loss) timing.Clear();
                track = TableTrack.None;
            }
            if (track != requested)
            {
                requested = track;
                Release(true);
                if (track != TableTrack.None) Start(track);
            }
            local?.UpdateVolume();
        }
        catch (Exception e)
        {
            DiagnosticLog.Warn($"[GameHall] Table audio unavailable ({e.GetType().Name})");
            Release(true);
        }
        if (result != TableTrack.None && owner == null)
            Effect(result == TableTrack.Win ? TableCue.Win : TableCue.Loss);
    }

    private unsafe void Effect(TableCue cue)
    {
        try
        {
            if (!(bankAvailable ??= Host.DataManager.FileExists(Bank))) return;
            var mixer = SoundManager.Instance();
            if (mixer == null || mixer->Disabled || mixer->IsSndMaster) return;
            // Only finite auto-released sounds. Keep drag ticks below the table impact.
            var (number, level) = cue switch
            {
                TableCue.Pick => (28u, .56f),
                TableCue.Unpick => (29u, .49f),
                TableCue.Bomb => (35u, .96f),
                TableCue.Win => (37u, .94f),
                TableCue.Loss => (15u, .94f),
                _ => (16u, .87f)
            };
            mixer->PlaySystemSound(Bank, level, number, 0, true, SoundVolumeCategory.Player);
        }
        catch (Exception e)
        {
            bankAvailable = false;
            DiagnosticLog.Warn($"[GameHall] Table effects unavailable ({e.GetType().Name})");
        }
    }

    private void Start(TableTrack track)
    {
        if (Natives.Bgm is not { } music) return;
        try
        {
            var path = Path.Combine(Host.PluginInterface.ConfigDirectory.FullName, "GameHall", "DouDizhu",
                track == TableTrack.Match ? "bgm.wav" : track == TableTrack.Win ? "win.wav" : "lose.wav");
            if (File.Exists(path))
            {
                local = new LocalTableWave(path, track == TableTrack.Match);
                owner = music;
                music.Play(1); // The same silent Content row used by the host's local music player.
                local.Play();
                return;
            }
        }
        catch (Exception e)
        {
            Release(true);
            DiagnosticLog.Warn($"[GameHall] Local {track} unavailable ({e.GetType().Name}), using client audio");
        }
        if (!Host.DataManager.GetExcelSheet<BGM>().TryGetRow((ushort)track, out var row) ||
            !Host.DataManager.FileExists(row.File.ToString())) return;
        owner = music;
        music.Play((ushort)track);
    }

    private void Release(bool sameVisit)
    {
        var wave = local;
        var music = owner;
        local = null;
        owner = null;
        try { wave?.Dispose(); }
        catch (Exception e) { DiagnosticLog.Warn($"[GameHall] Local audio cleanup ({e.GetType().Name})"); }
        try { if (sameVisit && music != null && ReferenceEquals(music, Natives.Bgm)) music.Reset(); }
        catch (Exception e) { DiagnosticLog.Warn($"[GameHall] Music cleanup ({e.GetType().Name})"); }
    }

    internal void Stop(bool sameVisit)
    {
        timing.Clear();
        requested = TableTrack.None;
        Release(sameVisit);
    }
}

// Optional files stay in the user's configuration directory. Stream on the wave
// output thread and scale samples, never the system output device.
internal sealed class LocalTableWave : IDisposable
{
    internal sealed class Source(WaveStream input, bool loop) : IWaveProvider
    {
        public WaveFormat WaveFormat => input.WaveFormat;
        public int Read(byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int n = input.Read(buffer, offset + total, count - total);
                if (n > 0) { total += n; continue; }
                if (!loop || input.Position == 0) break;
                input.Position = 0;
            }
            return total;
        }
    }

    private readonly WaveFileReader file;
    private readonly VolumeSampleProvider samples;
    private readonly WaveOutEvent output = new() { DesiredLatency = 100 };

    internal LocalTableWave(string path, bool loop)
    {
        file = new(path);
        try
        {
            if (file.WaveFormat is not { Encoding: WaveFormatEncoding.Pcm, BitsPerSample: 16, Channels: 1 or 2 }
                || file.Length < file.WaveFormat.BlockAlign || file.Length % file.WaveFormat.BlockAlign != 0)
                throw new InvalidDataException("Expected a nonempty 16-bit PCM wave.");
            samples = new(new Source(file, loop).ToSampleProvider());
            UpdateVolume();
            output.Init(samples.ToWaveProvider16());
        }
        catch { Dispose(); throw; }
    }
    internal void UpdateVolume() => samples.Volume = Math.Clamp(Bgm.BusVolume(SoundBus.Music), 0f, 1f);
    internal void Play() => output.Play();
    public void Dispose()
    {
        try { output.Dispose(); }
        finally { file.Dispose(); }
    }
}
