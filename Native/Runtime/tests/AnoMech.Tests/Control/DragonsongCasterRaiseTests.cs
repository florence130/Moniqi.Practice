using AnoMech.Core.Combat;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("RDM", 7514u, 7523u)]
    [TestCase("SMN", 7561u, 173u)]
    public void DragonsongCasterPreparesAndReleasesInstantRaise(string job, uint primer, uint spell)
    {
        StartLaterPhaseSource(job, "P1.5", PartyRole.CasterDps, numerical: true);
        typeof(ClientCombatRuntime).GetField("owner", Private)!.SetValue(runtime, game.LastRun);
        var healer = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        AdvanceP6Pet(.5);
        healer.OnKilled(false);
        var life = healer.LifeRevision;
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        var first = runtime.PrepareDragonsongRaise(game.World, source, preset!, healer, null);
        Assert.That(first?.Plan.ActionId, Is.EqualTo(primer), bridge.Failure);
        var held = first!.Value.Spell.Reserve(game.World, primer, first.Value.Plan.CastSeconds);
        Release(new(source, first.Value.Plan));
        AdvanceP6Pet(3);
        Assert.That(held.Current(game.World), Is.True);
        if (job == "RDM") Assert.That(bridge.Resource("DUALCAST"), Is.Positive);
        var next = runtime.PrepareDragonsongRaise(game.World, source, preset!, healer, held);
        Assert.That(next?.Plan.ActionId, Is.EqualTo(spell), bridge.Failure);
        Assert.That(next!.Value.Plan.CastSeconds, Is.Zero);
        Release(new(healer, next.Value.Plan));
        AdvanceP6Pet(6);
        Assert.That(healer.ConfirmedResurrectionLife, Is.EqualTo(life + 1), bridge.ResurrectionReason);

        void Release(DsrNpcSupportPlan support)
        {
            Assert.That(BeginP6Support(support), Is.True, bridge.Failure);
            AdvanceP6Pet(support.Cast.CastSeconds);
            Assert.That(ReleaseP6Support(support), Is.True, bridge.Failure);
        }
    }
}
