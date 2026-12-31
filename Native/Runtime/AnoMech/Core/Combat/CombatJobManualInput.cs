#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal bool InDamageWindow(DamageEventContext context) => Ready && world.DamageContext == context;

    internal ManualActionOrigin? CaptureManualOrigin(SimCharacter actor, SimCharacter target, bool resurrection) =>
        Ready ? ManualActionOrigin.Capture(world, actor, target, resurrection) : null;
}

public sealed partial class CombatJobModelBridge
{
    private sealed class PendingManual(ManualActionOrigin origin)
    {
        internal ManualActionOrigin Origin = origin;
        internal Action? Move;
    }
    private readonly Dictionary<string, PendingManual> pendingManual = [];
    private readonly Dictionary<string, DamageEventContext> releasedManualWindows = [];

    internal const float RoomCastGraceSeconds = 2f;

    // The native end callback can disappear with the player proxy. Only the
    // original, still-unreleased press may expire, even if a sequence is reused.
    internal void WatchRoomCast(string key, PlayerAction action, float castSeconds, Action interrupt)
    {
        if (!pendingManual.TryGetValue(key, out var held)) return;
        var bar = float.IsFinite(action.CastSeconds) ? Math.Max(action.CastSeconds, castSeconds) : castSeconds;
        held.Origin.World.Events.AddUnowned(bar + RoomCastGraceSeconds, () =>
        {
            if (Faulted || !pendingInputs.Contains(key) || pendingManual.GetValueOrDefault(key) != held) return;
            DiagnosticLog.Warn($"[RoomCombat] cast receipt expired job={job} action={action.ActionId} input={action.SourceSequence}");
            interrupt();
        });
    }

    internal void EnterPreparedEncounter(SimWorld world, ManualActionSeat seat)
    {
        AlignEncounterClock(world.Events.Elapsed);
        seat.EnterEncounter();
        foreach (var (key, held) in pendingManual)
            if (friendlyInputs.Contains(key)) held.Origin = held.Origin.EnterEncounter();
        foreach (var key in friendlyInputs)
            if (releasedManualWindows.ContainsKey(key)) releasedManualWindows[key] = world.DamageContext;
    }

    private void RetireUnreleasedInput(string key)
    {
        protectionInputs.Remove(key);
        if (releasedAdloquium?.Origin == key)
        {
            releasedAdloquium = null;
            pendingDeployment = null;
        }
        pendingManual.Remove(key);
        manualResponses.Remove(key);
        pendingInputs.Remove(key);
        cancelledInputs.Add(key);
    }

    // Retain the damage window for delayed hits and ground effects. Once released,
    // a spell no longer needs its original target to stay alive for every tick.
    private bool IsInputCurrent(string key)
    {
        if (cancelledInputs.Contains(key)) return false;
        if (pendingManual.TryGetValue(key, out var held))
            return transport is OwnedWorldCombatTransport { Ready: true } && held.Origin.CanRelease;
        if (releasedManualWindows.TryGetValue(key, out var context))
            return transport is OwnedWorldCombatTransport owner && owner.InDamageWindow(context);
        return InputContextCurrent?.Invoke(key) != false;
    }

    internal bool PressManual(ManualCombatInput input, string key, ushort nativeSequence)
    {
        if (!input.Origin.CanRelease || transport is not OwnedWorldCombatTransport owner ||
            !owner.TryBind(input.Origin.Source.Actor, out var token) || token != source ||
            sequences.ContainsKey(key) || !pendingManual.TryAdd(key, new(input.Origin))) return false;
        var accepted = false;
        try
        {
            accepted = input.Tactics is { } tactics ? PressManualEmergencyTactics(tactics, key, nativeSequence) :
                Press(input.Skill.Key, key, input.Targets, input.Friendly, deferNative: true, friendlyTargets: input.Friends,
                    nativeSequence: nativeSequence, groundPosition: input.Ground, acceptedMudraId: input.Mudra,
                    redMageSwordId: input.Skill.ActionId is >= 45960 and <= 45962 ? input.Skill.ActionId : null,
                    finishWithoutTarget: input.EmptyDance, manualRequest: true);
            return accepted;
        }
        finally
        {
            if (!accepted)
            {
                pendingManual.Remove(key);
                pendingInputs.Remove(key);
                RetireDsrLeyLinesInput(key);
                pendingGroundPlacements.Remove(key);
            }
        }
    }

    private bool ReleaseManual(string key, PendingManual held)
    {
        var actor = held.Origin.Source.Actor;
        if (held.Move != null && (actor.MovementLocked || actor.IsForcedMoving || actor.ActorControl.Confused))
        {
            CancelInput(key);
            return false;
        }
        // Stop retaining actor/proxy references after admission. A delayed tick
        // needs only its damage window, and a second receipt cannot move again.
        pendingManual.Remove(key);
        releasedManualWindows.Add(key, held.Origin.Context);
        if (!CompletePendingInput(key) || Faulted) return false;
        // Keep the issued centre even if the player changes selection while the cast is queued.
        if (job == "SCH" && inputActions.GetValueOrDefault(key) == "DEPLOYMENT_TACTICS" &&
            transport is OwnedWorldCombatTransport owner && owner.TryBind(held.Origin.Target.Actor, out var donor))
            DeployReleasedGalvanize(key, donor!);
        if (ManualTargeting && inputActions.GetValueOrDefault(key) == "SHIRK" && TryGetConfirmedStatusSequence(key, out _))
            held.Origin.World.SimEvents.Threat.Shirk(held.Origin.World, actor, held.Origin.Target.Actor);
        // The client can inspect the next replacement or cast time before the next
        // character tick. Publish the committed local status list in this same release.
        if (localPlayer && ManualTargeting) actor.FlushPendingStatuses();
        held.Move?.Invoke();
        return true;
    }
}
