#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AnoMech.Control;

public sealed class EmbeddedJobEngine : IDisposable
{
    internal sealed class RequestFailure(string operation, Exception cause)
        : InvalidOperationException($"Job engine request failed ({operation}): {cause.Message}", cause);

    private readonly int owningThread = Environment.CurrentManagedThreadId;
    private long dispatchRevision;
    private long globalRevision;
    private readonly Dictionary<string, long> sessionRevisions = new();
    private readonly Dictionary<string, JsonElement> ruleCatalogs = new(StringComparer.Ordinal);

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
        // Preparation owns one reference for the stay. Every in-flight bootstrap
        // holds another until it is either discarded or transferred to a session.
        private int owners = 1;

        internal Context Retain()
        {
            Interlocked.Increment(ref owners);
            return this;
        }

        internal void Release()
        {
            if (Interlocked.Decrement(ref owners) == 0) Unload();
        }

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
    private Func<string, string>? dispatch;
    private MethodInfo? dispose;

    // A stay shares only assemblies and the immutable prepared script. Each pull
    // claims its own interpreter, controller, timers and job sessions. The worker
    // never dispatches a request into an interpreter the framework can access.
    internal sealed class Preparation : IDisposable
    {
        private Context? stay;
        private Task<(Context Context, IDisposable Bootstrap)>? pending;
        internal bool Preparing => pending is { IsCompleted: false };

        internal Task Start()
        {
            if (pending != null) return pending;
            _ = Core.Combat.CombatRulePreparation.Start();
            _ = OpeningCodePreparation.Start();
            var loader = (stay ??= new Context()).Retain();
            return pending = Task.Run(() =>
            {
                try
                {
                    var type = SessionType(loader).GetNestedType("Bootstrap")!;
                    return (loader, (IDisposable)Activator.CreateInstance(type)!);
                }
                catch { loader.Release(); throw; }
            });
        }

        internal EmbeddedJobEngine Take()
        {
            if (pending is not { } task) return new();
            pending = null;
            (Context loader, IDisposable bootstrap) ready;
            // If a run starts immediately after loading, finish the one bootstrap
            // already in flight instead of compiling the bundle twice.
            try { ready = task.GetAwaiter().GetResult(); }
            catch (Exception error)
            {
                Core.DiagnosticLog.Warn("[Combat] Job engine preparation failed: " + error.GetBaseException().Message);
                return new();
            }
            using (ready.bootstrap)
            {
                var engine = new EmbeddedJobEngine(ready.loader, ready.bootstrap);
                _ = Start(); // Prepare the next retry while this session is running.
                return engine;
            }
        }

        public void Dispose() => DiscardPending();

        internal void DiscardPending()
        {
            var task = pending;
            pending = null;
            stay?.Release();
            stay = null;
            if (task == null) return;
            _ = task.ContinueWith(completed =>
            {
                if (!completed.IsCompletedSuccessfully) { _ = completed.Exception; return; }
                var (loader, bootstrap) = completed.Result;
                try { bootstrap.Dispose(); }
                finally { loader.Release(); }
            }, System.Threading.CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static Type SessionType(Context loader) => loader.LoadFromAssemblyName(new("Moniqi.JobEngine"))
        .GetType("Moniqi.JobEngine.EngineSession", throwOnError: true)!;

    public EmbeddedJobEngine() : this(new Context(), null) { }

    private EmbeddedJobEngine(Context loader, IDisposable? bootstrap)
    {
        context = loader;
        try
        {
            var type = SessionType(loader);
            session = bootstrap == null ? Activator.CreateInstance(type)! :
                bootstrap.GetType().GetMethod("Claim")!.Invoke(bootstrap, null)!;
            dispatch = type.GetMethod("Dispatch")!.CreateDelegate<Func<string, string>>(session);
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
        var requestJson = payload.GetRawText();
        // These read only bundle data before the JS session lookup. The full request
        // distinguishes profile-specific healing rules. Never cache actor state here.
        bool catalog = op is "buffCatalog" or "friendlyLinkCatalog" or "healingPayloadCatalog" or
            "multiCenterHealingCatalog" or "linkedHealingCatalog" or "weaponRecoveryCatalog" or
            "auraCatalog" or "hitRecoveryCatalog";
        if (catalog)
        {
            if (ruleCatalogs.TryGetValue(requestJson, out var cached)) return cached;
        }
        else if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var id) &&
            id.ValueKind == JsonValueKind.String && id.GetString() is { Length: > 0 } key)
        {
            if (op != "actions") sessionRevisions[key] = dispatchRevision;
        }
        else globalRevision = dispatchRevision;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var responseBytes = 0;
        try
        {
            string json;
            try { json = dispatch!(requestJson); }
            catch (Exception error) { throw new RequestFailure(op ?? "unknown", error); }
            responseBytes = json.Length;
            var response = JsonElement.Parse(json);
            if (catalog && ruleCatalogs.Count < 32) ruleCatalogs[requestJson] = response;
            return response;
        }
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
        internal static double FrameMs { get; private set; }
        internal static int FrameCreates { get; private set; }
        internal static int FrameReused { get; private set; }
        internal static void BeginFrame() { FrameMs = 0; FrameCreates = FrameReused = 0; }
        internal static void ReusedNpc() => FrameReused++;
        public static void Record(string op, double ms, int inBytes, int outBytes)
        {
            FrameMs += ms;
            if (op == "create") FrameCreates++;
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
        ruleCatalogs.Clear();
        sessionRevisions.Clear();
        try { if (session != null) dispose?.Invoke(session, null); }
        finally
        {
            session = null; dispatch = null; dispose = null;
            var loader = context;
            context = null;
            loader?.Release();
        }
    }
}
