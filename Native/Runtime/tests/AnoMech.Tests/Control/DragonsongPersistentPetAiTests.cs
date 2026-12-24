using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("SCH",17215u)][TestCase("SMN",25798u)]
    public void PersistentPetAiRetriesAfterMovementCancelsAnAppliedButUnreleasedSummon(string job,uint action)
    {
        Start(job);
        Plugin.Config.CasterAiMobileCast = false;
        resolver.SupportEnabled=true;
        Step(.05);
        Assert.That(resolver.SupportPlans.Single().Cast.ActionId,Is.EqualTo(action));
        // Deliver the model acknowledgement while the world cast is still cancellable.
        bridge.Advance(resolver.SupportPlans[0].Cast.CastSeconds+.02);
        var rule=bridge.PersistentSummonRules.Single(r=>r.Job==job);
        Assert.That(bridge.Resource(rule.Resource),Is.EqualTo(1));
        Assert.That(bridge.Summons,Is.Empty);
        source.SetPosition(source.Position+new System.Numerics.Vector3(1,0,0));
        combat.Update(game.World);
        Assert.That(bridge.Resource(rule.Resource),Is.Zero);
        Step(5);
        Assert.That(resolver.SupportPlans.Count(p=>p.Cast.ActionId==action),Is.EqualTo(2));
        Assert.That(bridge.Summons,Has.Count.EqualTo(1));
        Assert.That(bridge.Summons.Single().State,Is.EqualTo("ready"));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e=>e.Source==source.EntityId&&e.Effect.ActionId==action),Is.EqualTo(1));
    }

    [Test]
    public void MobileSummonerFinishesOneSummonWhileMoving()
    {
        Start("SMN");
        Plugin.Config.CasterAiMobileCast = true;
        Assert.That(source.AiEnabled, Is.True);
        resolver.SupportEnabled = true;
        Step(.05);
        var cast = resolver.SupportPlans.Single().Cast;
        Assert.That(cast.ActionId, Is.EqualTo(25798));
        bridge.Advance(cast.CastSeconds + .02);
        source.SetPosition(source.Position + System.Numerics.Vector3.UnitX);
        combat.Update(game.World);
        Step(5);
        Assert.That(resolver.SupportPlans.Count(p => p.Cast.ActionId == 25798), Is.EqualTo(1));
        Assert.That(bridge.Summons.Single().State, Is.EqualTo("ready"));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == 25798), Is.EqualTo(1));
    }

    [TestCase("SCH", 17215u, 6u)] [TestCase("SMN", 25798u, 23u)]
    public void SelectedNpcSupportSummonsItsOriginalPersistentPetOnce(string job, uint action, uint petRow)
    {
        Start(job);
        resolver.SupportEnabled = true;
        boss.SetTargetable(false);
        fake.BattleCharas.PacketSpawnFrames = (4, 4);
        Step(4);
        Assert.That(bridge.Summons, Has.Count.EqualTo(1));
        var pet = bridge.Summons.Single();
        Assert.That(pet.PetRow, Is.EqualTo(petRow));
        Assert.That(pet.State, Is.EqualTo("ready"));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == action), Is.EqualTo(1));
        Step(7);
        Assert.That(bridge.Summons.Single().Pawn, Is.EqualTo(pet.Pawn));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == action), Is.EqualTo(1));
    }

    [TestCase("P3")]
    [TestCase("P7")]
    public void CheckpointPlayerSelectsCarbuncleBeforeThereIsAnEnemyTarget(string phase)
    {
        StartLaterPhaseSource("SMN", phase, PartyRole.CasterDps, numerical: true);
        boss.SetTargetable(false);
        Assert.That(AnoMech.Control.ClientCombatRuntime.CheckpointCarbuncle(P6Fight, 27, bridge)?.ActionId, Is.EqualTo(25798u));
        P6Fight.SourceOwnsActions = false;
        Assert.That(AnoMech.Control.ClientCombatRuntime.CheckpointCarbuncle(P6Fight, 27, bridge), Is.Null);
    }

    [Test]
    public void SummonerNpcStartsBahamutOnlyAfterItsCarbuncleIsReady()
    {
        Start("SMN");
        resolver.SupportEnabled = true;
        resolver.OffenseEnabled = true;
        fake.BattleCharas.PacketSpawnFrames = (4, 4);
        var readyRows = new List<uint>();
        for (var tick = 0; tick < 160; tick++)
        {
            Step(.05);
            if (bridge.Summons.SingleOrDefault() is { State: "ready" } pet && readyRows.LastOrDefault() != pet.PetRow)
                readyRows.Add(pet.PetRow);
        }
        Assert.That(readyRows, Is.EqualTo(new uint[] { 23, 10 }));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == 25798), Is.EqualTo(1));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
    }

    [Test]
    public void SelectedNumericalP3SummonerAlternatesDemisAndDamagesTheSameTarget()
    {
        StartLaterPhaseSource("SMN", "P3", PartyRole.CasterDps, numerical: true);
        resolver.SupportEnabled = resolver.OffenseEnabled = true;
        var enemy = fake.BattleCharas.ActorAt(boss.Proxy!.Slot)!;
        enemy.Health = enemy.MaxHealth = 6_449_440;
        ushort[] favorIds = [2724, 4403, 2853, 2725];
        var seenFavors = new HashSet<ushort>();
        var consumedFavors = new HashSet<ushort>();
        var petEmitters = new Dictionary<uint, HashSet<uint>>();
        var results = (Queue<CombatResolutionResult>)typeof(AnoMech.Control.ClientCombatRuntime)
            .GetField("results", Private)!.GetValue(runtime)!;
        var receipts = new Dictionary<Guid, CombatResolutionResult>();
        for (var sample = 0; sample < 170; sample++)
        {
            Step(.5);
            foreach (var id in favorIds)
            {
                if (source.FindStatus(id, source.GameObjectId) != null) seenFavors.Add(id);
                else if (seenFavors.Contains(id)) consumedFavors.Add(id);
            }
            if (bridge.Summons.SingleOrDefault() is { State: "ready", Pawn: { } pawn } pet)
            {
                if (!petEmitters.TryGetValue(pet.PetRow, out var emitters)) petEmitters[pet.PetRow] = emitters = [];
                emitters.Add(pawn.EntityId);
            }
            foreach (var hit in results.Where(hit => hit.FormulaRevision == CombatSmnPetSettlement.Revision))
                receipts.TryAdd(hit.ExecutionId, hit);
        }
        Assert.That(consumedFavors, Is.EquivalentTo(favorIds), "Each favor must appear on the summoner and be consumed");
        var effects = fake.BattleCharas.ActionEffects;
        var ownerActions = effects.Where(e => e.Source == source.EntityId).Select(e => e.Effect.ActionId).ToList();
        int wind = ownerActions.IndexOf(25840);
        int swift = ownerActions.IndexOf(7561);
        int slipstream = ownerActions.IndexOf(25837);
        Assert.That(wind >= 0 && swift > wind && slipstream > swift, Is.True,
            $"First Garuda should weave Swiftcast before Slipstream: {string.Join(',', ownerActions)}");
        foreach (uint spell in new uint[] { 25820, 16514 })
            Assert.That(effects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == spell &&
                e.Effect.Targets?.Any(t => t.Id == boss.GameObjectId) == true), Is.GreaterThanOrEqualTo(4), $"Demi GCD {spell}");
        var sequence = string.Join(",", effects.Select(e => e.Effect.ActionId).Distinct());
        foreach (var (petRow, helper) in new[] { (10u, 7428u), (10u, 7449u), (14u, 16519u), (14u, 16518u) })
        {
            Assert.That(petEmitters.ContainsKey(petRow), Is.True, $"Pet {petRow}, actions {sequence}");
            Assert.That(effects.Any(e => petEmitters[petRow].Contains(e.Source) && e.Effect.ActionId == helper &&
                e.Effect.Targets?.Any(t => t.Id == boss.GameObjectId) == true), Is.True, $"Helper {helper}, actions {sequence}");
            var settled = receipts.Values.Where(hit => hit.ActionId == helper && hit.SourceEntityId == source.EntityId &&
                hit.TargetEntityId == boss.EntityId && petEmitters[petRow].Contains(hit.NativeEmitterEntityId)).ToArray();
            Assert.That(settled, Is.Not.Empty, $"Missing numerical receipt for helper {helper}");
            Assert.That(settled.All(hit => hit.State == "applied" && hit.HealthBefore > hit.HealthAfter &&
                hit.HealthBefore - hit.HealthAfter == hit.AppliedDelta), Is.True);
            TestContext.Out.WriteLine($"Helper {helper}: {settled.Length} hits, {settled.Sum(hit => (long)hit.AppliedDelta)} HP");
        }
        // In a full first cycle each primal must reach this boss before Phoenix replaces Bahamut.
        var beforePhoenix = effects.TakeWhile(effect => effect.Source != source.EntityId || effect.Effect.ActionId != 25831).ToArray();
        Assert.That(effects.Any(effect => effect.Source == source.EntityId && effect.Effect.ActionId == 25831), Is.True);
        var firstCycle = beforePhoenix.Where(effect => effect.Source == source.EntityId)
            .Select(effect => effect.Effect.ActionId).ToArray();
        TestContext.Out.WriteLine($"First cycle: {string.Join(",", firstCycle)}");
        foreach (uint favor in new uint[] { 25835, 25885, 25836, 25837 })
            Assert.That(firstCycle, Does.Contain(favor), $"Missing elemental follow-up {favor}");
        foreach (var (row, primal) in new[] { (30u, 25852u), (31u, 25853u), (32u, 25854u) })
        {
            Assert.That(petEmitters.ContainsKey(row), Is.True, $"Missing primal pawn {row}");
            Assert.That(beforePhoenix.Any(effect => petEmitters[row].Contains(effect.Source) && effect.Effect.SourceSequence == 0 && effect.Effect.ActionId == primal &&
                effect.Effect.Targets?.Any(target => target.Id == boss.GameObjectId) == true), Is.True,
                $"Missing primal {primal} before Phoenix. Actions: {sequence}");
            Assert.That(receipts.Values.Any(hit => hit.SourceEntityId == source.EntityId && hit.TargetEntityId == boss.EntityId &&
                petEmitters[row].Contains(hit.NativeEmitterEntityId) && hit.ActionId == primal && hit.State == "applied" && hit.AppliedDelta > 0 && hit.HealthBefore - hit.HealthAfter == hit.AppliedDelta), Is.True,
                $"Missing boss HP loss for primal {primal}");
        }
        Assert.That(bridge.SettledPetHits, Is.GreaterThanOrEqualTo(4));
        Assert.That(enemy.Health, Is.LessThan(enemy.MaxHealth));
    }

    [Test]
    public void AutomaticEosAllowsTheActualFairyCommandAndPartyHealing()
    {
        Start("SCH");
        var dawn = bridge.Actions(16537).Single(action => action.ActionId == 16537);
        Assert.That(bridge.HasReadyCommandPet(dawn), Is.False);
        Assert.That(runtime.BuildModelPlan(source, source, bridge, dawn, true, out _), Is.False,
            "A missing fairy must not consume the support decision.");
        resolver.SupportEnabled = true;
        Step(4);
        Assert.That(bridge.Summons.Single().State, Is.EqualTo("ready"));
        Assert.That(bridge.HasReadyCommandPet(dawn), Is.True);
        foreach(var member in game.World.Party.AllMembers())
        {
            var native = fake.BattleCharas.ActorAt(member.Proxy!.Slot)!;
            native.Health = native.MaxHealth / 2;
        }
        Step(9);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == source.EntityId && e.Effect.ActionId == 16537), Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == bridge.Summons.Single().Pawn!.EntityId && e.Effect.ActionId == 803), Is.True);
        Assert.That(game.World.Party.AllMembers().Any(member => member.Health > member.MaxHealth / 2), Is.True);
    }

    [Test]
    public void PersistentPetAiDoesNotReplaceAnActiveSeraphOrRepeatTheReturnSummon()
    {
        Start("SCH");
        resolver.SupportEnabled = true;
        Step(4);
        Assert.That(bridge.Press("SUMMON_SERAPH", "temporary", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("temporary"), Is.True);
        Step(2);
        Assert.That(bridge.Summons.Single().PetRow, Is.EqualTo(15));
        Step(23);
        Assert.That(bridge.Summons.Single().PetRow, Is.EqualTo(6));
        Assert.That(fake.BattleCharas.ActionEffects.Count(e => e.Source == source.EntityId && e.Effect.ActionId == 17215), Is.EqualTo(1));
    }

    [Test]
    public void SelectedNpcSupportDoesNotQueryActionsDuringItsSourceLock()
    {
        Start("SCH");
        // Match EnsureOwner when installing a bridge by hand. The fixture frames
        // before this input must not count toward recovery of its animation lock.
        typeof(AnoMech.Control.ClientCombatRuntime).GetField("previousModelTime", Private)!
            .SetValue(runtime, (double)game.World.Events.Elapsed);
        Assert.That(bridge.Press("LUCID_DREAMING", "lock", [actor], true, true), Is.True);
        Assert.That(bridge.CompleteInput("lock"), Is.True);
        Assert.That(bridge.SourceCanAct, Is.False);
        var revision = engine.DispatchRevision;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        resolver.SupportEnabled = true;
        for (var i = 0; i < 30; i++)
            Assert.That(resolver.TryPrepareSupport(game.World, source, preset!, out _), Is.False);
        Assert.That(engine.DispatchRevision, Is.EqualTo(revision));
        Step(3);
        Assert.That(bridge.Summons, Has.Count.EqualTo(1));
    }

    [Test]
    public void CriticalPartyMemberTakesPriorityOverSummoning()
    {
        Start("SCH");
        fake.BattleCharas.ActorAt(recipient.Proxy!.Slot)!.Health = recipient.MaxHealth / 4;
        resolver.SupportEnabled = true;
        Step(.1);
        Assert.That(resolver.SupportPlans, Is.Not.Empty);
        Assert.That(resolver.SupportPlans[0].Cast.ActionId, Is.Not.EqualTo(17215));
        Assert.That(bridge.Summons, Is.Empty);
    }
}
