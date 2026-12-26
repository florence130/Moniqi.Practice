using FFXIVClientStructs.FFXIV.Client.Graphics.Environment;

namespace Starlit.Stage;

// Pin only the current card-room environment, never the game clock or display settings.
internal sealed unsafe class TableDaylight : IDisposable
{
    internal const float Noon = 12 * 60 * 60;
    private nint scene;
    private float before;
    internal void Tick()
    {
        var env = EnvManager.Instance();
        if (env == null || env->EnvScene == null || !float.IsFinite(env->DayTimeSeconds)) return;
        if (scene != (nint)env->EnvScene || env->DayTimeSeconds != Noon)
        {
            scene = (nint)env->EnvScene;
            before = env->DayTimeSeconds;
            env->DayTimeSeconds = Noon;
        }
    }
    internal static bool CanRestore(nint owned, nint active, float current) =>
        owned != 0 && active == owned && current == Noon;
    public void Dispose()
    {
        if (scene == 0) return;
        var env = EnvManager.Instance();
        if (env != null && CanRestore(scene, (nint)env->EnvScene, env->DayTimeSeconds)) env->DayTimeSeconds = before;
        scene = 0;
    }
}
