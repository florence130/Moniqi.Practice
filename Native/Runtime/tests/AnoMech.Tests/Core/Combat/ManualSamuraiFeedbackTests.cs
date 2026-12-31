using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class ManualSamuraiFeedbackTests
{
    [TestCase(false)]
    [TestCase(true)]
    [TestCase(false, 100)]
    [TestCase(true, 100)]
    [TestCase(false, 90, true)]
    [TestCase(false, 100, true)]
    [TestCase(false, 90, false, true)]
    [TestCase(false, 100, false, true)]
    public void ConfirmedMidareGrantsKaeshiWhenBossLeavesBeforeDamage(bool dies, int level = 90, bool returnsEarly = false, bool changePhase = false)
    {
        using var practice = new ManualJobPractice(level, 34);
        var iai = level == 100 ? 36966u : 7487u;
        var ready = level == 100 ? (ushort)4218 : (ushort)4216;
        practice.Press(7499, practice.Player, 1);
        foreach (var action in new uint[] { 7481, 7482, 7480 })
            practice.Press(action, practice.Dummy, 2.6);
        var model = practice.Model;
        var cast = model.SelectManualAction(7867, allowQueue: false)!;
        Assert.That(cast.ActionId, Is.EqualTo(iai));
        Assert.That(cast.CastSeconds, Is.Positive);
        var health = practice.Dummy.Health;
        var native = practice.Fake.BattleCharas.Find(practice.Dummy.EntityId)!;
        if (!changePhase) practice.Game.Events.Add((float)cast.CastSeconds - .02f, () =>
        {
            if (dies) native.Health = 0;
            else practice.Dummy.SetTargetable(false);
        });
        practice.Press(7867, practice.Dummy, returnsEarly || changePhase ? .05 : .15, replacement: iai);
        if (dies) Assert.That(practice.Dummy.Health, Is.Zero);
        else Assert.That(practice.Dummy.Targetable, Is.EqualTo(changePhase));
        practice.Status(ready, 1);
        if (changePhase) practice.Game.World.SetDamageContext("next-phase");
        if (returnsEarly) practice.Dummy.SetTargetable(true);
        practice.Wait(1.5);
        Assert.That(practice.Dummy.Health, Is.EqualTo(dies ? 0u : health));
        Assert.That(model.Resource("TSUBAME_GAESHI_READY"), Is.EqualTo(1));
        practice.Status(ready, 1);
        if (dies) native.Health = health;
        else practice.Dummy.SetTargetable(true);
        practice.Wait(1);
        Assert.That(model.SelectManualAction(16483, allowQueue: false)?.Key, Is.EqualTo(level == 100 ? "TENDO_KAESHI_SETSUGEKKA" : "KAESHI_SETSUGEKKA"));
    }

    [TestCase(90)]
    [TestCase(100)]
    public void ManualFeintReplacesPriorHostileSource(int level)
    {
        using var practice = new ManualJobPractice(level, 34);
        practice.Dummy.AddStatus(1195, 4, sourceObject: practice.Dummy.GameObjectId);
        practice.Press(7549, practice.Dummy, 1);
        practice.Effect(1, 7549);
        var status = practice.Dummy.ActiveStatuses.Single(s => s.StatusId == 1195);
        Assert.That(status.SourceObject.Id, Is.EqualTo(practice.Player.GameObjectId.Id));
        Assert.That(status.RemainingTime, Is.GreaterThan(8));
    }

    [TestCase(.8, .5, true)]
    [TestCase(.8, -1, true)]
    [TestCase(5, 3, true)]
    [TestCase(5, -1, false)]
    [TestCase(5, 4.5, false)]
    public void TengentsuUsesEitherHitWindowOnlyOnce(double impact, double snapshot, bool expected)
    {
        using var practice = new ManualJobPractice(90, 34);
        var model = practice.Model;
        var enemy = practice.SyncedEnemy();
        var before = model.Resource("KENKI");
        practice.Press(36962, practice.Player, .2);
        Assert.That(model.Resource("TENGENTSU"), Is.EqualTo(1));
        practice.Wait(impact - .2);
        var now = model.Snapshot.GetProperty("time").GetDouble();
        var hit = new CombatConfirmedIncomingDamage(Guid.NewGuid(), Guid.NewGuid(), enemy, model.SourceActor,
            40001, 790, 0, 100000, 99000, 1000, 0, false, 20 + impact) { ResolvedAt = 20 + snapshot };
        Assert.That(model.ObserveIncomingDamage(hit, now), Is.EqualTo(expected), model.IncomingDamageFeedbackReason);
        Assert.That(model.ObserveIncomingDamage(hit, now), Is.False);
        var second = hit with { ReceiptId = Guid.NewGuid(), ExecutionId = Guid.NewGuid(), GlobalSequence = 791 };
        Assert.That(model.ObserveIncomingDamage(second, now), Is.False);
        practice.Wait(.1);
        Assert.That(model.Resource("KENKI"), Is.EqualTo(before + (expected ? 10 : 0)));
        Assert.That(model.Resource("TENGENTSUS_FORESIGHT"), Is.EqualTo(expected ? 1 : 0));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }
}
