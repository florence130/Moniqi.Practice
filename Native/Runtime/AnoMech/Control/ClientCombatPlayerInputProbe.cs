#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    public IReadOnlyList<(CombatJobModelAction Action,SimEnemy Target)> PlayerInputProbeCandidates()
    {
        if (!OwnsJobState || playerModel is not { Faulted: false } || playerModelFailure != null ||
            ConfirmedPracticeProfile?.JobId != playerModelJob || playerModelActor?.Proxy is not { Exists: true } player)
            return [];
        var targets=game.World.Children.OfType<SimEnemy>()
            .Where(enemy=>enemy.IsActive && !enemy.Dead && enemy.Targetable && enemy.SpawnConfig.IsHostile && enemy.Proxy is { Exists: true })
            .OrderBy(enemy=>Vector3.Distance(player.Position,enemy.Proxy!.Position)).ToArray();
        return CombatPlayerInputProbe.Candidates(playerModel.Actions(),ModelActionMetadata)
            .SelectMany(action=>targets.Select(target=>(action,target))).ToArray();
    }
}
