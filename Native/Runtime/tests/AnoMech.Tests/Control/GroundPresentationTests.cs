using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class GroundPresentationTests
{
    [TestCase(90)]
    [TestCase(100)]
    public void StarReplacementUsesItsOwnCooldownAndQueuesOnce(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Press(7439, p.Player, .25, ground: true);
        var view = new FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarUIIntermediate
            { ActionId = 7439, CooldownSeconds = 60, CooldownMode = 1 };
        AnoMech.Core.Native.Implementations.PracticeActionHotbar.PaintStellar(ref view, p.Model.Snapshot, 123);
        Assert.That(view.ActionId, Is.EqualTo(8324));
        Assert.That(view.ActionAvailable1, Is.True);
        Assert.That(view.CooldownSeconds, Is.Zero);
        Assert.That(p.Model.DetonatePracticeStar(p.Game), Is.Null);
        Assert.That(p.Model.DetonatePracticeStar(p.Game), Is.Not.Null);
        p.Wait(2);
        Assert.That(p.Model.CanDetonateStar, Is.False, p.Model.Failure);
        Assert.That(p.Fake.BattleCharas.ActionEffects.Count(e => e.Effect.ActionId == 7440), Is.EqualTo(1));
        Assert.That(p.Model.SelectManualAction(7439), Is.Null);
    }

    [TestCase(90, 2, 7440u)]
    [TestCase(100, 2, 7440u)]
    [TestCase(90, 11, 7441u)]
    [TestCase(100, 11, 7441u)]
    public void LocalStarCommandConsumesOnlyItsPlacedField(int level, int delay, uint explosion)
    {
        using var p = new ManualJobPractice(level, 33);
        Assert.That(p.Model.DetonatePracticeStar(p.Game), Is.Not.Null);
        p.Player.ApplyDamage(50000, 7);
        p.Press(7439, p.Player, delay, ground: true);
        var issued = p.Issued.Count;
        Assert.That(p.Model.DetonatePracticeStar(p.Game), Is.Null);
        Assert.That(p.Model.DetonatePracticeStar(p.Game), Is.Not.Null);
        p.Wait(1.5);
        var emitter = p.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == GroundPresentation.Star.Base);
        Assert.That(p.Model.CanDetonateStar, Is.False);
        p.Wait(19.5);
        Assert.That(emitter.IsActive, Is.False);
        Assert.That(p.Issued.Count, Is.EqualTo(issued));
        Assert.That(p.Model.Faulted, Is.False, p.Model.Failure);
        Assert.That(p.Fake.BattleCharas.ActionEffects.Where(e => e.Source == p.Player.EntityId && e.Effect.ActionId == 8324)
            .Select(e => e.Effect.SourceSequence), Is.EqualTo(new ushort[] { 0 }));
        p.Status(1224, null);
        p.Status(1248, null);
        Assert.That(p.Model.CanDetonateStar, Is.False);
        Assert.That(p.Runtime.Results.Count(r => r.ActionId == 8324 && r.TargetEntityId == p.Player.EntityId && r.AppliedDelta > 0), Is.EqualTo(1));
        Assert.That(p.Fake.BattleCharas.ActionEffects.Where(e => e.Effect.ActionId is 7440 or 7441)
            .Select(e => e.Effect.ActionId), Is.EqualTo(new[] { explosion }));
    }

    [TestCase(90, 2, 7440u)]
    [TestCase(100, 11, 7441u)]
    public void LateStarPlaysOnlyMarkersOnTheSettledTargets(int level, int age, uint action)
    {
        using var p = new ManualJobPractice(level, 33);
        var actors = p.Fake.BattleCharas;
        p.Player.ApplyDamage(50000, 7);
        p.Press(7439, p.Player, age, ground: true);
        var star = p.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == GroundPresentation.Star.Base);
        var native = actors.Find(star.EntityId)!;
        native.IsModelReady = false;
        p.Press(8324, p.Player, .7);
        var before = p.Runtime.Results.Where(r => r.ActionId == 8324 && r.AppliedDelta > 0).ToArray();
        Assert.That(before.Select(r => r.TargetEntityId), Is.EquivalentTo(new[] { p.Player.EntityId, p.Dummy.EntityId }));
        var texts = actors.DirectDamageText.Where(t => t.Action == 8324).ToArray();
        Assert.That(texts, Is.Not.Empty);
        Assert.That(actors.ActionEffects.Any(e => e.Effect.ActionId is 7440 or 7441), Is.False);
        p.Player.SetPosition(p.Dummy.Position + new Vector3(30, 0, 0));
        native.IsModelReady = true;
        p.Wait(1);
        var burst = actors.ActionEffects.Single(e => e.Effect.ActionId is 7440 or 7441);
        Assert.That(burst.Source, Is.EqualTo(star.EntityId));
        Assert.That(burst.Effect.ActionId, Is.EqualTo(action));
        var targets = burst.Effect.Targets!;
        Assert.That(targets.Select(t => t.Id.Id), Is.EquivalentTo(new[] { p.Player.GameObjectId.Id, p.Dummy.GameObjectId.Id }));
        foreach (var target in targets)
            Assert.That(target.Effects, Is.EqualTo(new[] { ActionEffectEntry.ActionMarker(action) }));
        Assert.That(actors.DirectDamageText.Where(t => t.Action == 8324), Is.EqualTo(texts));
        Assert.That(p.Runtime.Results.Where(r => r.ActionId == 8324 && r.AppliedDelta > 0), Is.EqualTo(before));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LateStarSkipsAnAllyWhoseOriginalLifeEnded(bool revive)
    {
        using var p = new ManualJobPractice(100, 33, solo: false);
        foreach (var bot in p.Game.World.Party.AllMembers().OfType<SimPartyNpc>()) bot.AiEnabled = false;
        var ally = (SimPartyNpc)p.Game.World.Party.Get(PartyRole.MainTank)!;
        ally.SetPosition(p.Player.Position);
        ally.ApplyDamage(50000, 7);
        p.Press(7439, p.Player, 2, ground: true);
        var star = p.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == GroundPresentation.Star.Base);
        var native = p.Fake.BattleCharas.Find(star.EntityId)!;
        native.IsModelReady = false;
        p.Press(8324, p.Player, .7);
        Assert.That(p.Runtime.Results.Any(r => r.ActionId == 8324 && r.TargetEntityId == ally.EntityId && r.AppliedDelta > 0), Is.True);
        Assert.That(ally.Die(0, "Stellar retry"), Is.True);
        if (revive) ally.ReviveFromLimitBreak();
        native.IsModelReady = true;
        p.Wait(1);
        var targets = p.Fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 7440).Effect.Targets!;
        Assert.That(targets.Any(t => t.Id.Id == ally.GameObjectId.Id), Is.False);
        Assert.That(targets.Any(t => t.Id.Id == p.Dummy.GameObjectId.Id), Is.True);
    }

    [TestCase(90)]
    [TestCase(100)]
    public void RetiredStarCannotAuthorizeLocalDetonation(int level)
    {
        using var p = new ManualJobPractice(level, 33);
        p.Press(7439, p.Player, 2, ground: true);
        Assert.That(p.Player.Die(0, "Earthly Star local command lifetime"), Is.True);
        p.Wait(1);
        Assert.That(p.Model.DetonatePracticeStar(p.Game), Is.Not.Null);
        p.Wait(20);
        Assert.That(p.Fake.BattleCharas.ActionEffects.Any(e => e.Effect.ActionId is 8324 or 7440 or 7441), Is.False);
    }

    [TestCase("zero")]
    [TestCase("throw")]
    [TestCase("result")]
    public void StellarExplosionRetriesOnlyUntilActionReceipt(string failure)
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
        var point = game.World.Coordinates.ToGlobal(new Vector3(2, 0, 0));
        var errors = new List<string>();
        using var view = new GroundPresentation(game.World, actor, CombatGroundEffectRules.Star, point, errors.Add);
        view.Start(90);
        fake.Frame(.1f, game.World.Tick);
        var pawn = game.World.Children.OfType<SimEnemy>().Single(e => e.BNpcBaseId == GroundPresentation.Star.Base);
        int attempts = 0, results = 0;
        ((FakeBattleChara)pawn.Proxy!).ActionEffectReceiptOverride = effect =>
        {
            if (effect.ActionId != 7441) return null;
            ++attempts;
            if (attempts == 1 && failure == "zero") return 0u;
            if (attempts == 1 && failure == "throw") throw new InvalidOperationException("action");
            return null;
        };
        fake.BattleCharas.Find(pawn.EntityId)!.EffectResultReceipt = (_, _, _) =>
        {
            ++results;
            if (failure == "result") throw new InvalidOperationException("result");
        };
        var model = fake.BattleCharas.Find(pawn.EntityId)!;
        model.IsModelReady = false;
        Assert.That(view.Detonate(true).Sequence, Is.Zero);
        game.Events.TickPreparation(.6f);
        view.CheckModel();
        Assert.That(attempts, Is.Zero);
        Assert.That(view.PlayingDetonation, Is.True);
        model.IsModelReady = true;
        var first = view.Detonate(true);
        view.CheckModel();
        view.CheckModel();
        view.Detonate(false);
        Assert.That(first.Sequence != 0, Is.EqualTo(failure == "result"));
        Assert.That(attempts, Is.EqualTo(failure == "result" ? 1 : 2));
        Assert.That(results, Is.EqualTo(1));
        Assert.That(view.RoomView().Detonation, Is.EqualTo(7441));
        var frozen = game.Events.Elapsed;
        game.Events.TickPreparation(.1f);
        view.CheckModel();
        Assert.That(game.Events.Elapsed, Is.EqualTo(frozen));
        Assert.That(view.PlayingDetonation, Is.True);
        Assert.That(fake.Timeline.Rows.Count(r => r["actor"] == pawn.EntityId.ToString("X8") &&
            r["id"] == "0x197" && r["p"] == SimTimeline.Params(4573)), Is.EqualTo(1));
        game.Events.TickPreparation(3f);
        Assert.That(view.PlayingDetonation, Is.True);
        if (failure == "zero") game.Events.Tick(.5f);
        else game.Events.TickPreparation(.5f);
        Assert.That(view.PlayingDetonation, Is.False);
        Assert.That(errors, Has.Count.EqualTo(failure == "zero" ? 0 : 1));
    }

    [TestCase(3613u, 379u)]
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
