using System.Numerics;
using AnoMech.Core.Native.Implementations;
using SceneCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.Camera;
using RenderCamera = FFXIVClientStructs.FFXIV.Client.Graphics.Render.Camera;
using Device = FFXIVClientStructs.FFXIV.Client.Graphics.Kernel.Device;

namespace AnoMech.Tests;

public sealed unsafe class NativeCameraReadbackTests
{
    [Test]
    public void TypedCameraAndViewportReadbackRetainsRawMatricesWithoutWrites()
    {
        SceneCamera scene = default;
        RenderCamera render = default;
        var device = (Device*)System.Runtime.InteropServices.NativeMemory.AllocZeroed((nuint)sizeof(Device));
        try
        {
            scene.Position = new(100, 10, 125);
            scene.LookAtVector = new(100, 0, 100);
            scene.ViewMatrix = Matrix4x4.CreateLookAt(new(100, 10, 125), new(100, 0, 100), Vector3.UnitY);
            render.ViewMatrix = Matrix4x4.CreateTranslation(1, 2, 3);
            render.Origin = new(4, 5, 6);
            render.ProjectionMatrix = Matrix4x4.CreatePerspectiveFieldOfView(1, 16f / 9, .1f, 1000);
            render.FoV = 1;
            render.AspectRatio = 16f / 9;
            render.NearPlane = .1f;
            render.FarPlane = 1000;
            render.StandardZ = false;
            render.FiniteFarPlane = true;
            scene.RenderCamera = &render;
            device->Width = 1920;
            device->Height = 1080;
            var state = NativeCameraReadback.Read(&scene, device, 2);
            Assert.That(state.Available, Is.True);
            Assert.That(state.ActiveCameraIndex, Is.EqualTo(2));
            Assert.That(state.Camera!.Position, Is.EqualTo(new[] { 100f, 10, 125 }));
            Assert.That(state.Camera.RenderOrigin, Is.EqualTo(new[] { 4f, 5, 6 }));
            Assert.That(state.Camera.RenderViewRowMajor![12..], Is.EqualTo(new[] { 1f, 2, 3, 1 }));
            Assert.That(state.Camera.SceneViewRowMajor![15], Is.EqualTo(scene.ViewMatrix.M44));
            Assert.That(state.Camera.ProjectionRowMajor![10], Is.EqualTo(render.ProjectionMatrix.M33));
            Assert.That(state.Camera.StandardZ, Is.False);
            Assert.That(state.Camera.FiniteFarPlane, Is.True);
            Assert.That(state.Viewport, Is.EqualTo(new NativeCameraReadback.ViewportState(1920, 1080)));
            Assert.That(render.ViewMatrix.M41, Is.EqualTo(1));
            Assert.That(scene.Position.Z, Is.EqualTo(125));
            Assert.That(scene.RenderCamera == &render, Is.True);
        }
        finally { System.Runtime.InteropServices.NativeMemory.Free(device); }
    }

    [Test]
    public void MissingPointersAndNonfiniteMatricesRemainExplicitUnknown()
    {
        Assert.That(NativeCameraReadback.Read(null, null, null).Camera, Is.Null);
        SceneCamera scene = default;
        Assert.That(NativeCameraReadback.Read(&scene, null, 0).Error, Is.EqualTo("Render camera unavailable"));
        RenderCamera render = default;
        scene.RenderCamera = &render;
        scene.ViewMatrix.M12 = float.NaN;
        var state = NativeCameraReadback.Read(&scene, null, 0);
        Assert.That(state.Available, Is.False);
        Assert.That(state.Camera!.SceneViewRowMajor, Is.Null);
        Assert.That(state.Viewport, Is.Null);
        Assert.That(float.IsNaN(scene.ViewMatrix.M12), Is.True);
    }

    [TestCase(0, 0, -5, true)]
    [TestCase(20, 0, -5, false)]
    [TestCase(0, 0, 5, false)]
    [TestCase(0, 0, -.05f, false)]
    [TestCase(0, 0, -101, false)]
    public void PerspectiveProjectionDistinguishesFrontBehindSidesAndDepth(float x, float y, float z, bool inside)
    {
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2, 1, .1f, 100);
        var result = NativeCameraReadback.ProjectWorldPoint(new(x, y, z), Matrix4x4.Identity, projection, 800, 800);
        Assert.That(result.Available, Is.True);
        Assert.That(result.PointInViewport, Is.EqualTo(inside));
        if (inside) Assert.That(result.PixelCoordinates, Is.EqualTo(new[] { 400f, 400 }));
    }

    [Test]
    public void ViewTranslationIsAppliedBeforeProjectionAndRawWIsPreserved()
    {
        var view = Matrix4x4.CreateLookAt(new(100, 0, 125), new(100, 0, 100), Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(1, 16f / 9, .1f, 1000);
        var result = NativeCameraReadback.ProjectWorldPoint(new(100, 0, 100), view, projection, 1920, 1080);
        Assert.That(result.PointInViewport, Is.True);
        Assert.That(result.ClipW, Is.EqualTo(25));
        Assert.That(result.PixelCoordinates, Is.EqualTo(new[] { 960f, 540 }));
    }

    [Test]
    public void DegenerateProjectionOrViewportDoesNotInventAnOffscreenPoint()
    {
        var zeroW = NativeCameraReadback.ProjectWorldPoint(Vector3.Zero, Matrix4x4.Identity, default, 800, 600);
        Assert.That(zeroW.Available, Is.False);
        Assert.That(zeroW.PointInViewport, Is.Null);
        var invalid = Matrix4x4.Identity;
        invalid.M11 = float.PositiveInfinity;
        Assert.That(NativeCameraReadback.ProjectWorldPoint(Vector3.Zero, invalid, Matrix4x4.Identity, 800, 600).Available, Is.False);
        var empty = NativeCameraReadback.ProjectWorldPoint(Vector3.Zero, Matrix4x4.Identity, Matrix4x4.Identity, 0, 0);
        Assert.That(empty.PointInViewport, Is.Null);
        Assert.That(empty.PixelCoordinates, Is.Null);
    }
}
