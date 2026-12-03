#nullable enable
using System;

namespace AnoMech.Core.Native.Interfaces;

public sealed class NativeRestoreDeferral(Func<string?> blocked)
{
    private Action? pending;
    public bool Pending => pending != null;

    public void Request(Action restore)
    {
        pending ??= restore;
        Tick();
    }

    public void Tick()
    {
        if (pending == null || blocked() != null) return;
        var restore = pending;
        pending = null;
        restore();
    }
}
