using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP6AbsorptionPresentationTests
{
    [Test]
    public void IndependentModelCarriersPreserveBothFlightsAndOutliveTheAbsorptionTimelines()
    {
        const float offset = 107f, firstAt = 201.40f - offset;
        SimEnemy[] carriers = [];
        uint[] originalActors = [], carrierIds = [];
        FFXIVClientStructs.FFXIV.Client.Game.Object.GameObjectId thordanTarget = default;
        var checks = 0;
        var run = ScenarioRun.Execute(typeof(DragonsongP6TouchdownScenario), 0, 2026, new()
        {
            StopAt = firstAt + 4.4f,
            Probe = p =>
            {
                if (p.Crossed(firstAt - .3f))
                {
                    carriers = p.World.Children.OfType<SimEnemy>()
                        .Where(e => e.IsActive && e.SpawnConfig.ModelCharaId == 3140).ToArray();
                    originalActors = p.World.Children.OfType<SimEnemy>()
                        .Where(e => e.IsActive && e.BNpcBaseId is BNpcBaseId.LeftEye or BNpcBaseId.RightEye
                            or BNpcBaseId.KingThordanP5 or BNpcBaseId.DragonKingThordan)
                        .Select(e => e.EntityId).ToArray();
                    carrierIds = carriers.Select(e => e.EntityId).ToArray();
                    thordanTarget = p.World.Children.OfType<SimEnemy>()
                        .Single(e => e.IsActive && e.BNpcBaseId == BNpcBaseId.KingThordanP5).GameObjectId;
                    Assert.That(carriers, Has.Length.EqualTo(2));
                    Assert.That(originalActors, Has.Length.EqualTo(4));
                    Assert.That(carriers.All(e => !e.Targetable && e.SpawnConfig.NameId == 0
                        && e.SpawnConfig.EnemyList == EnemyListMode.Never), Is.True);
                    checks++;
                }
                if (p.Crossed(firstAt + 3.35f))
                {
                    // 100 native timeline frames at 30 fps must finish before either source retires.
                    Assert.That(carriers.All(e => e.IsActive), Is.True);
                    checks++;
                }
                if (p.Crossed(firstAt + 4.3f))
                {
                    Assert.That(carriers.All(e => !e.IsActive), Is.True);
                    checks++;
                }
            }
        });
        Assert.That(run.Passed, Is.True, run.ToString);
        Assert.That(checks, Is.EqualTo(3));
        var effects = ((FakeBattleCharas)Natives.BattleCharas).ActionEffects;
        var absorbed = effects.Where(e => e.Effect.ActionId is 29365 or 25588).ToArray();
        var flights = effects.Where(e => e.Effect.ActionId == 25587).ToArray();
        Assert.That(absorbed, Has.Length.EqualTo(2));
        Assert.That(absorbed.Select(e => e.Source), Is.EquivalentTo(carrierIds));
        Assert.That(absorbed.All(e => !originalActors.Contains(e.Source)), Is.True);
        Assert.That(flights, Has.Length.EqualTo(2));
        Assert.That(flights.Select(e => e.Source).Distinct().Count(), Is.EqualTo(2));
        Assert.That(absorbed.Select(e => e.Effect.AnimationTarget), Is.All.EqualTo(thordanTarget));
        Assert.That(flights.Select(e => e.Effect.AnimationTarget), Is.All.EqualTo(thordanTarget));
    }
}
