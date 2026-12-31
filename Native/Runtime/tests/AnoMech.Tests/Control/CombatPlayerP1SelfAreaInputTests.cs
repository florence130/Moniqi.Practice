using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    private CombatJobModelBridge PrepareP1AreaPlayer(string job, int level = 90, bool selectedDsr90 = false,
        Action<CombatResolutionResult>? synced90Settlement = null)
    {
        StartP1Source(job);
        var player = game.Player!;
        var id = CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        fake.BattleCharas.Player.ClassJob = (byte)id;
        fake.BattleCharas.Player.Level = (byte)level;
        player.SetPosition(Vector3.Zero);
        Assert.That(owned.TryBind(player, out var token), Is.True);
        Assert.That(NpcCombatPresets.TryGet(id, out var preset), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        var metadata = typeof(ClientCombatRuntime).GetMethod("ModelActionMetadata", Private)!;
        var synced = level switch
        {
            80 => CombatSyncedJob.Preset80(CombatJobCatalog.Find(id)!, [id], player: true),
            100 => CombatSyncedJob.Preset100(CombatJobCatalog.Find(id)!, player: true),
            _ => null
        };
        var numeric = synced?.Numeric ?? preset!.Profile with { Level = level };
        var attributes = synced?.Attributes ?? new CombatHitAttributes(preset!.CriticalHit, preset.DirectHit, numeric.Determination, preset.SkillSpeed, preset.SpellSpeed);
        var hits = selectedDsr90 ? new CombatHitSettlementContext(CombatHitSettlement.Level90, attributes, () => new(.999m, .999m, 1)) : null;
        var model = synced90Settlement != null
            ? CombatSyncedJob.Preset90(preset!, [id], player: true).Create(engine.Dispatch, owned,
                action => (CombatJobActionMetadata?)metadata.Invoke(runtime, [action]), synced90Settlement,
                "p1-local-self-area", token!, data, true, new AnoMech.Scenarios.Rng(1079).Fork,
                () => engine.SessionRevision("p1-local-self-area"))
            : new CombatJobModelBridge(engine.Dispatch, owned,
            action => (CombatJobActionMetadata?)metadata.Invoke(runtime, [action]), _ => { },
            "p1-local-self-area", job, token!, numeric, preset!.Action.Formula,
            new { procMode = "Never", skillSpeed = attributes.SkillSpeed, spellSpeed = attributes.SpellSpeed,
                determination = numeric.Determination, criticalHit = attributes.CriticalHit, directHit = attributes.DirectHit },
            data, localPlayer: true, selectedDsrCaster: selectedDsr90, hitSettlement: hits);
        model.SetFriendlyParty(game.World.Party.AllMembers().Select(member => { owned.TryBind(member, out var bound); return bound!; }).ToArray());
        typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
        typeof(ClientCombatRuntime).GetField("playerModel", Private)!.SetValue(runtime, model);
        typeof(ClientCombatRuntime).GetField("playerModelActor", Private)!.SetValue(runtime, player);
        typeof(ClientCombatRuntime).GetField("playerModelJob", Private)!.SetValue(runtime, id);
        typeof(ClientCombatRuntime).GetField("previousModelTime", Private)!.SetValue(runtime, (double)game.World.Events.Elapsed);
        runtime.RegisterPlayerActions(model.Actions(), selectedDsr90);
        Assert.That(runtime.OwnsJobState, Is.True);
        return model;
    }

    [Test]
    public void NinjaMudraAdjustedRequestsPreserveTheAcceptedIdAndReachSuiton()
    {
        var model = PrepareP1AreaPlayer("NIN", selectedDsr90: true);
        try
        {
            var player = game.Player!;
            ushort sequence = 100;
            foreach (var (actionId, target) in new[] { (2259u, player.GameObjectId.Id), (18806u, player.GameObjectId.Id),
                         (18807u, player.GameObjectId.Id), (2271u, boss.GameObjectId.Id) })
            {
                var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, target, SourceSequence: ++sequence);
                Assert.That(runtime.BeginPlayerModelInput(input, true, () => { }), Is.True, $"ownership {actionId}");
                Assert.That(typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime), Is.Null);
                var retained = P1AreaPlayerInputs()[sequence];
                Assert.That(retained.Action, Is.EqualTo(actionId));
                Assert.That(model.CompleteInput(retained.Sequence), Is.True);
                if (actionId is 18806 or 18807)
                {
                    Assert.That(retained.ResolvedAction, Is.EqualTo(actionId), "Seat release must preserve the adjusted sign.");
                    Assert.That(fake.BattleCharas.ActionEffects.Any(hit => hit.Effect.ActionId == actionId &&
                        hit.Effect.SourceSequence == sequence), Is.True, $"confirmation {actionId}");
                }
                model.Advance(.75);
                Assert.That(model.Faulted, Is.False, model.Failure);
            }
            Assert.That(model.Resource("MUDRA_TRACKER"), Is.Zero);
        }
        finally { DisposeP1AreaPlayer(model); }
    }

    [Test]
    public void DragoonConfirmsComboOnceBeforeTheActualHit()
    {
        var model = PrepareP1AreaPlayer("DRG", selectedDsr90: true);
        try
        {
            model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P1"));
            boss.SetPosition(new Vector3(1, 0, 0));
            var action = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, 75, boss.GameObjectId.Id, SourceSequence: 411);
            var hp = boss.Health;
            Assert.That(runtime.BeginPlayerModelInput(action, true, () => { }), Is.True);
            Assert.That(runtime.CompletePlayerModelInput(action, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Owned),
                typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime)?.ToString());
            var packets = fake.BattleCharas.ActionEffects;
            Assert.That(packets.Count(e => e.Effect.SourceSequence == 411), Is.EqualTo(1));
            Assert.That(boss.Health, Is.EqualTo(hp));
            model.Advance(1, false);
            Assert.That(boss.Health, Is.LessThan(hp));
            Assert.That(packets.Count(e => e.Effect.SourceSequence == 411), Is.EqualTo(1));
            Assert.That(packets.Where(e => e.Effect.ActionId == 75).SelectMany(e => e.Effect.Targets ?? [])
                .SelectMany(t => t.Effects ?? []).Count(e => e.Type == ActionEffectEntry.ActionMarkerType), Is.EqualTo(1));
            model.Advance(1.55, false);
            var second = action with { ActionId = 87, SourceSequence = 412 };
            Assert.That(runtime.BeginPlayerModelInput(second, true, () => { }), Is.True);
            Assert.That(runtime.CompletePlayerModelInput(second, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            var marker = packets.Single(e => e.Effect.SourceSequence == 412).Effect.Targets!.SelectMany(t => t.Effects ?? [])
                .Single(e => e.Type == ActionEffectEntry.ActionMarkerType);
            Assert.That(marker.Param0, Is.EqualTo(1));
            model.Advance(1, false);
            Assert.That(packets.Count(e => e.Effect.SourceSequence == 412), Is.EqualTo(1));
        }
        finally { DisposeP1AreaPlayer(model); }
    }

    [Test]
    public void CommittedPlayerArrowAcceptsAWeaveBeforeImpactOnlyForTheMatchingRequest()
    {
        var model = PrepareP1AreaPlayer("BRD", selectedDsr90: true);
        try
        {
            boss.SetPosition(new Vector3(8, 0, 0));
            var target = boss.GameObjectId.Id;
            const uint arrow = 25783; // Ladonsbite has a sheet-defined range available to the headless client.
            const ushort sequence = 400;
            var request = typeof(ClientCombatRuntime).GetField("lastPlayerAiRequest", Private)!;
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, arrow, target, SourceSequence: sequence);
            request.SetValue(runtime, (arrow, target, sequence));
            Assert.That(runtime.BeginPlayerModelInput(input, true, () => { }), Is.True);
            var failure = typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!;
            var context = typeof(ClientCombatRuntime).GetField("playerInputFailureContext", Private)!;
            Assert.That(failure.GetValue(runtime), Is.Null, $"{context.GetValue(runtime)} {model.Failure}");
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(runtime.PendingPlayerBattleInput(false, false, 0, false, false, sequence, 399), Is.Not.Null);
            var before = boss.Health;
            Assert.That(runtime.CompletePlayerModelInput(input, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            Assert.That(boss.Health, Is.EqualTo(before));
            Assert.That(runtime.PendingPlayerBattleInput(false, false, 0, false, false, sequence, 399), Is.Null);
            Assert.That(runtime.PendingPlayerBattleInput(true, false, 0, false, false, sequence, 399), Is.Not.Null);
            Assert.That(runtime.PendingPlayerBattleInput(false, true, 0, false, false, sequence, 399), Is.Not.Null);
            Assert.That(runtime.PendingPlayerBattleInput(false, false, .4f, false, false, sequence, 399), Is.Not.Null);
            Assert.That(runtime.PendingPlayerBattleInput(false, false, 0, true, false, sequence, 399), Is.Not.Null);
            Assert.That(runtime.PendingPlayerBattleInput(false, false, 0, false, true, sequence, 399), Is.Not.Null);
            Assert.That(runtime.IsCommittedPlayerRequest(401), Is.False);
            request.SetValue(runtime, (arrow, game.Player!.GameObjectId.Id, sequence));
            Assert.That(runtime.IsCommittedPlayerRequest(sequence), Is.False);
            request.SetValue(runtime, (110u, target, sequence));
            Assert.That(runtime.IsCommittedPlayerRequest(sequence), Is.False);
            request.SetValue(runtime, (arrow, target, sequence));
            model.Advance(2, false);
            Assert.That(boss.Health, Is.LessThan(before));
            P6Fight.EnterPhase("P2", [], []);
            Assert.That(runtime.IsCommittedPlayerRequest(sequence), Is.False);
        }
        finally { DisposeP1AreaPlayer(model); }
    }

    [Test]
    public void P1PictomancerCanRetryADeclinedHostileRequestOnAFreshSequence()
    {
        var model = PrepareP1AreaPlayer("PCT", selectedDsr90: true);
        try
        {
            model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P1"));
            boss.SetPosition(new Vector3(50, 0, 0));
            var input = new PlayerAction(PlayerActionStep.CastStarted, ActionType.Action, 34650, boss.GameObjectId.Id, 1.5f, SourceSequence: 400);
            var health = boss.Health;
            Assert.That(runtime.BeginPlayerModelInput(input, true, () => { }), Is.True);
            Assert.That(runtime.CompletePlayerModelInput(input with { Step = PlayerActionStep.Resolved }, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
            boss.SetPosition(Vector3.Zero);
            Assert.That(runtime.BeginPlayerModelInput(input, true, () => { }), Is.True);
            Assert.That(P1AreaPlayerInputs(), Is.Empty);
            Assert.That(boss.Health, Is.EqualTo(health));
            var retry = input with { SourceSequence = 401 };
            Assert.That(runtime.BeginPlayerModelInput(retry, true, () => { }), Is.True);
            Assert.That(P1AreaPlayerInputs().ContainsKey(401), Is.True);
            model.Advance(2);
            Assert.That(runtime.CompletePlayerModelInput(retry with { Step = PlayerActionStep.Resolved }, () => { }), Is.EqualTo(PlayerActionResponseDisposition.Owned));
            model.Advance(2);
            Assert.That(boss.Health, Is.LessThan(health));
            Assert.That(model.Faulted, Is.False, model.Failure);
        }
        finally { DisposeP1AreaPlayer(model); }
    }

    [Test]
    public void ManualAreaP1UsesLiveCoordinatesAndKeepsTheSelectedKnightFirst()
    {
        var model = PrepareP1AreaPlayer("BRD", selectedDsr90: true);
        try
        {
            var other = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
            fake.Frame(.01f, game.Tick);
            game.Player!.SetPosition(Vector3.Zero);
            boss.SetPosition(new Vector3(0, 0, 4));
            other.SetPosition(new Vector3(18, 0, -4));
            var actor = fake.BattleCharas.Find(other.EntityId)!;
            var row = CombatJobNativeData.LoadEmbedded().Action(25783)!;
            uint[] Hits() => ClientCombatRuntime.ManualAreaTokens(game.World, owned, model, game.Player!, boss, row,
                AnoMech.Core.Combat.Player.PlayerTargeting.EffectArea(row)).Select(t => t.EntityId).ToArray();
            actor.Position = boss.Proxy!.Position + Vector3.UnitZ;
            Assert.That(Hits(), Is.EqualTo(new[] { boss.EntityId, other.EntityId }));
            actor.Position = boss.Proxy.Position + Vector3.UnitX * 20;
            Assert.That(Hits(), Is.EqualTo(new[] { boss.EntityId }));
            boss.SetTargetable(false);
            Assert.That(Hits(), Is.Empty);
        }
        finally { DisposeP1AreaPlayer(model); }
    }

    [Test]
    public void P1CometSplashFollowsTheMovingKnightsClientPosition()
    {
        StartP1Source("PCT");
        var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
        fake.Frame(.01f, game.Tick);
        boss.SetPosition(new Vector3(2, 0, 0));
        second.SetPosition(boss.Position);
        var comet = CombatJobNativeData.LoadEmbedded().Action(34663)!;
        var actor = fake.BattleCharas.Find(second.EntityId)!;
        actor.Position = boss.Proxy!.Position + new Vector3(comet.EffectRange + second.HitboxRadius + .1f, 0, 0);
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, comet, 0, liveHostileCircle: true), Is.EqualTo(new[] { boss }));
        actor.Position = boss.Proxy.Position;
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, comet, 0, liveHostileCircle: true), Is.EqualTo(new[] { boss, second }));
        boss.SetTargetable(false);
        Assert.That(ClientCombatRuntime.SelectEncounterAreaTargets(game.World, source, boss, comet, 0, liveHostileCircle: true), Is.Empty);
    }

    private void DisposeP1AreaPlayer(CombatJobModelBridge model)
    {
        typeof(ClientCombatRuntime).GetField("playerModel", Private)!.SetValue(runtime, null);
        model.Dispose();
    }

    private IReadOnlyDictionary<ushort, ClientCombatRuntime.PlayerSourceRequest> P1AreaPlayerInputs()
        => runtime.PlayerSourceInputs;

    [TestCase("PLD", 23u, false)] [TestCase("PLD", 23u, true)]
    [TestCase("WHM", 3571u, false)] [TestCase("WHM", 3571u, true)]
    public void P1AcceptedNativeSelfAreaInputKeepsSelfIdentityAndDamagesOnlyActualEnemyMembers(string job, uint actionId, bool outside)
    {
        var model = PrepareP1AreaPlayer(job);
        try
        {
            var player = game.Player!;
            boss.SetPosition(new Vector3(2, 0, 0));
            var second = game.World.SpawnEnemy(new EnemySpawnConfig(DragonsongConstants.BNpcBaseId.SerGrinnaux, Level: 90, Targetable: true))!;
            fake.Frame(.01f, game.Tick);
            second.SetPosition(new Vector3(outside ? 50 : -2, 0, 0));
            var before = new[] { boss.Health, second.Health };
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, player.GameObjectId.Id, SourceSequence: 400);
            var synced = 0;
            Assert.That(runtime.OwnsAction(input), Is.True);
            Assert.That(runtime.BeginPlayerModelInput(input, true, () => synced++), Is.True);
            Assert.That(typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime), Is.Null);
            Assert.That(synced, Is.EqualTo(1));
            var retained = P1AreaPlayerInputs().Single();
            Assert.That(retained.Key, Is.EqualTo(400));
            Assert.That(retained.Value.Target, Is.EqualTo(player.GameObjectId.Id));
            Assert.That(retained.Value.Recipient, Is.SameAs(player));
            Assert.That(retained.Value.Action, Is.EqualTo(actionId));
            Assert.That(model.Actions(actionId).Single(a => a.ActionId == actionId).Ready, Is.False, "The original ability cooldown was spent.");
            Assert.That(new[] { boss.Health, second.Health }, Is.EqualTo(before), "Accepted source input is not native effect confirmation.");
            Assert.That(model.CompleteInput(retained.Value.Sequence), Is.True);
            model.Advance(2, false);
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(boss.Health, Is.LessThan(before[0]));
            Assert.That(second.Health, outside ? Is.EqualTo(before[1]) : Is.LessThan(before[1]));
            var enemyIds = fake.BattleCharas.ActionEffects
                .Where(effect => effect.Source == player.EntityId && effect.Effect.ActionId == actionId && effect.Effect.SourceSequence == 400)
                .SelectMany(effect => effect.Effect.Targets ?? [])
                .Where(target => target.Id == boss.GameObjectId || target.Id == second.GameObjectId).Select(target => target.Id).Distinct().ToArray();
            Assert.That(enemyIds, Is.EquivalentTo(outside ? new[] { boss.GameObjectId } : new[] { boss.GameObjectId, second.GameObjectId }));
            var after = new[] { boss.Health, second.Health };
            Assert.That(runtime.BeginPlayerModelInput(input, true, () => synced++), Is.True);
            Assert.That(synced, Is.EqualTo(1), "Duplicate original request cannot replay input or synchronisation.");
            Assert.That(P1AreaPlayerInputs(), Has.Count.EqualTo(1));
            Assert.That(new[] { boss.Health, second.Health }, Is.EqualTo(after));
            TestContext.Out.WriteLine($"{job} native-self request {input.SourceSequence}, input target {input.TargetId}, enemy effect members {string.Join(',', enemyIds)}. Final unsafe gauge/recast projection replaced by one callback; no UI input was executed.");
        }
        finally { DisposeP1AreaPlayer(model); }
    }

    [TestCase("PLD", 23u, "unselected")] [TestCase("WHM", 3571u, "unselected")]
    [TestCase("PLD", 23u, "other-phase")] [TestCase("WHM", 3571u, "other-phase")]
    [TestCase("PLD", 23u, "unowned")] [TestCase("WHM", 3571u, "unowned")]
    [TestCase("PLD", 23u, "wrong-self")] [TestCase("WHM", 3571u, "wrong-self")]
    [TestCase("PLD", 23u, "level70")] [TestCase("WHM", 3571u, "level70")]
    [TestCase("PLD", 23u, "level80")] [TestCase("WHM", 3571u, "level80")]
    [TestCase("PLD", 23u, "level100")] [TestCase("WHM", 3571u, "level100")]
    [TestCase("PLD", 23u, "selected")] [TestCase("WHM", 3571u, "selected")]
    public void P1NativeSelfAreaCannotReachEnemiesNearAnotherRecipientOrFaultThePlayer(string job, uint actionId, string reason)
    {
        var level = reason.StartsWith("level", StringComparison.Ordinal) ? int.Parse(reason[5..]) : 90;
        var model = PrepareP1AreaPlayer(job, level, selectedDsr90: reason == "selected");
        try
        {
            if (reason == "other-phase") P6Fight.EnterPhase("P2", [], []);
            if (reason == "unowned") P6Fight.SourceOwnsActions = false;
            // The shared manual seat always centres this action on the caster.
            // A selected ally near a distant knight cannot move the damage circle there.
            boss.SetPosition(new Vector3(50, 0, 0));
            recipient.SetPosition(boss.Position);
            fake.BattleCharas.Player.Health = game.Player!.MaxHealth / 2;
            var playerHp = game.Player.Health;
            var target = reason == "wrong-self" ? recipient : game.Player!;
            var input = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, actionId, target.GameObjectId.Id, SourceSequence: 401);
            var before = model.Snapshot.GetRawText();
            var enemyHp = boss.Health;
            var syncs = 0;
            Assert.That(runtime.BeginPlayerModelInput(input, reason != "unselected", () => syncs++), Is.True, "Owned request remains owned even when its settlement is rejected.");
            Assert.That(typeof(ClientCombatRuntime).GetField("playerModelFailure", Private)!.GetValue(runtime), Is.Null);
            if (level != 70)
            {
                // Shared seats spend the original cooldown even on an empty circle. Assize also heals.
                var retained = P1AreaPlayerInputs().Single();
                Assert.That(retained.Key, Is.EqualTo(input.SourceSequence));
                Assert.That(retained.Value.Recipient, Is.SameAs(game.Player));
                Assert.That(retained.Value.Target, Is.EqualTo(input.TargetId));
                Assert.That(syncs, Is.EqualTo(1));
                Assert.That(runtime.CompletePlayerModelInput(input, () => syncs++), Is.EqualTo(PlayerActionResponseDisposition.Owned));
                model.Advance(2, false);
                Assert.That(boss.Health, Is.EqualTo(enemyHp));
                Assert.That(model.Faulted, Is.False, model.Failure);
                Assert.That(model.Actions(actionId).Single(a => a.ActionId == actionId).Ready, Is.False);
                Assert.That(game.Player.Health, job == "WHM" ? Is.GreaterThan(playerHp) : Is.EqualTo(playerHp));
                var settled = (Health: game.Player.Health, Effects: fake.BattleCharas.ActionEffects.Count, Syncs: syncs);
                Assert.That(runtime.BeginPlayerModelInput(input, reason != "unselected", () => syncs++), Is.True);
                Assert.That(runtime.CompletePlayerModelInput(input, () => syncs++), Is.EqualTo(PlayerActionResponseDisposition.Owned));
                Assert.That((game.Player.Health, fake.BattleCharas.ActionEffects.Count, syncs), Is.EqualTo(settled));
                Assert.That(boss.Health, Is.EqualTo(enemyHp));
                return;
            }
            Assert.That(P1AreaPlayerInputs(), Is.Empty);
            Assert.That(syncs, Is.Zero);
            Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
            Assert.That(model.Faulted, Is.False);
            Assert.That(runtime.CompletePlayerModelInput(input, () => syncs++), Is.EqualTo(PlayerActionResponseDisposition.Uncertain));
            Assert.That(syncs, Is.Zero);
            Assert.That(fake.BattleCharas.ActionEffects.Any(effect => effect.Source == game.Player!.EntityId && effect.Effect.ActionId == actionId), Is.False);
        }
        finally { DisposeP1AreaPlayer(model); }
    }
}
