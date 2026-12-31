using System;
using System.IO;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Sound;
using Lumina.Excel.Sheets;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Native.Implementations;

// Thin wrapper around Client::Game::BGMSystem for scenario music. SetBGM
// writes into the Content scene (sceneId 3 = instance music) and starts
// the SCD from the beginning. Reset hands the slot back so the territory/director BGM
// can resume.
//
// BGMSystem can't start a track mid-way. Tried and inert: the scene's "disable restart" resume
// entry (a timer, not a position) and ISoundData.SetSpeed on the music sound (reads back, still
// plays at 1x). A track that must start mid-way plays on our own output instead.
internal sealed unsafe class Bgm : IBgm
{
    internal sealed record NativeSceneState(uint SceneId, ushort BgmId, ushort PlayingBgmId, ushort PreviousBgmId,
        string PlayState, float? InitialVolume);
    internal sealed record NativePlaybackState(bool Available, string? Error, uint? NumScenes, long? VectorCount, NativeSceneState? ContentScene);
    internal sealed record SoundPlaybackState(bool Available, string? Error, float? EffectiveMusicVolume, float? MasterVolume,
        float? ActiveVolume, bool? Disabled, bool? IsSndMaster, bool? WindowInactive, bool? PlaySoundsWhenWindowInactive,
        float? CalculatedMusicVolume, IReadOnlyList<string> ZeroVolumeReasons);
    private const uint ContentSceneId = 3;
    private const ushort SilentBgmId = 1;

    // The bgm id currently forced into the content scene, or 0 when the slot has
    // been handed back to the territory/director. Lets Play() skip a redundant
    // restart when switching between scenarios that share a track.
    private ushort current;
    private bool phaseTrack;
    private ushort requested;
    private string? lastSubmissionError;
    private MusicPlayer? player;
    private readonly MusicPreparation<TrackOutput> preparation = new();
    private bool awaitingOutput;
    private float playOffset;
    private sealed record TrackOutput(MusicPlayer Player, float Mix) : IDisposable
    {
        public void Dispose() => Player.Dispose();
    }
    private const float PhaseFadeSeconds = 2f;
    private readonly record struct Tail(MusicPlayer Player, float TrackMix, float Duration, float Remaining);
    private readonly List<Tail> tails = [];
    private static bool EncounterTrack(ushort id) => id is 907 or >= 920 and <= 926 or
        Scenarios.Fru.FruConstants.BgmId.Fatebreaker or Scenarios.Fru.FruConstants.BgmId.Usurper or
        Scenarios.Fru.FruConstants.BgmId.Oracle or Scenarios.Fru.FruConstants.BgmId.OracleAndUsurper or
        Scenarios.Fru.FruConstants.BgmId.Pandora;
    internal static float FadeGain(float remaining, float duration) => Math.Clamp(remaining / duration, 0f, 1f);
    private float trackVolume = 1f;
    // While fading out: the seconds left and the fade's length (0 = no fade).
    private float fadeLeft, fadeLength;

    public void Play(ushort bgmId, float secondsIn = 0f) => Play(bgmId, secondsIn, false, EncounterTrack(bgmId));
    public void PlayPhase(ushort bgmId, float secondsIn = 0f) => Play(bgmId, secondsIn, false, true);

    private void Play(ushort bgmId, float secondsIn, bool seek, bool phase)
    {
        if (bgmId == 0) return; // 0 = use Reset
        requested = bgmId;
        if (BGMSystem.Instance() == null)
        {
            lastSubmissionError = "BGMSystem unavailable; request was not submitted.";
            DiagnosticLog.Warn($"[Bgm] Track {bgmId} not submitted: {lastSubmissionError}");
            return;
        }
        lastSubmissionError = null;
        if (!seek && secondsIn <= 0f && bgmId == current && phase == phaseTrack && fadeLength <= 0f) return;
        if (player != null && current != bgmId && phaseTrack)
        {
            var duration = fadeLength > 0f ? fadeLength : PhaseFadeSeconds;
            var remaining = fadeLength > 0f ? fadeLeft : duration;
            tails.Add(new(player, trackVolume, duration, remaining));
            DiagnosticLog.Info($"[Bgm] Track {current} fades into track {bgmId} over {remaining:F2}s.");
            player = null;
        }
        fadeLength = 0f;
        StopPlayer();
        if (awaitingOutput) CancelPreparation();
        if (bgmId != SilentBgmId && (secondsIn > 0f || phase))
        {
            Prepare(bgmId, secondsIn, phase);
            awaitingOutput = true;
            playOffset = MathF.Max(0f, secondsIn);
        }
        else if (bgmId != SilentBgmId) CancelPreparation();
        current = bgmId;
        phaseTrack = phase;
        if (awaitingOutput) TryStartOutput();
        BGMSystem.SetBGM(player != null || awaitingOutput ? SilentBgmId : bgmId, ContentSceneId);
        LogPosition("play request");
    }

