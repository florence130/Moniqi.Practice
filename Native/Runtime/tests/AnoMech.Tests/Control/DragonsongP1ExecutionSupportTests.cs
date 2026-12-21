using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("GNB", PartyRole.OffTank, 16152u, 1836)]
    [TestCase("DRK", PartyRole.OffTank, 3638u, 810)]
    [TestCase("WAR", PartyRole.OffTank, 43u, 409)]
    [TestCase("PLD", PartyRole.OffTank, 30u, 82)]
    public void P1ExecutionSupportUsesLastSlotWithReadyGcdOutsideMelee(string job, PartyRole seat, uint action, int status)
    {
        StartP1Source(job, seat);
        Assert.That(DragonsongFight.P1ExecutionTank(game.World), Is.EqualTo(seat));
        boss.SetPosition(new Vector3(12.3f, 0, 0));
        Assert.That(boss.Targetable, Is.True);
        SetP6Clock(63.3f);
        Assert.That(PrepareP6Support()?.Cast.ActionId, Is.Not.EqualTo(action), "Preserve the normal weave before the last slot");

        // Pull 4025 still had a targetable knight, a ready GCD and only 71 ms left.
        var lastWeave = job == "PLD" ? 67.929f : 66.429f;
        SetP6Clock(lastWeave);
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(action));
        Assert.That(support!.Target, Is.SameAs(source));
        Assert.That(BeginP6Support(support), Is.True);
        Assert.That(ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(68.84 - lastWeave);
        Assert.That(source.FindStatus((ushort)status, source.GameObjectId), Is.Not.Null);
        Assert.That(bridge.Actions(action).Any(a => a.Ready), Is.False);

        game.GodMode = false;
        source.SetPosition(new Vector3(11, 0, -5.5f));
        var before = source.Health;
        Assert.That(boss.TryResolveAndReleaseNow(DragonsongP1Actions.Execution, source.Position), Is.True);
        AdvanceP6Pet(1.5);
        Assert.That(source.IsAlive(), Is.True);
        Assert.That(source.Health, Is.EqualTo(job is "GNB" or "PLD" ? before : 1u));
    }

    [TestCase(PartyRole.OffTank)]
    [TestCase(PartyRole.MainTank)]
    public void P1ExecutionSupportRecoveryFollowsTheExecutionTank(PartyRole seat)
    {
        StartP1Source("GNB", seat);
        var execution = game.World.Party.Get(PartyRole.OffTank)!;
        var other = game.World.Party.Get(DragonsongFight.P1BashTank(game.World))!;
        Assert.That(game.World.Party.Get(DragonsongFight.P1ExecutionTank(game.World)), Is.SameAs(execution));
        var steps = DragonsongFight.P1PartySteps(game.World).ToArray();
        var dignity = steps.Single(s => s.Key == "p1-post-execution-dignity");
        var benediction = steps.Single(s => s.Key == "p1-ref-benediction");
        Assert.That(dignity.RecipientRole, Is.EqualTo(PartyRole.OffTank));
        Assert.That((dignity.Action, dignity.From, dignity.Until, dignity.Recovery), Is.EqualTo((3614u, 69f, 74.5f, true)));
        Assert.That(benediction.RecipientRole, Is.EqualTo(PartyRole.OffTank));
        Assert.That((benediction.Action, benediction.From, benediction.Until, benediction.Recovery), Is.EqualTo((140u, 69.8f, 75.5f, true)));

        // Keep the selected tank pair and drive the roster's White Mage through the normal resolver.
        Models().Remove(source);
        bridge.Dispose();
        source.AiEnabled = false;
        source = (SimPartyNpc)game.World.Party.Get(PartyRole.RegenHealer)!;
        source.AiEnabled = true;
        Assert.That(source.ClassJob, Is.EqualTo(24));
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health = other.MaxHealth / 2;
        SetP6Clock(69.81f);
        var entry = P6Fight.PlannedP1Support(game.World, source, out var now).Single(e => e.Action == 140);
        Assert.That(P6Fight.EvaluateP1Support(game.World, source, bridge, entry, now, out _),
            Is.EqualTo(DragonsongFight.P1SupportReadiness.Waiting), "Damage to the other tank must not spend Benediction");

        SetP6Clock(73.1f);
        fake.BattleCharas.ActorAt(execution.Proxy!.Slot)!.Health = execution.MaxHealth * 7 / 10;
        var support = PrepareP6Support();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(140u));
        Assert.That(support!.Target, Is.SameAs(execution));
        Assert.That(BeginP6Support(support), Is.True);
        Assert.That(ReleaseP6Support(support), Is.True);
        AdvanceP6Pet(1.5);
        Assert.That(execution.Health, Is.EqualTo(execution.MaxHealth));
        Assert.That(other.Health, Is.EqualTo(other.MaxHealth / 2));
    }
}
