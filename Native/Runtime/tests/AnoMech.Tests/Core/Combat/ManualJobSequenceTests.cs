using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using FFXIVClientStructs.FFXIV.Client.Game;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("PLD")] [TestCase("DRK")] [TestCase("AST")] [TestCase("SCH")]
    [TestCase("NIN")] [TestCase("RPR")] [TestCase("SAM")] [TestCase("MNK")] [TestCase("VPR")]
    [TestCase("WAR")] [TestCase("GNB")] [TestCase("DRG")] [TestCase("MCH")] [TestCase("DNC")] [TestCase("RDM")]
    public void DragonsongManualJobSequence(string job)
    {
        var hits = new List<CombatResolutionResult>();
        var model = PrepareP1AreaPlayer(job, selectedDsr90: true, synced90Settlement: hits.Add);
        try
        {
            model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P1"));
            boss.SetPosition(new Vector3(1, 0, 0));
            var tickPlayer = typeof(ClientCombatRuntime).GetMethod("AdvanceForPlayerInput", Private)!
                .CreateDelegate<Action<double>>(runtime);
            void Advance(float seconds)
            {
                for (; seconds > .00001f; seconds -= .05f)
                {
                    fake.Frame(Math.Min(.05f, seconds), game.Tick);
                    tickPlayer(game.World.Events.Elapsed);
                }
            }
            ManualJobSequence.Check(job, model, fake, game.Player!, boss, hits, Advance,
                action => Assert.That(runtime.BeginPlayerModelInput(action, true, () => { }), Is.True),
                action => runtime.CompletePlayerModelInput(action, () => { }));
        }
        finally { DisposeP1AreaPlayer(model); }
    }
}

public sealed partial class FruPartyCombatTests
{
    [TestCase("PLD")] [TestCase("DRK")] [TestCase("AST")] [TestCase("SCH")]
    [TestCase("NIN")] [TestCase("RPR")] [TestCase("SAM")] [TestCase("MNK")] [TestCase("VPR")]
    [TestCase("WAR")] [TestCase("GNB")] [TestCase("DRG")] [TestCase("MCH")] [TestCase("DNC")] [TestCase("RDM")]
    public void EdenManualJobSequence(string job)
    {
        var fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = (byte)CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId;
        fake.BattleCharas.Player.Level = 100;
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var arena = new Training();
        game.StartScenario(new(arena, FruRecordedParty.Create(), null, 0, 1079));
        fake.Frame(.04f, game.Tick);
        var driver = FruPartyCombat.Of(game)!;
        foreach (var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>()) npc.AiEnabled = false;
        var player = game.Player!;
        player.SetPosition(arena.Boss.Position);
        void Advance(float seconds)
        {
            for (; seconds > .00001f; seconds -= .05f) fake.Frame(Math.Min(.05f, seconds), game.Tick);
        }
        var hits = new List<CombatResolutionResult>();
        driver.ObserveSettlement = hits.Add;
        ManualJobSequence.Check(job, driver.Model(player)!, fake, player, arena.Boss, hits, Advance,
            action => driver.AcceptPlayer(action), driver.ReleasePlayer);
    }
}

