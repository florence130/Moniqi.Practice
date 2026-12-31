using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

internal sealed class FakeBgm(SimTimeline timeline) : IBgm
{
    internal (ushort Id, float Offset, bool Phase)? Prepared { get; private set; }
    public void Prepare(ushort bgmId, float secondsIn, bool phase = false) => Prepared = (bgmId, secondsIn, phase);
    public void CancelPreparation() => Prepared = null;
    public void Play(ushort bgmId, float secondsIn = 0f)
        => timeline.Add("bgm", id: bgmId.ToString(), name: "BGM", detail: $"seconds_in={SimTimeline.F(secondsIn)}");
    public void Sync(float secondsIn) { }
    public void FadeOut(float seconds)
        => timeline.Add("bgm", id: "fade", name: "BGM", detail: $"fade_seconds={SimTimeline.F(seconds)}");
    internal int Resets { get; private set; }
    internal List<ushort> PhaseTracks { get; } = [];
    public void PlayPhase(ushort id, float secondsIn)
    {
        PhaseTracks.Add(id);
        Play(id, secondsIn);
    }
    public void Reset() => Resets++;
    public void Tick(float deltaSeconds) { }
    public void PlayVoice(uint voiceLineId) => timeline.Add("voice", id: voiceLineId.ToString(), name: "Voice");
    public void LogPosition(string label) { }

    public void Dispose() { }
}
