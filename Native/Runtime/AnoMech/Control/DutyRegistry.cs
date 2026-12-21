using System;
using System.Collections.Generic;
using System.Linq;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed record ControlOutcome(bool Succeeded, string Message);

public interface IControlDuty
{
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
    public DutyInfo[] Describe() => duties.Values.Select(d => d.Describe()).ToArray();
}
