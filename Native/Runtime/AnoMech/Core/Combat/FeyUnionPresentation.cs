#nullable enable
using System;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal sealed class FeyUnionPresentation
{
    internal const ushort Channel = 59;
    private SimTether? beam;
    private bool unavailable;
    private double checkAt;
    internal SimTether? Beam => beam is { IsActive: true } ? beam : null;

    internal void Update(SimWorld world, SimCharacter fairy, SimCharacter? recipient)
    {
        if (recipient == null || !recipient.IsAlive() || !fairy.IsAlive())
        {
            Clear();
            return;
        }
        if (unavailable) return;
        try
        {
            if (Beam is { } current && current.A == fairy && current.B == recipient && fairy.TetherVfxOwner == current)
            {
                if (world.Events.CombatElapsed >= checkAt)
                {
                    checkAt = double.PositiveInfinity;
                    current.RestoreMissingVfx();
                }
                return;
            }
            Clear();
            // Slot zero may already carry a mechanic. Wait for its owner to release it.
            if (fairy.TetherVfxOwner != null || fairy.Proxy is not { Exists: true, IsModelReady: true } proxy ||
                recipient.Proxy is not { Exists: true, IsModelReady: true } || proxy.GetTetherId(0) != 0)
                return;
            beam = world.Tether(fairy, recipient, Channel);
            checkAt = world.Events.CombatElapsed + .1;
        }
        catch (Exception error)
        {
            unavailable = true;
            DiagnosticLog.Warn($"[Combat] Fey Union visual unavailable: {error.Message}");
        }
    }

    internal void Clear()
    {
        unavailable = false;
        var previous = beam;
        beam = null;
        try { previous?.Despawn(); }
        catch (Exception error) { DiagnosticLog.Warn($"[Combat] Fey Union visual cleanup failed: {error.Message}"); }
    }
}
