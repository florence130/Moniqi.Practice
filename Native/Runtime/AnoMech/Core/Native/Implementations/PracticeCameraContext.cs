using System;
using System.Diagnostics;
using System.Numerics;
using Camera = FFXIVClientStructs.FFXIV.Client.Game.Camera;
using CameraManager = FFXIVClientStructs.FFXIV.Client.Game.Control.CameraManager;
using CameraControlMode = FFXIVClientStructs.FFXIV.Client.Game.CameraControlMode;
using CameraZoomMode = FFXIVClientStructs.FFXIV.Client.Game.CameraZoomMode;
using GameObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe class PracticeCameraContext
{
    internal sealed record Angles(float DirH, float DirV, float Distance, float InterpDistance, float SavedDistance);
    internal sealed record InputDeltas(float H, float V, float AdjustedH, float AdjustedV);
    internal sealed record Frame(nint Owner, bool Normal, string? Refusal, Angles Values, Vector3? PlayerPosition,
        float? LookYaw, float? MatrixYaw, string? ControlMode = null, InputDeltas? Input = null, Vector3? LookAtPosition = null);
    private enum Pending { None, Initialize, VerifyInitialization, Restore, VerifyRestoration }

    private readonly Func<Frame?> read;
    private readonly Func<nint, float, bool> writeYaw;
    private readonly Func<nint, Angles, bool> restore;
    private readonly Func<double> clock;
    private Frame? original;
    private Frame? initializationBefore, initializationAfter, restoreBefore, restoreAfter;
    private bool captureAttempted, initializationAttempted, mutationAttempted, completed;
    private bool initialized, restoreAttempted, restoreVerified;
    private bool initializationImmediateVerified, restoreSettledVerified;
    private Pending pending;
    private double requestedAt;
    private Frame? previousQuiet;
    private int quietFrames;
    private Vector3 arenaCenter;
    private Angles? initializedValues;
    private string state = "not-captured";
    private string? reason;
    private const float AngleTolerance = .02f;
    private const double RequestDeadlineSeconds = 5;

    internal PracticeCameraContext() : this(ReadNative, WriteNativeYaw, RestoreNative) { }
    internal PracticeCameraContext(Func<Frame?> read, Func<nint, float, bool> writeYaw, Func<nint, Angles, bool> restore,
        Func<double>? clock = null)
    { this.read = read; this.writeYaw = writeYaw; this.restore = restore; this.clock = clock ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency); }

    internal object Snapshot
    {
        get
        {
            var current = ReadSafely();
            bool? currentMatchesOriginal = current == null || original == null ? null :
                current.Owner == original.Owner && current.Values == original.Values;
            return new { State = state, Reason = reason, OwnedCamera = original == null ? null : $"0x{original.Owner:X}",
                Original = Describe(original), Current = Describe(current), Initialized = initialized,
                InitializationBefore = Describe(initializationBefore), InitializationAfter = Describe(initializationAfter),
                RestoreBefore = Describe(restoreBefore), RestoreAfter = Describe(restoreAfter),
                InitializationAttempted = initializationAttempted, MutationAttempted = mutationAttempted,
                RestoreAttempted = restoreAttempted, RestoreImmediateReadbackVerified = restoreVerified,
                InitializationImmediateReadbackVerified = initializationImmediateVerified,
                CurrentMatchesOriginal = currentMatchesOriginal, RestoreVerified = restoreSettledVerified,
                PendingRequest = pending.ToString(), QuietFrames = quietFrames,
                Scope = "One horizontal request per stay after native placement and camera settling; a single same-owner restore is checked on later native updates. Historical settled verification is separate from current matching. No render flags, input, control mode or config writes." };
        }
    }

    internal bool Capture()
    {
        if (captureAttempted && !completed) return false;
        captureAttempted = true;
        initializationAttempted = mutationAttempted = completed = initialized = restoreAttempted = restoreVerified = false;
        initializationImmediateVerified = restoreSettledVerified = false;
        pending = Pending.None; previousQuiet = null; quietFrames = 0; initializedValues = null;
        initializationBefore = initializationAfter = restoreBefore = restoreAfter = null;
        original = ReadSafely();
        if (original == null || !original.Normal || !ConventionVerified(original))
            return Refuse("camera-unavailable", original?.Refusal ?? (original == null ? "Native camera unavailable" : "Camera yaw convention not verified"));
        state = "captured"; reason = null;
        return true;
    }

    internal bool InitializeArenaView(Vector3 worldCenter)
    {
        if (initializationAttempted) return initialized;
        initializationAttempted = true;
        if (!captureAttempted || original == null || !original.Normal || !ConventionVerified(original))
            return Refuse("camera-unavailable", "No verified camera capture");
        if (!Finite(worldCenter)) return Refuse("camera-unavailable", "Finite arena position required");
        arenaCenter = worldCenter;
        Queue(Pending.Initialize);
        return false;
    }

    internal bool Restore()
    {
        if (completed) return !mutationAttempted || restoreSettledVerified;
        if (pending is Pending.Restore or Pending.VerifyRestoration) return false;
        restoreAttempted = true;
        pending = Pending.None;
        if (!mutationAttempted)
        {
            completed = true; state = "no-camera-mutation"; reason = null;
            return true;
        }
        Queue(Pending.Restore);
        return false;
    }

    internal void Tick()
    {
        if (pending == Pending.None) return;
        if (clock() - requestedAt > RequestDeadlineSeconds) { StopPending("camera-timeout", "Native camera did not settle before the request deadline"); return; }
        var current = ReadSafely();
        if (current == null) { ResetQuiet(); return; }
        if (original == null || current.Owner != original.Owner)
        { StopPending("camera-unavailable", "Main camera owner changed; no other camera was written"); return; }
        if (current.Input is { } input && (input.H != 0 || input.V != 0))
        { StopPending("camera-user-input", "Native camera input took precedence over the pending practice request"); return; }
        if (!Owns(current) || !ConventionVerified(current) || !TrackingPlayer(current) || !QuietInput(current))
        { ResetQuiet(); return; }
        if (pending is Pending.VerifyInitialization or Pending.VerifyRestoration)
        {
            var expected = pending == Pending.VerifyInitialization ? initializedValues : original.Values;
            if (current.Values != expected)
            { StopPending("native-camera-adjusted", "Native camera changed the requested values; no repeated write was made"); return; }
        }
        quietFrames = previousQuiet != null && previousQuiet.Values == current.Values &&
            previousQuiet.PlayerPosition == current.PlayerPosition ? quietFrames + 1 : 1;
        previousQuiet = current;
        if (quietFrames < 2) return;
        if (pending == Pending.Initialize) ApplyInitialization(current);
        else if (pending == Pending.Restore) ApplyRestoration(current);
        else if (pending == Pending.VerifyInitialization)
        { pending = Pending.None; initialized = true; state = "initialized"; reason = null; }
        else
        { pending = Pending.None; completed = restoreSettledVerified = true; state = "restored"; reason = null; }
    }

    internal void CancelPending(string message)
    {
        if (!captureAttempted) return;
        if (pending != Pending.None || !completed) StopPending("camera-cancelled", message);
        completed = true;
    }

    private void ApplyInitialization(Frame current)
    {
        var delta = arenaCenter - current.PlayerPosition!.Value;
        if (delta.X * delta.X + delta.Z * delta.Z < .0001f)
        { StopPending("camera-unavailable", "Player is at the arena center; horizontal heading is undefined"); return; }
        var yaw = -MathF.Atan2(delta.X, -delta.Z);
        initializationBefore = current;
        mutationAttempted = true;
        try
        {
            var submitted = writeYaw(original!.Owner, yaw);
            initializationAfter = ReadSafely();
            initializedValues = current.Values with { DirH = yaw };
            initializationImmediateVerified = submitted && Owns(initializationAfter) && initializationAfter!.Values == initializedValues;
            if (!initializationImmediateVerified)
            { StopPending("initialization-unverified", "Horizontal request did not read back on the owned main camera"); return; }
            Queue(Pending.VerifyInitialization);
        }
        catch (InvalidOperationException e) { StopPending("initialization-unverified", e.Message); }
    }

    private void ApplyRestoration(Frame current)
    {
        restoreBefore = current;
        try
        {
            var submitted = restore(original!.Owner, original.Values);
            restoreAfter = ReadSafely();
            restoreVerified = submitted && Owns(restoreAfter) && restoreAfter!.Values == original.Values;
            if (!restoreVerified) { StopPending("partial-restore", "Original snapshot retained; no automatic rewrite was made"); return; }
            Queue(Pending.VerifyRestoration);
        }
        catch (InvalidOperationException e) { StopPending("partial-restore", e.Message); }
    }

    private void Queue(Pending request)
    {
        pending = request;
        if (request is Pending.Initialize or Pending.Restore) requestedAt = clock();
        ResetQuiet(); state = $"waiting-{request}"; reason = null;
    }
    private void ResetQuiet() { previousQuiet = null; quietFrames = 0; }
    private void StopPending(string nextState, string message)
    {
        var ending = pending is Pending.Restore or Pending.VerifyRestoration;
        pending = Pending.None; ResetQuiet();
        if (ending) completed = nextState != "partial-restore";
        Refuse(nextState, message);
    }

    private static bool QuietInput(Frame frame) => frame.Input is { H: 0, V: 0, AdjustedH: 0, AdjustedV: 0 };
    private static bool TrackingPlayer(Frame frame)
    {
        if (frame.PlayerPosition is not { } player || frame.LookAtPosition is not { } target || !Finite(player) || !Finite(target)) return false;
        var delta = target - player;
        return delta.X * delta.X + delta.Z * delta.Z <= frame.Values.Distance * frame.Values.Distance;
    }

    private bool Owns(Frame? frame) => original != null && frame is { Normal: true } && frame.Owner == original.Owner;
    private Frame? ReadSafely() { try { return read(); } catch (InvalidOperationException) { return null; } }
    private bool Refuse(string nextState, string message) { state = nextState; reason = message; return false; }
    private static bool AngleMatches(float a, float b) => MathF.Abs(MathF.IEEERemainder(a - b, MathF.Tau)) <= AngleTolerance;
    private static bool ConventionVerified(Frame frame) => frame.LookYaw is { } look && frame.MatrixYaw is { } matrix
        && AngleMatches(look, matrix) && AngleMatches(-frame.Values.DirH, look);
    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static float? Heading(Vector3 direction) => Finite(direction) && direction.X * direction.X + direction.Z * direction.Z > .0001f
        ? MathF.Atan2(direction.X, -direction.Z) : null;

    private static object? Describe(Frame? frame) => frame == null ? null : new
    {
        Camera = $"0x{frame.Owner:X}", frame.Normal, frame.Refusal,
        DirH = Number(frame.Values.DirH), DirV = Number(frame.Values.DirV), Distance = Number(frame.Values.Distance),
        InterpDistance = Number(frame.Values.InterpDistance), SavedDistance = Number(frame.Values.SavedDistance),
        DerivedLookYaw = frame.LookYaw, DerivedMatrixYaw = frame.MatrixYaw, YawConventionVerified = ConventionVerified(frame),
        frame.ControlMode, InputDeltaH = frame.Input == null ? null : Number(frame.Input.H),
        InputDeltaV = frame.Input == null ? null : Number(frame.Input.V),
        InputDeltaHAdjusted = frame.Input == null ? null : Number(frame.Input.AdjustedH),
        InputDeltaVAdjusted = frame.Input == null ? null : Number(frame.Input.AdjustedV),
        PlayerWorldPosition = Vector(frame.PlayerPosition), LookAtPosition = Vector(frame.LookAtPosition),
    };
    private static float? Number(float value) => float.IsFinite(value) ? value : null;
    private static float[]? Vector(Vector3? value) => value is { } v && Finite(v) ? [v.X, v.Y, v.Z] : null;

    internal static Frame? ReadTyped(CameraManager* manager, Camera* active, GameObject* player)
    {
        if (manager == null || manager->Camera == null) return null;
        var camera = manager->Camera;
        var values = new Angles(camera->DirH, camera->DirV, camera->Distance, camera->InterpDistance, camera->SavedDistance);
        var normal = manager->ActiveCameraIndex == 0 && active == camera && camera->ZoomMode == CameraZoomMode.ThirdPerson
            && camera->ControlMode is CameraControlMode.ThirdPersonFixed or CameraControlMode.ThirdPersonLegacy
            && !camera->IsEventCameraAutoControl && !camera->ShouldResetAngles;
        var bounded = float.IsFinite(values.DirH) && float.IsFinite(values.DirV) && float.IsFinite(camera->DirVMin)
            && float.IsFinite(camera->DirVMax) && values.DirV >= camera->DirVMin && values.DirV <= camera->DirVMax
            && float.IsFinite(camera->MinDistance) && float.IsFinite(camera->MaxDistance) && camera->MinDistance >= 0
            && camera->MaxDistance > camera->MinDistance && camera->MaxDistance <= 10000
            && float.IsFinite(values.Distance) && values.Distance >= camera->MinDistance && values.Distance <= camera->MaxDistance
            && float.IsFinite(values.InterpDistance) && values.InterpDistance >= 0 && values.InterpDistance <= camera->MaxDistance
            && float.IsFinite(values.SavedDistance) && values.SavedDistance >= 0 && values.SavedDistance <= camera->MaxDistance;
        var scene = &camera->SceneCamera;
        var matrix = scene->ViewMatrix;
        return new((nint)camera, normal && bounded, !normal ? "Main camera is not in normal third-person mode" :
            !bounded ? "Native camera angle or distance bounds are invalid" : null, values,
            player == null ? null : (Vector3)player->Position,
            Heading((Vector3)scene->LookAtVector - (Vector3)scene->Position),
            Heading(new Vector3(-matrix.M13, -matrix.M23, -matrix.M33)), camera->ControlMode.ToString(),
            new(camera->InputDeltaH, camera->InputDeltaV, camera->InputDeltaHAdjusted, camera->InputDeltaVAdjusted), (Vector3)scene->LookAtVector);
    }

    private static Frame? ReadNative()
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread) return null;
        var manager = CameraManager.Instance();
        return ReadTyped(manager, manager == null ? null : manager->GetActiveCamera(),
            (GameObject*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0));
    }

    private static bool WriteNativeYaw(nint owner, float yaw)
    {
        var current = ReadNative();
        if (current is not { Normal: true } || current.Owner != owner || !float.IsFinite(yaw)) return false;
        ((Camera*)owner)->DirH = yaw;
        return true;
    }

    private static bool RestoreNative(nint owner, Angles values)
    {
        var current = ReadNative();
        if (current is not { Normal: true } || current.Owner != owner) return false;
        var camera = (Camera*)owner;
        camera->DirH = values.DirH;
        camera->DirV = values.DirV;
        camera->Distance = values.Distance;
        camera->InterpDistance = values.InterpDistance;
        camera->SavedDistance = values.SavedDistance;
        return true;
    }
}
