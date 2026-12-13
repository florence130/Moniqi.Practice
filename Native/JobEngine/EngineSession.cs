using System.Text.Json;
using Acornima.Ast;
using Jint;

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
    private readonly int thread = Environment.CurrentManagedThreadId;
    private bool disposed;

    public EngineSession()
    {
        engine = new Engine(options => options.LimitMemory(192_000_000).MaxStatements(4_000_000)
            .TimeoutInterval(TimeSpan.FromSeconds(15)).LimitRecursion(128));
        engine.Execute(ConsoleBootstrap);
        engine.Execute(BundleScript);
    }

    public string Dispatch(string json)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (thread != Environment.CurrentManagedThreadId) throw new InvalidOperationException("The job engine must stay on its owning thread.");
        if (json.Length > 65536) throw new ArgumentException("Job request is too large.");
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("A job request object is required.");
        var output = engine.Invoke("MoniqiJobEngine", json).AsString();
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
