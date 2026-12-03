using System.Reflection;
using AnoMech.Control;
using Dalamud.Plugin.Services;

namespace AnoMech.Tests;

public sealed class CombatCalibrationControlTests
{
    public class ClientEvents : DispatchProxy
    {
        public readonly Dictionary<string, List<Delegate>> Handlers = new();
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            var name = method!.Name;
            if (name.StartsWith("add_") && args is [Delegate added])
            {
                if (!Handlers.TryGetValue(name[4..], out var handlers)) Handlers.Add(name[4..], handlers = []);
                handlers.Add(added); return null;
            }
            if (name.StartsWith("remove_") && args is [Delegate removed])
            { Handlers[name[7..]].Remove(removed); return null; }
            throw new NotSupportedException(name);
        }
    }

    [Test]
    public void ManagedSessionSubscriptionsAreReleasedOnOwnerDisposalWithoutNativeReads()
    {
        var client = DispatchProxy.Create<IClientState, ClientEvents>();
        var events = (ClientEvents)(object)client;
        DalamudServices.Install(nameof(Plugin.ClientState), client);
        var control = new CombatCalibrationControl(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert.That(events.Handlers.Keys, Is.EquivalentTo(new[] { "Login", "Logout", "TerritoryChanged" }));
        Assert.That(events.Handlers.Values.Sum(handlers => handlers.Count), Is.EqualTo(3));
        events.Handlers["Login"].Single().DynamicInvoke();
        events.Handlers["Logout"].Single().DynamicInvoke(0, 0);
        events.Handlers["TerritoryChanged"].Single().DynamicInvoke(990u);
        Assert.That(control.Capture().state, Is.EqualTo("idle"));
        control.Dispose(); control.Dispose();
        Assert.That(events.Handlers.Values.Sum(handlers => handlers.Count), Is.Zero);
        Assert.That(control.Execute("armCalibration").Succeeded, Is.False);
    }
}
