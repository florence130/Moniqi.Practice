using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using System.Numerics;

namespace AnoMech.Core.Combat;

internal static class CombatCastMovement
{
    internal static bool Enabled => Plugin.Multiplayer is { InSession: true, Session.MobileCast: { } shared }
        ? shared : Plugin.Config?.CasterAiMobileCast != false;

    internal static bool IsCasterJob(uint classJob) => classJob is 24 or 28 or 33 or 40 or 25 or 27 or 35 or 42;

    internal static bool CanWalkDuringCast(SimCharacter actor) =>
        IsMobileCaster(actor) && (actor is SimPartyNpc { AiEnabled: true } ||
            actor is SimPlayer && DebugBotControl.Enabled &&
            (Plugin.Game == null || Plugin.Game.World.Party.IsBotDriven(actor)));

    internal static bool IsMobileCaster(SimCharacter actor) =>
        Enabled && actor is { IsForcedMoving: false, ActionsLocked: false, Proxy: { Exists: true } proxy } &&
        IsCasterJob(proxy.ClassJob);

    internal const float MaximumSlideSeconds = .5f;

    internal static bool HasRequiredBar(PlayerAction input, float castSeconds) => castSeconds <= 0 ||
        input.Step == PlayerActionStep.CastStarted && float.IsFinite(input.CastSeconds) && input.CastSeconds > 0;

    internal static bool Interrupts(Vector3? origin, Vector3? current, float remaining, float slideSeconds) =>
        remaining > slideSeconds && (origin is not { } start || current is not { } position ||
            !(Vector3.DistanceSquared(start, position) <= .05f * .05f));
}
