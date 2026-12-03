using System;
using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private bool sourceThordanAtGaze, sourceThordanDeparted, sourceThordanReturned, sourceThordanWalked;
    public Vec2? SourceSanctityThordanPosition { get; private set; }

    private void ClearSourceThordanPresentation()
    {
        sourceThordanAtGaze = sourceThordanDeparted = sourceThordanReturned = sourceThordanWalked = false;
        SourceSanctityThordanPosition = null;
    }

    private void TickSourceThordanPresentation()
    {
        if (!SourcePureHeart || Phase != Phase.P2Thordan) return;
        var gaze = Timeline.FirstOrDefault(entry => entry.Kind == "CastStart" && entry.ActionId == 25552);
        var reappear = Timeline.FirstOrDefault(entry => entry.Kind == "Targetable" && entry.Group == "P2SanctityOfTheWard");
        var broadSwing = Timeline.FirstOrDefault(entry => entry.Kind == "CastStart" && entry.ActionId is 25536 or 25537);
        if (gaze == null || reappear == null || broadSwing == null) return;
        var actor = FindActor("BossP2");
        if (!sourceThordanAtGaze && Time >= gaze.At - 4.72f)
        {
            sourceThordanAtGaze = true;
            var candidates = Enumerable.Range(0, 8).Where(index => index != GazeEyeIndex).ToArray();
            var index = candidates[random.Fork("DSR.P2.SourceThordanPlacement").Next(candidates.Length)];
            var position = Vec2.Direction(MathF.PI - index * MathF.PI / 4) * 25;
            SourceSanctityThordanPosition = position;
            if (actor is { HP: > 0 }) PlaceActor(actor, position, Vec2.Angle(position * -1), "圣杖龙眼场边站位");
        }
        if (!sourceThordanDeparted && Time >= gaze.At + 11.10f)
        {
            sourceThordanDeparted = true;
            if (actor is { HP: > 0 } && Time < reappear.At)
            {
                var cue = Emit(25540, "ThordanDeparture", actor.Key, "托尔丹离场", actor.Position, -1);
                cue.SourceActorOID = actor.OID; cue.HasFacing = true; cue.Facing = actor.Facing;
                cue.ReleaseAt = reappear.At;
            }
        }
        if (!sourceThordanReturned && Time >= reappear.At)
        {
            sourceThordanReturned = true;
            if (actor is { HP: > 0 }) PlaceActor(actor, new Vec2(0, -19), 0, "万物终结北方站位");
        }
        if (!sourceThordanWalked && Time >= broadSwing.At - 3.63f)
        {
            sourceThordanWalked = true;
            if (actor is { HP: > 0 })
            {
                PlaceActor(actor, new Vec2(0, -9), 0, "宽剑前进入场内");
                var cue = Emit(25535, "ThordanWalkIn", actor.Key, "托尔丹走入场内", actor.Position, -1);
                cue.SourceActorOID = actor.OID; cue.HasFacing = true; cue.Facing = actor.Facing;
                cue.ReleaseAt = broadSwing.At;
            }
        }
    }
}
