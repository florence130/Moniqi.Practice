using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Training;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class CombatManualFollowupTests
{
    private sealed class TankTarget(SimEnemy boss, SimCharacter initial) : IWorldEventListener, IPartyEnmityControl
    {
        public SimCharacter Holder = initial;
        public SimCharacter? EnmityHolder(SimEnemy enemy) => enemy == boss ? Holder : null;
        public void SetEnmityHolder(SimEnemy enemy, SimCharacter member) => Holder = member;
    }

    private static IEnumerable<TestCaseData> Jobs()
    {
        foreach (var level in new[] { 90, 100 })
        foreach (var job in new uint[] { 24, 21, 32, 28, 33, 31 }.Select(id => CombatJobCatalog.Find(id)!))
            yield return new TestCaseData(level, job.JobId, job.Key, 11, 0u).SetName($"ManualFollowup_{level}_{job.Key}");
    }

    [TestCaseSource(nameof(Jobs))]
    [TestCase(90, 19u, "PLD", 0, 28u)]
    [TestCase(100, 19u, "PLD", 0, 28u)]
    [TestCase(90, 21u, "WAR", 0, 48u)]
    [TestCase(100, 21u, "WAR", 0, 48u)]
    [TestCase(90, 32u, "DRK", 0, 3629u)]
    [TestCase(100, 32u, "DRK", 0, 3629u)]
    [TestCase(90, 37u, "GNB", 0, 16142u)]
    [TestCase(100, 37u, "GNB", 0, 16142u)]
    [TestCase(90, 19u, "PLD", 0, 7537u)]
    [TestCase(100, 19u, "PLD", 0, 7537u)]
    [TestCase(90, 28u, "SCH", 0, 17215u)]
    [TestCase(100, 28u, "SCH", 0, 17215u)]
    [TestCase(90, 28u, "SCH", 0, 16545u)]
    [TestCase(100, 28u, "SCH", 0, 16545u)]
    [TestCase(90, 28u, "SCH", 0, 3586u)]
    [TestCase(100, 28u, "SCH", 0, 3586u)]
    [TestCase(90, 33u, "AST", 2, TestName = "EarlyStar90")]
    [TestCase(100, 33u, "AST", 2, TestName = "EarlyStar100")]
    [TestCase(90, 33u, "AST", 0, TestName = "AutomaticStar90")]
    [TestCase(100, 33u, "AST", 0, TestName = "AutomaticStar100")]
    [TestCase(100, 33u, "AST", -1, TestName = "AutomaticStarMissingProp")]
    public void ManualFollowupSettlesOnce(int level, uint job, string key, int detonateAt, uint support = 0)
    {
        var fake = FakeGame.Install();
        var native = fake.BattleCharas.Player;
        native.ClassJob = (byte)job;
        native.Level = (byte)level;
        native.Mana = native.MaxMana = 10000;
        native.Health = native.MaxHealth = 150000;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        using var runtime = new ClientCombatRuntime(game);
        Action<double>? advance = null;
        void Wait(double seconds)
        {
            while (seconds > .000001)
            {
                var step = Math.Min(seconds, .05);
                fake.Frame((float)step, game.Tick);
                advance?.Invoke(game.Events.Elapsed);
                seconds -= step;
            }
        }

        game.ZoneIn(TrainingZone.Instance, SessionMode.Local);
        Wait(.1);
        var sync = level == 90;
        if (sync)
            game.StartScenario(new(new TrainingScenario(1, 90) { UsesSelectedProfile = true },
                new LocalPartyProvider { Solo = support is not (17215 or 16545 or 3586 or 7537) }, null, 0, 7));
        else
            game.StartScenario(new(new Training100Scenario(1, false), new LocalPartyProvider { Solo = support is not (17215 or 16545 or 3586 or 7537) }, null, 0, 7));
        Wait(.5);
        var dummy = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive);
        var player = game.Player!;
        player.SetPosition(dummy.Position);
        Wait(.05);
        var model = sync ? CombatAllJobsManualInputTests.BindPreset(runtime, player, job, out advance) : game.PartyCombat!.Model(player)!;
        Assert.That(game.World.Party.IsBotDriven(player), Is.False, "Manual player seat required");
        Assert.That(runtime.TrainingPlayerReady, Is.True);
        Assert.That(model.NumericProfileId, Is.EqualTo(sync ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100));
        Assert.That(model.Snapshot.GetProperty("level").GetInt32(), Is.EqualTo(level));
        Assert.That(model.BaseNumericProfile.WeaponDamage, Is.EqualTo(sync ? 120 : 146));
        ushort sequence = 0;
        var firstPacket = fake.BattleCharas.ActionEffects.Count;
        var issued = new List<(ushort Sequence, uint Action)>();

        CombatResolutionResult[] Press(uint button, SimCharacter target, double wait = 2, bool ground = false,
            uint? replacement = null)
        {
            var action = replacement ?? button;
            var label = $"{key} Lv.{level} #{++sequence} {button} -> {action}";
            var skill = model.SelectManualAction(button, allowQueue: false)
                ?? throw new AssertionException($"{label} unavailable: {model.Failure}");
            Assert.That(skill.ActionId, Is.EqualTo(action), label);
            var cast = skill.CastSeconds;
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, button, target.GameObjectId.Id, cast, sequence);
            if (ground)
            {
                var point = player.Proxy!.Position;
                fake.PlayerInput.AcceptedGroundAction = (sequence, action, point);
                input = input with { TargetId = CombatDsrLeyLinesRules.GroundTarget, GroundPosition = point };
            }
            var previous = runtime.Results.LastOrDefault();
            Assert.That(runtime.OwnsAction(input), Is.True, label);
            if (sync) Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True, label);
            else runtime.ObserveAccepted(input);
            Wait(cast);
            var release = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            var response = sync ? runtime.CompletePlayerModelInput(release, () => { }) : runtime.Prepare(release)?.Commit();
            Assert.That(response, Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{label} {model.Failure}");
            issued.Add((sequence, action));
            Wait(wait);
            Assert.That(model.Faulted, Is.False, $"{label} {model.Failure}");
            // Eight-player regen can fill the rolling 64-result window during one command.
            var rows = runtime.Results.ToArray();
            return rows.Skip(Array.FindLastIndex(rows, r => ReferenceEquals(r, previous)) + 1).ToArray();
        }

        void CheckDelta(CombatResolutionResult result, SimCharacter target)
        {
            Assert.That(result.TargetEntityId, Is.EqualTo(target.EntityId));
            Assert.That(result.State, Is.EqualTo("applied"), result.Reason);
            var delta = target == player ? (long)result.HealthAfter - result.HealthBefore
                : (long)result.HealthBefore - result.HealthAfter;
            Assert.That(delta, Is.Positive.And.EqualTo(result.AppliedDelta), $"{result.ActionId} HP change");
            Assert.That(result.NominalAmount, Is.GreaterThanOrEqualTo(result.AppliedDelta));
        }

        CombatResolutionResult One(CombatResolutionResult[] rows, uint action, SimCharacter target)
        {
            var matches = rows.Where(r => r.ActionId == action && r.SourceEntityId == player.EntityId &&
                r.TargetEntityId == target.EntityId).ToArray();
            Assert.That(matches, Has.Length.EqualTo(1), $"{action} -> {target.EntityId}: " +
                string.Join(", ", rows.Select(r => $"{r.ActionId}/{r.TargetEntityId} {r.State} {r.Reason}")));
            CheckDelta(matches[0], target);
            return matches[0];
        }

        if (key != "DRK") player.ApplyDamage(50000, 7);
        var before = player.Health;
        var enemyBefore = dummy.Health;
        if (support == 7537)
        {
            var ally = game.World.Party.ActiveMembers().Single(a => a != player && a is ISimPartyMember m && m.Role.IsTank());
            ally.SetPosition(player.Position);
            var encounter = new TankTarget(dummy, player);
            game.World.SimEvents.Listener = encounter;
            Press(28, dummy);
            dummy.ApplyDamage(1000, 9, source: player);
            dummy.ApplyDamage(900, 9, source: ally);
            var threat = game.World.SimEvents.Threat;
            Assert.That(encounter.Holder, Is.SameAs(player));
            var original = threat.Amount(dummy, player);
            var other = threat.Amount(dummy, ally);
            Assert.That(original, Is.GreaterThan(1000));
            Press(7537, ally);
            Assert.That(threat.Amount(dummy, player), Is.EqualTo(original * .75m));
            Assert.That(threat.Amount(dummy, ally), Is.EqualTo(other + original / 4));
            Assert.That(encounter.Holder, Is.SameAs(ally));
        }
        else if (support != 0 && key != "SCH")
        {
            var (resource, status, release) = key switch
            {
                "PLD" => ("IRON_WILL", 79, 32065u),
                "WAR" => ("DEFIANCE", 91, 32066u),
                "DRK" => ("GRIT", 743, 32067u),
                "GNB" => ("ROYAL_GUARD", 1833, 32068u),
                _ => throw new AssertionException(key)
            };
            Press(support, dummy, 2.2);
            Assert.That(model.Resource(resource), Is.EqualTo(1));
            Assert.That(player.FindStatus((ushort)status, player.GameObjectId), Is.Not.Null, resource);
            Press(support, dummy, 2.2, replacement: release);
            Assert.That(model.Resource(resource), Is.Zero);
            Assert.That(player.FindStatus((ushort)status, player.GameObjectId), Is.Null);
            Press(support, dummy);
            Assert.That(player.FindStatus((ushort)status, player.GameObjectId), Is.Not.Null);
        }
        else if (support == 16545)
        {
            var ally = game.World.Party.Get(PartyRole.MainTank)!;
            ally.SetPosition(player.Position);
            Press(17215, dummy, 3);
            Press(16545, dummy, 3);
            Assert.That(model.LocalCommandPet?.PetRow, Is.EqualTo(15));
            var seraph = model.LocalCommandPet!.Pawn!.EntityId;
            Assert.That(model.SelectManualAction(16543, allowQueue: false), Is.Null);
            Assert.That(model.SelectManualAction(7437, allowQueue: false), Is.Null);
            Press(16538, dummy);
            Assert.That(ally.FindStatus(1875, player.GameObjectId), Is.Not.Null, model.PetCommandReason);
            Press(16537, dummy);
            Assert.That(ally.FindStatus(1874, player.GameObjectId), Is.Not.Null, model.PetCommandReason);
            ally.ApplyDamage(30000, 7);
            var heals = Press(16545, dummy, replacement: 16546);
            Assert.That(heals.Any(r => r.ActionId == 16547 && r.NativeEmitterEntityId == seraph &&
                r.TargetEntityId == ally.EntityId && r.AppliedDelta > 0), Is.True, model.PetCommandReason);
            Assert.That(ally.ConfirmedShieldHp, Is.Positive, model.BarrierReason);
            Press(16546, dummy);
            Assert.That(model.SelectManualAction(16546, allowQueue: false), Is.Null);
            var helpers = fake.BattleCharas.ActionEffects.Skip(firstPacket).Where(p => p.Source == seraph &&
                p.Effect.ActionId is 16547 or 16550 or 16551).Select(p => p.Effect.ActionId);
            Assert.That(helpers, Is.EqualTo(new uint[] { 16551, 16550, 16547, 16547 }));
            Wait(14);
            Assert.That(model.LocalCommandPet?.PetRow, Is.EqualTo(6), model.SummonReason);
            Assert.That(model.SelectManualAction(16546, allowQueue: false), Is.Null);
        }
        else if (support == 17215)
        {
            Press(17215, dummy, 3);
            var pet = model.Summons.Single();
            Assert.That(pet.State, Is.EqualTo("ready"), pet.Reason);
            Assert.That(model.LocalCommandPet, Is.EqualTo(pet));
            Press(16538, dummy);
            Assert.That(player.FindStatus(317, player.GameObjectId), Is.Not.Null, model.PetCommandReason);
            Press(16537, dummy);
            Assert.That(player.FindStatus(315, player.GameObjectId), Is.Not.Null, model.PetCommandReason);
            Assert.That(Press(16543, dummy).Any(r => r.ActionId == 16544 && r.NativeEmitterEntityId == pet.Pawn!.EntityId &&
                r.NominalAmount > 0), Is.True, model.PetCommandReason);
            Press(25865, dummy, 3);
            Press(166, dummy);
            Press(167, dummy);
            Assert.That(model.Resource("FAERIE_GAUGE"), Is.EqualTo(10));
            var tank = game.World.Party.Get(PartyRole.MainTank)!;
            tank.SetPosition(player.Position);
            tank.ApplyDamage(10000, 7);
            var union = Press(7437, tank, 5);
            Assert.That(union.Where(r => r.ActionId == 7438 && r.NominalAmount > 0).Select(r => r.TargetEntityId),
                Is.EqualTo(new[] { tank.EntityId }), $"{model.PetCommandReason} / {model.SummonReason} / " +
                string.Join(", ", union.Select(r => $"{r.ActionId} {r.State} {r.Reason}")));
            Assert.That(model.Resource("FAERIE_GAUGE"), Is.Zero);
            Press(16545, dummy, 3);
            Assert.That(model.LocalCommandPet?.PetRow, Is.EqualTo(15));
            Wait(22);
            Assert.That(model.LocalCommandPet?.PetRow, Is.EqualTo(6), model.SummonReason);
            Assert.That(model.LocalCommandPet?.Pawn, Is.Not.EqualTo(pet.Pawn));
            var returned = model.LocalCommandPet!.Pawn!;
            Wait(95);
            Press(16538, dummy);
            Assert.That(tank.FindStatus(317, player.GameObjectId), Is.Not.Null);
            Press(16537, dummy);
            Assert.That(tank.FindStatus(315, player.GameObjectId), Is.Not.Null);
            Assert.That(Press(16543, dummy).Any(r => r.ActionId == 16544 && r.NativeEmitterEntityId == returned.EntityId &&
                r.NominalAmount > 0), Is.True, model.PetCommandReason);
            Press(167, dummy);
            tank.ApplyDamage(10000, 7);
            var resumed = Press(7437, tank, 5);
            Assert.That(resumed.Where(r => r.ActionId == 7438 && r.NominalAmount > 0)
                .Select(r => (r.TargetEntityId, r.GlobalSequence)), Is.EqualTo(new[] { (tank.EntityId, 0u) }));
            var effects = fake.BattleCharas.ActionEffects.Skip(firstPacket).ToArray();
            Assert.That(effects.Last(p => p.Effect.ActionId == 7438).Source, Is.EqualTo(returned.EntityId));
            Assert.That(effects.Last(p => p.Effect.ActionId == 7437).Effect.AnimationTarget?.Id, Is.EqualTo(tank.GameObjectId.Id));
        }
        else if (support == 3586)
        {
            Press(3586, dummy);
            Assert.That(player.FindStatus(792, player.GameObjectId), Is.Not.Null);
            var converted = One(Press(185, player, 3), 185, player);
            Assert.That(converted.CalculationSteps!["emergencyTactics"], Is.EqualTo(1));
            Assert.That(player.ConfirmedShieldHp, Is.Zero);
            Assert.That(player.FindStatus(792, player.GameObjectId), Is.Null);
            Press(185, player, 3);
            Assert.That(player.ConfirmedShieldHp, Is.Positive, model.BarrierReason);
            var tank = game.World.Party.Get(PartyRole.MainTank)!;
            tank.SetPosition(player.Position);
            Press(3585, player);
            Assert.That(tank.FindStatus(297, player.GameObjectId), Is.Not.Null, model.BarrierReason);
            Assert.That(tank.FindStatus(1918, player.GameObjectId), Is.Null);
        }
        else switch (key)
        {
            case "MCH":
                var facing = player.Proxy!.Rotation;
                var forward = new System.Numerics.Vector3(MathF.Sin(facing), 0, MathF.Cos(facing));
                dummy.SetPosition(player.Position + forward * 7);
                Wait(.1);
                var flame = Press(7418, player, 3.1).Where(r => r.ActionId == 7418 && r.AppliedDelta > 0).ToArray();
                Assert.That(flame, Has.Length.GreaterThanOrEqualTo(2));
                foreach (var tick in flame) CheckDelta(tick, dummy);
                var flameRelease = fake.BattleCharas.ActionEffects.Single(e => e.Effect.ActionId == 7418).Effect;
                Assert.That(flameRelease.AnimationTarget?.Id, Is.EqualTo(player.GameObjectId.Id));
                Assert.That(flameRelease.Targets!.Single().Effects, Is.EqualTo(new[] { ActionEffectEntry.StatusGain(1205) }));
                Assert.That(player.FindStatus(1205, player.GameObjectId), Is.Not.Null);
                Assert.That(dummy.FindStatus(1205, player.GameObjectId), Is.Null);
                var remaining = dummy.Health;
                dummy.SetPosition(player.Position - forward * 7);
                Wait(1.2);
                Assert.That(dummy.Health, Is.EqualTo(remaining));
                dummy.SetPosition(player.Position + forward * 7);
                Wait(1.2);
                Assert.That(dummy.Health, Is.LessThan(remaining));
                remaining = dummy.Health;
                player.SetPosition(player.Position + forward);
                Wait(1.2);
                Assert.That(dummy.Health, Is.EqualTo(remaining));
                Assert.That(model.Resource("FLAMETHROWER"), Is.Zero);
                Assert.That(player.FindStatus(1205, player.GameObjectId), Is.Null);
                One(Press(7411, dummy), 7411, dummy);
                break;
            case "WHM":
                var regen = Press(137, player, 0);
                Assert.That(regen.Any(r => r.ActionId == 137 && r.AppliedDelta != 0), Is.False);
                Assert.That(player.Health, Is.EqualTo(before));
                var marker = fake.BattleCharas.ActionEffects.Skip(firstPacket).Single(p => p.Effect.ActionId == 137).Effect;
                Assert.That(marker.AnimationTarget?.Id, Is.EqualTo(player.GameObjectId.Id));
                Wait(4);
                var ticks = runtime.Results.Where(r => r.ActionId == 137 && r.AppliedDelta > 0).ToArray();
                Assert.That(ticks, Is.Not.Empty);
                foreach (var tick in ticks) CheckDelta(tick, player);
                var assize = Press(3571, player);
                var damage = One(assize, 3571, dummy);
                var heal = One(assize, 3571, player);
                Assert.That(heal.GlobalSequence, Is.Positive.And.EqualTo(damage.GlobalSequence));
                Assert.That(model.SelectManualAction(3571, allowQueue: false), Is.Null);
                break;
            case "WAR":
                var grant = Press(25751, player, 1);
                Assert.That(grant.Any(r => r.TargetEntityId == player.EntityId && r.HealthAfter > r.HealthBefore), Is.False);
                Assert.That(player.FindStatus(2678, player.GameObjectId), Is.Not.Null);
                Assert.That(player.ConfirmedShieldHp, Is.Positive);
                var swing = Press(31, dummy);
                var hit = One(swing, 31, dummy);
                var recovery = One(swing, 31, player);
                Assert.That(recovery.ParentExecutionId, Is.EqualTo(hit.ExecutionId));
                Assert.That(recovery.ParentGlobalSequence, Is.Positive.And.EqualTo(hit.GlobalSequence));
                Assert.That(recovery.GlobalSequence, Is.Zero);
                Assert.That(recovery.ResponseEmissionStarted, Is.False);
                Assert.That(model.AppliedWeaponHitRecoveries, Is.EqualTo(1));
                Wait(8);
                Assert.That(player.FindStatus(2678, player.GameObjectId), Is.Null);
                var late = Press(31, dummy);
                One(late, 31, dummy);
                Assert.That(late.Any(r => r.ParentExecutionId != null), Is.False);
                Assert.That(model.AppliedWeaponHitRecoveries, Is.EqualTo(1));
                break;
            case "DRK":
                One(Press(16470, dummy), 16470, dummy);
                var shadow = Press(16472, player, 24).Where(r => r.FormulaRevision == CombatPetSettlement.Revision).ToArray();
                Assert.That(shadow.Select(r => r.ActionId), Is.EquivalentTo(new uint[]
                    { 17904, 25881, 17908, 17909, sync ? 17915u : 36933u }));
                foreach (var strike in shadow) CheckDelta(strike, dummy);
                break;
            case "SCH":
                One(Press(25865, dummy, 3), 25865, dummy);
                Press(166, player);
                Assert.That(model.Resource("AETHERFLOW"), Is.EqualTo(3));
                var soil = Press(188, player, 7, ground: true).Where(r => r.ActionId == 188 &&
                    r.SourceEntityId == player.EntityId && r.TargetEntityId == player.EntityId && r.GlobalSequence == 0).ToArray();
                Assert.That(model.Resource("AETHERFLOW"), Is.EqualTo(2));
                Assert.That(player.FindStatus(299, player.GameObjectId), Is.Not.Null);
                Assert.That(soil.Length, Is.GreaterThanOrEqualTo(2));
                foreach (var tick in soil) CheckDelta(tick, player);
                Wait(14);
                Assert.That(player.FindStatus(299, player.GameObjectId), Is.Null);
                break;
            case "AST":
                var placement = Press(7439, player, detonateAt <= 0 ? 19.5 : detonateAt, ground: true);
                Assert.That(placement.Any(r => r.ActionId == 8324 && r.AppliedDelta > 0), Is.False);
                Assert.That(model.CanDetonateStar, Is.True);
                Assert.That(model.Resource(detonateAt == 2 ? "EARTHLY_DOMINANCE" : "GIANT_DOMINANCE"), Is.EqualTo(1));
                var prop = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == 7245);
                var emitter = prop.EntityId;
                if (detonateAt < 0) prop.Despawn();
                var star = detonateAt switch
                {
                    <= 0 => Press(25871, dummy, 3),
                    2 => Press(8324, player, 19),
                    _ => Press(7439, player, 11, replacement: 8324)
                };
                One(star, 8324, dummy);
                One(star, 8324, player);
                if (detonateAt <= 0) One(star, 25871, dummy);
                Assert.That(model.CanDetonateStar, Is.False);
                var explosions = fake.BattleCharas.ActionEffects.Skip(firstPacket).Where(p => p.Effect.ActionId is 7440 or 7441).ToArray();
                if (detonateAt < 0) Assert.That(explosions, Is.Empty);
                else
                {
                    Assert.That(explosions, Has.Length.EqualTo(1), model.GroundEffectReason);
                    Assert.That(explosions[0].Source, Is.EqualTo(emitter));
                    Assert.That(explosions[0].Effect.ActionId, Is.EqualTo(detonateAt == 2 ? 7440 : 7441));
                    Assert.That(explosions[0].Effect.SourceSequence, Is.Zero);
                }
                if (detonateAt <= 0) Assert.That(fake.BattleCharas.ActionEffects.Skip(firstPacket).Any(p => p.Effect.ActionId == 8324), Is.False);
                One(Press(25871, dummy, 3), 25871, dummy);
                Assert.That(model.Resource("GIANT_DOMINANCE"), Is.Zero);
                break;
            default: throw new AssertionException(key);
        }
        if (support == 0 || support == 17215) Assert.That(dummy.Health, Is.LessThan(enemyBefore));
        if ((support == 0 || key == "SCH") && key is not ("DRK" or "MCH")) Assert.That(player.Health, Is.GreaterThan(before));
        Assert.That(model.Faulted, Is.False, model.Failure);

        // Count across the whole chain, including delayed replays with a missing source sequence.
        var packets = fake.BattleCharas.ActionEffects.Skip(firstPacket).Where(p => p.Source == player.EntityId &&
            issued.Any(i => i.Action == p.Effect.ActionId || i.Sequence == p.Effect.SourceSequence)).Select(p => p.Effect).ToArray();
        Assert.That(packets.Length, Is.EqualTo(issued.Count), $"{key} player animations");
        for (var i = 0; i < issued.Count; i++)
        {
            Assert.That(packets[i].SourceSequence, Is.EqualTo(issued[i].Sequence));
            Assert.That(packets[i].ActionId, Is.EqualTo(issued[i].Action));
            Assert.That(packets[i].SpellId, Is.EqualTo(issued[i].Action));
        }
    }
}
