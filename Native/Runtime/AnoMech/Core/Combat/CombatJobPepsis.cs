#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

public sealed partial class OwnedWorldCombatTransport
{
    internal sealed record PepsisShield(Guid Execution, uint Status, bool Krasis, bool Autophysis);

    internal PepsisShield? ReadPepsisShield(CombatActorToken sage, CombatActorToken target, float radius)
    {
        if (!JobSync.IsSynchronized() || radius <= 0 || !TryRead(sage, out var from, out _) ||
            from is not { Alive: true } || Get(sage).Proxy.ClassJob != 40 ||
            !TryRead(target, out var to, out _) || to is not { Alive: true, PartyMember: true, Hostile: false } ||
            Vector3.Distance(from.Position, to.Position) > radius + to.HitboxRadius ||
            !shieldOwners.TryGetValue(target, out var layers) ||
            layers.FirstOrDefault(s => s.Source == sage && CombatHealerShieldPolicy.Eukrasian(s.Key.StatusId))
                is not { } shield || !HasConfirmedShield(sage, target, (ushort)shield.Key.StatusId, 0)) return null;
        var actor = Get(target).Actor;
        bool Active(ushort id) => actor.ActiveStatuses.Any(s => s.StatusId == id && s.IsActive);
        return new(shield.OriginalBarrierExecution, shield.Key.StatusId, Active(2622), Active(2621));
    }

    internal bool ConsumePepsisShield(CombatActorToken sage, CombatActorToken target, float radius, Guid execution, uint status)
    {
        if (ReadPepsisShield(sage, target, radius) is not { } current ||
            current.Execution != execution || current.Status != status) return false;
        var layers = shieldOwners[target];
        var shield = layers.First(s => s.Source == sage && s.OriginalBarrierExecution == execution && s.Key.StatusId == status);
        // Conversion withdraws just this cast. It never reports damage or grants Addersting.
        RemoveRoomShield(Get(target).Actor, layers, shield);
        return true;
    }
}

public sealed partial class CombatJobModelBridge
{
    private sealed record PepsisInput(float Radius, List<SourceShield> Shields);
    private readonly Dictionary<string, PepsisInput> pepsisInputs = [];
    private readonly Dictionary<string, HashSet<CombatActorToken>> pepsisConverted = [];

    private object[]? PreparePepsis(CombatJobModelAction skill, string sequence, CombatJobActionMetadata row,
        ref ImmutableArray<CombatActorToken> recipients)
    {
        if (job != "SGE" || skill.ActionId != 24301 || transport is not OwnedWorldCombatTransport owned ||
            !owned.JobSync.IsSynchronized()) return null;
        var shields = new List<SourceShield>();
        var payload = new List<object>();
        foreach (var target in friendlyParty.Append(source).Distinct())
        {
            if (owned.ReadPepsisShield(source, target, row.EffectRange) is not { } layer ||
                !sourceShields.TryGetValue((layer.Execution, target, layer.Status), out var shield)) continue;
            shields.Add(shield);
            payload.Add(new { target = target.InstanceId.ToString("N"), instance = shield.Instance,
                statusId = shield.Status, krasis = layer.Krasis, autophysis = layer.Autophysis });
        }
        pepsisInputs[sequence] = new(row.EffectRange, shields);
        // An empty conversion still acknowledges the button, without a healing event.
        recipients = shields.Count == 0 ? [source] : shields.Select(s => s.Target).ToImmutableArray();
        return payload.ToArray();
    }

    private void ConfirmPepsis(string sequence)
    {
        if (!pepsisInputs.Remove(sequence, out var input) || transport is not OwnedWorldCombatTransport owned) return;
        var converted = pepsisConverted[sequence] = [];
        var retired = new List<string>();
        foreach (var shield in input.Shields)
        {
            if (!SameRecipientLife(sequence, shield.Target) ||
                !owned.ConsumePepsisShield(source, shield.Target, input.Radius, shield.Execution, shield.Status)) continue;
            converted.Add(shield.Target);
            retired.Add(shield.Instance);
            sourceShields.Remove((shield.Execution, shield.Target, shield.Status));
        }
        if (retired.Count > 0)
            ReadState(dispatch(new { op = "confirmPepsis", id, sequence, instances = retired }).GetProperty("state"));
    }

    private bool PepsisRecipientConfirmed(string? origin, CombatActorToken target) =>
        transport is not OwnedWorldCombatTransport owned || !owned.JobSync.IsSynchronized() ||
        origin != null && pepsisConverted.TryGetValue(origin, out var converted) && converted.Contains(target);
}
