using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Sound;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;

namespace AnoMech.Windows;

// Local cache: little-endian width, height, frame count; one offset/length per JPEG,
// then the encoded frames. All file IO and image decoding run off the draw thread.
internal sealed class EdenScenePlayer : IDisposable
{
    private readonly Game game;
    private readonly string folder;
    private Clip? clip;
    private const int VictoryScene = 3560;
    private bool skipRequested;
    private readonly object gate = new();

    internal EdenScenePlayer(Game game, string configDirectory)
    {
        this.game = game;
        folder = Path.Combine(configDirectory, "scenes", Cn.CnClientRelease.Current.GameVersion);
        game.ResetRequested += Stop;
        game.InstanceExited += Stop;
        game.RunFinished += Finished;
        game.EncounterScenePlaying = () => { lock (gate) return clip != null; };
        Plugin.PluginInterface.UiBuilder.Draw += Draw;
    }

    private void Finished(bool clean)
    {
        if (game.Mode == SessionMode.Local && game.ActiveScenario is FruEncounterScenario { CanComplete: true }) PlayVictory();
    }

    private void PlayVictory()
    {
        lock (gate)
        {
            Stop();
            string video = Path.Combine(folder, VictoryScene + ".frames");
            string audio = Path.Combine(folder, VictoryScene + ".ogg");
            if (!File.Exists(video) || !File.Exists(audio)) return;
            clip = new Clip(video, audio);
        }
    }

    private void Stop()
    {
        lock (gate)
        {
            skipRequested = false;
            clip?.Dispose();
            clip = null;
        }
    }

    private void Draw()
    {
        lock (gate)
        {
            if (clip == null) return;
            try
            {
                if (skipRequested || !clip.Advance())
                {
                    DiagnosticLog.Info($"[Eden scene] Row {VictoryScene} {(skipRequested ? "skipped" : "finished")}.");
                    Stop();
                    return;
                }
                var viewport = ImGui.GetMainViewport();
                ImGui.SetNextWindowPos(viewport.Pos);
                ImGui.SetNextWindowSize(viewport.Size);
                ImGui.SetNextWindowBgAlpha(1f);
                ImGui.Begin("##EdenCinematic", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoMove |
                    ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoScrollbar);
                try
                {
                    var draw = ImGui.GetWindowDrawList();
                    draw.AddRectFilled(viewport.Pos, viewport.Pos + viewport.Size, 0xff000000);
                    if (clip.Texture is { } image)
                    {
                        var size = new Vector2(image.Width, image.Height);
                        size *= MathF.Min(viewport.Size.X / size.X, viewport.Size.Y / size.Y);
                        var origin = viewport.Pos + (viewport.Size - size) / 2;
                        draw.AddImage(image.Handle, origin, origin + size);
                    }
                    ImGui.SetCursorPos(new Vector2(MathF.Max(8, viewport.Size.X - 150), 18));
                    if (ImGui.Button("跳过动画") || ImGui.IsKeyPressed(ImGuiKey.Escape, false)) skipRequested = true;
                }
                finally { ImGui.End(); }
            }
            catch (Exception e) { DiagnosticLog.Warn($"[Eden scene] Playback ended: {e.GetBaseException().Message}"); Stop(); }
        }
    }

    public void Dispose()
    {
        Plugin.PluginInterface.UiBuilder.Draw -= Draw;
        game.ResetRequested -= Stop;
        game.InstanceExited -= Stop;
        game.RunFinished -= Finished;
        game.EncounterScenePlaying = null;
        Stop();
    }

    private sealed class Clip : IDisposable
    {
        private readonly CancellationTokenSource cancel = new();
        private readonly Task<Media> loading;
        private readonly Stopwatch clock = new();
        private Task<IDalamudTextureWrap>? next;
        private int requested = -1;
        internal IDalamudTextureWrap? Texture { get; private set; }

        internal Clip(string video, string audio) => loading = Task.Run(() => Media.Open(video, audio));

