#nullable enable
using System;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private readonly record struct HealingStatus(ushort Id, double Remaining, ushort[] Conflicts, bool Active);

    // Only applied payloads enter this projection. The same frozen status row serves every confirmed recipient.
    // Keep the source's historical receipt, but stop reading party members once its last status expires.
    private sealed class HealingProjection(CombatHealingPayloadRule rule)
    {
        private readonly HealingStatus[] statuses = new HealingStatus[rule.Companions.Length + (rule.Hot == null ? 0 : 1)];
        public bool Complete { get; private set; }

        public ReadOnlySpan<HealingStatus> Read(JsonElement row)
        {
            var companions = row.GetProperty("companions");
            if (companions.GetArrayLength() != rule.Companions.Length)
                throw new InvalidOperationException("Recovery companions differ from their reviewed profile.");

            // The source enumerates Companions in rule order. Reject missing or repeated rows
            // before they can overwrite another status or reach a party member.
            var count = 0;
            foreach (var companion in companions.EnumerateArray())
            {
                var spec = rule.Companions[count];
                statuses[count++] = VerifiedStatus(companion, spec.StatusId, spec.Resource, spec.MaximumDuration, spec.ConflictingStatuses);
            }
            var hot = row.GetProperty("hot");
            if (hot.ValueKind != JsonValueKind.Null)
            {
                if (hot.ValueKind != JsonValueKind.Object || rule.Hot is not { } spec)
                    throw new InvalidOperationException("The recovery over time effect is absent from its reviewed profile.");
                statuses[count++] = VerifiedStatus(hot, spec.StatusId, spec.Resource, spec.MaximumDuration, []);
            }
            var active = statuses.AsSpan(0, count);
            Complete = true;
            foreach (ref readonly var status in active)
                if (status.Remaining > 0) Complete = false;
            return active;
        }

        private static HealingStatus VerifiedStatus(JsonElement row, ushort id, string resource, double maximum, ushort[] conflicts)
        {
            var remaining = row.GetProperty("remaining").GetDouble();
            if (row.GetProperty("statusId").GetUInt16() != id || !row.GetProperty("resource").ValueEquals(resource) ||
                !double.IsFinite(remaining) || remaining > maximum + .001)
                throw new InvalidOperationException("Recovery status identity or duration differs from its reviewed version profile.");
            return new(id, remaining, conflicts, remaining > 0 && row.GetProperty("value").GetDecimal() > 0);
        }
    }
}