    public void Sync(float secondsIn)
    {
        if (current == 0) { DiagnosticLog.Info("[Bgm] Sync: no scenario track is playing."); return; }
        Play(current, secondsIn, true, phaseTrack);
    }

    // Only our own output can be moved; the game's keeps playing.
    public void Hold(float seconds)
    {
        if (fadeLength > 0f || seconds <= 0f) return;
        if (awaitingOutput) playOffset = MathF.Max(0, playOffset - seconds);
        if (player == null) return;
        player.Rewind(seconds);
        DiagnosticLog.Info($"[Bgm] Track {current} held back {seconds:F2}s with the fight.");
    }

    public void FadeOut(float seconds)
    {
        if (current == 0 || current == SilentBgmId) return;
        // The game's own output can't be turned down from here: the track stops at the fade's end.
        fadeLeft = fadeLength = MathF.Max(seconds, 0.01f);
        DiagnosticLog.Info($"[Bgm] Track {current} fades out over {seconds:F2}s{(player == null ? " (game output: stops at the end)" : "")}.");
    }

    public void Reset()
    {
        if (awaitingOutput) CancelPreparation();
        fadeLength = 0f;
        foreach (var tail in tails) tail.Player.Dispose();
        tails.Clear();
        requested = 0;
        lastSubmissionError = null;
        StopPlayer();
        if (current == 0) return;
        var system = BGMSystem.Instance();
        if (system != null) system->ResetBGM(ContentSceneId);
        current = 0;
        phaseTrack = false;
    }

    // The client's voice language when its file has sound, Japanese otherwise: the CN client ships
    // empty stubs (432 bytes) for many battle lines. CutsceneMovieVoice: 0 ja, 1 en, 2 de, 3 fr, 4 chs
    // (UNVERIFIED mapping beyond Japanese; logged).
    private static readonly string[] VoiceLanguages = ["ja", "en", "de", "fr", "chs", "ko"];
    private const int StubBytes = 1024;

    public void PlayVoice(uint voiceLineId)
    {
        var manager = SoundManager.Instance();
        if (manager == null) { DiagnosticLog.Warn($"[Bgm] Voice {voiceLineId}: SoundManager unavailable."); return; }
        var configured = Plugin.GameConfig.System.TryGetUInt("CutsceneMovieVoice", out var setting) && setting < VoiceLanguages.Length
            ? VoiceLanguages[setting] : "ja";
        foreach (var language in new[] { configured, "ja" }.Distinct())
        {
            var path = $"sound/voice/vo_line/{voiceLineId}_{language}.scd";
            if (Plugin.DataManager.GetFile(path)?.Data is not { Length: > StubBytes }) continue;
            manager->PlayCutsceneVoSound(path);
            DiagnosticLog.Info($"[Bgm] Voice {path} (voice setting {setting}).");
            return;
        }
        DiagnosticLog.Warn($"[Bgm] Voice {voiceLineId}: no file with sound (voice setting {setting}).");
    }

    public void Tick(float deltaSeconds)
    {
        if (awaitingOutput)
        {
            playOffset += deltaSeconds;
            TryStartOutput(deltaSeconds);
            if (!awaitingOutput && player == null && BGMSystem.Instance() != null)
                BGMSystem.SetBGM(current, ContentSceneId);
        }
        var volume = player != null || tails.Count > 0 ? MusicVolume() : 0f;
        for (var i = tails.Count - 1; i >= 0; i--)
        {
            var tail = tails[i];
            var remaining = tail.Remaining - deltaSeconds;
            tail.Player.Volume = tail.TrackMix * volume * FadeGain(remaining, tail.Duration);
            if (remaining > 0f) tails[i] = tail with { Remaining = remaining };
            else { tail.Player.Dispose(); tails.RemoveAt(i); }
        }
        var fade = 1f;
        if (fadeLength > 0f)
        {
            fadeLeft -= deltaSeconds;
            if (fadeLeft <= 0f)
            {
                fadeLength = 0f;
                StopPlayer();
                Play(SilentBgmId);
                LogPosition("faded out");
                return;
            }
            fade = FadeGain(fadeLeft, fadeLength);
        }
        if (player != null) player.Volume = trackVolume * volume * fade;
    }

