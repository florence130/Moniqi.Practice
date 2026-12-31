#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private DirectTargetPolicy DirectTargets => new()
    {
        ReleaseArea = profile.Level == 70 && transport is OwnedWorldCombatTransport { ResolveSecondaryAreaAtRelease70: true },
        Manual = ManualTargeting,
        SynchronizedEncounter = transport is OwnedWorldCombatTransport { Encounter90: not null },
        PlannedArea = profile.Level == 90 && BossModWindow?.Impact.SnapshotDirectTargets == true,
        Level100Rules = UsesLevel100JobRules
    };

    private sealed record ConfirmedDirectTargets(uint Action, CombatJobActionMetadata Metadata,
        CombatActorToken Primary, Dictionary<int, CombatActorToken> Targets, bool Confirmed);
    private readonly Dictionary<string, ConfirmedDirectTargets> directTargetSnapshots = [];

    private void CaptureDirectTargets(in PressRequest request, in AdmittedPress actor)
    {
        var skill = actor.Skill;
        if (request.Healing || request.Ground != null || skill.DamagePotency <= 0 && !(job == "MCH" && skill.ActionId == 2878))
            return;
        var targets = request.Targets;
        var policy = DirectTargets;
        if (!policy.Capture(targets.Count))
            return;
        var captured = new ConfirmedDirectTargets(skill.ActionId, actor.Native, targets[0],
            targets.ToDictionary(target => enemyNumbers[target], target => target), false);
        directTargetSnapshots[request.Sequence] = captured with
        {
            Confirmed = !(policy.ReleaseArea && request.DeferNative) && skill.CastSeconds == 0 && DirectTargetsEligible(captured)
        };
    }

    private void ConfirmDirectTargets(string sequence)
    {
        if (!directTargetSnapshots.TryGetValue(sequence, out var direct) || direct.Confirmed)
            return;
        if (!DirectTargets.FilterOnConfirmation(direct.Targets.Count) &&
            !(ManualTargeting && profile.Level is 90 or 100 && GrantsKaeshiOnCompletion(direct.Action)))
        {
            directTargetSnapshots[sequence] = direct with
            {
                Confirmed = DirectTargetsEligible(direct)
            };
            return;
        }
        var allowed = ReachableHostileTargets(direct.Primary, direct.Targets.Values.ToArray(), direct.Metadata);
        directTargetSnapshots[sequence] = direct with
        {
            Confirmed = true,
            Targets = direct.Targets.Where(target => allowed.Contains(target.Value)).ToDictionary()
        };
    }

    private bool DirectTargetsEligible(ConfirmedDirectTargets input)
        => transport.TryRead(source, out var caster, out _) && caster is { Alive: true } &&
            input.Targets.Values.All(token => transport.TryRead(token, out var target, out _) &&
                target is { Alive: true, Targetable: true } && caster.Hostile != target.Hostile &&
                WithinActionRange(caster, target, input.Metadata, input.Primary, true));
}
