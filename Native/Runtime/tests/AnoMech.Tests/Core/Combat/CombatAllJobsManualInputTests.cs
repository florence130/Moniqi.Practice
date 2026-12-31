using System.Numerics;
using System.Reflection;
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
public sealed class CombatAllJobsManualInputTests
{
    public enum Sequence { Single, Area, Role, Group }

    private static IEnumerable<TestCaseData> ConsecutiveAttacks()
    {
        foreach (var level in new[] { 90, 100 })
        foreach (var job in CombatJobCatalog.Jobs)
            yield return new TestCaseData(level, job.JobId, job.Key).SetName($"ConsecutiveAttacks_{level}_{job.Key}");
    }

    [TestCaseSource(nameof(ConsecutiveAttacks))]
    public void ConsecutiveGlobalCooldownsKeepIndependentHits(int level, uint job, string key)
    {
        uint[] buttons = key switch
        {
            "PLD" => [9, 15, 3539],
            "WAR" => [31, 37, 42],
            "DRK" => [3617, 3623, 3632],
            "GNB" => [16137, 16139, 16145],
            "WHM" => [25859, 25859, 25859],
            "SCH" => [25865, 25865, 25865],
            "AST" => [25871, 25871, 25871],
            "SGE" => [24312, 24312, 24312],
            "MNK" => level == 90 ? [53, 54, 56] : [36945, 36946, 36947],
            "DRG" => [75, level == 90 ? 87u : 36955u, 25772],
            "NIN" => [2240, 2242, 2255],
            "SAM" => [level == 90 ? 7477u : 36963u, 7478, 7481],
            "RPR" => [24373, 24374, 24375],
            "VPR" => [34606, 34608],
            "BRD" => [16495, 16495, 16495],
            "MCH" => [7411, 7412, 7413],
            "DNC" => [15989, 15990, 15989],
            "BLM" => [141, 154, 3576],
            "SMN" => [3579, 3579, 3579],
            "RDM" => [37004, 25855, 37004],
            "PCT" => [34650, 34650, 34650],
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        using var run = new ManualJobPractice(level, job);
        var actors = run.Fake.BattleCharas;
        var expected = new List<uint>();
        foreach (var button in buttons)
        {
            Assert.That(run.Runtime.PrepareNativeButton(button), Is.Null, $"{key} {button}");
            var skill = run.Model.SelectManualAction(button, allowQueue: false);
            Assert.That(skill, Is.Not.Null, $"{key} {button} {run.Model.Failure}");
            var id = key == "PCT" ? button + (uint)expected.Count : button;
            expected.Add(id);
            run.Press(button, run.Dummy, 0, replacement: id);
            var release = actors.ActionEffects.Single(e => e.Source == run.Player.EntityId &&
                e.Effect.SourceSequence == expected.Count).Effect;
            Assert.That(release.ActionId, Is.EqualTo(id));
            if (expected.Count < buttons.Length)
                run.Wait(Math.Max(.16, skill!.RecastSeconds - skill.CastSeconds + .025));
        }
        run.Wait(2);
        var rows = run.Runtime.Results.Where(r => r.SourceEntityId == run.Player.EntityId &&
            r.TargetEntityId == run.Dummy.EntityId && expected.Contains(r.ActionId) &&
            r.FormulaRevision != CombatPeriodicSettlement.DamageRevision && r.AppliedDelta > 0).ToArray();
        Assert.That(rows.Select(r => r.ActionId), Is.EqualTo(expected));
        Assert.That(rows.Select(r => r.GlobalSequence).Distinct().Count(), Is.EqualTo(expected.Count));
        var texts = actors.DirectDamageText.Where(t => t.Source == run.Player.EntityId &&
            t.Target == run.Dummy.EntityId && expected.Contains(t.Action)).ToArray();
        Assert.That(texts.Select(t => t.Action), Is.EqualTo(expected));
        Assert.That(texts.Select(t => t.Amount), Is.EqualTo(rows.Select(r => r.HealthBefore - r.HealthAfter)));
        Assert.That(actors.ActionEffects.Where(e => e.Source == run.Player.EntityId &&
            expected.Contains(e.Effect.ActionId)).Select(e => e.Effect.ActionId), Is.EqualTo(expected));
    }

    private static IEnumerable<TestCaseData> Jobs()
    {
        foreach (var level in new[] { 90, 100 })
        foreach (var job in CombatJobCatalog.Jobs)
        {
            yield return new TestCaseData(level, job.JobId, job.Key, Sequence.Single).SetName($"ManualInput_{level}_{job.Key}");
            yield return new TestCaseData(level, job.JobId, job.Key, Sequence.Area).SetName($"ManualArea_{level}_{job.Key}");
            yield return new TestCaseData(level, job.JobId, job.Key, Sequence.Group).SetName($"ManualGroup_{level}_{job.Key}");
            yield return new TestCaseData(level, job.JobId, job.Key, Sequence.Role).SetName($"ManualRole_{level}_{job.Key}");
        }
    }

    // The fake client cannot confirm equipped gear or write a live gauge. Use the same preset
    // and input clock as ManualRecastTests, leaving selection, targeting and settlement intact.
    internal static CombatJobModelBridge BindPreset(ClientCombatRuntime runtime, SimPlayer player, uint job,
        out Action<double> advance) => BindPreset(runtime, player, job, out advance, out _);

    internal static CombatJobModelBridge BindPreset(ClientCombatRuntime runtime, SimPlayer player, uint job,
        out Action<double> advance, out OwnedWorldCombatTransport transport)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo Field(string name) => typeof(ClientCombatRuntime).GetField(name, flags)!;
        transport = (OwnedWorldCombatTransport)Field("transport").GetValue(runtime)!;
        Assert.That(transport.TryBind(player, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
        Assert.That(PracticeJobProfile.TryGet(job, 90, out var practice), Is.True);
        var model = runtime.CreatePlayerModel(source!, CombatJobCatalog.Find(job)!, preset!,
            ClientCombatRuntime.SelectNumericProfile(true, practice, null)!, null, null, true);
        Field("playerModel").SetValue(runtime, model);
        Field("playerModelActor").SetValue(runtime, player);
        Field("playerModelJob").SetValue(runtime, job);
        runtime.RegisterPlayerActions(model.Actions(), true);
        advance = typeof(ClientCombatRuntime).GetMethod("AdvanceForPlayerInput", flags)!.CreateDelegate<Action<double>>(runtime);
        return model;
    }

    [TestCaseSource(nameof(Jobs))]
    public void ManualButtonsReleaseOnceAndCarryState(int level, uint job, string key, Sequence scenario)
    {
        var group = scenario == Sequence.Group;
        var area = scenario is Sequence.Area or Sequence.Group;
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
            game.StartScenario(new(new TrainingScenario(group ? 3 : 1, 90) { UsesSelectedProfile = true },
                new LocalPartyProvider { Solo = true }, null, 0, 7));
        else
            game.StartScenario(new(new Training100Scenario(group ? 3 : 1, false),
                new LocalPartyProvider { Solo = true }, null, 0, 7));
        Wait(.5);
        var enemies = game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToArray();
        Assert.That(enemies, Has.Length.EqualTo(group ? 3 : 1));
        var dummy = enemies[0];
        if (group)
        {
            // One neighbour is inside the narrowest line or cone and the other is out of range.
            enemies[1].SetPosition(dummy.Position + Vector3.UnitZ + Vector3.UnitX * .25f);
            enemies[2].SetPosition(dummy.Position + Vector3.UnitX * 18);
        }
        var player = game.Player!;
        player.SetPosition(dummy.Position);
        Wait(.05);
        var model = sync ? BindPreset(runtime, player, job, out advance) : game.PartyCombat!.Model(player)!;
        Assert.That(game.World.Party.IsBotDriven(player), Is.False, "Manual player seat required");
        Assert.That(runtime.TrainingPlayerReady, Is.True);
        Assert.That(model.NumericProfileId, Is.EqualTo(sync ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100));
        Assert.That(model.Snapshot.GetProperty("level").GetInt32(), Is.EqualTo(level));
        Assert.That(model.BaseNumericProfile.WeaponDamage, Is.EqualTo(sync ? 120 : 146));
        ushort sequence = 0;

        void Resource(string name, int expected) => Assert.That(model.Resource(name), Is.EqualTo(expected), name);
        void Status(ushort id, bool expected) => Assert.That(player.FindStatus(id, player.GameObjectId) != null,
            Is.EqualTo(expected), $"Player status {id}");
        CombatJobModelAction Select(uint button) => model.SelectManualAction(button, allowQueue: false)
            ?? throw new AssertionException($"{key} Lv.{level} button {button} unavailable after #{sequence}: {model.Failure}");

        void Press(uint button, bool cast = false, bool combo = false, bool heal = false,
            uint? replacement = null, int hits = 1, bool enemy = false)
        {
            var action = replacement ?? button;
            var skill = Select(button);
            sequence++;
            var label = $"{key} Lv.{level} #{sequence} button {button} -> {action}";
            Assert.That(skill.ActionId, Is.EqualTo(action), label);
            Assert.That(skill.CastSeconds > 0, Is.EqualTo(cast), $"{label} cast");
            SimCharacter target = heal || hits == 0 && !enemy ? player : dummy;
            var requestTarget = area && model.NativeMetadata(action) is { CanTargetSelf: true, CanTargetHostile: false } ? player.GameObjectId.Id : target.GameObjectId.Id;
            var input = new PlayerAction(cast ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, button, requestTarget, skill.CastSeconds, sequence);
            if (action is 3573 or 34675 or 2262)
            {
                var point = player.Proxy!.Position + (action == 2262 ? Vector3.UnitX * 6 : Vector3.Zero);
                fake.PlayerInput.AcceptedGroundAction = (sequence, action, point);
                input = input with { TargetId = CombatDsrLeyLinesRules.GroundTarget, GroundPosition = point };
            }
            var firstText = fake.BattleCharas.DirectDamageText.Count;
            var firstPacket = fake.BattleCharas.ActionEffects.Count;
            var firstResult = runtime.Results.Count;
            var hp = target.Health;
            // Count packets even if a second animation at impact dropped the request sequence.
            ActionEffectData[] Packets() => fake.BattleCharas.ActionEffects.Skip(firstPacket)
                .Where(p => p.Source == player.EntityId && (p.Effect.ActionId == action ||
                    p.Effect.ActionId == button || p.Effect.SourceSequence == input.SourceSequence))
                .Select(p => p.Effect).ToArray();
            CombatResolutionResult[] Receipts() => runtime.Results.Skip(firstResult)
                .Where(r => r.SourceEntityId == player.EntityId && r.ActionId == action && r.TargetEntityId == target.EntityId)
                .ToArray();

            Assert.That(runtime.OwnsAction(input), Is.True, label);
            if (sync) Assert.That(runtime.BeginPlayerModelInput(input, false, () => { }), Is.True, label);
            else runtime.ObserveAccepted(input);
            if (sequence == 1)
                Assert.That(model.SelectManualAction(button, allowQueue: false), Is.Null, $"{label} recast lock");
            if (cast)
            {
                Wait(skill.CastSeconds / 2);
                Assert.That(model.SourceCanAct, Is.False, $"{label} cast lock");
                Assert.That(Packets(), Is.Empty, $"{label} premature animation");
                Assert.That(Receipts(), Is.Empty, $"{label} premature settlement");
                Wait(skill.CastSeconds / 2);
            }
            var release = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            var response = sync ? runtime.CompletePlayerModelInput(release, () => { }) : runtime.Prepare(release)?.Commit();
            Assert.That(response, Is.EqualTo(PlayerActionResponseDisposition.Owned), $"{label} {model.Failure}");
            // These sequences specify expected hits independently of the model.
            // Barrage still carries all three damage entries on one native packet.
            var earlyAttack = !heal && hits == 1;
            var nativeHit = !heal && hits > 0 && !earlyAttack;
            if (earlyAttack)
            {
                var released = Packets();
                Assert.That(released, Has.Length.EqualTo(1), $"{label} immediate attack response");
                Assert.That(released[0].Targets!.Single().Effects, Is.EqualTo(new[] { ActionEffectEntry.ActionMarker(action, combo) }),
                    $"{label} marker only at release");
                Assert.That(Receipts(), Is.Empty, $"{label} no premature damage");
                Assert.That(fake.BattleCharas.DirectDamageText.Skip(firstText).Any(t => t.Source == player.EntityId && t.Action == action),
                    Is.False, $"{label} no premature damage text");
            }
            if (sequence == 1 && !nativeHit) Assert.That(Packets(), Has.Length.EqualTo(1), $"{label} at release");
            if (player.IsForcedMoving)
            {
                var start = player.Position;
                var frames = AnoMech.Core.Game.Motion.ForcedMove.Skill.Frames(action);
                var sample = (frames.Start + frames.Length * .5) / 30;
                Wait(sample);
                var middle = player.Position;
                Wait(3.5 - sample);
                Assert.That(middle, Is.Not.EqualTo(start).And.Not.EqualTo(player.Position), $"{label} travel");
            }
            else Wait(3.5);
            Assert.That(model.Faulted, Is.False, $"{label} {model.Failure}");
            var packets = Packets();
            Assert.That(packets, Has.Length.EqualTo(1), $"{label} after impact {string.Join(" | ", packets.Select(p => $"{p.ActionId}/{p.SpellId} seq={p.SourceSequence} recipient={p.AnimationTarget?.Id}"))}");
            var packet = packets[0];
            Assert.That(packet.SourceSequence, Is.EqualTo(input.SourceSequence), label);
            Assert.That(packet.ActionId, Is.EqualTo(action), label);
            Assert.That(packet.SpellId, Is.EqualTo(action), label);
            Assert.That(packet.AnimationTarget?.Id, Is.EqualTo(requestTarget), label);
            var recipient = nativeHit ? target.GameObjectId.Id : requestTarget;
            var recipients = packet.Targets?.Where(t => t.Id.Id == recipient).ToArray();
            Assert.That(recipients, Has.Length.EqualTo(1), $"{label} animation recipient");
            if (combo) Assert.That(recipients![0].Effects, Does.Contain(ActionEffectEntry.ActionMarker(action, true)), label);

            if (group)
            {
                var affected = runtime.Results.Skip(firstResult).Where(r => r.SourceEntityId == player.EntityId &&
                    r.ActionId == action && r.State == "applied" && r.AppliedDelta > 0).ToArray();
                var expected = hits == 0 ? Array.Empty<uint>() : new[] { dummy.EntityId, enemies[1].EntityId };
                Assert.That(affected.Select(r => r.TargetEntityId), Is.EquivalentTo(expected), $"{label} area recipients");
                foreach (var row in affected)
                {
                    Assert.That(row.HealthBefore - row.HealthAfter, Is.EqualTo(row.AppliedDelta), $"{label} area HP");
                    var text = fake.BattleCharas.DirectDamageText.Skip(firstText).Single(t =>
                        t.Source == player.EntityId && t.Action == action && t.Target == row.TargetEntityId);
                    Assert.That(text.Amount, Is.EqualTo(row.NominalAmount), $"{label} area damage text");
                }
            }
            var results = Receipts();
            if (action == 25772)
            {
                var ticks = results.Where(r => r.FormulaRevision == CombatPeriodicSettlement.DamageRevision).ToArray();
                Assert.That(ticks, Has.Length.EqualTo(1), $"{label} first bleed tick");
                Assert.That(ticks[0].AppliedDelta, Is.Positive.And.EqualTo(ticks[0].HealthBefore - ticks[0].HealthAfter), label);
                results = results.Except(ticks).ToArray();
            }
            Assert.That(results, Has.Length.EqualTo(hits), $"{label} receipts");
            if (nativeHit)
            {
                var damage = recipients![0].Effects!.Where(e => e.Type == 3).ToArray();
                Assert.That(damage, Has.Length.EqualTo(hits), $"{label} native damage");
                Assert.That(fake.BattleCharas.DirectDamageText.Skip(firstText).Any(t => t.Source == player.EntityId && t.Action == action),
                    Is.False, $"{label} duplicate damage text");
                for (var hit = 0; hit < hits; hit++)
                {
                    var steps = results[hit].CalculationSteps;
                    var flags = (steps?.GetValueOrDefault("critical") == 1 ? 0x20 : 0) |
                                (steps?.GetValueOrDefault("direct") == 1 ? 0x40 : 0);
                    var entry = damage[hit];
                    Assert.That(entry.Value | (entry.Param3 << 16), Is.EqualTo(results[hit].NominalAmount), label);
                    Assert.That(entry.Param0 & 0x60, Is.EqualTo(flags), label);
                }
            }
            else if (!heal && hits > 0)
            {
                var text = fake.BattleCharas.DirectDamageText.Skip(firstText)
                    .Where(t => t.Source == player.EntityId && t.Target == target.EntityId && t.Action == action).ToArray();
                Assert.That(text, Has.Length.EqualTo(hits), $"{label} direct damage text");
                for (var hit = 0; hit < hits; hit++)
                {
                    var steps = results[hit].CalculationSteps;
                    var flags = (steps?.GetValueOrDefault("critical") == 1 ? 0x20 : 0) |
                                (steps?.GetValueOrDefault("direct") == 1 ? 0x40 : 0);
                    Assert.That(text[hit].Amount, Is.EqualTo(results[hit].NominalAmount), label);
                    Assert.That(text[hit].Flags, Is.EqualTo(flags), label);
                }
            }
            if (hits == 0) return;
            foreach (var result in results)
            {
                Assert.That(result.State, Is.EqualTo("applied"), $"{label} {result.Reason}");
                var delta = heal ? (long)result.HealthAfter - result.HealthBefore : (long)result.HealthBefore - result.HealthAfter;
                Assert.That(delta, Is.Positive.And.EqualTo(result.AppliedDelta), label);
                var limit = heal ? target.MaxHealth - result.HealthBefore : result.HealthBefore;
                Assert.That(result.AppliedDelta, Is.EqualTo(Math.Min(result.NominalAmount, limit)), label);
            }
            Assert.That(heal ? target.Health > hp : target.Health < hp, Is.True, $"{label} live target HP");
            if (action is 42 or 3632 or 16139)
            {
                var recovery = runtime.Results.Skip(firstResult).Where(r => r.ActionId == action &&
                    r.SourceEntityId == player.EntityId && r.TargetEntityId == player.EntityId).ToArray();
                Assert.That(recovery, Has.Length.EqualTo(1), $"{label} combo recovery");
                var healResult = recovery[0];
                Assert.That(healResult.State, Is.EqualTo("applied"), label);
                Assert.That((long)healResult.HealthAfter - healResult.HealthBefore,
                    Is.Positive.And.EqualTo(healResult.AppliedDelta), label);
            }
            if (hits > 1)
            {
                Assert.That(results.Select(r => r.GlobalSequence).Distinct().Count(), Is.EqualTo(1), label);
                Assert.That(results.Select(r => r.CalculationSteps!["hitIndex"]), Is.EqualTo(new[] { 0, 1, 2 }), label);
            }
        }

        void Chain(uint first, uint second, uint third, string gauge, int earned)
        {
            if (third is 42 or 3632 || second == 16139) player.ApplyDamage(50000, 7);
            Press(first);
            Press(second, combo: true);
            Press(third, combo: true);
            Resource(gauge, earned);
        }

        void Healer(uint attack, uint cure)
        {
            Press(attack, cast: true);
            Press(attack, cast: true);
            player.ApplyDamage(50000, 7);
            Press(cure, cast: true, heal: true);
        }

        if (scenario == Sequence.Role)
        {
            var caster = key is "WHM" or "SCH" or "AST" or "SGE" or "BLM" or "SMN" or "RDM" or "PCT";
            var resistance = caster ? 7559u : 7548u;
            var status = (ushort)(caster ? 160 : 1209);
            Assert.That(player.HasConfirmedKnockbackImmunity, Is.False);
            Press(resistance, hits: 0);
            Status(status, true);
            Assert.That(player.HasConfirmedKnockbackImmunity, Is.True, "active knockback immunity");
            Wait(3.5);
            Status(status, false);
            Assert.That(player.HasConfirmedKnockbackImmunity, Is.False, "expired knockback immunity");
            Assert.That(model.SelectManualAction(resistance, allowQueue: false), Is.Null, "resistance cooldown");
            if (caster)
            {
                Press(7561, hits: 0);
                Status(167, true);
                uint spell = key switch
                {
                    "WHM" => 25859, "SCH" => 25865, "AST" => 25871, "SGE" => 24312,
                    "BLM" => 141, "SMN" => 3579, "RDM" => 25855, "PCT" => 34650,
                    _ => throw new AssertionException($"Missing Swiftcast spell for {key}")
                };
                Press(spell);
                Status(167, false);
            }
            else if (key is "PLD" or "WAR" or "DRK" or "GNB")
            {
                Press(7531, hits: 0);
                Status(1191, true);
            }
            else
            {
                player.ApplyDamage(50000, 7);
                Press(7541, heal: true);
                if (key is "BRD" or "MCH" or "DNC") return;
                Press(7542, hits: 0);
                Status(84, true);
                uint starter = key switch
                {
                    "MNK" => sync ? 53u : 36945u, "DRG" => 75, "NIN" => 2240,
                    "SAM" => sync ? 7477u : 36963u, "RPR" => 24373, "VPR" => 34606,
                    _ => throw new AssertionException($"Missing Bloodbath attack for {key}")
                };
                void CheckBloodbath(uint attack)
                {
                    var offset = runtime.Results.Count;
                    Press(attack);
                    var applied = runtime.Results.Skip(offset).Where(r => r.State == "applied").ToArray();
                    var hit = applied.Single(r => r.ActionId == attack && r.TargetEntityId == dummy.EntityId);
                    Assert.That(applied.Count(r => r.ParentExecutionId == hit.ExecutionId), Is.EqualTo(1), $"{key} recovery {model.HitRecoveryReason}");
                    var recovery = applied.Single(r => r.ParentExecutionId == hit.ExecutionId);
                    Assert.That(recovery.TargetEntityId, Is.EqualTo(player.EntityId));
                    Assert.That(recovery.AppliedDelta, Is.Positive.And.EqualTo(hit.AppliedDelta / 4));
                    Assert.That(recovery.HealthAfter - recovery.HealthBefore, Is.EqualTo(recovery.AppliedDelta));
                    Assert.That(recovery.ResponseEmissionStarted, Is.False);
                }
                CheckBloodbath(starter);
                if (key == "MNK")
                {
                    CheckBloodbath(sync ? 54u : 36946u);
                    CheckBloodbath(sync ? 56u : 36947u);
                }
            }
            return;
        }

        if (area)
        {
            player.SetPosition(dummy.Position - Vector3.UnitZ * 2);
            player.Face(dummy.Position);
            Wait(.1);
            switch (key)
            {
                case "PLD": Press(7381); Press(16457, combo: true); break;
                case "WAR": Press(41); Press(16462, combo: true); break;
                case "DRK": Press(3621); Press(16468, combo: true); break;
                case "GNB": Press(16141); Press(16149, combo: true); break;
                case "WHM": Press(25860, cast: true); break;
                case "SCH": Press(25866); break;
                case "AST": Press(25872, cast: true); break;
                case "SGE": Press(24315); break;
                case "MNK":
                    Press(25767);
                    Status(108, true);
                    Assert.That(model.SelectManualAction(70, allowQueue: false), Is.Null, "Wrong form for Rockbreaker");
                    Press(16473);
                    Status(109, true);
                    Assert.That(model.SelectManualAction(16473, allowQueue: false), Is.Null, "Wrong form for Four-point Fury");
                    Press(70);
                    Status(107, true);
                    break;
                case "DRG": Press(86); Press(7397, combo: true); Press(16477, combo: true); break;
                case "NIN": Press(2254); Press(16488, combo: true); break;
                case "SAM": Press(25780); Press(7484, combo: true); break;
                case "RPR": Press(24376); Press(24377, combo: true); break;
                case "VPR": Press(34614); Press(34616, combo: true); break;
                case "BRD": Press(25783); break;
                case "MCH": Press(25786); break;
                case "DNC": Press(15993); Press(15994, combo: true); break;
                case "BLM": Press(25794, cast: true); break;
                case "SMN": Press(25826, cast: true); break;
                case "RDM": Press(16524, cast: true); Press(16526); break;
                case "PCT": Press(34656, cast: true); Press(34656, cast: true, replacement: 34657); break;
                default: throw new AssertionException($"Missing manual area sequence for {key}");
            }
            if (key is "WHM" or "SCH" or "SGE" or "MNK")
            {
                player.SetPosition(dummy.Position - Vector3.UnitZ * 15);
                Wait(.1);
                var start = runtime.Results.Count;
                var before = player.Health;
                var dummyBefore = dummy.Health;
                switch (key)
                {
                    case "WHM": Press(25860, cast: true, hits: 0); break;
                    case "SCH": Press(25866, hits: 0); break;
                    case "SGE": Press(24315, hits: 0); break;
                    case "MNK":
                        Press(25767, hits: 0);
                        Status(108, true);
                        Press(16473, hits: 0);
                        Status(109, true);
                        Press(70, hits: 0);
                        Status(107, true);
                        break;
                }
                Assert.That(runtime.Results.Skip(start).Where(r => r.SourceEntityId == player.EntityId && r.AppliedDelta > 0), Is.Empty);
                Assert.That(player.Health, Is.EqualTo(before));
                Assert.That(dummy.Health, Is.EqualTo(dummyBefore));
            }
            return;
        }

        switch (key)
        {
            case "PLD": Chain(9, 15, 3539, "DIVINE_MIGHT", 1); break;
            case "WAR": Chain(31, 37, 42, "BEAST_GAUGE", 30); break;
            case "DRK": Chain(3617, 3623, 3632, "BLOOD_GAUGE", 20); break;
            case "GNB":
                Chain(16137, 16139, 16145, "POWDER_GAUGE", 1);
                Assert.That(player.ConfirmedShieldHp, Is.Positive);
                Status(1898, true);
                break;
            case "WHM": Healer(25859, 120); break;
            case "SCH": Healer(25865, 190); break;
            case "AST": Healer(25871, 3594); break;
            case "SGE": Healer(24312, 24284); break;
            case "MNK":
                Press(sync ? 53u : 36945u);
                Status(108, true);
                Press(sync ? 54u : 36946u);
                Status(108, false);
                Status(109, true);
                Press(sync ? 56u : 36947u);
                Status(109, false);
                Status(107, true);
                break;
            case "DRG": Chain(75, sync ? 87u : 36955u, 25772, "POWER_SURGE", 1); break;
            case "NIN": Chain(2240, 2242, 2255, "NINKI", 25); break;
            case "SAM": Chain(sync ? 7477u : 36963u, 7478, 7481, "GETSU", 1); break;
            case "RPR":
                Chain(24373, 24374, 24375, "SOUL", 30);
                var origin = player.Position;
                Press(24401, hits: 0);
                Assert.That(model.TryGetGroundCenter("THRESHOLD", out _), Is.True);
                Assert.That(Vector3.Distance(player.Position, origin), Is.EqualTo(15).Within(.01));
                Wait(.1);
                Press(24403, hits: 0);
                Assert.That(System.Numerics.Vector3.Distance(player.Position, origin), Is.LessThan(.01f));
                Assert.That(model.TryGetGroundCenter("THRESHOLD", out _), Is.False);
                break;
            case "VPR":
                Press(34606);
                Press(34608, combo: true);
                Resource("HUNTERS_INSTINCT", 1);
                break;
            case "BRD":
                Press(16495);
                Press(107, hits: 0);
                Status(128, true);
                Press(7409, hits: 3);
                Status(128, false);
                break;
            case "MCH":
                Chain(7411, 7412, 7413, "HEAT_GAUGE", 15);
                Press(2876, hits: 0);
                Resource("REASSEMBLED", 1);
                Press(16500);
                Resource("REASSEMBLED", 0);
                Resource("BATTERY_GAUGE", 30);
                Press(16498);
                Press(2887, hits: 0, enemy: true);
                Assert.That(dummy.FindStatus(860, player.GameObjectId), Is.Not.Null);
                Status(860, false);
                break;
            case "DNC":
                Press(15989);
                Press(15990, combo: true);
                Resource("ESPRIT_GAUGE", 10);
                break;
            case "BLM":
                Press(141, cast: true);
                Press(154, cast: true);
                Press(3576, cast: true);
                Resource("UMBRAL_HEART", 3);
                var anchor = player.Position;
                Press(3573, hits: 0);
                Assert.That(model.TryGetGroundCenter("LEY_LINES", out _), Is.True);
                player.SetPosition(anchor + new System.Numerics.Vector3(5, 0, 0));
                Wait(.1);
                Press(7419, hits: 0);
                Assert.That(System.Numerics.Vector3.Distance(player.Position, anchor), Is.LessThan(.01f));
                break;
            case "SMN":
                Press(3579, cast: true);
                Press(16508);
                Resource("AETHERFLOW", 2);
                Status(2701, true);
                Press(7426);
                Status(2701, false);
                Press(sync ? 181u : 36990u);
                Resource("AETHERFLOW", 1);
                break;
            case "RDM":
                Press(37004, cast: true);
                Status(1249, true);
                Press(25855);
                Status(1249, false);
                Assert.That(Select(25855).CastSeconds, Is.Positive);
                break;
            case "PCT":
                Press(34650, cast: true);
                Status(3675, true);
                Press(34650, cast: true, replacement: 34651);
                Status(3675, false);
                Status(3676, true);
                Press(34650, cast: true, replacement: 34652);
                Status(3676, false);
                Resource("PALETTE_GAUGE", 25);
                Assert.That(Select(34650).ActionId, Is.EqualTo(34650));
                Press(34675, hits: 0);
                var painted = player.Position;
                bool Inspired() => model.Snapshot.GetProperty("resources").EnumerateArray().Single(r =>
                    r.GetProperty("key").ValueEquals("INSPIRATION")).GetProperty("enabled").GetBoolean();
                Assert.That(Inspired(), Is.True);
                player.SetPosition(painted + new System.Numerics.Vector3(9, 0, 0));
                Wait(.2);
                Assert.That(Inspired(), Is.False);
                Assert.That(model.TryGetGroundCenter("INSPIRATION", out _), Is.True);
                player.SetPosition(painted);
                Wait(.2);
                Assert.That(Inspired(), Is.True);
                break;
            default: throw new AssertionException($"Missing manual sequence for {key}");
        }
        // Exercise movement through actual manual selection, without relying on AI walk orders.
        void Move(uint button, float distance, bool damage = false, bool enemy = false)
        {
            var before = player.Position;
            Press(button, hits: damage ? 1 : 0, enemy: enemy);
            Assert.That(Vector3.Distance(before, player.Position), Is.EqualTo(distance).Within(.02), $"{key} {button} movement");
        }
        switch (key)
        {
            case "NIN": Move(2262, 6); break;
            case "WHM": Move(37008, 15); break;
            case "PCT": Move(34684, 15); break;
            case "DNC": Move(16010, 10); break;
            case "DRG": Move(94, 15); break;
            case "BRD": Move(112, 10, enemy: true); break;
            case "RDM": Move(7515, 15, damage: true); break;
            case "SAM": Move(7493, 10, damage: true); break;
        }
        uint closer = key switch
        {
            "PLD" => 16461, "WAR" => 7386, "DRK" => 36926, "GNB" => 36934,
            "DRG" => 36951, "SGE" => 24295, "VPR" => 34646, "RDM" => 7506, "SAM" => 7492, _ => 0
        };
        if (closer != 0)
        {
            player.SetPosition(dummy.Position + Vector3.UnitX * 9);
            Wait(.1);
            Move(closer, 9 - player.HitboxRadius - dummy.HitboxRadius, key is "PLD" or "WAR" or "RDM" or "SAM", true);
            Assert.That(Vector3.Distance(player.Position, dummy.Position), Is.EqualTo(player.HitboxRadius + dummy.HitboxRadius).Within(.02));
        }
    }
}
