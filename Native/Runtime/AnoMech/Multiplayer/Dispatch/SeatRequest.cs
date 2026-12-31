namespace AnoMech.Multiplayer;

internal enum SeatRequestKind
{
    Invalid, Claim, LiveAi, Resurrection, Protection, LimitBreak
}

internal static class SeatRequest
{
    // These requests share one reliable wire envelope. A mixed or incomplete request
    // must never fall through to a lobby claim and acquire a seat.
    internal static SeatRequestKind Classify(ClaimRoleMessage request)
    {
        var ai = request.SeatAi != null || request.SeatAiRequest != Guid.Empty;
        var reply = request.ResurrectionId != Guid.Empty || request.AcceptResurrection != null;
        return (request.LimitBreak != null, request.PersonalProtection != null, reply, ai) switch
        {
            (true, false, false, false) => SeatRequestKind.LimitBreak,
            (false, true, false, false) => SeatRequestKind.Protection,
            (false, false, true, false) => SeatRequestKind.Resurrection,
            (false, false, false, true) => SeatRequestKind.LiveAi,
            (false, false, false, false) when request.Pull == Guid.Empty => SeatRequestKind.Claim,
            _ => SeatRequestKind.Invalid,
        };
    }
}
