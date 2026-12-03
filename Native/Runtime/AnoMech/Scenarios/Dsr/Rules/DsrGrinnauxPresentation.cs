using System.Linq;

namespace AnoMech.Scenarios.Dsr.Rules;

public sealed partial class DsrEncounter
{
    private bool sourceGrinnauxTeleportAttempted, sourceGrinnauxCentered, sourceSecondSlashPresented;

    public bool SourceGrinnauxRelocating => SourcePureHeart && Phase == Phase.P1Knights &&
        sourceGrinnauxTeleportAttempted && !sourceGrinnauxCentered;

    private void ClearSourceGrinnauxPresentation()
    {
        sourceGrinnauxTeleportAttempted = sourceGrinnauxCentered = sourceSecondSlashPresented = false;
    }

    private void TickSourceGrinnauxPresentation()
    {
        if (!SourcePureHeart || Phase != Phase.P1Knights) return;
        var cast = Timeline.FirstOrDefault(entry => entry.Kind == "CastStart" && entry.ActionId == 25302);
        var waves = Timeline.Where(entry => entry.Component == "HyperdimensionalSlash" && entry.Kind == "Mechanic")
            .OrderBy(entry => entry.At).ToArray();
        if (cast == null || waves.Length != 2) return;
        var actor = FindActor("SerGrinnaux");
        if (!sourceGrinnauxTeleportAttempted && Time >= waves[0].At - 8.3f)
        {
            sourceGrinnauxTeleportAttempted = true;
            if (actor is { HP: > 0 } && Time < cast.At)
            {
                var cue = Emit(25321, "GrinnauxTeleport", actor.Key, "格里诺回到场中", new Vec2(), -1);
                cue.SourceActorOID = actor.OID; cue.HasFacing = true; cue.Facing = actor.Facing;
                cue.ReleaseAt = cast.At;
            }
        }
        if (!sourceGrinnauxCentered && Time >= cast.At)
        {
            sourceGrinnauxCentered = true;
            if (actor is { HP: > 0 }) PlaceActor(actor, new Vec2(), actor.Facing, "超维斩场中来源");
        }
        if (!sourceSecondSlashPresented && Time >= waves[1].At - 1.2f)
        {
            sourceSecondSlashPresented = true;
            if (actor is { HP: > 0 } && Time < waves[1].At)
            {
                var cue = Emit(25365, "GrinnauxSecondSlash", actor.Key, "第二轮超维斩动作", actor.Position, -1);
                cue.SourceActorOID = actor.OID; cue.HasFacing = true; cue.Facing = actor.Facing;
                cue.ReleaseAt = waves[1].At;
            }
        }
    }
}