        internal bool Advance()
        {
            if (!loading.IsCompleted) return true;
            var media = loading.GetAwaiter().GetResult();
            if (next?.IsCompleted == true)
            {
                var image = next.GetAwaiter().GetResult();
                next = null;
                Texture?.Dispose();
                Texture = image;
                if (!clock.IsRunning)
                {
                    UpdateVolumes(media.Sound);
                    media.Sound.Play();
                    clock.Start();
                    DiagnosticLog.Info($"[Eden scene] Row {VictoryScene} started with the first decoded frame and audio.");
                }
            }
            int frame = (int)(clock.Elapsed.TotalSeconds * 30);
            if (frame >= media.Frames.Length) return false;
            if (next == null && requested != frame)
            {
                requested = frame;
                next = media.LoadFrame(frame, cancel.Token);
            }
            if (clock.IsRunning) UpdateVolumes(media.Sound);
            return true;
        }

        private static void UpdateVolumes(EdenSceneAudio sound)
        {
            sound.EffectsVolume = Bgm.BusVolume(SoundBus.SE);
            sound.VoiceVolume = Bgm.BusVolume(SoundBus.Voice);
        }

        public void Dispose()
        {
            cancel.Cancel();
            Texture?.Dispose();
            _ = Release(loading, next, cancel);
        }

        private static async Task Release(Task<Media> mediaTask, Task<IDalamudTextureWrap>? frameTask, CancellationTokenSource source)
        {
            try
            {
                var media = await mediaTask.ConfigureAwait(false);
                using (media.Stream)
                {
                    // Stop playback immediately, even if a pending frame still needs its stream.
                    media.Sound.Dispose();
                    if (frameTask != null) (await frameTask.ConfigureAwait(false)).Dispose();
                }
            }
            catch (Exception) { /* A failed open or cancelled decode has nothing further to retire. */ }
            finally { source.Dispose(); }
        }
    }

    private sealed record Media(FileStream Stream, EdenSceneAudio Sound, (long Offset, int Length)[] Frames, byte[] FrameBuffer)
    {
        internal static Media Open(string video, string audio)
        {
            var stream = new FileStream(video, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.Asynchronous | FileOptions.RandomAccess);
            try
            {
                using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
                int width = reader.ReadInt32(), height = reader.ReadInt32(), count = reader.ReadInt32();
                if (width is < 1 or > 3840 || height is < 1 or > 2160 || count is < 1 or > 18000) throw new InvalidDataException("Invalid scene dimensions or duration.");
                var frames = new (long, int)[count];
                int largestFrame = 0;
                long end = 12L + count * 12L;
                for (int i = 0; i < count; i++)
                {
                    long offset = reader.ReadInt64();
                    int length = reader.ReadInt32();
                    if (offset != end || length is < 1 or > 8_000_000 || length > stream.Length - end) throw new InvalidDataException("Invalid scene frame range.");
                    frames[i] = (offset, length);
                    largestFrame = Math.Max(largestFrame, length);
                    end += length;
                }
                if (end != stream.Length || new FileInfo(audio).Length > 32_000_000) throw new InvalidDataException("Invalid scene cache length.");
                var buffer = new byte[largestFrame];
                var sound = new EdenSceneAudio(File.ReadAllBytes(audio), null);
                return new(stream, sound, frames, buffer);
            }
            catch { stream.Dispose(); throw; }
        }

        internal async Task<IDalamudTextureWrap> LoadFrame(int index, CancellationToken token)
        {
            var (offset, length) = Frames[index];
            // Clip.Advance permits one decode in flight, including its texture upload.
            var bytes = FrameBuffer.AsMemory(0, length);
            Stream.Position = offset;
            await Stream.ReadExactlyAsync(bytes, token).ConfigureAwait(false);
            return await Plugin.TextureProvider.CreateFromImageAsync(bytes, "Moniqi Eden cinematic", token).ConfigureAwait(false);
        }
    }
}
