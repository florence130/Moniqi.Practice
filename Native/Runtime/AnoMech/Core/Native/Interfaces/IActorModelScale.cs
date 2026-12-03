namespace AnoMech.Core.Native.Interfaces;

public interface IActorModelScale
{
    float ModelScale { get; }
    bool TrySetModelScale(float scale);
}
