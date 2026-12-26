using System.Text.Json;
using Acornima.Ast;
using Jint;
using Jint.Native;

namespace Moniqi.JobEngine;

public sealed class EngineSession : IDisposable
{
    private static readonly Prepared<Script> ConsoleBootstrap = Engine.PrepareScript(
        "var console={debug:function(){},log:function(){},warn:function(){},error:function(){throw new Error(Array.from(arguments).join(' '));},assert:function(ok){if(!ok)throw new Error(Array.from(arguments).slice(1).join(' '));}};");
    private static readonly Prepared<Script> BundleScript = PrepareBundle();

    private static Prepared<Script> PrepareBundle()
    {
        using var stream = typeof(EngineSession).Assembly.GetManifestResourceStream("Moniqi.JobEngine.Bundle.js")!;
        using var reader = new StreamReader(stream);
        return Engine.PrepareScript(reader.ReadToEnd());
    }

    private readonly Engine engine;
    private readonly JsValue dispatch;
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool disposed;

    public EngineSession() : this(CreateEngine()) { }

    private EngineSession(Engine engine)
    {
        this.engine = engine;
        dispatch = engine.GetValue("MoniqiJobEngine");
    }

    // Bootstrap contains no jobs, callbacks or world state. Only the thread
    // claiming it can construct the session and dispatch combat requests.
    public sealed class Bootstrap : IDisposable
    {
        private Engine? prepared = CreateEngine();
        public EngineSession Claim() => new(Interlocked.Exchange(ref prepared, null)
            ?? throw new InvalidOperationException("The job engine was already claimed."));
        public void Dispose() => Interlocked.Exchange(ref prepared, null)?.Dispose();
    }

    private static Engine CreateEngine()
    {
        var engine = new Engine(options => options.LimitMemory(192_000_000).MaxStatements(4_000_000)
            .TimeoutInterval(TimeSpan.FromSeconds(15)).LimitRecursion(128));
        try
        {
            engine.Execute(ConsoleBootstrap);
            engine.Execute(BundleScript);
            return engine;
        }
        catch { engine.Dispose(); throw; }
    }

    public string Dispatch(string json)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("The job engine must stay on its owning thread.");
        if (json.Length > 65536) throw new ArgumentException("Job request is too large.");
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("A job request object is required.");
        // This boundary only carries JSON strings. Avoid the CLR object converter
        // even on teardown, when a failed conversion would interrupt a death.
        var output = engine.Call(dispatch, JsValue.Undefined, [(JsValue)json]).AsString();
        if (output.Length > 2_000_000) throw new InvalidOperationException("Job response exceeded its boundary.");
        return output;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        engine.Dispose();
    }
}
