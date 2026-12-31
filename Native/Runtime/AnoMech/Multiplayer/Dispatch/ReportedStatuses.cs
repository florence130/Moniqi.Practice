using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private bool CurrentLanReporter(PartyRole role, Guid pull, long life) =>
        running && pull != Guid.Empty && pull == Session.PullId &&
        Plugin.Game.World.Party.Get(role) is { } actor && actor.IsAlive() && actor.LifeRevision == life;

    private PartyRole? ReportingSeat(Guid peer, bool sprint, Guid pull, long life, int targetCount, int maximum, long[]? generations)
    {
        if (OwnerCombat(peer) ? !sprint : DelegatedSeat(peer))
            return null;
        if (Session.RoleOf(peer) is not { } role || Plugin.Game.World.Party.Get(role)?.ResurrectionActionLocked == true)
            return null;
        if (IsLan && (!CurrentLanReporter(role, pull, life) || targetCount <= 0 ||
            targetCount > maximum || generations?.Length != targetCount))
            return null;
        return role;
    }

    private static bool KnownMitigation(ushort id, string who, string target)
    {
        if (Mitigation.ByStatusId.ContainsKey(id))
            return true;
        DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported {target} status {id}, which is no known mitigation -- dropping.");
        return false;
    }

    private static void ReplaceMitigation(SimCharacter target, ushort id, ushort param, float duration)
    {
        // A re-press replaces the peer's earlier mitigation instead of stacking it.
        target.RemoveStatus(id);
        target.AddStatusParam(id, param, duration);
    }

    private void ReceiveEnemyStatus(PeerAppliedEnemyStatusMessage applied)
    {
        if (ReportingSeat(applied.PeerId, false, applied.Pull, applied.Life, applied.Enemies?.Count ?? 0,
            NetGuard.MaxReportedEnemies, applied.Spawns) == null)
            return;
        var who = Session.NameOf(applied.PeerId);
        if (!KnownMitigation(applied.StatusId, who, "enemy"))
            return;

        var duration = NetGuard.Clamp(applied.Duration, 0f, NetGuard.MaxMitigationSeconds);
        var enemies = Plugin.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToList();
        var ids = NetGuard.Cap(applied.Enemies, NetGuard.MaxReportedEnemies);
        for (var i = 0; i < ids.Count; i++)
        {
            var entityId = ids[i];
            if (IsLan && !CurrentEnemySpawn(entityId, applied.Spawns![i]))
                continue;
            if (enemies.FirstOrDefault(e => e.EntityId == entityId) is not { } enemy)
            {
                DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported status {applied.StatusId} on unknown enemy 0x{entityId:X} -- dropping.");
                continue;
            }
            ReplaceMitigation(enemy, applied.StatusId, applied.Param, duration);
            DiagnosticLog.Info($"[Multiplayer] Host: applied {who}'s reported status {applied.StatusId} (duration={duration:F1}) to enemy 0x{entityId:X}.");
        }
    }

    // A seat with its own combat model may only report its own current Sprint.
    private bool CurrentOwnerSprint(PeerAppliedRoleStatusMessage applied, PartyRole reporter) =>
        applied.Pull == Session.PullId && applied.Roles is [var only] && only == reporter &&
        Plugin.Game.World.Party.Get(reporter) is { } source && source.IsAlive() &&
        source.LifeRevision == applied.Life && !source.HasStatus(50) && applied.Duration is > 0 and <= 10;

    private void ReceiveRoleStatus(PeerAppliedRoleStatusMessage applied)
    {
        var sprint = applied.StatusId == SprintHandler.SprintStatusId;
        if (ReportingSeat(applied.PeerId, sprint, applied.Pull, applied.Life, applied.Roles?.Count ?? 0,
            8, applied.TargetLives) is not { } reporter)
            return;
        if (OwnerCombat(applied.PeerId) && !CurrentOwnerSprint(applied, reporter))
            return;
        var who = Session.NameOf(applied.PeerId);
        if (!sprint && !KnownMitigation(applied.StatusId, who, "role"))
            return;

        var duration = NetGuard.Clamp(applied.Duration, 0f, NetGuard.MaxMitigationSeconds);
        var roles = NetGuard.Cap(applied.Roles, 8);
        for (var i = 0; i < roles.Count; ++i)
        {
            var role = roles[i];
            if (!Enum.IsDefined(role))
                continue;
            // Sprint is only ever a player's own.
            if (sprint && role != reporter)
                continue;
            if (Plugin.Game.World.Party.Get(role) is not { } member)
            {
                DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported status {applied.StatusId} on role {role}, but that slot is empty -- dropping.");
                continue;
            }
            if (IsLan && (!member.IsAlive() || member.LifeRevision != applied.TargetLives![i]))
                continue;
            if (sprint)
                SprintHandler.Apply(member, duration);
            else
                ReplaceMitigation(member, applied.StatusId, applied.Param, duration);
            DiagnosticLog.Info($"[Multiplayer] Host: applied {who}'s reported status {applied.StatusId} (duration={duration:F1}) to role {role}.");
        }
    }
}
