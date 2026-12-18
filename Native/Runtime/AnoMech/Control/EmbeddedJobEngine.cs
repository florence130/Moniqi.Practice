#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace AnoMech.Control;

public sealed class EmbeddedJobEngine : IDisposable
{
    private readonly int owningThread = Environment.CurrentManagedThreadId;
    private long dispatchRevision;
    private long globalRevision;
    private readonly Dictionary<string, long> sessionRevisions = new();

    public long SessionRevision(string id)
    {
        _ = DispatchRevision;
        return Math.Max(globalRevision, sessionRevisions.GetValueOrDefault(id));
    }
    public long DispatchRevision
    {
        get
        {
            ObjectDisposedException.ThrowIf(session == null, this);
            if (owningThread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("The job engine must stay on its owning thread.");
            return dispatchRevision;
        }
    }
    private sealed class Context() : AssemblyLoadContext("Moniqi embedded job engine", isCollectible: true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name is not ("Moniqi.JobEngine" or "Jint" or "Acornima")) return null;
            using var stream = typeof(EmbeddedJobEngine).Assembly.GetManifestResourceStream("Moniqi.JobEngine.Payload." + name.Name + ".dll")
                ?? throw new FileNotFoundException("An embedded job engine dependency is missing: " + name.Name);
            return LoadFromStream(stream);
        }
    }

    private Context? context;
    private object? session;
    private MethodInfo? dispatch;
    private MethodInfo? dispose;

    public EmbeddedJobEngine()
    {
        context = new();
        try
        {
            var assembly = context.LoadFromAssemblyName(new("Moniqi.JobEngine"));
            var type = assembly.GetType("Moniqi.JobEngine.EngineSession", throwOnError: true)!;
            session = Activator.CreateInstance(type)!;
            dispatch = type.GetMethod("Dispatch")!;
            dispose = type.GetMethod("Dispose")!;
        }
        catch { Dispose(); throw; }
    }

    public JsonElement Dispatch(object request)
    {
        _ = DispatchRevision;
        dispatchRevision++;
        var payload = request is JsonElement element ? element : JsonSerializer.SerializeToElement(request);
        var op = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("op", out var operation) &&
            operation.ValueKind == JsonValueKind.String ? operation.GetString() : null;
        if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var id) &&
            id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } key)
        {
            if (op != "actions") sessionRevisions[key] = dispatchRevision;
        }
        else globalRevision = dispatchRevision;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var requestJson = payload.GetRawText();
        var responseBytes = 0;
        try
        {
            var json = (string)dispatch!.Invoke(session, [requestJson])!;
            responseBytes = json.Length;
            return JsonElement.Parse(json);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException("Job engine request failed: " + error.InnerException.Message, error.InnerException); }
        finally
        {
            Timing.Record(op ?? "?", System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, requestJson.Length, responseBytes);
        }
    }

    // Per-op cost of the interpreted job engine, reported once a second with [PracticeFrame]
    // (2026-11-13: the stutter during NPC actions is this engine's time on the frame thread).
    public static class Timing
    {
        private sealed class Op { public int Count; public double Ms, MaxMs; public long InBytes, OutBytes; }
        private static readonly Dictionary<string, Op> ops = new();
        public static void Record(string op, double ms, int inBytes, int outBytes)
        {
            if (!ops.TryGetValue(op, out var o)) ops[op] = o = new Op();
            o.Count++; o.Ms += ms; o.MaxMs = Math.Max(o.MaxMs, ms); o.InBytes += inBytes; o.OutBytes += outBytes;
        }
        public static string Drain()
        {
            if (ops.Count == 0) return "none";
            var text = string.Join(" ", System.Linq.Enumerable.Select(System.Linq.Enumerable.OrderByDescending(ops, kv => kv.Value.Ms),
                kv => $"{kv.Key}:n{kv.Value.Count}/{kv.Value.Ms:F1}ms/max{kv.Value.MaxMs:F1}/in{kv.Value.InBytes / 1024}k/out{kv.Value.OutBytes / 1024}k"));
            ops.Clear();
            return text;
        }
    }

    public void Dispose()
    {
        if (session != null) dispose?.Invoke(session, null);
        session = null; dispatch = null; dispose = null;
        context?.Unload(); context = null;
    }
}
