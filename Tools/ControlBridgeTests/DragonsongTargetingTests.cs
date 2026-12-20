using AnoMech.Control;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public class DragonsongTargetingTests
{
    private static DragonsongTarget Pin(string id, int seat, string choice) => new() { mechanic = id, seat = seat, choice = choice };

    [Test]
    public void EmptyCommandsKeepLegacyRollsAndOmitTheOptionalWireField()
    {
        Assert.That(DragonsongTargeting.TryCreate([], out var plan, out _, _ => throw new AssertionException("drew a seed")), Is.True);
        Assert.That(plan, Is.Null);
        Assert.That(System.Text.Json.JsonSerializer.Serialize(new ControlCommand(), ControlJson.Options), Does.Not.Contain("dragonsongTargets"));
        var cmd = new ControlCommand { dragonsongTargets = [Pin("p6.vow", 6, "yes")] };
        var copy = ControlJson.Copy(cmd);
        cmd.dragonsongTargets[0].seat = 4;
        Assert.That(copy.dragonsongTargets.Single().seat, Is.EqualTo(6));
    }

    [Test]
    public void EverySelectableCellCanBeFilledAndRoundTrips()
    {
        foreach (var row in DragonsongTargeting.Rows)
        foreach (var seat in Enumerable.Range(0, 8))
        foreach (var choice in row.Choices.Keys.Where(choice => row.Allows(seat, choice)))
        {
            var pin = Pin(row.Id, seat, choice);
            Assert.That(DragonsongTargeting.TryCreate([pin], out var plan, out var error), Is.True, $"{row.Id} {seat} {choice} {error}");
            Assert.That(plan.Choice(row.Id, seat), Is.EqualTo(choice));
        }
    }

    [Test]
    public void SparseAssignmentsRespectCoupledGroupsAndIndependentRandomStreams()
    {
        DragonsongTarget[] pins = [Pin("p1.shape", 0, "cross"), Pin("p1.cone", 2, "2"), Pin("p2.meteor", 3, "yes"),
            Pin("p3.order", 6, "2"), Pin("p3.arrow", 6, "backward"), Pin("p5.altar", 1, "yes"),
            Pin("p5.shape", 2, "circle"), Pin("p6.flames", 1, "no")];
        var variations = new HashSet<string>();
        for (int seed = 0; seed < 60; seed++)
        {
            Func<int, int> RandomFor(string group) => new Random(seed + group.Length).Next;
            Assert.That(DragonsongTargeting.TryCreate(pins, out var plan, out var error, RandomFor), Is.True, error);
            Assert.That(plan.Seats("p1.shape", "cross").Last(), Is.InRange(2, 3));
            Assert.That(plan.Choice("p1.slash", 2), Is.EqualTo("1"));
            Assert.That(plan.Seats("p2.meteor", "yes"), Is.All.LessThan(4));
            Assert.That(plan.Seats("p3.order", "2").Select(s => plan.Choice("p3.arrow", s)), Is.EquivalentTo(new[] { "forward", "backward" }));
            Assert.That(plan.Choice("p5.wrath", 1), Is.AnyOf("line1", "line2", "leap", "green"));
            Assert.That(plan.Choice("p5.thunder", 1), Is.EqualTo("no"));
            Assert.That(plan.Seats("p5.thunder", "yes"), Does.Not.Contain(plan.Seats("p5.wrath", "liquid").Single()));
            Assert.That(plan.Choice("p5.doom", 2), Is.EqualTo("yes"));
            Assert.That(plan.Seats("p6.flames", "spread").Count(), Is.EqualTo(4));
            Assert.That(plan.Has("p6.vow"), Is.False);
            Assert.That(DragonsongTargeting.TryCreate([pins[^1]], out var only, out _, RandomFor), Is.True);
            Assert.That(plan.Seats("p6.flames", "spread"), Is.EqualTo(only.Seats("p6.flames", "spread")));
            variations.Add(string.Join(",", plan.Seats("p6.flames", "spread")));
        }
        Assert.That(variations.Count, Is.GreaterThan(4));
    }

    [Test]
    public void GreenBaitMayHaveAltarOrLightningAndBothFiresExcludeLightning()
    {
        foreach (var other in new[] { "p5.altar", "p5.thunder" })
        {
            DragonsongTarget[] pins = [Pin("p5.wrath", 0, "green"), Pin(other, 0, "yes")];
            Assert.That(DragonsongTargeting.TryCreate(pins, out var plan, out var error), Is.True, error);
            Assert.That(plan.Choice(other, 0), Is.EqualTo("yes"));
            Assert.That(plan.Choice("p5.wrath", 0), Is.EqualTo("green"));
            Assert.That(plan.Seats("p5.thunder", "yes").Count(), Is.EqualTo(2));
            Assert.That(plan.Seats("p5.thunder", "yes").Intersect(plan.Seats("p5.altar", "yes")), Is.Empty);
            Assert.That(plan.Seats("p5.thunder", "yes").Intersect(plan.Seats("p5.wrath", "liquid")), Is.Empty);
        }
    }

    [Test]
    public void MirageDivesResolveEarlierSwapsFromLaterPins()
    {
        var pins = new[] { Pin("p4.dive1", 0, "yes"), Pin("p4.dive2", 4, "yes"), Pin("p4.dive3", 7, "yes"), Pin("p4.dive4", 0, "yes") };
        Assert.That(DragonsongTargeting.TryCreate(pins, out var plan, out var error), Is.True, error);
        var red = new HashSet<int> { 0, 1, 2, 3 };
        for (int i = 0; i < 4; i++)
        {
            var hit = plan.Seats("p4.dive" + (i + 1), "yes").ToArray();
            Assert.That(hit, Has.Length.EqualTo(2));
            Assert.That(hit, Does.Contain(pins[i].seat));
            Assert.That(hit, Is.SubsetOf(red));
            red.ExceptWith(hit);
            red.UnionWith(i == 0 ? [4, 5] : i == 1 ? [6, 7] : plan.Seats("p4.dive1", "yes"));
        }
    }

    [Test]
    public void MalformedAndImpossibleCommandsNeverReturnAPartialPlan()
    {
        DragonsongTarget[][] invalid =
        [
            [null!], [Pin("unknown", 0, "yes")], [Pin("p1.shield", -1, "no")], [Pin("p1.blaze", 8, "yes")],
            [Pin("p6.vow", 3, "yes")], [Pin("p6.vow", 4, "random")], [Pin("p6.vow", 4, "yes"), Pin("p6.vow", 4, "yes")],
            [Pin("p1.shape", 0, "cross"), Pin("p1.shape", 1, "cross")], [Pin("p1.slash", 3, "2"), Pin("p1.cone", 3, "2")],
            [Pin("p2.meteor", 3, "yes"), Pin("p2.meteor", 4, "yes")],
            [Pin("p2.strength", 4, "leap"), Pin("p2.bash", 4, "left")],
            [Pin("p2.bash", 5, "left"), Pin("p2.bash", 6, "left")],
            [Pin("p2.bash", 0, "right")],
            [Pin("p3.order", 2, "2"), Pin("p3.order", 3, "2"), Pin("p3.arrow", 2, "forward"), Pin("p3.arrow", 3, "high")],
            [Pin("p4.dive1", 1, "yes"), Pin("p4.dive2", 1, "yes")],
            [Pin("p5.wrath", 0, "liquid"), Pin("p5.altar", 0, "yes")],
            [Pin("p5.wrath", 0, "liquid"), Pin("p5.thunder", 0, "yes")],
            [Pin("p5.altar", 0, "yes"), Pin("p5.thunder", 0, "yes")],
            [Pin("p5.doom", 4, "yes"), Pin("p5.shape", 4, "cross")],
            [Pin("p6.vow", 4, "yes"), Pin("p6.vow", 6, "yes")],
            [Pin("p6.afah1", 2, "dark"), Pin("p6.afah1", 3, "dark")], [Pin("p6.afah2", 4, "light")],
            [Pin("p7.trinity", 4, "2"), Pin("p7.trinity", 5, "2")],
            [Pin("p7.swords", 0, "3"), Pin("p7.swords", 1, "3")],
            [Pin("p7.swords", 0, "7"), Pin("p7.swords", 4, "7"), Pin("p7.swords", 5, "7")]
        ];
        foreach (var pins in invalid)
        {
            Assert.That(DragonsongTargeting.TryCreate(pins, out var plan, out var error), Is.False, pins[0]?.mechanic);
            Assert.That(plan, Is.Null);
            Assert.That(error, Is.Not.Empty);
        }
    }
}
