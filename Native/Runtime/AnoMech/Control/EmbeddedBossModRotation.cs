#nullable enable
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;

namespace AnoMech.Control;

public sealed class EmbeddedBossModRotation : IDisposable
{
    private sealed class Context() : AssemblyLoadContext("Moniqi BossMod actor adapter", true)
    {
        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name != "Moniqi.BossModAdapter") return null;
            using var stream = typeof(EmbeddedBossModRotation).Assembly.GetManifestResourceStream("Moniqi.BossMod.Payload.Moniqi.BossModAdapter.dll")
                ?? throw new FileNotFoundException("Embedded BossMod adapter missing.");
            return LoadFromStream(stream);
        }
    }
    private Context? context;
    private object? session;
    private MethodInfo? decide;
    private readonly int thread = Environment.CurrentManagedThreadId;
    public EmbeddedBossModRotation()
    {
        context = new();
        try
        {
            var type = context.LoadFromAssemblyName(new("Moniqi.BossModAdapter")).GetType("Moniqi.BossModAdapter.Blm90Session", true)!;
            session = Activator.CreateInstance(type);
            decide = type.GetMethod("DecideJson")!;
        }
        catch { Dispose(); throw; }
    }
    public JsonElement Decide(object frame, Func<uint, ulong, bool> admitted)
    {
        ObjectDisposedException.ThrowIf(session == null, this);
        if (Environment.CurrentManagedThreadId != thread) throw new InvalidOperationException("BossMod actor decisions must stay on their source thread.");
        var input = JsonSerializer.Serialize(frame, new JsonSerializerOptions { IncludeFields = true });
        try
        {
            var response = (string)decide!.Invoke(session, [input, admitted])!;
            using var parsed = JsonDocument.Parse(response);
            return parsed.RootElement.Clone();
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        { throw new InvalidOperationException("BossMod decision failed: " + error.InnerException.Message, error.InnerException); }
    }
    public void Dispose()
    {
        decide = null; session = null; context?.Unload(); context = null;
    }
}
