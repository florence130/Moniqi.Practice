using System.Text.Json;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrP6ContinuousRoleAuditTests
{
    [TestCase(1)] [TestCase(7)] [TestCase(19)] [TestCase(37)] [TestCase(73)]
    public void DiagnosticProtectedContinuousMovementRecordsActualMechanics(int seed)
    {
        var e = new Rules.DsrEncounter(seed) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        e.SelectPhase(Rules.Phase.P6Dragons); e.SetPaused(false);
        var snapshots = new List<object>();
        var failures = 0;
        var cues = 0;
        while (e.Time < 202 && e.Phase == Rules.Phase.P6Dragons && !e.Paused)
        {
            var goals = DsrMechanicAi.Plan(e);
            var roles = DsrRoleGoals.Plan(e);
            foreach (var p in e.Party.Where(p => p.Alive && p.PyreticUntil <= e.Time))
            {
                var offset = goals[p.Slot] - p.Position;
                e.MovePlayer(p.Slot, offset.Normalized * Math.Min(offset.Length, .9f));
                if (roles.Goals.TryGetValue(p.Slot, out var role) && role.Facing is { } facing) p.Facing = facing;
            }
            e.Advance(.15f);
            if (failures == e.Failures.Count && cues == e.Cues.Count) continue;
            snapshots.Add(new
            {
                time = e.Time,
                failures = e.Failures.Skip(failures).Select(f => new { f.At, f.Slot, f.Reason }).ToArray(),
                cues = e.Cues.Skip(cues).Select(c => new { c.ActionId, c.Kind, c.ActorKey, c.Label, c.TargetSlot, x = c.Position.X, y = c.Position.Y, c.ResolvedHitSlots }).ToArray(),
                party = e.Party.Select(p => new { p.Slot, x = p.Position.X, y = p.Position.Y, p.Element, p.Status, statuses = p.StatusStacks.Keys.ToArray(), p.PyreticUntil, p.AtonementUntil }).ToArray(),
                e.MortalVowHolder, e.MortalVowPasses
            });
            failures = e.Failures.Count; cues = e.Cues.Count;
        }
        var path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"p6-continuous-role-diagnostic-seed{seed}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { seed, mode = "protected diagnostic; no damage/job resolver; not a normal clear", time = e.Time, failures = e.Failures.Select(f => f.ToString()).ToArray(), snapshots }, new JsonSerializerOptions { WriteIndented = true }));
        TestContext.AddTestAttachment(path);
        TestContext.Out.WriteLine(string.Join("\n", e.Failures.Select(f => f.ToString())));
        Assert.That(e.Time, Is.GreaterThanOrEqualTo(201));
        Assert.That(e.Party.All(p => float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y)), Is.True);
        Assert.That(e.Cues.Any(c => c.ActionId == 27967 && c.Kind == "Resolve"), Is.True);
        Assert.That(e.Cues.Count(c => c.ActionId == 27974 && c.Kind == "Resolve"), Is.EqualTo(1));
        Assert.That(e.Cues.Count(c => c.ActionId == 27975 && c.Kind == "Resolve"), Is.EqualTo(3));
        Assert.That(e.Failures.Where(f => f.Reason.Contains("死亡轮回") || f.Reason.Contains("邪念之炎")), Is.Empty);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("挡线俯冲")), Is.Empty);
        Assert.That(e.Failures.Where(f => f.Reason.Contains("散开之炎") || f.Reason.Contains("缠绕之炎")), Is.Empty);
        Assert.That(e.MortalVowPasses, Is.EqualTo(4));
        Assert.That(e.Failures.Where(f => f.Reason.Contains("龙息") && !f.Reason.Contains("未减伤") || f.Reason.Contains("双发光")), Is.Empty);
        Assert.That(e.Failures.Where(f => !f.Reason.Contains("未减伤") && !f.Reason.Contains("狂暴时仍未击破")), Is.Empty,
            "Only unmodelled job mitigation and the no-DPS enrage are isolated from these actual positioning checks.");
        foreach (var slot in Enumerable.Range(2, 6))
        {
            Assert.That(e.Cues.Count(c => c.Kind == "Resolve" && c.ActionId == 27958 && c.At < 50 && c.ResolvedHitSlots.Contains(slot)), Is.EqualTo(1));
            Assert.That(e.Cues.Count(c => c.Kind == "Resolve" && c.ActionId == 27959 && c.At < 50 && c.ResolvedHitSlots.Contains(slot)), Is.EqualTo(1));
            Assert.That(e.Cues.Count(c => c.Kind == "Resolve" && c.ActionId is 27958 or 27959 && c.At > 150 && c.ResolvedHitSlots.Contains(slot)), Is.EqualTo(1));
        }
        Assert.That(e.Failures.Where(f => f.Reason.Contains("吐息分摊")), Is.Empty,
            "Both healer groups must assemble during the actual cast, including after earlier mechanics.");
    }
}
