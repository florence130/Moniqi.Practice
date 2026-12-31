using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P4PerfectAlexander;

internal sealed partial class PerfectAlexander
{
    private sealed class PunishmentWindow(float start, bool shared)
    {
        internal float Start => start;
        internal bool Shared => shared;
        internal SimCharacter? CapitalTarget;
        internal SimCharacter? PunishmentTarget;
        internal SimCharacter? Successor;
        internal bool Shirked;
    }

    private PunishmentWindow? punishment;
    private const uint Rampart = 7531, Shirk = 7537;
    // Model a missed swap as a physical vulnerability check. No measured multiplier is available.
    private static readonly EnemyAction PerfectAttack = TeaHits.Hit(TeaSkill.PerfectAttack) with
    {
        Effects = [Damage(TeaActions.PhysicallyVulnerable)]
    };
    private static readonly EnemyAction Punishment = TeaHits.Hit(TeaSkill.Punishment) with
    {
        Effects = [Damage(Severity.TankBuster), ApplyStatus(StatusId.PhysicalVulnerabilityUp, 30)]
    };

    // Start is the end of the Capital cast. The first set is shared. The last two use
    // the current holder's own invulnerability, without resetting threat between sets.
    internal void SchedulePunishment(float start, bool shared)
    {
        var window = new PunishmentWindow(start, shared);
        Move(start - 3.8f, seat => seat == MainTank || shared && seat < 2 ? new(0, -5) : new(0, 5));
        At(start - 3, () =>
        {
            punishment = window;
            boss.Cast((uint)TeaSkill.Capital);
        });
        At(start, () => window.CapitalTarget = Tank(boss));
        foreach (var offset in new[] { 3.1f, 4.2f, 5.3f })
            At(start + offset, () => CapitalHit(window));
        At(start + 4.2f, () => CastPunishment(window));
        Move(start + 5.6f, seat => seat >= 2 ? null : shared ? new(seat == 0 ? -4 : 4, -5)
            : Seat(seat) != window.PunishmentTarget ? new(0, 5) : null);
        At(start + 10, () => punishment = null);
        Move(start + 10.1f, DefaultPosition);
    }

    private void CapitalHit(PunishmentWindow window)
    {
        if (window.CapitalTarget is not { } tank || !TeaCombatRoster.CurrentTank(World, tank)) return;
        // A movement drill checks mitigation through the shared drill policy. Numerical
        // combat requires actual protection on each understacked hit.
        var hit = !Numerical && !window.Shared ? TeaHits.Hit(TeaSkill.CapitalHit) with
        {
            Effects = [Damage(split: Distribution.Stack(2, Severity.TankBuster.MinMit(1)))]
        } : TeaHits.Stack(TeaSkill.CapitalHit, 2);
        Helper(Flat(tank))?.Cast(hit, tank);
    }

    private void CastPunishment(PunishmentWindow window)
    {
        if (Tank(boss) is not { } victim || victim is not ISimPartyMember member) return;
        window.PunishmentTarget = victim;
        boss.Cast(Punishment, victim);
        window.Successor = Seat(1 - (int)member.Role);
        if (!Numerical && Routing && window.Successor is { } next && Party.IsBotDriven(next)) Exchange(boss, next);
    }

    internal override uint? AssignedAbility(SimCharacter actor, SimEnemy target) =>
        Numerical && Routing && target == boss && punishment?.Successor == actor && Tank(boss) != actor &&
        TeaCombatRoster.CurrentTank(World, actor) && Party.IsBotDriven(actor) ? Provoke : null;

    internal override IEnumerable<EncounterSupport90> Support(SimCharacter actor)
    {
        if (punishment is not { } window || !Numerical || !Routing || !Party.IsBotDriven(actor) ||
            !TeaCombatRoster.CurrentTank(World, actor) || actor.Proxy == null) return Triage(actor);
        return TankSupport(window, actor, actor.Proxy.ClassJob);
    }

    private IEnumerable<EncounterSupport90> TankSupport(PunishmentWindow window, SimCharacter actor, uint job)
    {
        var elapsed = Time - window.Start;
        var defenses = CombatDefensiveActions.Tank90(job);
        if (window.Shared && elapsed < 3)
        {
            yield return new(defenses.Long);
            yield return new(Rampart);
        }
        if (!window.Shared && elapsed is >= 1 and < 3.1f && actor == window.CapitalTarget)
            yield return new(defenses.Invulnerability);
        if (ShirkTarget(window, actor) is { } next) yield return new(Shirk, Recipient: next);
    }

    private SimCharacter? ShirkTarget(PunishmentWindow window, SimCharacter actor) =>
        !window.Shirked && actor == window.PunishmentTarget && window.Successor is { } next &&
        TeaCombatRoster.CurrentTank(World, next) && Tank(boss) == next ? next : null;

    internal override void SupportReleased(SimCharacter actor, uint action)
    {
        if (action != Shirk || !Numerical || !Routing || !Party.IsBotDriven(actor) ||
            punishment is not { } window || ShirkTarget(window, actor) is not { } next) return;
        window.Shirked = true;
        World.SimEvents.Threat.Shirk(World, actor, next);
    }
}
