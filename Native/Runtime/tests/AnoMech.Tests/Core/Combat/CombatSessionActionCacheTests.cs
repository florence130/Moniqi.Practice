using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatSessionRevisionTests
{
    [Test]
    public void SessionRevisionsSeparateActorsAndInvalidateBeforeFailedOrGlobalRequests()
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new { op = "create", id = "a", job = "DRG", level = 90 });
        var original = engine.SessionRevision("a");
        engine.Dispatch(new { op = "create", id = "b", job = "WAR", level = 90 });
        engine.Dispatch(new { op = "press", id = "b", action = "HEAVY_SWING", sequence = "b1" });
        engine.Dispatch(new { op = "advance", id = "b", seconds = 1 });
        Assert.That(engine.SessionRevision("a"), Is.EqualTo(original));
        Assert.Throws<EmbeddedJobEngine.RequestFailure>(() => engine.Dispatch(new { op = "press", id = "a", action = "GLARE_III", sequence = "invalid" }));
        Assert.That(engine.SessionRevision("a"), Is.GreaterThan(original));
        original = engine.SessionRevision("a");
        engine.Dispatch(new { op = "catalog" });
        Assert.That(engine.SessionRevision("a"), Is.GreaterThan(original));
        Assert.Throws<InvalidOperationException>(() => Task.Run(() => engine.SessionRevision("a")).GetAwaiter().GetResult());
        engine.Dispose();
        Assert.Throws<ObjectDisposedException>(() => engine.SessionRevision("a"));
    }
}

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void AnotherPartyActorDoesNotRegenerateAnUnchangedCatalogButDirectOwnInputDoes()
    {
        transport.TryBind(game.Player!, out var player);
        NpcCombatPresets.TryGet(22, out var preset);
        var queries = 0;
        System.Text.Json.JsonElement Dispatch(object request)
        {
            var row = System.Text.Json.JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions") queries++;
            return engine.Dispatch(request);
        }
        using var model = new CombatJobModelBridge(Dispatch, transport, id => new(id, 100, 1), results.Add,
            "isolated-catalog", "DRG", player!, preset!.Profile, preset.Action.Formula,
            sourceRevision: () => engine.SessionRevision("isolated-catalog"));
        var first = model.Actions().Single(a => a.Key == "TRUE_THRUST");
        Assert.That(first.Ready, Is.True);
        engine.Dispatch(new { op = "create", id = "other-party-actor", job = "WAR", level = 90 });
        engine.Dispatch(new { op = "press", id = "other-party-actor", action = "HEAVY_SWING", sequence = "other-1" });
        for (var i = 0; i < 8; i++)
        {
            engine.Dispatch(new { op = "advance", id = "other-party-actor", seconds = .1 });
            Assert.That(model.Actions().Single(a => a.Key == "TRUE_THRUST").Availability.GetRawText(), Is.EqualTo(first.Availability.GetRawText()));
        }
        Assert.That(queries, Is.EqualTo(1));
        Assert.That(engine.Dispatch(new { op = "press", id = "isolated-catalog", action = "TRUE_THRUST", sequence = "own-1" }).GetProperty("accepted").GetBoolean(), Is.True);
        Assert.That(model.Actions().Single(a => a.Key == "TRUE_THRUST").Ready, Is.False);
        Assert.That(queries, Is.EqualTo(2));
        engine.Dispatch(new { op = "advance", id = "isolated-catalog", seconds = 3 });
        Assert.That(model.Actions().Single(a => a.Key == "VORPAL_THRUST").ComboReady, Is.True);
        Assert.That(queries, Is.EqualTo(3));
    }
}
