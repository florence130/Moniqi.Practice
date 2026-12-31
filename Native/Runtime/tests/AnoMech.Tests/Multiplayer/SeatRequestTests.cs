using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

[TestFixture]
internal sealed class SeatRequestTests
{
    private static readonly ClaimRoleMessage Claim = new(Guid.NewGuid(), PartyRole.MainTank);

    [Test]
    public void EmptyClaimIsTheOnlyEnvelopeThatCanAcquireASeat()
    {
        Assert.That(SeatRequest.Classify(Claim), Is.EqualTo(SeatRequestKind.Claim));
        Assert.That(SeatRequest.Classify(Claim with
        {
            Pull = Guid.NewGuid()
        }), Is.EqualTo(SeatRequestKind.Invalid));
        Assert.That(SeatRequest.Classify(Claim with
        {
            SeatAiRequest = Guid.NewGuid()
        }), Is.EqualTo(SeatRequestKind.LiveAi));
        Assert.That(SeatRequest.Classify(Claim with
        {
            ResurrectionId = Guid.NewGuid()
        }), Is.EqualTo(SeatRequestKind.Resurrection));
    }

    [Test]
    public void FalseAndZeroAreValuesAndMixedControlsCannotFallThrough()
    {
        var pull = Guid.NewGuid();
        for (var mask = 1; mask < 16; ++mask)
        {
            var request = Claim with
            {
                Pull = pull,
                LimitBreak = (mask & 1) != 0 ? new RoomLimitBreakChange(0, null, null) : null,
                PersonalProtection = (mask & 2) != 0 ? false : null,
                AcceptResurrection = (mask & 4) != 0 ? false : null,
                SeatAi = (mask & 8) != 0 ? false : null,
            };
            var expected = mask switch
            {
                1 => SeatRequestKind.LimitBreak,
                2 => SeatRequestKind.Protection,
                4 => SeatRequestKind.Resurrection,
                8 => SeatRequestKind.LiveAi,
                _ => SeatRequestKind.Invalid,
            };
            Assert.That(SeatRequest.Classify(request), Is.EqualTo(expected), $"mask {mask}");
        }
    }
}
