using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrRescuePresentation
{
    internal const ushort SuccessTimeline = 8772;
    private readonly Dictionary<SimEnemy, bool> retiring = new();

    public bool Owns(SimEnemy actor) => retiring.ContainsKey(actor);

    public object Capture(IReadOnlyDictionary<string, SimEnemy> combatActors, IReadOnlyList<SimEnemy> friends)
        => new { TimelineId = SuccessTimeline, Actors = retiring.Select(pair =>
        {
            var actor = pair.Key;
            ActionTimelinePlayback playback = default;
            var readable = actor.Proxy is IActionTimelineReadback readback && readback.TryReadActionTimeline(SuccessTimeline, out playback);
            return new { actor.EntityId, Active = actor.IsActive, actor.Targetable, ObservedStart = pair.Value,
                Readable = readable, Present = readable ? (bool?)playback.Present : null,
                Timestamp = readable ? (float?)playback.Timestamp : null,
                NativeTimeline = actor.Proxy?.DescribeActionTimeline(), NativeDraw = actor.Proxy?.DescribeDrawState(),
                InCombatActors = combatActors.Values.Any(value => ReferenceEquals(value, actor)),
                InFriendlyCombatActors = friends.Any(value => ReferenceEquals(value, actor)) };
        }).ToArray() };

    public void Play(SimEnemy actor)
    {
        if (!actor.IsActive || actor.Dead || actor.BNpcBaseId != 0x333D || !retiring.TryAdd(actor, false)) return;
        actor.StopMoving();
        actor.SetTargetable(false);
        actor.Cast(new EnemyAction(25367) { Effects = [new DsrVisualHitEffect(() => [actor])] }, actor);
    }

    public void Update()
    {
        foreach (var actor in new List<SimEnemy>(retiring.Keys))
        {
            if (!actor.IsActive) { retiring.Remove(actor); continue; }
            if (actor.Proxy is not IActionTimelineReadback readback || !readback.TryReadActionTimeline(SuccessTimeline, out var playback)) continue;
            if (playback.Present) retiring[actor] = true;
            else if (retiring[actor]) { actor.Despawn(); retiring.Remove(actor); }
        }
    }

    public void Clear()
    {
        foreach (var actor in retiring.Keys) actor.Despawn();
        retiring.Clear();
    }
}
