using System;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests.Scenarios.Dsr;

// Not a pass/fail test: runs every phase headless with the bots' mechanic AI moving all eight seats and
// writes what fired when (cues) and which mechanic hit whom (failures), for auditing the timeline
// against log-derived references and finding where the party AI does not handle a mechanic.
// Run with --filter FullyQualifiedName~DsrAuditReport; output goes to MONIQI_AUDIT_OUT or the temp dir.
[Explicit]
public sealed class DsrAuditReport
{
    private const float Step = 0.05f;

    [Test]
    public void WriteHeadlessAudit()
    {
        var root = Environment.GetEnvironmentVariable("MONIQI_AUDIT_OUT") ?? Path.Combine(Path.GetTempPath(), "dsr-audit");
        Directory.CreateDirectory(root);
        var failures = new StringBuilder("seed\tphase\tat\tslot\trole\treason\n");
        var cues = new StringBuilder("phase\tat\taid\tkind\tactor\tlabel\ttarget\n");
        foreach (var seed in new[] { 1, 2, 3 })
            foreach (var phase in Enum.GetValues<Rules.Phase>())
            {
                var encounter = new Rules.DsrEncounter(seed) { TrainingAssist = false, ProtectedPractice = true, EnableNominalAutoAttacks = false, EnableNominalRescueDamage = false };
                encounter.SelectPhase(phase);
                encounter.SetPaused(false);
                var end = encounter.TotalPhaseDuration + 5;
                while (encounter.Time < end && !encounter.Cleared && !encounter.Paused)
                {
                    // The goals the in-game bots navigate to (DsrScenario feeds DsrMechanicAi the same way).
                    var goals = AnoMech.Scenarios.Dsr.DsrMechanicAi.Plan(encounter);
                    for (var i = 0; i < 8; i++) encounter.Party[i].Goal = goals[i];
                    encounter.MoveTowardsGoals(Step);
                    encounter.Advance(Step);
                }
                foreach (var f in encounter.Failures)
                    failures.Append($"{seed}\t{phase}\t{f.At:0.00}\t{f.Slot}\t{(f.Slot >= 0 ? encounter.Party[f.Slot].Role : "")}\t{f.Reason}\n");
                if (seed == 1)
                    foreach (var c in encounter.Cues)
                        cues.Append($"{phase}\t{c.At:0.00}\t{c.ActionId}\t{c.Kind}\t{c.ActorKey}\t{c.Label}\t{c.TargetSlot}\n");
            }
        File.WriteAllText(Path.Combine(root, "headless-failures.tsv"), failures.ToString());
        File.WriteAllText(Path.Combine(root, "headless-cues.tsv"), cues.ToString());
        TestContext.Out.WriteLine("Audit written to " + root);
    }
}
