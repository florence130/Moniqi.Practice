using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class NpcOrdinaryHealingTests
{
    private static NpcCombatPreset Preset(uint job) { Assert.That(NpcCombatPresets.TryGet(job,out var value),Is.True);return value!; }
    [TestCase(24u,135u,1000,2000)] [TestCase(28u,190u,400,1500)]
    public void ReviewedHealingUsesSpellSpeedActualCostAndOnlyCommitAdvances(uint job,uint action,int cost,int baseCast)
    {
        var preset=Preset(job) with { SpellSpeed=1200,SkillSpeed=400 };
        Assert.That(NpcHealingPolicy.TryGet(job,90,out var definition),Is.True);
        var state=new NpcOrdinaryState(); var plan=state.Prepare(preset,elapsedSeconds:5,healingAction:definition);
        Assert.That(plan.Supported,Is.True,plan.Reason); Assert.That(plan.HealingAction,Is.SameAs(definition));
        Assert.That(plan.ActionId,Is.EqualTo(action)); Assert.That(plan.ActionOverride!.ActionId,Is.EqualTo(action));
        Assert.That(plan.ManaCost,Is.EqualTo(cost)); Assert.That(plan.ManaOnApplication,Is.Zero);
        Assert.That(plan.CastMilliseconds,Is.EqualTo(Level90DerivedStats.UnhastedTimeMilliseconds(baseCast,1200)));
        Assert.That(plan.RecastMilliseconds,Is.EqualTo(Level90DerivedStats.UnhastedTimeMilliseconds(2500,1200)));
        Assert.That(state.Revision,Is.Zero); Assert.That(state.MarkStarted(plan),Is.True); Assert.That(state.Revision,Is.Zero);
        state.CancelStarted(plan); Assert.That(state.Revision,Is.Zero);
        Assert.That(NpcOrdinaryState.TryGetFallbackSpec(plan,out _,out _),Is.False);
        Assert.That(state.Commit(plan),Is.True); Assert.That(state.Revision,Is.EqualTo(1)); Assert.That(state.Commit(plan),Is.False);
    }
    [Test]
    public void WrongJobAlteredDefinitionLevelManaAndMixedPeriodicAreUnsupported()
    {
        var state=new NpcOrdinaryState(); var preset=Preset(24);
        CombatPeriodicDefinitions.TryGet(137,24,90,out var periodic,out _);
        var plans=new[]{state.Prepare(Preset(28),healingAction:NpcHealingPolicy.CureII),
            state.Prepare(preset with { Profile=preset.Profile with { Level=100 } },healingAction:NpcHealingPolicy.CureII),
            state.Prepare(preset,healingAction:NpcHealingPolicy.CureII with { Potency=999 }),
            state.Prepare(preset,periodicAction:periodic,healingAction:NpcHealingPolicy.CureII),
            state.Prepare(preset,maxMana:9000,healingAction:NpcHealingPolicy.CureII),
            state.Prepare(preset,elapsedSeconds:double.NaN,healingAction:NpcHealingPolicy.CureII)};
        foreach(var plan in plans) { Assert.That(plan.Supported,Is.False);Assert.That(state.Commit(plan),Is.False); }
        Assert.That(state.Revision,Is.Zero);
        var valid=state.Prepare(preset,healingAction:NpcHealingPolicy.CureII); state.Reset();
        Assert.That(state.Commit(valid),Is.False);
    }
}
