using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

internal sealed class FakeBgm(SimTimeline timeline) : IBgm
{
    public void Play(ushort bgmId, float secondsIn = 0f)
        => timeline.Add("bgm", id: bgmId.ToString(), name: "BGM", detail: $"seconds_in={SimTimeline.F(secondsIn)}");
    public void Sync(float secondsIn) { }
    public void FadeOut(float seconds)
        => timeline.Add("bgm", id: "fade", name: "BGM", detail: $"fade_seconds={SimTimeline.F(seconds)}");
    public void Reset() { }
    public void Tick(float deltaSeconds) { }
    public void PlayVoice(uint voiceLineId) => timeline.Add("voice", id: voiceLineId.ToString(), name: "Voice");
    public void LogPosition(string label) { }

    public void Dispose() { }
}
