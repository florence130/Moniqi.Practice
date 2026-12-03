#nullable enable
using System;
using System.IO;
using System.Text.Json;
using AnoMech.Core.Native.Implementations;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed class CombatCalibrationControl : IDisposable
{
    private readonly object gate = new();
    private readonly CombatCalibrationSampler sampler = new(duration: TimeSpan.FromMinutes(10));
    private readonly IClientState clientState;
    private readonly string root;
    private string directory = "";
    private string persistenceError = "";
    private string savedStatus = "";
    private bool disposed;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public CombatCalibrationControl(string configDirectory)
    {
        root = Path.Combine(configDirectory, "combat-calibration");
        clientState = Plugin.ClientState;
        sampler.SampleCaptured += sample =>
        {
            try { Save("sample-" + sample.Index.ToString("D2") + ".json", sample); }
            catch (Exception error)
            {
                persistenceError = error.Message;
                sampler.Stop("Evidence persistence failed.");
            }
        };
        clientState.Login += OnLogin;
        clientState.Logout += OnLogout;
        clientState.TerritoryChanged += OnTerritoryChanged;
    }

    private void OnLogin() => sampler.InvalidateSession("The login session changed; the calibration was discarded.");
    private void OnLogout(int type, int code) => sampler.InvalidateSession("The player logged out; the calibration was discarded.");
    private void OnTerritoryChanged(uint territory) => sampler.InvalidateSession("The territory session changed; the calibration was discarded.");

    public ControlOutcome Execute(string action)
    {
        lock (gate)
        {
            if (disposed) return new(false, "The calibration owner was disposed.");
            if (action == "stopCalibration")
            {
                sampler.Stop("Stopped through the client control bridge.");
                PersistStatus();
                return new(true, "The read-only calibration window was stopped.");
            }
            if (action != "armCalibration") return new(false, "Unsupported calibration command.");
            if (!sampler.Arm(out var reason)) return new(false, reason);
            persistenceError = "";
            savedStatus = "";
            directory = Path.Combine(root, sampler.Status.ArmId.ToString("D"));
            try
            {
                Directory.CreateDirectory(directory);
                Save("baseline.json", sampler.Baseline);
                PersistStatus();
                return new(true, "Waiting for the first valid self-Physick response; then up to ten minutes to retain five responses. Cancel is available while waiting. Evidence: " + directory);
            }
            catch (Exception error)
            {
                persistenceError = error.Message;
                sampler.Stop("Evidence persistence failed.");
                return new(false, "Calibration was stopped because evidence could not be saved: " + error.Message);
            }
        }
    }

    public void Tick()
    {
        lock (gate)
        {
            if (disposed) return;
            sampler.Tick();
            if (directory.Length == 0) return;
            try { PersistStatus(); }
            catch (Exception error)
            {
                persistenceError = error.Message;
                sampler.Stop("Evidence persistence failed.");
            }
        }
    }

    public CalibrationSnapshot Capture()
    {
        lock (gate)
        {
            var state = sampler.Status;
            return new CalibrationSnapshot
            {
                state = state.State, armId = state.ArmId == Guid.Empty ? "" : state.ArmId.ToString("D"),
                samples = state.SampleCount, skipped = state.SkippedCount, evidenceDirectory = directory,
                reason = persistenceError.Length == 0 ? state.Reason : "Evidence persistence failed: " + persistenceError,
            };
        }
    }

    private void Save(string name, object? value)
    {
        var path = Path.Combine(directory, name);
        var staging = path + ".tmp";
        File.WriteAllText(staging, JsonSerializer.Serialize(value, Json));
        File.Move(staging, path, true);
    }

    private void PersistStatus()
    {
        if (directory.Length == 0) return;
        var serialized = JsonSerializer.Serialize(sampler.Status, Json);
        if (serialized == savedStatus) return;
        Save("status.json", sampler.Status);
        savedStatus = serialized;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            clientState.Login -= OnLogin;
            clientState.Logout -= OnLogout;
            clientState.TerritoryChanged -= OnTerritoryChanged;
            sampler.DiscardOwner();
            try { PersistStatus(); }
            catch (Exception error) { persistenceError = error.Message; }
        }
    }
}
