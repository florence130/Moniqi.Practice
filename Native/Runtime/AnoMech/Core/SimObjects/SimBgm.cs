using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.SimObjects;

// The run's music track. One per world: SimWorld.PlayBgm replaces any previous track.
internal sealed class SimBgm : ISimObject
{
    // A track asked for with a negative start waits this long, silent, then plays from its start.
    private ushort pendingBgm;
    private float pendingIn;
    private bool pendingPhase;
    // The BGM row the native side already uses for silence (Bgm.SilentBgmId): without it the reset
    // before the wait would hand the scene back to the territory's own music.
    private const ushort Silence = 1;

    public bool IsActive => true;

    // A new cue supersedes any delayed start in this world.
    internal void Play(ushort bgmId, float secondsIn, bool phase = false)
    {
        pendingBgm = 0;
        if (secondsIn < 0f)
        {
            pendingBgm = bgmId;
            pendingPhase = phase;
            pendingIn = -secondsIn;
            Natives.Bgm.Play(Silence);
            return;
        }
        Submit(bgmId, secondsIn, phase);
    }

    private static void Submit(ushort bgmId, float secondsIn, bool phase)
    {
        if (phase) Natives.Bgm.PlayPhase(bgmId, secondsIn);
        else Natives.Bgm.Play(bgmId, secondsIn);
    }

    public void Tick(float deltaSeconds)
    {
        if (pendingBgm != 0 && (pendingIn -= deltaSeconds) <= 0f)
        {
            Submit(pendingBgm, -pendingIn, pendingPhase);
            pendingBgm = 0;
        }
        Natives.Bgm.Tick(deltaSeconds);
    }

    public void Despawn() => Natives.Bgm.Reset();
}