    public void LogPosition(string label)
    {
        var position = awaitingOutput ? $"waiting for local output at {playOffset:F2}s" :
            player != null ? $"on our output at {player.PositionSeconds:F2}s, volume {player.Volume:F2}" :
            $"requested on the game's output, effective music volume {MusicVolume():F2}";
        DiagnosticLog.Info($"[Bgm] {label}: track {current} {position}.");
    }

    internal object CapturePlaybackState()
    {
        NativePlaybackState native;
        SoundPlaybackState sound;
        if (!Plugin.Framework.IsInFrameworkUpdateThread)
        {
            native = new(false, "Framework thread required", null, null, null);
            sound = ReadSoundPlaybackState(null, null, "Framework thread required");
        }
        else
        {
            try { native = ReadNativePlaybackState(BGMSystem.Instance()); }
            catch (InvalidOperationException e) { native = new(false, $"{e.GetType().Name}: {e.Message}", null, null, null); }
            try
            {
                var manager = SoundManager.Instance();
                float? effective = null;
                string? error = null;
                if (manager != null)
                {
                    try { effective = manager->GetEffectiveVolume(SoundBus.Music); }
                    catch (InvalidOperationException e) { error = $"{e.GetType().Name}: {e.Message}"; }
                }
                sound = ReadSoundPlaybackState(manager, effective, error);
            }
            catch (InvalidOperationException e) { sound = ReadSoundPlaybackState(null, null, $"{e.GetType().Name}: {e.Message}"); }
        }
        return new { RequestedBgmId = requested, SubmittedBgmId = current, LastSubmissionError = lastSubmissionError,
            CustomOutputActive = player != null, PreparingOutput = awaitingOutput, Native = native, Sound = sound,
            Scope = "Read-only native scene and sound settings; a request or scene ID does not prove audible output." };
    }

    internal static NativePlaybackState ReadNativePlaybackState(BGMSystem* system)
    {
        if (system == null) return new(false, "BGMSystem unavailable", null, null, null);
        var count = system->Scenes.LongCount;
        if (count < 0 || count > 64 || count > 0 && system->Scenes.First == null)
            return new(false, "Invalid native BGM scene vector", system->NumScenes, null, null);
        NativeSceneState? content = null;
        for (var index = 0L; index < count; index++)
        {
            var scene = system->Scenes[index];
            if (scene.SceneId != ContentSceneId) continue;
            if (content != null) return new(false, "Duplicate native Content scene", system->NumScenes, count, null);
            content = new(scene.SceneId, scene.BgmId, scene.PlayingBgmId, scene.PreviousBgmId, scene.PlayState.ToString(), Finite(scene.InitialVolume));
        }
        return new(true, content == null ? "Native Content scene missing" : content.InitialVolume == null ?
            "Non-finite native Content scene initial volume" : null, system->NumScenes, count, content);
    }

    internal static SoundPlaybackState ReadSoundPlaybackState(SoundManager* manager, float? effectiveMusic, string? error)
    {
        if (manager == null) return new(false, error ?? "SoundManager unavailable", null, null, null, null, null, null, null, null, []);
        // Both supported SDKs expose this name. Only one also exposes its replacement.
        // Keep the 1.0.6 readback contract until native observations establish the flag polarity.
#pragma warning disable CS0618
        var playsInBackground = manager->PlaySoundsWhenWindowInactive;
#pragma warning restore CS0618
        var master = Finite(manager->MasterVolume);
        var active = Finite(manager->ActiveVolume);
        var effective = effectiveMusic is { } value ? Finite(value) : null;
        error ??= effectiveMusic != null && effective == null ? "Non-finite effective music volume" :
            master == null || active == null ? "Non-finite master/active volume" : effective == null ? "Effective music volume unavailable" : null;
        var reasons = new List<string>();
        if (manager->Disabled) reasons.Add("SoundManager disabled");
        if (manager->IsSndMaster) reasons.Add("Master muted");
        if (master <= 0) reasons.Add("Master volume is zero");
        if (active <= 0) reasons.Add("Active volume is zero");
        if (manager->WindowInactive && !playsInBackground) reasons.Add("Background playback disabled");
        if (effective <= 0) reasons.Add("Effective music bus volume is zero");
        float? calculated = manager->Disabled || manager->IsSndMaster ? 0 : effective * master * active;
        return new(true, error, effective, master, active, manager->Disabled, manager->IsSndMaster,
            manager->WindowInactive, playsInBackground, calculated, reasons);
    }

