using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Native.Implementations;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using CameraControlMode = FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode;
using CameraZoomMode = FFXIVClientStructs.FFXIV.Client.Game.CameraZoomMode;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AnoMech.Tests;

public sealed unsafe class PracticeCameraContextTests
{
    private sealed class Fixture
    {
        public PracticeCameraContext.Frame? Current = new(1, true, null, new(.4f, -.3f, 12, 11.5f, 10),
            new Vector3(100, 0, 118), -.4f, -.4f, "ThirdPersonFixed", new(0, 0, 0, 0), new Vector3(100, 1.5f, 118));
        public int YawWrites, RestoreWrites;
        public int Reads;
        public bool PartialRestore;
        public double Time;
        public readonly PracticeCameraContext Context;
        public Fixture()
        {
            Context = new(() => { Reads++; return Current; }, (owner, yaw) =>
            {
                if (Current is not { Normal: true } frame || frame.Owner != owner) return false;
                YawWrites++;
                Current = frame with { Values = frame.Values with { DirH = yaw }, LookYaw = -yaw, MatrixYaw = -yaw };
                return true;
            }, (owner, saved) =>
            {
                if (Current is not { Normal: true } frame || frame.Owner != owner) return false;
                RestoreWrites++;
                Current = frame with { Values = PartialRestore ? frame.Values with { DirH = saved.DirH } : saved,
                    LookYaw = -saved.DirH, MatrixYaw = -saved.DirH };
                return !PartialRestore;
            }, () => Time);
        }
        public void Tick() { Time += 1d / 60; Context.Tick(); }
        public void Settle() { for (int i = 0; i < 6; i++) Tick(); }
        public bool Initialize(Vector3 center) { Context.InitializeArenaView(center); Settle(); return Context.InitializeArenaView(center); }
        public bool Restore()
        {
            Context.Restore(); Settle();
            using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(Context.Snapshot));
            return snapshot.RootElement.GetProperty("RestoreVerified").GetBoolean() ||
                snapshot.RootElement.GetProperty("State").GetString() == "no-camera-mutation";
        }
    }

    [TestCase(100, 0, 0)]
    [TestCase(118, 118, -MathF.PI / 2)]
    [TestCase(100, 140, -MathF.PI)]
    [TestCase(82, 118, MathF.PI / 2)]
    public void FirstStartUsesActualPlayerWorldPositionAndWritesOnlyHorizontalHeading(float centerX, float centerZ, float expectedYaw)
    {
        var fixture = new Fixture();
        var saved = fixture.Current!.Values;
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(centerX, 0, centerZ)), Is.True);
        Assert.That(fixture.Current!.Values.DirH, Is.EqualTo(expectedYaw).Within(.00001));
        Assert.That(fixture.Current.Values with { DirH = saved.DirH }, Is.EqualTo(saved));
        Assert.That(fixture.YawWrites, Is.EqualTo(1));
        Assert.That(fixture.RestoreWrites, Is.Zero);
    }

    [Test]
    public void NaturalChangesAndRestartsCannotRetakeUserCameraOrReplaceOriginalSnapshot()
    {
        var fixture = new Fixture();
        var original = fixture.Current!.Values;
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        fixture.Current = fixture.Current! with { Values = new(.8f, -.1f, 15, 14, 13), LookYaw = -.8f, MatrixYaw = -.8f };
        Assert.That(fixture.Context.Capture(), Is.False);
        Assert.That(fixture.Initialize(new(118, 0, 118)), Is.True);
        Assert.That(fixture.Current.Values.DirH, Is.EqualTo(.8f));
        Assert.That(fixture.YawWrites, Is.EqualTo(1));
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.Current.Values, Is.EqualTo(original));
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
    }

    [Test]
    public void DifferentCameraOwnerOrNonNormalModeIsNeverWritten()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        fixture.Current = fixture.Current! with { Owner = 2 };
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.False);
        Assert.That(fixture.YawWrites, Is.Zero);
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.RestoreWrites, Is.Zero);
        var second = new Fixture();
        Assert.That(second.Context.Capture(), Is.True);
        Assert.That(second.Initialize(new(100, 0, 100)), Is.True);
        second.Current = second.Current! with { Owner = 2 };
        Assert.That(second.Restore(), Is.False);
        Assert.That(second.RestoreWrites, Is.Zero);
        second.Current = second.Current with { Owner = 1, Normal = false };
        Assert.That(second.Restore(), Is.False);
        Assert.That(second.RestoreWrites, Is.Zero);
    }

    [Test]
    public void FailedPartialRestoreRetainsTheOriginalForSameOwnerRetry()
    {
        var fixture = new Fixture();
        var original = fixture.Current!.Values;
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        fixture.Current = fixture.Current! with { Values = new(1, -.6f, 18, 17, 16), LookYaw = -1, MatrixYaw = -1 };
        fixture.PartialRestore = true;
        Assert.That(fixture.Restore(), Is.False);
        Assert.That(fixture.Current!.Values.DirH, Is.EqualTo(original.DirH));
        Assert.That(fixture.Current.Values.Distance, Is.EqualTo(18));
        Assert.That(fixture.Context.Capture(), Is.False);
        fixture.PartialRestore = false;
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.Current.Values, Is.EqualTo(original));
        Assert.That(fixture.RestoreWrites, Is.EqualTo(2));
    }

    [Test]
    public void UnverifiedOrbitConventionAndUnavailableCameraRemainReadOnly()
    {
        var fixture = new Fixture();
        fixture.Current = fixture.Current! with { LookYaw = .4f - MathF.PI, MatrixYaw = .4f - MathF.PI };
        Assert.That(fixture.Context.Capture(), Is.False);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.False);
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.YawWrites + fixture.RestoreWrites, Is.Zero);
        Assert.That(JsonSerializer.Serialize(fixture.Context.Snapshot), Does.Contain("\"YawConventionVerified\":false"));
        var missing = new Fixture { Current = null };
        Assert.That(missing.Context.Capture(), Is.False);
        Assert.That(missing.Initialize(new(100, 0, 100)), Is.False);
        Assert.That(missing.Restore(), Is.True);
    }

    [Test]
    public void RejectedUndefinedHeadingDoesNotResetTheCameraOnLeave()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 118)), Is.False);
        fixture.Current = fixture.Current! with { Values = fixture.Current.Values with { DirH = .7f } };
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.Current.Values.DirH, Is.EqualTo(.7f));
        Assert.That(fixture.RestoreWrites, Is.Zero);
    }

    [Test]
    public void CompletedStayCanCaptureANewOriginalButSnapshotsNeverWrite()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        _ = fixture.Context.Snapshot; _ = fixture.Context.Snapshot;
        Assert.That(fixture.YawWrites + fixture.RestoreWrites, Is.Zero);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        Assert.That(fixture.Restore(), Is.True);
        fixture.Current = fixture.Current! with { Values = new(.9f, -.4f, 18, 17, 16), LookYaw = -.9f, MatrixYaw = -.9f };
        var nextOriginal = fixture.Current.Values;
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.Current.Values, Is.EqualTo(nextOriginal));
    }

    [Test]
    public void TypedReadRetainsNativeAnglesAndRejectsUnsupportedCameraWithoutWrites()
    {
        CameraManager manager = default;
        Camera camera = default;
        GameObject player = default;
        manager.Camera = &camera;
        camera.ZoomMode = CameraZoomMode.ThirdPerson;
        camera.ControlMode = CameraControlMode.ThirdPersonFixed;
        camera.DirH = 0; camera.DirV = -.3f;
        camera.DirVMin = -1.5f; camera.DirVMax = .75f;
        camera.Distance = 12; camera.InterpDistance = 11; camera.SavedDistance = 10;
        camera.MinDistance = 1; camera.MaxDistance = 20;
        camera.InputDeltaH = .2f; camera.InputDeltaV = -.1f;
        camera.InputDeltaHAdjusted = .03f; camera.InputDeltaVAdjusted = -.04f;
        camera.SceneCamera.Position = new(100, 3, 130);
        camera.SceneCamera.LookAtVector = new(100, 2, 100);
        camera.SceneCamera.ViewMatrix = Matrix4x4.CreateLookAt(new(100, 3, 130), new(100, 2, 100), Vector3.UnitY);
        player.Position = new(100, 0, 118);
        var read = PracticeCameraContext.ReadTyped(&manager, &camera, &player)!;
        Assert.That(read.Normal, Is.True);
        Assert.That(read.Owner, Is.EqualTo((nint)(&camera)));
        Assert.That(read.Values, Is.EqualTo(new PracticeCameraContext.Angles(0, -.3f, 12, 11, 10)));
        Assert.That(read.LookYaw, Is.Zero);
        Assert.That(read.MatrixYaw, Is.Zero);
        Assert.That(read.PlayerPosition, Is.EqualTo(new Vector3(100, 0, 118)));
        Assert.That(read.ControlMode, Is.EqualTo("ThirdPersonFixed"));
        Assert.That(read.Input, Is.EqualTo(new PracticeCameraContext.InputDeltas(.2f, -.1f, .03f, -.04f)));
        manager.ActiveCameraIndex = 1;
        Assert.That(PracticeCameraContext.ReadTyped(&manager, &camera, &player)!.Normal, Is.False);
        manager.ActiveCameraIndex = 0;
        camera.ShouldResetAngles = true;
        Assert.That(PracticeCameraContext.ReadTyped(&manager, &camera, &player)!.Normal, Is.False);
        camera.ShouldResetAngles = false;
        camera.Distance = float.NaN;
        Assert.That(PracticeCameraContext.ReadTyped(&manager, &camera, &player)!.Normal, Is.False);
        Assert.That(camera.DirH, Is.Zero);
        Assert.That(camera.InterpDistance, Is.EqualTo(11));
        Assert.That(camera.SavedDistance, Is.EqualTo(10));
        Assert.That(camera.InputDeltaH, Is.EqualTo(.2f));
        Assert.That(camera.InputDeltaV, Is.EqualTo(-.1f));
        Assert.That(camera.InputDeltaHAdjusted, Is.EqualTo(.03f));
        Assert.That(camera.InputDeltaVAdjusted, Is.EqualTo(-.04f));
        Assert.That(PracticeCameraContext.ReadTyped(null, null, null), Is.Null);
    }

    [TestCase(2.7087164f, -2.7087164f, true)]
    [TestCase(.4f, .4f, false)]
    public void ActualNativeYawUsesTheOppositeSignOfWorldViewHeading(float nativeYaw, float worldYaw, bool verified)
    {
        var fixture = new Fixture();
        fixture.Current = fixture.Current! with { Values = fixture.Current.Values with { DirH = nativeYaw }, LookYaw = worldYaw, MatrixYaw = worldYaw };
        var original = fixture.Current.Values;
        Assert.That(fixture.Context.Capture(), Is.EqualTo(verified));
        Assert.That(fixture.Initialize(new(118, 0, 118)), Is.EqualTo(verified));
        if (verified)
        {
            Assert.That(fixture.Current!.Values.DirH, Is.EqualTo(-MathF.PI / 2));
            Assert.That(fixture.Current.LookYaw, Is.EqualTo(MathF.PI / 2));
        }
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.Current!.Values, Is.EqualTo(original));
        Assert.That(fixture.YawWrites, Is.EqualTo(verified ? 1 : 0));
    }

    [Test]
    public void LaterCameraChangeCannotMasqueradeAsCurrentRestorationOrTriggerAForcedRewrite()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        Assert.That(fixture.Restore(), Is.True);
        fixture.Current = fixture.Current! with { Values = fixture.Current.Values with { DirH = .32146f } };
        using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(fixture.Context.Snapshot));
        Assert.That(snapshot.RootElement.GetProperty("RestoreImmediateReadbackVerified").GetBoolean(), Is.True);
        Assert.That(snapshot.RootElement.GetProperty("CurrentMatchesOriginal").GetBoolean(), Is.False);
        Assert.That(snapshot.RootElement.GetProperty("RestoreVerified").GetBoolean(), Is.True);
        Assert.That(fixture.Restore(), Is.True);
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
        Assert.That(fixture.Current.Values.DirH, Is.EqualTo(.32146f));
    }

    [Test]
    public void OperationSnapshotsRetainExistingReadsWithoutExtraNativeReadsOrWritesAndResetForNextStay()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Reads, Is.EqualTo(1));
        Assert.That(fixture.Context.InitializeArenaView(new(100, 0, 100)), Is.False);
        Assert.That(fixture.Reads, Is.EqualTo(1));
        fixture.Settle();
        Assert.That(fixture.Reads, Is.EqualTo(6));
        Assert.That(fixture.Context.Restore(), Is.False);
        Assert.That(fixture.Reads, Is.EqualTo(6));
        fixture.Settle();
        Assert.That(fixture.Reads, Is.EqualTo(11));
        fixture.Current = fixture.Current! with { Input = new(0, 0, -.07854f, 0) };
        using (var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(fixture.Context.Snapshot)))
        {
            var root = snapshot.RootElement;
            Assert.That(root.GetProperty("InitializationBefore").GetProperty("DirH").GetSingle(), Is.EqualTo(.4f));
            Assert.That(root.GetProperty("InitializationAfter").GetProperty("DirH").GetSingle(), Is.Zero);
            Assert.That(root.GetProperty("InitializationBefore").GetProperty("InputDeltaH").GetSingle(), Is.Zero);
            Assert.That(root.GetProperty("RestoreBefore").GetProperty("InputDeltaHAdjusted").GetSingle(), Is.Zero);
            Assert.That(root.GetProperty("RestoreAfter").GetProperty("DirH").GetSingle(), Is.EqualTo(.4f));
            Assert.That(root.GetProperty("RestoreAfter").GetProperty("InputDeltaHAdjusted").GetSingle(), Is.Zero);
            Assert.That(root.GetProperty("Current").GetProperty("InputDeltaHAdjusted").GetSingle(), Is.EqualTo(-.07854f));
        }
        Assert.That(fixture.Reads, Is.EqualTo(12));
        Assert.That(fixture.YawWrites, Is.EqualTo(1));
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
        Assert.That(fixture.Context.Capture(), Is.True);
        using var next = JsonDocument.Parse(JsonSerializer.Serialize(fixture.Context.Snapshot));
        foreach (var name in new[] { "InitializationBefore", "InitializationAfter", "RestoreBefore", "RestoreAfter" })
            Assert.That(next.RootElement.GetProperty(name).ValueKind, Is.EqualTo(JsonValueKind.Null));
    }

    [Test]
    public void NativePlacementAndOneFrameFollowMustSettleBeforeTheSingleRequestAndRestore()
    {
        var fixture = new Fixture();
        var original = fixture.Current!.Values;
        Assert.That(fixture.Context.Capture(), Is.True);
        fixture.Current = fixture.Current with { LookAtPosition = new Vector3(-1, 1.5f, 2) };
        fixture.Context.InitializeArenaView(new(100, 0, 100));
        fixture.Settle();
        Assert.That(fixture.YawWrites, Is.Zero, "The camera still targets the old inn position.");
        fixture.Current = fixture.Current with { Values = original with { DirH = original.DirH + .07854f },
            LookYaw = -original.DirH - .07854f, MatrixYaw = -original.DirH - .07854f,
            LookAtPosition = new Vector3(100, 1.5f, 118) };
        fixture.Tick();
        Assert.That(fixture.YawWrites, Is.Zero, "One native observation is insufficient.");
        fixture.Tick();
        Assert.That(fixture.YawWrites, Is.EqualTo(1));
        fixture.Settle();
        Assert.That(fixture.Context.InitializeArenaView(new(100, 0, 100)), Is.True);
        fixture.Current = fixture.Current with { PlayerPosition = new Vector3(-1, 0, 2) };
        fixture.Context.Restore();
        fixture.Settle();
        Assert.That(fixture.RestoreWrites, Is.Zero, "Restoration waits independently after network/position restoration.");
        fixture.Current = fixture.Current with { Values = fixture.Current.Values with { DirH = -.07854f },
            LookYaw = .07854f, MatrixYaw = .07854f, LookAtPosition = new Vector3(-1, 1.5f, 2) };
        fixture.Settle();
        Assert.That(fixture.Context.Restore(), Is.True);
        Assert.That(fixture.Current.Values, Is.EqualTo(original));
        Assert.That(fixture.YawWrites, Is.EqualTo(1));
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
    }

    [Test]
    public void NativePostWriteAdjustmentIsReportedWithoutACompensationOrRepeatedWrite()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        fixture.Context.Restore(); fixture.Tick(); fixture.Tick();
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
        fixture.Current = fixture.Current! with { Values = fixture.Current.Values with { DirH = .32146f },
            LookYaw = -.32146f, MatrixYaw = -.32146f };
        fixture.Settle();
        using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(fixture.Context.Snapshot));
        Assert.That(snapshot.RootElement.GetProperty("RestoreImmediateReadbackVerified").GetBoolean(), Is.True);
        Assert.That(snapshot.RootElement.GetProperty("RestoreVerified").GetBoolean(), Is.False);
        Assert.That(snapshot.RootElement.GetProperty("State").GetString(), Is.EqualTo("native-camera-adjusted"));
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
        Assert.That(fixture.Context.Restore(), Is.False);
    }

    [Test]
    public void PendingRequestsYieldToActualInputAndExpireWithoutHoldingAnyOtherLifecycle()
    {
        var input = new Fixture();
        Assert.That(input.Context.Capture(), Is.True);
        input.Context.InitializeArenaView(new(100, 0, 100));
        input.Current = input.Current! with { Input = new(.1f, 0, 0, 0) };
        input.Tick(); input.Settle();
        Assert.That(input.YawWrites, Is.Zero);
        Assert.That(input.Context.Restore(), Is.True);
        var timeout = new Fixture();
        Assert.That(timeout.Context.Capture(), Is.True);
        Assert.That(timeout.Initialize(new(100, 0, 100)), Is.True);
        timeout.Current = timeout.Current! with { LookAtPosition = new Vector3(-1, 1.5f, 2) };
        timeout.Context.Restore();
        timeout.Time += 6;
        timeout.Tick();
        Assert.That(timeout.RestoreWrites, Is.Zero);
        using var snapshot = JsonDocument.Parse(JsonSerializer.Serialize(timeout.Context.Snapshot));
        Assert.That(snapshot.RootElement.GetProperty("PendingRequest").GetString(), Is.EqualTo("None"));
        Assert.That(snapshot.RootElement.GetProperty("State").GetString(), Is.EqualTo("camera-timeout"));
    }

    [Test]
    public void LeavingBeforeInitializationOrStartingAnotherStayCancelsTheOldPendingWork()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        fixture.Context.InitializeArenaView(new(100, 0, 100));
        Assert.That(fixture.Context.Restore(), Is.True);
        fixture.Settle();
        Assert.That(fixture.YawWrites, Is.Zero);
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        fixture.Context.Restore();
        fixture.Context.CancelPending("New stay");
        Assert.That(fixture.Context.Capture(), Is.True);
        fixture.Settle();
        Assert.That(fixture.RestoreWrites, Is.Zero);
        Assert.That(fixture.YawWrites, Is.EqualTo(1));
    }

    [Test]
    public void NewStayCannotInheritAnOldFailedPartialRestore()
    {
        var fixture = new Fixture();
        Assert.That(fixture.Context.Capture(), Is.True);
        Assert.That(fixture.Initialize(new(100, 0, 100)), Is.True);
        fixture.Current = fixture.Current! with { Values = new(1, -.6f, 18, 17, 16), LookYaw = -1, MatrixYaw = -1 };
        fixture.PartialRestore = true;
        Assert.That(fixture.Restore(), Is.False);
        fixture.Context.CancelPending("New stay replaces failed old restore");
        var nextOriginal = fixture.Current!.Values;
        Assert.That(fixture.Context.Capture(), Is.True);
        fixture.Settle();
        Assert.That(fixture.Current.Values, Is.EqualTo(nextOriginal));
        Assert.That(fixture.RestoreWrites, Is.EqualTo(1));
    }
}
