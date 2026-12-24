using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public class FormationRecommendationTests
{
    private static PracticePartySeat Seat(int job, params int[] choices) =>
        new() { job = job, choices = choices.Length == 0 ? [job] : choices };
    private static PracticePartySeat Player(int job) => new() { job = job, player = true, choices = [job] };

    private static PracticePartySeat[] Eden() =>
    [
        Seat(32), Seat(19), Seat(24), Seat(28), Seat(41, 30, 22, 34, 41), Player(22),
        Seat(38, 38, 23, 31), Seat(35, 35, 25, 27, 42)
    ];

    private static PracticePartySeat[] Dragonsong() =>
    [
        Seat(19, 21, 19, 32, 37), Seat(32, 21, 19, 32, 37), Seat(33, 24, 33), Seat(40, 28, 40),
        Player(22), Seat(39, 22, 20, 30, 34, 39, 41), Seat(31, 23, 31, 38), Seat(35, 25, 27, 35, 42)
    ];

    [Test]
    public void SwitchingDutiesUsesRecordedSeatsWithoutChangingTheSavedParty()
    {
        var seats = Eden();
        var eden = FormationRecommendation.ForDuty("fru")!;
        Assert.That(eden.TryFill(seats, out var jobs, out var exact), Is.True);
        Assert.That(exact, Is.True);
        Assert.That(jobs, Is.EqualTo(new[] { 32, 19, 24, 28, 30, 22, 31, 25 }));
        Assert.That(seats.Select(s => s.job), Is.EqualTo(new[] { 32, 19, 24, 28, 41, 22, 38, 35 }));
        var dsr = FormationRecommendation.ForDuty("dragonsong")!;
        Assert.That(eden.Label, Is.EqualTo("推荐"));
        Assert.That(dsr.Label, Is.EqualTo("推荐"));
        Assert.That(dsr.TryFill(Dragonsong(), out var other, out exact), Is.True);
        Assert.That(exact, Is.True);
        Assert.That(other, Is.EqualTo(new[] { 21, 19, 24, 28, 22, 34, 23, 25 }));
        Assert.That(FormationRecommendation.ForDuty("training"), Is.Null);
        jobs[0] = 0;
        Assert.That(FormationRecommendation.ForDuty("fru")!.TryFill(seats, out jobs, out exact), Is.True);
        Assert.That(jobs[0], Is.EqualTo(32));
    }

    [Test]
    public void OmegaPreservesTheSelectedPlayerAndOnlyClaimsAReferenceFormation()
    {
        var seats = Dragonsong();
        var omega = FormationRecommendation.ForDuty("top")!;
        Assert.That(omega.Describe(job => job.ToString()), Does.Contain("参考阵容").And.Not.Contain("实测"));
        Assert.That(omega.TryFill(seats, out var recommended, out var exact), Is.True);
        Assert.That(exact, Is.True);
        Assert.That(recommended, Is.EqualTo(new[] { 21, 19, 24, 28, 22, 34, 23, 25 }));
        seats[4] = Player(25);
        seats[7] = Seat(39, 22, 20, 30, 34, 39, 41);
        Assert.That(omega.TryFill(seats, out var swapped, out exact), Is.True);
        Assert.That(exact, Is.False);
        Assert.That(swapped, Is.EqualTo(new[] { 21, 19, 24, 28, 25, 34, 23, 22 }));
        Assert.That(seats[7].job, Is.EqualTo(39));
    }

    [Test]
    public void DifferentMainPlayerIsDisclosedEvenWhenAllJobsMatch()
    {
        var seats = Eden();
        seats[0] = Player(32);
        seats[5] = Seat(39, 39, 22, 34, 41);
        Assert.That(FormationRecommendation.ForDuty("fru")!.TryFill(seats, out var jobs, out var exact), Is.True);
        Assert.That(exact, Is.False);
        Assert.That(jobs, Is.EqualTo(new[] { 32, 19, 24, 28, 30, 22, 31, 25 }));
    }

    [Test]
    public void DisplacedJobsFollowAvailableSeatsAndKeepThePlayer()
    {
        var seats = Dragonsong();
        seats[4] = Player(34);
        Assert.That(FormationRecommendation.ForDuty("dragonsong")!.TryFill(seats, out var jobs, out var exact), Is.True);
        Assert.That(jobs, Is.EqualTo(new[] { 21, 19, 24, 28, 34, 22, 23, 25 }));
        Assert.That(exact, Is.False);
        seats[4] = Player(25);
        seats[7] = Seat(39, 22, 20, 30, 34, 39, 41);
        Assert.That(FormationRecommendation.ForDuty("dragonsong")!.TryFill(seats, out jobs, out exact), Is.True);
        Assert.That(jobs, Is.EqualTo(new[] { 21, 19, 24, 28, 25, 34, 23, 22 }));
        Assert.That(exact, Is.False);
    }

    [Test]
    public void LockedSeatAndUnavailableChoiceAreRespected()
    {
        var seats = Eden();
        seats[6] = Seat(23);
        seats[7] = Seat(27, 35, 27);
        Assert.That(FormationRecommendation.ForDuty("fru")!.TryFill(seats, out var jobs, out var exact), Is.True);
        Assert.That(jobs[6], Is.EqualTo(23));
        Assert.That(jobs[7], Is.AnyOf(35, 27));
        Assert.That(exact, Is.False);
    }

    [Test]
    public void PartialOrConflictingRosterCannotBeApplied()
    {
        var seats = Eden();
        var preset = FormationRecommendation.ForDuty("fru")!;
        Assert.That(preset.TryFill(seats[..7], out _, out _), Is.False);
        seats[4] = Seat(22);
        Assert.That(preset.TryFill(seats, out _, out _), Is.False);
        seats[4] = Player(30);
        Assert.That(preset.TryFill(seats, out _, out _), Is.False);
    }
}
