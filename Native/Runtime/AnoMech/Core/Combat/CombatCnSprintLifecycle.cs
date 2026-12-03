#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatCnSprintParameters(ushort SprintParam, ushort JogParam);

public sealed class CombatCnSprintLifecycle : IDisposable
{
    public const ushort SprintStatus = 50;
    public const ushort JogStatus = 4209;
    private readonly SimCharacter actor;
    private readonly CombatCnSprintParameters parameters;
    private readonly Func<bool> readCombat;
    private SimStatus? sprint;
    private SimStatus? jog;
    private long sprintRevision;
    private long jogRevision;
    private bool disposed;

    public CombatCnSprintLifecycle(SimCharacter actor, CombatCnSprintParameters parameters, Func<bool> readCombat)
    {
        if (parameters.SprintParam == 0 || parameters.JogParam == 0) throw new ArgumentOutOfRangeException(nameof(parameters));
        this.actor = actor;
        this.parameters = parameters;
        this.readCombat = readCombat;
    }

    public bool TryApply()
    {
        if (disposed || !Alive || ForeignMovementStatus()) return false;
        var combat = readCombat();
        RetireJog();
        RetireSprint();
        actor.ObserveActionBegin(3);
        sprint = actor.AddStatus(SprintStatus, combat ? 10 : 20, parameters.SprintParam,
            overrideStacks: true, sourceObject: actor.GameObjectId);
        if (sprint == null) return false;
        sprintRevision = sprint.Revision;
        sprint.Ended += SprintEnded;
        return true;
    }

    public void Tick()
    {
        if (disposed) return;
        if (!Alive) { RetireSprint(); RetireJog(); return; }
        if (readCombat()) RetireJog();
    }

    private bool Alive => actor.IsActive && !actor.Dead && actor.Proxy is { Exists: true, Health: > 0 };
    private bool OwnSprint(SimStatus status) => ReferenceEquals(status, sprint) && status.Revision == sprintRevision;
    private bool OwnJog(SimStatus status) => ReferenceEquals(status, jog) && status.Revision == jogRevision;
    private bool ForeignMovementStatus() => actor.ActiveStatuses.Any(s =>
        s.StatusId == SprintStatus && !OwnSprint(s) || s.StatusId == JogStatus && !OwnJog(s));

    private void SprintEnded(SimStatus ended)
    {
        ended.Ended -= SprintEnded;
        if (!ReferenceEquals(ended, sprint)) return;
        sprint = null;
        if (disposed || ended.Revision != sprintRevision + 1 || ended.LastLossReason != StatusLossReason.Expired ||
            readCombat() || !Alive || ForeignMovementStatus()) return;
        jog = actor.AddStatus(JogStatus, 0, parameters.JogParam,
            overrideStacks: true, sourceObject: actor.GameObjectId);
        jogRevision = jog?.Revision ?? -1;
    }

    private void RetireSprint()
    {
        var original = sprint;
        if (original == null) return;
        original.Ended -= SprintEnded;
        if (original.IsActive && OwnSprint(original)) original.Despawn();
        sprint = null;
    }

    private void RetireJog()
    {
        var original = jog;
        if (original == null) return;
        if (original.IsActive && OwnJog(original)) original.Despawn();
        jog = null;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        RetireSprint();
        RetireJog();
    }
}
