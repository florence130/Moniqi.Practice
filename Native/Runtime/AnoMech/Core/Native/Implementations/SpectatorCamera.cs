using System;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;

namespace AnoMech.Core.Native.Implementations;

// Debug (Configuration.SpectatorCamera): during a sim, keeps the camera looking at the arena centre
// from the local character's side, pulled back and tilted down, so a screen recording sees the
// mechanics with nobody steering it. Off by default; the player's own camera is left alone then.
internal static unsafe class SpectatorCamera
{
    public static void Tick()
    {
        if (!Plugin.Config.SpectatorCamera || Plugin.Game?.World.Map.IsInInstance != true) return;
        if (Plugin.ObjectTable.LocalPlayer is not { } player) return;
        var manager = CameraManager.Instance();
        var camera = manager == null ? null : manager->GetActiveCamera();
        if (camera == null) return;
        var delta = Plugin.Game.World.Coordinates.ToGlobal(System.Numerics.Vector3.Zero) - player.Position;
        if (delta.X * delta.X + delta.Z * delta.Z > 1f) camera->DirH = -MathF.Atan2(delta.X, -delta.Z);
        camera->DirV = Math.Clamp(Plugin.Config.SpectatorPitch, camera->DirVMin, camera->DirVMax);
        if (Plugin.Config.SpectatorDistance > 0f) camera->MaxDistance = Plugin.Config.SpectatorDistance;
        if (Plugin.Config.SpectatorFov > 0f) camera->MaxFoV = camera->FoV = Plugin.Config.SpectatorFov;
        camera->Distance = camera->InterpDistance = camera->MaxDistance;
    }
}
