using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class GroundPresentationTests
{
    [TestCase(188u, 1770u)]
    [TestCase(3569u, 1771u)]
    [TestCase(3573u, 377u)]
    [TestCase(3639u, 380u)]
    [TestCase(2270u, 194u)]
    [TestCase(18880u, 194u)]
    [TestCase(25837u, 691u)]
    [TestCase(24401u, 1219u)]
    [TestCase(24402u, 1219u)]
    [TestCase(34675u, 1759u)]
    public void SustainedFieldUsesClientRow(uint action, uint expected) =>
        Assert.That(GroundPresentation.FieldRow(action), Is.EqualTo(expected));

    [Test]
    public void FieldVfxInvertsTheAuthoredRevisedScale()
    {
        Assert.That(global::AnoMech.Core.Native.Implementations.GroundVfx.FieldScale(GroundPresentation.FieldRow(25837)),
            Is.EqualTo(new Vector3(5)));
        Assert.That(global::AnoMech.Core.Native.Implementations.GroundVfx.FieldScale(GroundPresentation.FieldRow(3573)),
            Is.EqualTo(new Vector3(1f / .315f)));
        Assert.That(global::AnoMech.Core.Native.Implementations.GroundVfx.FieldScale(691), Is.EqualTo(new Vector3(5)));
        Assert.That(global::AnoMech.Core.Native.Implementations.GroundVfx.FieldScale(380), Is.EqualTo(Vector3.One));
        Assert.That(global::AnoMech.Core.Native.Implementations.GroundVfx.FieldScale(9999), Is.EqualTo(Vector3.One));
    }

    [Test]
    public void PlacementOwnsOneEffectInWorldSpaceAndRetiresOnce()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        var actor = (SimPartyNpc)game.World.Party.Get(0)!;
        var point = new Vector3(86, 2, 107);
        var errors = new List<string>();
        GroundPresentation Start(Vector3 position)
        {
            var view = new GroundPresentation(game.World, actor, CombatGroundEffectRules.Salt, position, errors.Add);
            view.Start(90);
            return view;
        }
        using var first = Start(point);
        first.CheckModel();
        first.CheckModel();
        var field = fake.GroundVfx.Instances.Single();
        Assert.That(field.Position, Is.EqualTo(point));
        Assert.That(field.Row, Is.EqualTo(380));
        first.Dispose();
        using var second = Start(point + Vector3.UnitX);
        first.Dispose();
        Assert.That(field.Releases, Is.EqualTo(1));
        Assert.That(fake.GroundVfx.Instances.Last().Releases, Is.Zero);
        Assert.That(errors, Is.Empty);
        fake.GroundVfx.Unavailable = true;
        using var missing = Start(point);
        Assert.That(errors.Single(), Does.Contain("VFX unavailable"));
        Assert.That(fake.GroundVfx.Instances, Has.Count.EqualTo(2));
        second.Dispose();
        Assert.That(fake.GroundVfx.Instances.Last().Releases, Is.EqualTo(1));
    }
}
