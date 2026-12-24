#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public static class CombatEnemyAreaMitigation
{
    public const string Profile80 = "cn-2026.10.06-owned-enemy-area-mitigation80-v1";
    public const string Profile90 = "cn-2026.10.06-owned-enemy-area-mitigation90-v1";
    public const uint Action = 7535;
    public const ushort Status = 1193;
    public const float Radius = 5;
    public const double Duration = 10;
    public static bool Supports(string job, int level) => level is 80 or 90 && job is "PLD" or "WAR" or "DRK" or "GNB";
    internal static string? ProfileFor(string job, int level) =>
        !Supports(job, level) ? null : level == 80 ? Profile80 : Profile90;
}

public sealed record CombatEnemyAreaMitigationRelease(string Sequence, uint GlobalSequence,
    IReadOnlyList<CombatActorToken> Targets, double Remaining);

public interface ICombatEnemyAreaMitigationTransport
{
    CombatEnemyAreaMitigationRelease ReleaseEnemyAreaMitigation(CombatActorToken provider, string job, int level,
        string sequence, double remaining, ushort nativeSequence);
    void ClearEnemyAreaMitigations(CombatActorToken provider);
}

public sealed partial class CombatJobModelBridge
{
    private readonly string? enemyAreaMitigationProfile;
    private readonly HashSet<string> enemyAreaInputs = [];
    private readonly HashSet<string> completedEnemyAreaInputs = [];
    private readonly List<CombatEnemyAreaMitigationRelease> enemyAreaReleases = [];
    public bool EnemyAreaMitigationEnabled => enemyAreaMitigationProfile != null;
    public IReadOnlyList<CombatEnemyAreaMitigationRelease> EnemyAreaMitigationReleases => enemyAreaReleases;
    private bool IsEnemyAreaMitigation(CombatJobModelAction action)
        => EnemyAreaMitigationEnabled && action.ActionId == CombatEnemyAreaMitigation.Action;

    private void ValidateEnemyAreaInput(CombatJobModelAction action, IReadOnlyList<CombatActorToken> targets,
        bool healing, CombatJobActionMetadata native)
    {
        if (!IsEnemyAreaMitigation(action)) return;
        if (!healing || targets.Count != 1 || targets[0] != source ||
            native is not { HasTargetPermissions: true, CanTargetSelf: true, CanTargetHostile: false, Range: 0,
                CastType: 2, EffectRange: 5 })
            throw new InvalidOperationException("Reprisal requires its reviewed owned self-centered input.");
    }

    private bool OwnedEnemyAreaResource(JsonElement resource)
        => EnemyAreaMitigationEnabled && resource.GetProperty("key").GetString() == "REPRISAL";

    private void SynchronizeEnemyAreaMitigation()
    {
        if (!EnemyAreaMitigationEnabled || Faulted) return;
        foreach (var resource in snapshot.GetProperty("resources").EnumerateArray())
        {
            if (!OwnedEnemyAreaResource(resource) || resource.GetProperty("value").GetDecimal() <= 0 ||
                !resource.GetProperty("enabled").GetBoolean() || resource.GetProperty("remaining").ValueKind != JsonValueKind.Number ||
                resource.GetProperty("remaining").GetDouble() is not > 0 ||
                !resource.TryGetProperty("grant", out var grant) || grant.ValueKind != JsonValueKind.Object ||
                grant.GetProperty("sequence").GetString() is not { } sequence || !enemyAreaInputs.Contains(sequence) ||
                pendingInputs.Contains(sequence) || cancelledInputs.Contains(sequence) || !completedEnemyAreaInputs.Add(sequence)) continue;
            try
            {
                if (grant.GetProperty("actionId").GetUInt32() != CombatEnemyAreaMitigation.Action ||
                    transport is not ICombatEnemyAreaMitigationTransport area)
                    throw new InvalidOperationException("Enemy-area grant lost its original source action or transport.");
                if (!transport.TryRead(source, out var owner, out _) || owner is not { Alive: true }) continue;
                var nativeSequence = localPlayer && nativeSequences.TryGetValue(sequence, out var request) ? request : (ushort)0;
                var released = area.ReleaseEnemyAreaMitigation(source, job, profile.Level, sequence,
                    resource.GetProperty("remaining").GetDouble(), nativeSequence);
                AcknowledgeInputEffect(sequence, released.GlobalSequence);
                enemyAreaReleases.Add(released);
                nativeInputGlobals[sequence] = released.GlobalSequence;
                releasedSequences.Add(sequence);
                ConfirmNativeInput(sequence);
            }
            catch (Exception error) { Faulted = true; Failure = error.Message; }
        }
    }
}

