using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

[TestFixture]
public sealed class CombatModelSetupTests
{
    [Test]
    public void OnlySelectedLevel90ActorsReceiveTheirOwnSupportContracts()
    {
        Assert.That(CombatJobCatalog.Jobs, Has.Count.EqualTo(21));
        foreach (var identity in CombatJobCatalog.Jobs)
        {
            var job = identity.Key;
            var expected = job switch
            {
                "PLD" => new Level90JobSupport(Tank: CombatDsrTankStatusRules.Profile90,
                    Healer: null, Dragoon: null, LeyLines: null, PetBarrier: null, Shake: null),
                "WAR" => new(CombatDsrTankStatusRules.Profile90, null, null, null, null, CombatShieldDefinitions.DsrShakeProfile),
                "WHM" => new(null, CombatDsrHealerSupportRules.Profile90, null, null, null, null),
                "DRG" => new(null, null, CombatDsrDragoonNativeRules.Profile90, null, null, null),
                "SCH" => new(null, null, null, null, CombatHealerBarrierRules.DsrPetStacking90, null),
                "BLM" => new(null, null, null, CombatDsrLeyLinesRules.Profile90, null, null),
                _ => default
            };
            Assert.That(Level90JobSupport.Select(job, 90, true), Is.EqualTo(expected), job);
            Assert.That(Level90JobSupport.Select(job, 90, false), Is.EqualTo(default(Level90JobSupport)), job);
            foreach (var level in new[] { 70, 80, 100 })
                Assert.That(Level90JobSupport.Select(job, level, true), Is.EqualTo(default(Level90JobSupport)), $"{job} at {level}");
        }
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    public void APlayerCannotBePreparedAsAnUnclaimedNpc(bool local, bool remote) =>
        Assert.Throws<InvalidOperationException>(() => CombatModelSource.ResolveBinding(local, remote, true));
}

public sealed partial class CombatJobModelBridgeTests
{
    private CombatModelSource PreparedWarrior()
    {
        var warrior = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(actor => actor.ClassJob == 21);
        Assert.That(transport.TryBind(warrior, out var token), Is.True);
        Assert.That(NpcCombatPresets.TryGet(21, out var preset), Is.True);
        return new("setup-warrior", "WAR", token!, preset!.Profile, preset.Action.Formula)
        {
            Binding = CombatSeatBinding.PreparedNpc
        };
    }

    [Test]
    public void PreparedActorUsesTheSameWireContractAndBindsOnlyOnce()
    {
        var requests = new List<JsonElement>();
        JsonElement Dispatch(object input)
        {
            var request = JsonSerializer.SerializeToElement(input);
            if (request.GetProperty("op").GetString() == "create") requests.Add(request);
            return engine.Dispatch(input);
        }
        var actor = PreparedWarrior();
        using (var legacy = new CombatJobModelBridge(Dispatch, transport, id => new(id, 100, 1), results.Add,
            actor.Id, actor.Job, actor.Actor, actor.Numeric, actor.Formula, prepareNpc: true))
            Assert.Throws<InvalidOperationException>(() => legacy.Actions());

        var host = new CombatModelHost(Dispatch, transport, id => new(id, 100, 1), results.Add);
        using var typed = new CombatJobModelBridge(host, actor, new());
        Assert.That(requests, Has.Count.EqualTo(2));
        Assert.That(JsonElement.DeepEquals(requests[0], requests[1]), Is.True);
        Assert.Throws<InvalidOperationException>(() => typed.Press("HEAVY_SWING", "idle", [target]));
        typed.BindPreparedNpc(0);
        Assert.Throws<InvalidOperationException>(() => typed.BindPreparedNpc(0));
        Assert.That(typed.Actions().Any(action => action.Key == "HEAVY_SWING" && action.Ready), Is.True);
    }

    [Test]
    public void ValidationRejectsUnownedOrMismatchedProfilesBeforeDispatch()
    {
        var actor = PreparedWarrior();
        var calls = 0;
        var host = new CombatModelHost(request => { calls++; return engine.Dispatch(request); },
            transport, id => new(id, 100, 1), results.Add);
        var unknown = actor with { Numeric = actor.Numeric with { GameVersion = "unknown" } };
        Assert.Throws<InvalidOperationException>(() => new CombatJobModelBridge(host, unknown, new()));
        Assert.Throws<InvalidOperationException>(() => new CombatJobModelBridge(host, actor,
            new() { AutoApplication = CombatJobModelBridge.AutoApplication90 }));
        Assert.Throws<InvalidOperationException>(() => new CombatJobModelBridge(host, actor,
            new() { TargetEffects = CombatEncounterTargetGrant.Profile90, WorldOrigin = 0 }));
        Assert.That(calls, Is.Zero);
    }
}
