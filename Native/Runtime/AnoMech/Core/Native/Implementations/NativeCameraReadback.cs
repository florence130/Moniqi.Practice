using System;
using System.Numerics;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using Device = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;

namespace AnoMech.Core.Native.Implementations;

internal static unsafe class NativeCameraReadback
{
    internal sealed record ViewportState(uint Width, uint Height);
    internal sealed record CameraState(float[]? Position, float[]? LookAtVector, float[]? RenderOrigin,
        float[]? SceneViewRowMajor, float[]? RenderViewRowMajor, float[]? ProjectionRowMajor,
        float? FoV, float? AspectRatio, float? NearPlane, float? FarPlane, bool? StandardZ,
        bool? FiniteFarPlane, bool? IsOrtho);
    internal sealed record CameraSnapshot(bool Available, string? Error, int? ActiveCameraIndex,
        CameraState? Camera, ViewportState? Viewport, string Scope);
    internal sealed record PointProjection(bool Available, string? Error, float? ClipW, float[]? NormalizedDeviceCoordinates,
        float[]? PixelCoordinates, bool? PointInViewport);

    private const string Scope = "Read-only camera and viewport. Matrices are unmodified row-major M11..M44; " +
        "world row vector * SceneView * Projection. Point projection does not establish mesh bounds, occlusion or visible pixels.";

    internal static CameraSnapshot Capture()
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread)
            return new(false, "Framework thread required", null, null, null, Scope);
        try
        {
            var manager = CameraManager.Instance();
            if (manager == null) return new(false, "CameraManager unavailable", null, null, null, Scope);
            var camera = manager->GetActiveCamera();
            return Read(camera == null ? null : &camera->SceneCamera, Device.Instance(), manager->ActiveCameraIndex);
        }
        catch (InvalidOperationException e)
        {
            return new(false, $"{e.GetType().Name}: {e.Message}", null, null, null, Scope);
        }
    }

    internal static CameraSnapshot Read(SceneCamera* camera, Device* device, int? activeCameraIndex)
    {
        var viewport = device == null ? null : new ViewportState(device->Width, device->Height);
        if (camera == null) return new(false, "Active camera unavailable", activeCameraIndex, null, viewport, Scope);
        var render = camera->RenderCamera;
        var state = new CameraState(Vector(camera->Position), Vector(camera->LookAtVector),
            render == null ? null : Vector(render->Origin), Matrix(camera->ViewMatrix),
            render == null ? null : Matrix(render->ViewMatrix), render == null ? null : Matrix(render->ProjectionMatrix),
            render == null ? null : Finite(render->FoV), render == null ? null : Finite(render->AspectRatio),
            render == null ? null : Finite(render->NearPlane), render == null ? null : Finite(render->FarPlane),
            render == null ? null : render->StandardZ, render == null ? null : render->FiniteFarPlane,
            render == null ? null : render->IsOrtho);
        string? error = render == null ? "Render camera unavailable" :
            state.Position == null || state.LookAtVector == null || state.RenderOrigin == null ||
            state.SceneViewRowMajor == null || state.RenderViewRowMajor == null || state.ProjectionRowMajor == null ||
            state.FoV == null || state.AspectRatio == null || state.NearPlane == null || state.FarPlane == null ?
            "Non-finite native camera field" : viewport == null ? "Graphics device unavailable" :
            viewport.Width == 0 || viewport.Height == 0 ? "Empty native viewport" : null;
        return new(error == null, error, activeCameraIndex, state, viewport, Scope);
    }

    internal static PointProjection ProjectWorldPoint(Vector3 worldPoint, Matrix4x4 sceneView, Matrix4x4 projection,
        uint viewportWidth, uint viewportHeight)
    {
        if (Vector(worldPoint) == null || Matrix(sceneView) == null || Matrix(projection) == null)
            return new(false, "Non-finite point or matrix", null, null, null, null);
        var clip = Vector4.Transform(new Vector4(worldPoint, 1), sceneView * projection);
        if (!float.IsFinite(clip.X) || !float.IsFinite(clip.Y) || !float.IsFinite(clip.Z) || !float.IsFinite(clip.W))
            return new(false, "Non-finite clip coordinates", null, null, null, null);
        if (MathF.Abs(clip.W) <= float.Epsilon)
            return new(false, "Zero clip W", clip.W, null, null, null);
        var ndc = new Vector3(clip.X, clip.Y, clip.Z) / clip.W;
        if (Vector(ndc) == null) return new(false, "Non-finite normalized coordinates", clip.W, null, null, null);
        var inside = clip.W > 0 && ndc.X is >= -1 and <= 1 && ndc.Y is >= -1 and <= 1 && ndc.Z is >= 0 and <= 1;
        if (viewportWidth == 0 || viewportHeight == 0)
            return new(false, "Empty viewport", clip.W, Vector(ndc), null, null);
        return new(true, null, clip.W, Vector(ndc),
            [(ndc.X + 1) * viewportWidth * .5f, (1 - ndc.Y) * viewportHeight * .5f], inside);
    }

    private static float? Finite(float value) => float.IsFinite(value) ? value : null;
    private static float[]? Vector(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z) ? [value.X, value.Y, value.Z] : null;
    private static float[]? Matrix(Matrix4x4 value)
    {
        float[] entries = [value.M11, value.M12, value.M13, value.M14, value.M21, value.M22, value.M23, value.M24,
            value.M31, value.M32, value.M33, value.M34, value.M41, value.M42, value.M43, value.M44];
        foreach (var entry in entries) if (!float.IsFinite(entry)) return null;
        return entries;
    }
}
