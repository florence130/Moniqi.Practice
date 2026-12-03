using AnoMech.Scenarios.Dsr;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using System.Numerics;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrCauterizeRoleAiTests
{
    private static Rules.DsrEncounter Prepare(bool darkLeft)
    {
        var encounter = new Rules.DsrEncounter(7) { ProtectedPractice = true, TrainingAssist = false, EnableNominalAutoAttacks = false };
        encounter.SelectPhase(Rules.Phase.P6Dragons); encounter.SetPaused(false);
        while (encounter.Time < 166) encounter.Advance(.05f);
        foreach (var lane in encounter.Hazards.Where(h => h.IsWildCharge))
        {
            lane.Origin = new((lane.ActionId == 27966) == darkLeft ? -11 : 11, -34);
            encounter.FindActor(lane.ActorKey).Position = lane.Origin;
        }
        foreach (var member in encounter.Party)
        {
            encounter.ObserveStatus(member.Slot, 2898, 0, 0); encounter.ObserveStatus(member.Slot, 2899, 0, 0);
            encounter.ObserveStatus(member.Slot, 960, 0, 0);
            member.Position = new(0, 0);
            if (member.Slot > 1) encounter.ObserveStatus(member.Slot, member.Slot % 2 == 0 ? 2898 : 2899, 1, 20);
        }
        encounter.Failures.Clear();
        return encounter;
    }

    [TestCase(false)] [TestCase(true)]
    public void EachActualDragonSideGetsOneLeadingTankAndOnlyTheOppositeElement(bool darkLeft)
    {
        var encounter = Prepare(darkLeft);
        foreach (var member in encounter.Party)
        {
            var lane = DsrCauterizeRoles.Lane(encounter, member)!;
            Assert.That(lane, Is.Not.Null);
            var position = DsrCauterizeRoles.Position(lane, member);
            Assert.That(lane.Contains(position), Is.True);
            Assert.That(DsrCauterizeRoles.WrongSide(encounter, member, position), Is.False);
            member.Position = position;
            Assert.That(lane.ActionId, Is.EqualTo(member.Slot == 0 || member.Element == "Freezing" ? 27966 : 27967));
        }
        while (encounter.Time < 168.6f) encounter.Advance(.05f);
        Assert.That(encounter.Failures.Where(failure => failure.Reason.Contains("挡线俯冲")), Is.Empty);
        Assert.That(encounter.Party.All(member => member.Element == "" && member.PyreticUntil == 0), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void WrongElementSideUsesTheActualDragonPositionsIncludingTheCenterTie(bool darkLeft)
    {
        var encounter = Prepare(darkLeft);
        var boiling = encounter.Party[2]; var freezing = encounter.Party[3];
        Assert.That(DsrCauterizeRoles.WrongSide(encounter, boiling, encounter.FindActor("NidhoggP6").Position), Is.True);
        Assert.That(DsrCauterizeRoles.WrongSide(encounter, freezing, encounter.FindActor("HraesvelgrP6").Position), Is.True);
        Assert.That(DsrCauterizeRoles.WrongSide(encounter, boiling, new(0, 0)), Is.False);
        Assert.That(DsrCauterizeRoles.WrongSide(encounter, freezing, new(0, 0)), Is.True);
    }

    [TestCase(false)] [TestCase(true)]
    public void OrdinaryMovementFulfilsBothRequiredLanesWithoutChangingTheMechanic(bool darkLeft)
    {
        var encounter = Prepare(darkLeft);
        while (encounter.Time < 168.6f)
        {
            var goals = DsrMechanicAi.Plan(encounter);
            foreach (var member in encounter.Party)
            {
                var offset = goals[member.Slot] - member.Position;
                encounter.MovePlayer(member.Slot, offset.Normalized * Math.Min(offset.Length, .3f));
            }
            encounter.Advance(.05f);
        }
        Assert.That(encounter.Failures.Where(failure => failure.Reason.Contains("挡线俯冲") || failure.Reason == "热病期间移动"), Is.Empty);
        Assert.That(encounter.Party.All(member => member.Element == "" && member.PyreticUntil == 0), Is.True);
        foreach (var lane in encounter.Hazards.Where(h => h.IsWildCharge))
        {
            var hits = encounter.Party.Where(member => lane.Contains(member.Position))
                .OrderBy(member => Rules.Vec2.Dot(member.Position - lane.Origin, Rules.Vec2.Direction(lane.Facing))).ToArray();
            Assert.That(hits, Is.Not.Empty);
            Assert.That(hits[0].Slot, Is.LessThan(2));
        }
    }

    [TestCase(false)] [TestCase(true)]
    public void PlanningPreservesTheControlledPlayerAndPyreticPlayersPositions(bool darkLeft)
    {
        var encounter = Prepare(darkLeft);
        encounter.Party[4].Position = encounter.FindActor("NidhoggP6").Position + new Rules.Vec2(0, 30);
        encounter.Party[5].Position = new(3, 10);
        encounter.ObserveStatus(5, 960, 1, 10);
        var goals = DsrMechanicAi.Plan(encounter, 4);
        Assert.That(goals[4].X, Is.EqualTo(encounter.Party[4].Position.X));
        Assert.That(goals[4].Y, Is.EqualTo(encounter.Party[4].Position.Y));
        Assert.That(goals[5].X, Is.EqualTo(3)); Assert.That(goals[5].Y, Is.EqualTo(10));
        Assert.That(encounter.Party[4].Element, Is.EqualTo("Boiling"));
        Assert.That(DsrCauterizeRoles.WrongSide(encounter, encounter.Party[4], goals[4]), Is.True,
            "The bot must not relocate the controlled player to conceal their wrong-side choice.");
    }

    [TestCase(false)] [TestCase(true)]
    public void NativeAiDispatchesActualLaneMovementAndStopsAPyreticNpc(bool darkLeft)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.05f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P6Dragons, () => true), new LocalPartyProvider(), null, 0, 7)); fake.Frame(.05f, game.Tick);
        var encounter = Prepare(darkLeft);
        var playerPosition = game.World.Party.Player!.Position;
        encounter.ObserveStatus(5, 960, 1, 10);
        var frozen = game.World.Party.Get(5)!;
        frozen.MoveTo(new Vector3(20, 0, 20));
        new DsrMechanicAi().Update(encounter, game.World, sourceOwnsRequiredActions: true);
        foreach (var slot in new[] { 0, 1 })
        {
            var expected = DsrCauterizeRoles.Position(DsrCauterizeRoles.Lane(encounter, encounter.Party[slot])!, encounter.Party[slot]);
            Assert.That(game.World.Party.Get(slot)!.MoveDestination, Is.EqualTo(new Vector3(expected.X, 0, expected.Y)));
        }
        Assert.That(frozen.MoveDestination, Is.Null);
        Assert.That(game.World.Party.Player.Position, Is.EqualTo(playerPosition));
    }
}
