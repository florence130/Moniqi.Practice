#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly Dictionary<string, uint> nativeInputGlobals = [];

    private bool ReleaseDirectMarker(string sequence)
    {
        if (!pendingDirectReleases.Remove(sequence, out var marker) || releasedSequences.Contains(sequence))
            return true;
        if (marker.Target != source && directTargetSnapshots.TryGetValue(sequence, out var captured) &&
            (!captured.Confirmed || !captured.Targets.ContainsValue(marker.Target)))
            return true;
        if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true } ||
            !transport.TryRead(marker.Target, out var victim, out _) || victim is not { Alive: true, Targetable: true })
            return true;

        // Acknowledge the release once. HP, procs and recovery still wait for impact.
        var target = new GameObjectId { Id = marker.Target.GameObjectId };
        var release = EmitMarkerRelease(sequence, new(marker.Action, ActionType.Action, 0, (ushort)marker.Action,
            0, 0, owner.Rotation, owner.Position, AnimationTarget: target,
            Targets: [new(target, [ActionEffectEntry.ActionMarker(marker.Action, comboContinuations.Contains(sequence))])],
            SourceSequence: nativeSequences.GetValueOrDefault(sequence)));
        if (release == 0)
        {
            Faulted = true;
            Failure = "Direct action release failed.";
            return false;
        }
        releasedSequences.Add(sequence);
        presentedActions[(sequence, marker.Action)] = release;
        transport.Confirm(marker.Target, release, 0, victim.Health);
        if (friendlyOnlyAreaInputs.Contains(sequence) || untargetedDanceInputs.Contains(sequence))
        {
            nativeInputGlobals[sequence] = release;
            ConfirmNativeInput(sequence);
        }
        return true;
    }

    private bool ReleaseStatusInput(string sequence, uint actionId, CombatActorToken recipient)
    {
        try
        {
            if (!transport.TryRead(source, out var actor, out _) || actor is not { Alive: true } ||
                !transport.TryRead(recipient, out var target, out _) || target is not { Alive: true })
                return true;
            if (presentedActions.TryGetValue((sequence, actionId), out var existing))
            {
                ConfirmPresentedInput(sequence, existing);
                return true;
            }
            AssessShieldCopy(actionId, recipient);
            if (actionId == 7385 && Natives.Data?.Action(actionId)?.ReleaseTimeline is { } timeline)
                Natives.TimelinePreload?.Preload([timeline], "Passage of Arms");
            var native = localPlayer ? nativeSequences.GetValueOrDefault(sequence) : (ushort)0;
            var effect = StatusMarkerEffect(actionId, recipient);
            var objectId = new GameObjectId { Id = recipient.GameObjectId };
            var response = EmitMarkerRelease(sequence, new(actionId, ActionType.Action, 0, (ushort)actionId,
                0, 0, actor.Rotation, DsrLeyLinesReleasePosition(sequence, ReleasePosition(sequence, actor.Position)),
                AnimationTarget: objectId, Targets: [new(objectId, [effect])], SourceSequence: native));
            if (response == 0)
                throw new InvalidOperationException("Source status release was not emitted.");
            transport.Confirm(recipient, response, 0, target.Health);
            if (!transport.TryRead(recipient, out var after, out _) || after?.Health != target.Health)
                throw new InvalidOperationException("Source status confirmation did not preserve readable HP.");
            if (UsesSelectedJobRules)
                presentedActions[(sequence, actionId)] = response;
            ConfirmPresentedInput(sequence, response);
            if (actionId is 7538 or 7551 or 3561 or 7385 && transport is OwnedWorldCombatTransport utility)
                utility.ApplyReleasedUtility(source, recipient, actionId);
            if (actionId == SeraphismAction && SeraphismInput100(sequence))
                BeginSeraphism(sequence);
            return true;
        }
        catch (Exception error)
        {
            Faulted = true;
            Failure = error.Message;
            RetireDsrLeyLinesInput(sequence);
            return false;
        }
    }

    private void ConfirmPresentedInput(string sequence, uint response)
    {
        nativeInputGlobals[sequence] = response;
        releasedSequences.Add(sequence);
        ConfirmNativeInput(sequence);
    }

    // The marker shows the actual recipient. The source clock still owns duration, interruption and impact.
    private ActionEffectEntry StatusMarkerEffect(uint actionId, CombatActorToken recipient) => (job, actionId) switch
    {
        ("AST", 3613) => ActionEffectEntry.StatusGain(2283),
        ("PLD", 7385) => ActionEffectEntry.StatusGain(1175),
        ("MCH", 2878) when recipient != source => ActionEffectEntry.StatusGain(861),
        ("MCH", 2887) when recipient != source && UsesSelectedJobRules => ActionEffectEntry.StatusGain(860),
        ("MCH", 7418) when recipient == source => ActionEffectEntry.StatusGain(1205),
        _ => ActionEffectEntry.ActionMarker(actionId)
    };
}
