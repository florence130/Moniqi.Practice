using System;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Core.EnemyActions;

internal static class DamageCheck
{
    // Null when the hit is survivable, otherwise why it kills ("" when it simply does).
    // checkMitigation false: the hit has a real number, so HP decides survival, not a required
    // mitigation fraction.
    public static string? LethalCause(SimCharacter target, VulnSpec spec, Severity severity, DamageKind kind, SimParty party, bool checkMitigation = true)
    {
        if (spec.Protections.Any(id => target.FindStatus(id) != null)) return null;
        if (severity.Kind == SeverityKind.Lethal) return MissingProtection(spec) ?? "";
        // Ordinary vulnerability and role checks run before the numerical damage path.
        if (target.ResurrectionActionLocked) return null;
        var vuln = CarriedVulnerability(target, spec);
        // With no incoming HP quote the mechanic still checks a confirmed
        // self-applied invulnerability. Numeric hits use their own floor quote.
        if (checkMitigation && vuln != null && spec.TankInvulnerabilityCoversVulnerability &&
            IsTank(target) && (IncomingDamage.HasSelfImmunity(target) || IncomingDamage.HasSelfFloor(target))) return null;
        if (vuln is { RequiredMitigation: null }) return "had vuln up debuff";
        if (severity.Kind == SeverityKind.TankBuster && !IsTank(target)) return "tank buster";
        if (!checkMitigation) return null;
        if (Survives(target, party, MathF.Max(severity.MinMitigation, vuln?.RequiredMitigation ?? 0f), kind)) return null;
        return vuln != null ? "not enough mitigation for a hit with vuln up" : "not enough mitigation";
    }

    private static string? MissingProtection(VulnSpec spec)
        => spec.Protections.Count > 0 ? $"no {Natives.Data.StatusName(spec.Protections[0])}" : null;

    public static bool IsTank(SimCharacter target) => target is ISimPartyMember { Role: PartyRole.OffTank or PartyRole.MainTank };

    private static Vulnerability? CarriedVulnerability(SimCharacter target, VulnSpec spec)
    {
        foreach (var vuln in spec.Vulnerabilities)
        {
            var present = spec.MatchAnySource
                ? target.ActiveStatuses.Any(s => s.StatusId == vuln.StatusId && s.Stacks >= vuln.MinStacks)
                : target.FindStatus(vuln.StatusId) is { } status && status.Stacks >= vuln.MinStacks;
            if (!present) continue;
            DiagnosticLog.Info($"[EnemyAction] {(target as ISimPartyMember)?.Role} is hit carrying vuln up {vuln.StatusId}: needs {(vuln.RequiredMitigation is { } required ? $"{required:P0} mitigation" : "nothing, always lethal")}.");
            return vuln;
        }
        return null;
    }

    // Only a human's own statuses are ever checked: a bot always passes. Spends the target's shields.
    private static bool Survives(SimCharacter target, SimParty party, float requiredMitigation, DamageKind kind)
    {
        if (requiredMitigation <= 0f || !ChecksMitigation(target, party)) return true;
        var effective = Mitigation.Effective(target.ActiveStatusSnapshot.Select(s => s.StatusId), kind);
        Mitigation.SpendShields(target);
        var survives = effective >= requiredMitigation - 0.0005f;
        DiagnosticLog.Info($"[EnemyAction] Mitigation check: {(target as ISimPartyMember)?.Role} has {effective:P1} {kind}, needs {requiredMitigation:P1} -- {(survives ? "survives" : "dies")}.");
        return survives;
    }

    private static bool ChecksMitigation(SimCharacter target, SimParty party)
        => Mitigation.Required && target is ISimPartyMember && !party.IsBotDriven(target);
}
