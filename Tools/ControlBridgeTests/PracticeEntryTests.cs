using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public sealed class PracticeEntryTests
{
    private static DutyInfo Duty(string id, params string[] phases) => new()
    {
        id = id, available = true,
        phases = phases.Select(p => new PhaseInfo { id = p, name = p, available = true }).ToArray()
    };

    [Test]
    public void CustomSeedUsesPublishedOpeningAndRecognizesOlderHalfPhaseLabels()
    {
        const string saved = "FruEncounterScenario.ResumePractice";
        var duty = Duty("fru", "FruEncounterScenario.P2", "FruEncounterScenario.Ice", saved);
        duty.phases[2].name = "继续上次进度 · P2.5 冰晶转场·阶段练习";
        Assert.That(PracticeEntry.WithCustomSeed(duty, saved), Is.EqualTo("FruEncounterScenario.Ice"));
        duty.phases[2].resumePhaseId = "FruEncounterScenario.P2";
        Assert.That(PracticeEntry.WithCustomSeed(duty, saved), Is.EqualTo("FruEncounterScenario.P2"));
        duty.phases[0].available = false;
        Assert.That(PracticeEntry.WithCustomSeed(duty, saved), Is.EqualTo(saved));
        Assert.That(PracticeEntry.WithCustomSeed(duty, "FruEncounterScenario.Ice"), Is.EqualTo("FruEncounterScenario.Ice"));
    }

    [Test]
    public void BothPickersUseOnlyAvailableOpeningsAndSeparateResume()
    {
        var duty = Duty("dragonsong", "DragonsongP1KnightsScenario", "DragonsongP7Scenario",
            "DragonsongRun.ResumePractice", "DragonsongRun", "DragonsongP2UltimateEndScenario",
            "DragonsongThordanCheckpoint", "DragonsongP4EyesScenario");
        duty.phases[^1].available = false;
        var entries = PracticeEntry.Available(duty);
        Assert.That(entries.Select(e => e.Id), Is.EqualTo(new[] { "DragonsongRun", "DragonsongThordanCheckpoint",
            "DragonsongP7Scenario", "DragonsongRun.ResumePractice" }));
        Assert.That(entries.Take(3).All(e => e.Group == PracticeEntry.OpeningGroup), Is.True);
        Assert.That(entries.Last().Group, Is.EqualTo(PracticeEntry.ResumeGroup));
        Assert.That(PracticeEntry.Selected(entries, "DragonsongP1KnightsScenario"), Is.SameAs(entries[0]));
        Assert.That(PracticeEntry.Selected(entries, "DragonsongP2UltimateEndScenario"), Is.Null);
        Assert.That(PracticeEntry.ForStage("dragonsong", "P2"), Is.SameAs(entries[1]));
        duty.available = false;
        Assert.That(PracticeEntry.Available(duty), Is.Empty);
    }

    [Test]
    public void EdenFiltersInternalBlocksAndTrainingRetainsItsOwnChoices()
    {
        var eden = Duty("fru", "FruEncounterScenario.Ice", "FruEncounterScenario.P2", "FruEncounterScenario",
            "FruEncounterScenario.P3", "FruEncounterScenario.debug", "FruEncounterScenario.ResumePractice");
        eden.phases[^1].name = "继续上次进度 · P3 开场·阶段验证";
        var entries = PracticeEntry.Available(eden);
        Assert.That(entries.Select(e => e.Label), Is.EqualTo(new[] { "P1 绝命战士", "P2 希瓦·米特隆",
            "P2.5 冰晶转场", "P3 暗之巫女", "继续上次进度 · P3 开场" }));
        Assert.That(PracticeEntry.ForStage("fru", "Oracle of Darkness"), Is.SameAs(entries[3]));
        Assert.That(PracticeEntry.Available(Duty("training", "dummies5", "dummies1")).Select(e => e.Label),
            Is.EqualTo(new[] { "dummies5", "dummies1" }));
        Assert.That(PracticeEntry.Available(null), Is.Empty);
    }

    [Test]
    public void OmegaKeepsBothPublishedRoutesAndNeverInfersOneFromThePhaseNumber()
    {
        const string stack = "TopRun.P1.StackChasesFire";
        const string fire = "TopRun.P1.FireChasesStack";
        var duty = Duty("top", "TopRun.P1.ProgramLoop", stack, fire, "TopRun.P6.AlphaOmega", "hidden");
        duty.phases[1].name = "P1 从头 · 分摊追火";
        duty.phases[2].name = "P1 从头 · 火追分摊";
        duty.phases[^1].available = false;
        var available = PracticeEntry.Available(duty);
        Assert.That(available.Select(p => p.Id), Is.EqualTo(duty.phases.Take(4).Select(p => p.id)));
        Assert.That(PracticeEntry.Selected(available, stack)?.Label, Is.EqualTo(duty.phases[1].name));
        Assert.That(PracticeEntry.Selected(available, fire)?.Label, Is.EqualTo(duty.phases[2].name));
        Assert.That(PracticeEntry.ForStage("top", "P1"), Is.Null);
        Assert.That(PracticeEntry.WithCustomSeed(duty, fire), Is.EqualTo(fire));
    }

    [Test]
    public void RepeatedPollingNeverOverwritesPendingEdits()
    {
        var selection = new PracticeEntrySelection();
        var state = new RuntimeSnapshot { runtimeId = "a", dutyId = "dragonsong" };
        Assert.That(selection.Observe(state), Is.False);
        state.phaseId = "DragonsongRun";
        Assert.That(selection.Observe(state), Is.True);
        ++state.generation;
        Assert.That(selection.Observe(state), Is.False);
        state.phaseId = "DragonsongThordanCheckpoint";
        Assert.That(selection.Observe(state), Is.True);
        state.runtimeId = "b";
        Assert.That(selection.Observe(state), Is.True);
        Assert.That(selection.Observe(null), Is.False);
        Assert.That(selection.Observe(state), Is.True);
    }
}
