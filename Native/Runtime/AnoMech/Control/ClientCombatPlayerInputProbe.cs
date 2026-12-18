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
        if (!OwnsJobState || game.Player is not { Proxy: { Exists: true } player } actor) return [];
        var training = game.ActiveScenario as Scenarios.Training.TrainingScenario;
        var party = training == null ? null : game.PartyCombat;
        var model = party != null ? party.Model(actor) : playerModel;
        if (model is not { Faulted: false } || model.Snapshot.GetProperty("job").GetString() != CombatJobCatalog.Find(player.ClassJob)?.Key ||
            model.Snapshot.GetProperty("level").GetInt32() != (party == null ? 90 : 100)) return [];
        if (party == null && (playerModelFailure != null || ConfirmedPracticeProfile?.JobId != playerModelJob || !ReferenceEquals(actor, playerModelActor))) return [];
        CombatJobActionMetadata? Row(uint id) => party != null ? party.Metadata(actor, id) : ModelActionMetadata(id);
        var targets=game.World.Children.OfType<SimEnemy>()
            .Where(enemy=>(training == null || training.OwnsDummy(enemy)) && enemy.IsActive && !enemy.Dead && enemy.Targetable && enemy.SpawnConfig.IsHostile && enemy.Proxy is { Exists: true })
            .OrderBy(enemy=>Vector3.Distance(player.Position,enemy.Proxy!.Position)).ToArray();
        return CombatPlayerInputProbe.Candidates(model.Actions(),Row)
            .SelectMany(action=>targets.Select(target=>(action,target))).ToArray();
    }
}