    private static float? Finite(float value) => float.IsFinite(value) ? value : null;

    public void Prepare(ushort bgmId, float secondsIn, bool phase = false)
    {
        if (preparation.Matches(bgmId, secondsIn)) return;
        CancelPreparation();
        if (bgmId <= SilentBgmId || !(secondsIn > 0f || phase || EncounterTrack(bgmId))) return;
        try
        {
            // Read the sheet and capture the managed archive on the framework thread. No client
            // pointer, plugin service, mixer state or native scene crosses into the worker.
            var path = Plugin.DataManager.GetExcelSheet<BGM>()?.GetRowOrDefault(bgmId)?.File.ExtractText();
            var archive = Plugin.DataManager.GameData;
            var offset = MathF.Max(0f, secondsIn);
            var gain = bgmId switch { 923 => 2.5f, 924 => 1.75f, _ => 1f };
            preparation.Begin(bgmId, offset, token =>
            {
                if (string.IsNullOrEmpty(path) || archive.GetFile(path)?.Data is not { } scd)
                    throw new FileNotFoundException("No readable track in the local archive");
                token.ThrowIfCancellationRequested();
                var ogg = ScdOgg.Extract(scd, out var error) ?? throw new InvalidDataException(error);
                var mix = ScdOgg.SoundVolume(scd);
                token.ThrowIfCancellationRequested();
                return new TrackOutput(MusicPlayer.Prepare(ogg, offset, gain), mix);
            });
        }
        catch (Exception error) { preparation.Set(bgmId, secondsIn, Task.FromException<TrackOutput>(error)); }
    }

    public void CancelPreparation()
    {
        awaitingOutput = false;
        preparation.Discard();
    }

    private void TryStartOutput(float playbackDelta = 0)
    {
        if (!preparation.TryTake(out var output, out var error, playbackDelta)) return;
        awaitingOutput = false;
        if (output != null)
        {
            try
            {
                trackVolume = output.Mix;
                output.Player.Start(trackVolume * MusicVolume(), playOffset);
                player = output.Player;
                DiagnosticLog.Info($"[Bgm] Track {current} started at {playOffset:F2}s, track mix {trackVolume:F2}.");
                return;
            }
            catch (Exception failure) { output.Dispose(); error = failure.Message; }
        }
        lastSubmissionError = error;
        DiagnosticLog.Warn($"[Bgm] Track {current} failed to start ({error}). Playing from the top on the game output.");
    }

    private void StopPlayer()
    {
        if (player == null) return;
        player.Dispose();
        player = null;
    }

    // GetEffectiveVolume throws if its signature didn't resolve.
    private static bool volumeFallbackLogged;

    // The Music bus carries the BGM slider, the BGM mute and the background-window rule; the game
    // applies the master volume and mute at its output instead, so they're multiplied in here.
    private static float MusicVolume() => BusVolume(SoundBus.Music);

    internal static float BusVolume(SoundBus bus)
    {
        var manager = SoundManager.Instance();
        if (manager == null || manager->Disabled || manager->IsSndMaster) return 0f;
        var master = manager->MasterVolume * manager->ActiveVolume;
        try
        {
            return manager->GetEffectiveVolume(bus) * master;
        }
        catch (InvalidOperationException e)
        {
            if (!volumeFallbackLogged) DiagnosticLog.Warn($"[Sound] {bus} volume unreadable ({e.Message}); our output follows the master volume only.");
            volumeFallbackLogged = true;
            return master;
        }
    }

    public void Dispose()
    {
        CancelPreparation();
        Reset();
    }
}