internal static class ManualJobSequence
{
    internal static unsafe void Check(string job, CombatJobModelBridge model, FakeGame fake, SimPlayer player,
        SimEnemy boss, List<CombatResolutionResult> hits, Action<float> advance, Action<PlayerAction> accept,
        Func<PlayerAction, PlayerActionResponseDisposition> release)
    {
        var level = model.Snapshot.GetProperty("level").GetInt32();
        JobGaugeManager Gauge()
        {
            JobGaugeManager gauge = default;
            SourceJobGaugeMirror.Project(&gauge, player.Proxy!.ClassJob, model.Snapshot, localGaugeProfile: model.LocalGaugeProfile);
            return gauge;
        }
        ushort sequence = 700;
        void Use(uint id, bool self = false, bool? continuation = null, bool queued = false, float? queueNext = null)
        {
            var target = self ? player.GameObjectId.Id : boss.GameObjectId.Id;
            ++sequence;
            // Party models can sleep between batches. Admission advances the requesting
            // actor to the current world time before reading an instant's queue delay.
            if (queued) accept(new(PlayerActionStep.Resolved, ActionType.Action, id, target, SourceSequence: sequence));
            var skill = model.SelectManualAction(id, allowQueue: queued);
            Assert.That(skill, Is.Not.Null, () => $"Button {id} {model.Actions(id).FirstOrDefault()?.Availability} {model.Failure}");
            Assert.That(skill!.Ready, Is.EqualTo(!queued), $"Queue window for {id}");
            var start = hits.Count;
            // A Chaotic Spring tick shares the action ID but has no direct action sequence.
            int Impacts() => hits.Skip(start).Count(h => h.GlobalSequence != 0 && h.ActionId == skill.ActionId && h.SourceEntityId == player.EntityId &&
                h.TargetEntityId == boss.EntityId && h.State == "applied" && h.AppliedDelta > 0);
            var cast = skill!.CastSeconds;
            var input = new PlayerAction(cast > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
                ActionType.Action, id, target, cast, sequence);
            if (!queued) accept(input);
            if (cast > 0) advance(cast + .1f);
            Assert.That(release(input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 }),
                Is.EqualTo(PlayerActionResponseDisposition.Owned), () => $"Button {id} {model.Failure} {model.UnsupportedActionReason} {model.SummonReason}");
            int Responses() => fake.BattleCharas.ActionEffects.Count(e => e.Source == player.EntityId &&
                e.Effect.ActionId == skill.ActionId && e.Effect.SourceSequence == sequence);
            if (id == 3606)
            {
                Assert.That(player.FindStatus(841, player.GameObjectId), Is.Not.Null, "Lightspeed on release");
                Assert.That(fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId == 841), Is.True, "Native Lightspeed on release");
                Assert.That(model.ActionByKey("FALL_MALEFIC")!.CastSeconds, Is.Zero);
                var (bindings, warnings) = SourceRecastMirror.Bind([skill], _ => new(18, 71, 2, 2), party100: level == 100);
                var cd = SourceRecastMirror.Project(33, model.Snapshot, bindings, new RecastDetail[80], warnings, party100: level == 100);
                Assert.That(cd.Mapped, Does.Contain(18));
                Assert.That(cd.After[18].Total, Is.EqualTo(120).Within(.01));
                Assert.That(cd.After[18].Elapsed >= 60, Is.EqualTo(!self));
            }
            if (continuation.HasValue)
            {
                accept(input);
                release(input);
                if (queued)
                {
                    Assert.That(Responses(), Is.Zero, "No early response to a queued request");
                    var unlock = skill.Availability.GetProperty("timeTillAvailable").GetSingle();
                    // Straddle unlock by one client frame, ending half a millisecond
                    // after readiness. A fixed delay here would cost another frame.
                    advance(unlock - .016f);
                    Assert.That(Responses(), Is.Zero, $"No response before unlock for {id}");
                    advance(.0165f);
                    Assert.That(Responses(), Is.EqualTo(1), $"First frame after unlock for {id}");
                }
                Assert.That(Impacts(), Is.Zero, $"No premature damage from {id}");
                if (skill.ActionId == 16459)
                    Assert.That(fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId == 3019), Is.False, "Native Confiteor Ready consumed on release");
                if (skill.ActionId is 16459 or 25748 or 25749 or 25750)
                    Assert.That(Gauge().Paladin.ConfiteorComboStep, Is.EqualTo(skill.ActionId switch
                    {
                        16459 => 1, 25748 => 2, 25749 => 3, _ => 0
                    }), "Route on release");
                if (skill.ActionId == 36930)
                    Assert.That(fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId == 3836), Is.False, "Native Delirium consumed on release");
                Assert.That(Responses(), Is.EqualTo(1), $"Release {id} before impact");
                var packet = fake.BattleCharas.ActionEffects.Single(e => e.Source == player.EntityId &&
                    e.Effect.SourceSequence == sequence).Effect;
                // Job-specific routes preserve the ordinary combo. Their gauge drives the swap.
                if (skill.ActionId is not (16459 or 25748 or 25749 or 25750 or 16460 or 36918 or 36919 or 7392 or 36928 or 36929 or 36930
                    or 16146 or 16147 or 16150 or 36937 or 36938 or 36939))
                    Assert.That(packet.Targets!.SelectMany(t => t.Effects ?? []),
                        Does.Contain(ActionEffectEntry.ActionMarker(skill.ActionId, continuation.Value)), $"Combo marker {skill.ActionId}");
            }
            advance(queueNext.HasValue ? (float)CombatJobActionPolicy.GcdRemaining(model) - queueNext.Value : 2.7f);
            Assert.That(model.Faulted, Is.False, model.Failure);
            Assert.That(Responses(), Is.EqualTo(1), $"Native confirmation for {id}");
            if (continuation.HasValue) Assert.That(Impacts(), Is.EqualTo(1), $"One hit for {id}");
        }
        void Chain(params uint[] buttons)
        {
            // Alternate the beginning and end of the native queue window on consecutive GCDs.
            for (var i = 0; i < buttons.Length; ++i)
                Use(buttons[i], continuation: job != "MNK" && i > 0, queued: i > 0,
                    queueNext: i == buttons.Length - 1 ? null : i % 2 == 0 ? .45f : .075f);
        }
        switch (job)
        {
            case "WAR": Chain(31, 37, 42); break;
            case "GNB":
                Chain(16137, 16139, 16145);
                Chain(16146, 16147, 16150);
                Assert.That(Gauge().Gunbreaker.AmmoComboStep, Is.Zero);
                if (level == 100)
                {
                    Use(16164);
                    Chain(36937, 36938, 36939);
                    Assert.That(Gauge().Gunbreaker.AmmoComboStep, Is.Zero);
                }
                break;
            case "DRG": Chain(75, level == 90 ? 87u : 36955u, 25772); break;
            case "MCH":
                Chain(7411, 7412, 7413);
                Use(2887);
                Assert.That(boss.FindStatus(860, player.GameObjectId), Is.Not.Null);
                Assert.That(player.FindStatus(860, player.GameObjectId), Is.Null);
                Use(16498, continuation: false);
                Use(16500, continuation: false);
                Use(25788, continuation: false);
                Assert.That(boss.FindStatus(860, player.GameObjectId), Is.Null);
                Assert.That(model.LocalCommandPet, Is.Null);
                Assert.That(model.SelectManualAction(16502), Is.Null);
                Use(16501, self: true);
                advance(4);
                var queen = model.LocalCommandPet;
                Assert.That(queen, Is.EqualTo(model.Summons.Single()), model.SummonReason);
                Assert.That(queen!.PetRow, Is.EqualTo(18));
                Assert.That(model.SelectManualAction(7415)?.ActionId, Is.EqualTo(16502));
                Use(16502, self: true);
                Assert.That(model.LocalCommandPet, Is.Null);
                Assert.That(model.SelectManualAction(16502), Is.Null);
                Assert.That(model.Summons.Single().Pawn, Is.EqualTo(queen.Pawn));
                Assert.That(hits.Where(h => h.NativeEmitterEntityId == queen.Pawn!.EntityId && h.State == "applied")
                    .Select(h => h.ActionId), Is.EqualTo(new uint[] { 17206, 16503, 25787 }));
                break;
            case "DNC":
                Chain(15989, 15990);
                Chain(15993, 15994);
                break;
            case "RDM":
                Use(37004);
                Use(7521, self: true);
                Chain(45960, 45961, 45962);
                break;
            case "NIN":
            case "RPR":
            case "SAM":
            case "MNK":
            case "VPR":
                var chain = job switch
                {
                    "NIN" => new uint[] { 2240, 2242, 2255 },
                    "RPR" => [24373, 24374, 24375],
                    "VPR" => [34606, 34608, 34610],
                    "MNK" => level == 90 ? [53, 54, 56] : [36945, 36946, 36947],
                    _ => [level == 90 ? 7477u : 36963u, 7478, 7481]
                };
                Chain(chain);
                break;
            case "PLD":
                Use(23);
                Assert.That(boss.FindStatus(248, player.GameObjectId)?.RemainingTime, Is.InRange(12f, 15f));
                Assert.That(player.FindStatus(248, player.GameObjectId), Is.Null);
                Use(level == 90 ? 7383u : 36921u);
                foreach (var (action, step) in new (uint, int)[] { (16459, 1), (25748, 2), (25749, 3), (25750, 0) })
                {
                    Assert.That(model.SelectManualAction(16459)?.ActionId, Is.EqualTo(action));
                    Use(action == 25748 ? 16459u : action, continuation: action != 16459,
                        queued: action != 16459, queueNext: action == 25750 ? null : .25f);
                    Assert.That(Gauge().Paladin.ConfiteorComboStep, Is.EqualTo(step));
                    Assert.That(Gauge().Paladin.ConfiteorComboTimer > 0, Is.EqualTo(step > 0));
                    Assert.That(model.Resource("CONFITEOR_READY"), Is.Zero);
                    Assert.That(player.FindStatus(3019, player.GameObjectId), Is.Null);
                    if (action != 16459) Assert.That(model.SelectManualAction(action), Is.Null, $"Stale blade {action}");
                }
                Assert.That(hits.Any(h => h.ActionId == 23 && h.SourceEntityId == player.EntityId &&
                    h.FormulaRevision == CombatPeriodicSettlement.DamageRevision && h.AppliedDelta > 0), Is.True);
                var finished = hits.Count;
                foreach (var id in new uint[] { 16459, 25748, 25749, 25750 })
                {
                    Assert.That(model.SelectManualAction(id), Is.Null, $"Finished chain {id}");
                    var stale = new PlayerAction(PlayerActionStep.Resolved, ActionType.Action, id, boss.GameObjectId.Id, SourceSequence: ++sequence);
                    accept(stale);
                    release(stale);
                    Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == player.EntityId && e.Effect.SourceSequence == sequence), Is.False);
                }
                advance(1);
                Assert.That(hits.Skip(finished).Any(h => h.SourceEntityId == player.EntityId && h.ActionId is 16459 or 25748 or 25749 or 25750), Is.False);
                if (level == 100)
                {
                    Assert.That(player.FindStatus(3831, player.GameObjectId), Is.Not.Null);
                    Use(36922);
                    Assert.That(player.FindStatus(3831, player.GameObjectId), Is.Null);
                    Assert.That(model.SelectManualAction(36922), Is.Null);
                }
                else
                {
                    Assert.That(player.FindStatus(3831, player.GameObjectId), Is.Null);
                    Assert.That(model.SelectManualAction(36922), Is.Null);
                }
                Chain(9, 15, 3539);
                foreach (var (action, status) in new (uint, ushort)[] { (16460, 1902), (36918, 3827), (36919, 3828) })
                {
                    Assert.That(model.SelectManualAction(16460)?.ActionId, Is.EqualTo(action));
                    Assert.That(player.FindStatus(status, player.GameObjectId), Is.Not.Null);
                    Use(16460, continuation: false);
                    Assert.That(player.FindStatus(status, player.GameObjectId), Is.Null);
                }
                foreach (var id in new uint[] { 16460, 36918, 36919 }) Assert.That(model.SelectManualAction(id), Is.Null);
                break;
            case "DRK":
                Use(16470);
                Assert.That(model.Resource("BLOOD_GAUGE"), Is.Zero);
                Use(7390, self: true);
                ushort delirium = level < 96 ? (ushort)1972 : (ushort)3836;
                Assert.That(player.FindStatus(delirium, player.GameObjectId), Is.Not.Null);
                Assert.That(fake.BattleCharas.Player.Statuses.Values.Where(s => s.StatusId is 1972 or 3836)
                    .Select(s => s.StatusId), Is.EqualTo(new[] { delirium }));
                for (var i = 0; i < 3; i++)
                {
                    uint id = level == 90 ? 7392u : 36928u + (uint)i;
                    Assert.That(model.SelectManualAction(7392)?.ActionId, Is.EqualTo(id));
                    var mana = model.Resource("MANA");
                    Use(id, continuation: i > 0);
                    Assert.That(model.Resource("BLOOD_GAUGE"), Is.EqualTo(10 * (i + 1)));
                    Assert.That(model.Resource("MANA"), Is.GreaterThanOrEqualTo(Math.Min(10000m, mana + 600m)));
                    Assert.That(model.Resource("DELIRIUM"), Is.EqualTo(2 - i));
                    Assert.That(Gauge().DarkKnight.DeliriumStep, Is.EqualTo(level == 90 ? 0 : (i + 1) % 3));
                }
                Assert.That(model.SelectManualAction(7392), Is.Null);
                Assert.That(player.FindStatus(delirium, player.GameObjectId), Is.Null);
                Assert.That(fake.BattleCharas.Player.Statuses.Values.Any(s => s.StatusId is 1972 or 3836), Is.False);
                Chain(3617, 3623, 3632);
                break;
            case "AST":
                int Cast(uint action, int native = 1500) => model.LightspeedCastMilliseconds(player, action, native);
                Assert.That(Cast(25871), Is.EqualTo(1500));
                var normalRaise = model.ActionByKey("ASCEND")!.CastSeconds;
                Use(3606);
                Assert.That(player.FindStatus(841, player.GameObjectId), Is.Not.Null);
                Assert.That(Cast(3596), Is.Zero, "Base Malefic button");
                Assert.That(Cast(3594), Is.Zero, "Benefic");
                Assert.That(Cast(3606), Is.EqualTo(1500), "Ability");
                Assert.That(Cast(999999), Is.EqualTo(1500), "Unowned action");
                var raise = model.ActionByKey("ASCEND")!;
                Assert.That(raise.CastSeconds, Is.InRange(.1f, normalRaise - 1));
                Assert.That(Cast(raise.ActionId, 8000), Is.EqualTo(Math.Round(raise.CastSeconds * 1000)));
                Assert.That(Cast(raise.ActionId, 0), Is.Zero, "Native instant");
                Assert.That(Cast(raise.ActionId, 4000), Is.EqualTo(4000), "No second reduction");
                for (var i = 0; i < 2; i++)
                {
                    var malefic = model.ActionByKey("FALL_MALEFIC")!;
                    Assert.That(malefic.CastSeconds, Is.Zero);
                    Assert.That(Cast(malefic.ActionId), Is.Zero);
                    Use(malefic.ActionId);
                }
                advance(8);
                Assert.That(player.FindStatus(841, player.GameObjectId), Is.Null);
                Assert.That(Cast(25871), Is.EqualTo(1500));
                Assert.That(model.ActionByKey("FALL_MALEFIC")!.CastSeconds, Is.Positive);
                Use(3606, self: true);
                Assert.That(model.SelectManualAction(3606), Is.Null);
                Assert.That(model.ActionByKey("FALL_MALEFIC")!.CastSeconds, Is.Zero);
                Assert.That(Cast(25871), Is.Zero);
                player.RemoveStatus(841, player.GameObjectId);
                Assert.That(Cast(25871), Is.EqualTo(1500), "Lost status before next model tick");
                break;
            case "SCH":
                Use(17215, self: true);
                Assert.That(model.Summons.Single().State, Is.EqualTo("ready"), model.SummonReason);
                Assert.That(model.Summons.Single().PetRow, Is.EqualTo(6));
                Assert.That(model.LocalCommandPet, Is.EqualTo(model.Summons.Single()));
                var eos = model.Summons.Single().Pawn!.EntityId;
                Use(16537, self: true);
                Assert.That(fake.BattleCharas.ActionEffects.Any(e => e.Source == eos && e.Effect.ActionId == 803), Is.True, model.PetCommandReason);
                Use(16545, self: true);
                Assert.That(model.Summons.Single().State, Is.EqualTo("ready"), model.SummonReason);
                Assert.That(model.Summons.Single().PetRow, Is.EqualTo(15));
                Assert.That(model.LocalCommandPet, Is.EqualTo(model.Summons.Single()));
                var seraph = model.Summons.Single().Pawn!.EntityId;
                Use(16546, self: true);
                Assert.That(hits.Any(h => h.ActionId == 16547 && h.NativeEmitterEntityId == seraph && h.State == "applied"), Is.True, model.PetCommandReason);
                break;
        }
    }
}