public sealed partial class OwnedWorldCombatTransport : ICombatEnemyAreaMitigationTransport
{
    private sealed record EnemyAreaStatus(SimStatus Status, long Revision);
    private readonly Dictionary<CombatActorToken, List<EnemyAreaStatus>> enemyAreaStatuses = [];

    public CombatEnemyAreaMitigationRelease ReleaseEnemyAreaMitigation(CombatActorToken provider, string job, int level,
        string sequence, double remaining, ushort nativeSequence)
    {
        if (!CombatEnemyAreaMitigation.Supports(job, level) || string.IsNullOrWhiteSpace(sequence) ||
            !double.IsFinite(remaining) || remaining <= 0 || remaining > CombatEnemyAreaMitigation.Duration ||
            !TryRead(provider, out var caster, out _) || caster is not { Alive: true, Hostile: false } ||
            Get(provider).Proxy.ClassJob != CombatJobCatalog.Jobs.Single(j => j.Key == job).JobId)
            throw new InvalidOperationException("Enemy-area release requires its matching tank and source lifetime.");
        var targets = new List<CombatActorToken>();
        foreach (var enemy in world.Children.OfType<SimEnemy>())
        {
            if (!TryBind(enemy, out var token) || !TryRead(token!, out var actor, out _) ||
                actor is not { Alive: true, Hostile: true, Targetable: true }) continue;
            if (System.Numerics.Vector3.Distance(caster.Position, actor.Position) <= CombatEnemyAreaMitigation.Radius + actor.HitboxRadius)
                targets.Add(token!);
        }
        if (targets.Count > 16) throw new InvalidOperationException("Enemy-area response exceeds the native target capacity.");
        var recipients = targets.Count == 0 ? new[] { provider } : targets.ToArray();
        var response = Emit(provider, new(CombatEnemyAreaMitigation.Action, ActionType.Action, 0,
            (ushort)CombatEnemyAreaMitigation.Action, 0, 0, caster.Rotation, caster.Position,
            AnimationTarget: new GameObjectId { Id = provider.GameObjectId },
            Targets: recipients.Select(t => new ActionEffectTarget(new GameObjectId { Id = t.GameObjectId },
                [ActionEffectEntry.ActionMarker(CombatEnemyAreaMitigation.Action)])).ToArray(), SourceSequence: nativeSequence));
        if (response == 0) throw new InvalidOperationException("Enemy-area native response was not emitted.");
        for (var i = 0; i < recipients.Length; i++)
        {
            if (!TryRead(recipients[i], out var actor, out _) || actor is not { Alive: true })
                throw new InvalidOperationException("Enemy-area response recipient lost its accepted lifetime.");
            Confirm(recipients[i], response, (byte)i, actor.Health);
        }
        if (!enemyAreaStatuses.TryGetValue(provider, out var retained)) enemyAreaStatuses[provider] = retained = [];
        retained.RemoveAll(s => !s.Status.IsActive);
        foreach (var target in targets)
        {
            var status = Get(target).Actor.AddStatus(CombatEnemyAreaMitigation.Status, (float)remaining,
                sourceObject: Get(provider).Actor.GameObjectId);
            if (status == null) throw new InvalidOperationException("Enemy-area recipient rejected the confirmed status.");
            retained.Add(new(status, status.Revision));
        }
        return new(sequence, response, targets.ToArray(), remaining);
    }

    public void ClearEnemyAreaMitigations(CombatActorToken provider)
    {
        if (!enemyAreaStatuses.Remove(provider, out var statuses)) return;
        foreach (var retained in statuses)
            if (retained.Status.IsActive && retained.Status.Revision == retained.Revision) retained.Status.Despawn();
    }
}
