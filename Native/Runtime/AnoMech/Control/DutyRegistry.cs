using System;
using System.Collections.Generic;
using System.Linq;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed record ControlOutcome(bool Succeeded, string Message);

internal enum DutyTargetFamily { None, Dragonsong, Eden }

// Restart deliberately carries no opening. The duty owns its previous selection.
internal readonly record struct DutyLaunch(string? Opening, bool Jump, int Seed, bool RerollOnRetry, DragonsongTarget[]? Targets)
{
    internal static DutyLaunch From(ControlCommand command, DutyTargetFamily family)
    {
        var targets = family switch
        {
            DutyTargetFamily.Dragonsong => command.dragonsongTargets,
            DutyTargetFamily.Eden => command.fruTargets,
            _ => null
        };
        var opening = command.action switch
        {
            "restart" => null,
            "start" or "jump" => command.phaseId ?? throw new InvalidOperationException("Missing duty phase."),
            _ => throw new InvalidOperationException("Unsupported duty launch command."),
        };
        return new(opening, command.action == "jump", command.seed, command.rerollOnRetry, targets);
    }
}

public interface IControlDuty
{
    internal DutyTargetFamily TargetFamily => DutyTargetFamily.None;
    internal void Launch(DutyLaunch launch, Action<ControlOutcome> completed)
    {
        if (launch.Opening == null) Restart(launch.Seed, completed);
        else if (launch.Jump) Jump(launch.Opening, launch.Seed, completed);
        else Start(launch.Opening, launch.Seed, completed);
    }

    DutyInfo Describe();
    bool OwnsCurrentSession { get; }
    string CurrentPhaseId { get; }
    void Enter(Action<ControlOutcome> completed);
    void Enter(string phaseId, Action<ControlOutcome> completed) => Enter(completed);
    void Start(string phaseId, int seed, Action<ControlOutcome> completed);
    void Restart(int seed, Action<ControlOutcome> completed);
    void Jump(string phaseId, int seed, Action<ControlOutcome> completed);
}

public sealed partial class DutyRegistry
{
    private readonly Dictionary<string, IControlDuty> duties = new(StringComparer.Ordinal);
    public void Register(IControlDuty duty)
    {
        ArgumentNullException.ThrowIfNull(duty);
        var info = duty.Describe();
        if (string.IsNullOrWhiteSpace(info.id) || !duties.TryAdd(info.id, duty))
            throw new ArgumentException("Duty id is missing or already registered.", nameof(duty));
    }
    public IControlDuty? Find(string id) => duties.GetValueOrDefault(id);
    public IControlDuty? Active => duties.Values.SingleOrDefault(d => d.OwnsCurrentSession);
    public DutyInfo[] Describe() => Describe(null, out _);

    internal DutyInfo[] Describe(IControlDuty? active, out string activeId)
    {
        var catalog = new DutyInfo[duties.Count];
        var index = 0;
        activeId = "";
        foreach (var duty in duties.Values)
        {
            var info = duty.Describe();
            if (ReferenceEquals(duty, active)) activeId = info.id;
            catalog[index++] = info;
        }
        return catalog;
    }
}
