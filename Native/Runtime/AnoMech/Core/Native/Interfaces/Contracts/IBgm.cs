using System;

namespace AnoMech.Core.Native.Interfaces;

// Scenario music in the Content BGM scene.
public interface IBgm : IDisposable
{
    // Optional warm-up. Only Play or PlayPhase may make the track audible.
    void Prepare(ushort bgmId, float secondsIn, bool phase = false) { }
    void CancelPreparation() { }

    // Idempotent for the track already playing.
    void Play(ushort bgmId, float secondsIn = 0f);
    void PlayPhase(ushort bgmId, float secondsIn = 0f) => Play(bgmId, secondsIn);
    void Sync(float secondsIn);

    // Turns the track down to nothing over `seconds`, then leaves the scene silent.
    void FadeOut(float seconds);

    // Hands the scene back so the territory's own BGM resumes.
    void Reset();

    void Tick(float deltaSeconds);

    // The fight was held `seconds` behind real time (a stalled frame): hold the track back with it.
    void Hold(float seconds) { }

    // A spoken line, sound/voice/vo_line/{voiceLineId}_{language}.scd, on the voice bus.
    void PlayVoice(uint voiceLineId);
    void LogPosition(string label);
}
