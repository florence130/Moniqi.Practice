using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private sealed record DummyInput(double At, string Key, uint Action, string Kind, double Cast,
        double GcdRemaining, double GcdDelay, ushort Sequence, Dictionary<string, decimal> Resources, double ThunderRemaining);
    private sealed record GenericPolicyMeasure(int Gcds, double MaxGcdDelay, ulong Damage);

    private GenericPolicyMeasure MeasureGenericPolicy(string job, bool gcdAware)
    {
        var observed = new ObserveTransport(transport);
        var model = PlayerPolicyModel(job, observed);
        var nextGcd = 0d;
        var gcds = 0;
        var maxDelay = 0d;
        var hp = enemy.Health;
        for (var tick = 0; tick < 600; tick++)
        {
            var now = model.Snapshot.GetProperty("time").GetDouble();
            var action = gcdAware
                ? CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target, model.NativeMetadata)
                : CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata);
            if (action != null)
            {
                if (action.Kind != "ability")
                {
                    gcds++;
                    maxDelay = Math.Max(maxDelay, Math.Max(0, now - nextGcd));
                }
                AcceptPlayerPolicyAction(model, action, (ushort)(tick + 1));
                if (action.Kind != "ability") nextGcd = now + P1OriginalGcdRemaining(model);
            }
            model.Advance(.1, false);
            Assert.That(model.Faulted, Is.False, model.Failure);
        }
        model.Dispose();
        return new(gcds, maxDelay, hp - enemy.Health);
    }

    [TestCase("WHM")]
    [TestCase("SCH")]
    public void Selected90GenericPolicyImprovesGcdCadenceAgainstTheLegacyAbilityFirstOrder(string job)
    {
        var legacy = MeasureGenericPolicy(job, gcdAware: false);
        var optimized = MeasureGenericPolicy(job, gcdAware: true);
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { Job = job, Legacy = legacy, Optimized = optimized }));
        Assert.That(optimized.Gcds, Is.GreaterThanOrEqualTo(legacy.Gcds), job);
        Assert.That(optimized.MaxGcdDelay, Is.LessThanOrEqualTo(legacy.MaxGcdDelay + .05), job);
        Assert.That(optimized.Damage, Is.GreaterThanOrEqualTo(legacy.Damage), job);
    }

    [TestCase("WAR", "Never")][TestCase("PLD", "Never")][TestCase("WHM", "Never")][TestCase("SCH", "Never")]
    [TestCase("DRG", "Never")][TestCase("BRD", "Never")][TestCase("BLM", "Never")]
    [TestCase("BRD", "RNG")][TestCase("BLM", "RNG")]
    [TestCase("DRG", "Fixed")]
    public void SelectedRaidRotationDummy(string job, string procMode)
    {
        const double duration = 180, frame = .1;
        var observed = new ObserveTransport(transport);
        var model = procMode == "Fixed" ? P1LifeSurgeModel(observed) : PlayerPolicyModel(job, observed, procMode: procMode);
        var plan = procMode == "Fixed" ? P1FixedObservedPlan(model) : null;
        var inputs = new List<DummyInput>();
        var stalls = new List<object>();
        var resources = new[] { "MANA", "BEAST_GAUGE", "SURGING_TEMPEST", "STORM_COMBO", "INNER_RELEASE", "NASCENT_CHAOS", "REQUIESCAT", "DIVINE_MIGHT",
            "AETHERFLOW", "SOUL_VOICE", "ASTRAL_FIRE", "UMBRAL_ICE", "UMBRAL_HEART", "PARADOX", "FIRESTARTER", "POWER_SURGE", "DRG_CHAOS_COMBO_TRACKER", "DRG_HEAVENS_COMBO_TRACKER" };
        var hp = enemy.Health;
        double gcdDue = 0, stalled = 0, tempestMissing = 0;
        var tempestStarted = false;
        ushort sequence = 0;
        for (var tick = 0; tick < duration / frame; tick++)
        {
            var now = model.Snapshot.GetProperty("time").GetDouble();
            if (job == "WAR")
            {
                if (model.Resource("SURGING_TEMPEST") > 0) tempestStarted = true;
                else if (tempestStarted) tempestMissing += frame;
            }
            var remaining = P1OriginalGcdRemaining(model);
            CombatDragonsong90DragoonPlan.Entry? entry = null;
            var action = plan == null ? P1Action(model, 2)
                : P1FixedDragoonChoice(model, plan, now, out entry, raidBuff: model.Resource("BATTLE_LITANY") > 0);
            if (plan != null && now >= 6 && now < 10 && remaining >= .75 && model.Actions(3557)
                .FirstOrDefault(a => a.Key == "BATTLE_LITANY" && a.Ready) is { } litany)
            { action = litany; entry = null; }
            action = CombatDragonsongP1Offense.SelectUtility(model, target, action,
                id => P1Metadata(model, id), _ => true, _ => true, true) ?? action;
            if (action != null)
            {
                var before = model.Snapshot.GetProperty("resources").EnumerateArray()
                    .Where(r => resources.Contains(r.GetProperty("key").GetString()))
                    .ToDictionary(r => r.GetProperty("key").GetString()!, r => r.GetProperty("value").GetDecimal());
                var delay = action.Kind == "ability" ? 0 : Math.Max(0, now - gcdDue);
                inputs.Add(new(now, action.Key, action.ActionId, action.Kind, action.CastSeconds,
                    remaining, delay, ++sequence, before, job == "BLM" ? model.HostileEffectRemaining("THUNDER_III", target) : 0));
                if (entry != null) Assert.That(plan!.Reserve(entry, now), Is.True);
                AcceptPlayerPolicyAction(model, action, sequence);
                if (entry != null)
                {
                    var origin = "player-policy-" + sequence;
                    plan!.Submitted(entry, origin, true, () => model.HasConfirmedPlannedInput(origin), () => model.Faulted);
                }
                if (action.Kind != "ability") gcdDue = now + Math.Max(P1OriginalGcdRemaining(model), action.CastSeconds);
                stalled = 0;
            }
            else if (remaining <= .00001 && CombatDragonsong90ActionPolicy.SourceCanAct(model))
            {
                stalled += frame;
                if (stalled > .25 && stalled < .35)
                    stalls.Add(new { At = now, State = model.Snapshot,
                        Actions = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, CombatJobActionPolicy.Priority(job)) });
            }
            else stalled = 0;
            model.Advance(frame, false);
            Assert.That(model.Faulted, Is.False, model.Failure);
        }
        var measuredDamage = hp - enemy.Health;
        model.Advance(5, false);
        plan?.Refresh(duration + 5);
        var report = new
        {
            Schema = "moniqi-selected90-dummy-v2", Job = job, Duration = duration, Frame = frame,
            Scope = "Offline single stationary target; selected source policy, native metadata and owned HP settlement. No autos, external party buffs, encounter holds, native bar or movement. Preset stats; Fixed uses independent numerical90 DRG.",
            ProcMode = procMode, Seed = "moniqi-rotation-preflight-v1", Damage = measuredDamage, Dps = measuredDamage / duration,
            SettlementTailSeconds = 5, SettledDamage = hp - enemy.Health,
            Inputs = inputs, Stalls = stalls,
            Actions = inputs.GroupBy(i => i.Key).Select(g => new { Key = g.Key, Count = g.Count(), First = g.First().At, Last = g.Last().At }),
            DamageActions = results.Where(r => r.State == "applied" && r.AppliedDelta > 0 && r.TargetEntityId == target.EntityId && r.HealthAfter < r.HealthBefore)
                .GroupBy(r => r.ActionId).Select(g => new { Action = g.Key, Count = g.Count(), Amount = g.Sum(r => (long)r.AppliedDelta) }),
            MaxGcdDelay = inputs.Where(i => i.Kind != "ability").Max(i => i.GcdDelay),
            Fault = model.Failure,
            TempestMissingSeconds = tempestMissing,
            Plan = plan?.Entries.Select(e => new { e.Step.Id, e.Step.ReferenceAt, State = e.State.ToString(), e.SourceSequence, e.SubmittedAt, e.Reason, e.LastSlot }),
        };
        var folder = Environment.GetEnvironmentVariable("MONIQI_ROTATION_REPORT_DIR") ?? TestContext.CurrentContext.WorkDirectory;
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "dummy-" + job + "-" + procMode + ".json");
        File.WriteAllText(path, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        TestContext.AddTestAttachment(path, "Selected level90 rotation trace");
        TestContext.Out.WriteLine(JsonSerializer.Serialize(new { job, report.Damage, report.Dps, report.MaxGcdDelay, Inputs = inputs.Count, Stalls = stalls.Count }));
        Assert.That(inputs.Count(i => i.Kind != "ability"), Is.GreaterThan(35), "A sustained loop must keep admitting original offensive GCDs.");
        Assert.That(hp - enemy.Health, Is.GreaterThan(0), "Inputs alone do not prove damage settlement.");
        Assert.That(stalls, Is.Empty, "A ready source with a ready GCD must not stall on a stationary reachable dummy; see trace.");
        Assert.That(report.MaxGcdDelay, Is.LessThan(.85), "Avoid chained ability locks over an available offensive GCD.");
        if (job == "WAR")
        {
            Assert.That(tempestMissing, Is.Zero, "Maintain the original damage buff after its first grant.");
            Assert.That(inputs.First(i => i.Key == "STORMS_EYE").At, Is.LessThan(8));
            Assert.That(inputs.Where(i => i.Key == "INNER_RELEASE").All(i => i.Resources["SURGING_TEMPEST"] > 0), Is.True);
            Assert.That(inputs.Where(i => i.Key == "INFURIATE").All(i => i.Resources["BEAST_GAUGE"] <= 50 &&
                i.Resources["NASCENT_CHAOS"] == 0 && i.Resources["INNER_RELEASE"] == 0), Is.True);
        }
        if (job == "BRD")
        {
            Assert.That(inputs.Count(i => i.Key == "CAUSTIC_BITE"), Is.EqualTo(1));
            Assert.That(inputs.Count(i => i.Key == "STORMBITE"), Is.EqualTo(1));
            Assert.That(inputs.Count(i => i.Key == "IRON_JAWS"), Is.GreaterThanOrEqualTo(3));
        }
        if (plan != null)
        {
            Assert.That(plan.Entries, Has.Count.EqualTo(34));
            Assert.That(plan.Entries.All(e => e.State == CombatDragonsong90DragoonPlan.State.CommandConfirmed &&
                e.SourceSequence != null && model.HasConfirmedPlannedInput(e.SourceSequence)), Is.True,
                "Every fixed opportunity needs its own original input and matching command receipt.");
        }
        if (job == "BLM")
        {
            Assert.That(inputs.Any(i => i.Key is "TRIPLECAST" or "SWIFTCAST"), Is.False,
                "Stationary short casts must not consume the movement budget on cooldown.");
            Assert.That(inputs.Where(i => i.Key == "THUNDER_III").All(i => i.ThunderRemaining < 3), Is.True);
            Assert.That(inputs.Any(i => i.Key == "THUNDER_III" && i.ThunderRemaining > 0), Is.True,
                "Refresh the actual target before expiry instead of waiting for the DoT to disappear.");
            var reentries = inputs.Where(i => i.Key == "FIRE_III").ToArray();
            Assert.That(reentries.Length, Is.GreaterThan(2));
            Assert.That(reentries.Skip(1).All(i => i.Resources["ASTRAL_FIRE"] == 1 && i.Resources["FIRESTARTER"] > 0), Is.True,
                "Retain the guaranteed Firestarter through ice and use it after the owned Transpose weave.");
            var line = new List<DummyInput>();
            foreach (var input in inputs)
            {
                if (input.Key is "FIRE_III" or "MANAFONT") line.Clear();
                line.Add(input);
                if (input.Key != "DESPAIR") continue;
                Assert.That(line.Count(i => i.Key == "FIRE_IV"), Is.EqualTo(6), "Each complete baseline fire line needs six original Fire IV casts.");
                Assert.That(line.Count(i => i.Key == "PARADOX"), Is.EqualTo(1), "The baseline line spends its actual fire Paradox once.");
            }
        }
    }
}
