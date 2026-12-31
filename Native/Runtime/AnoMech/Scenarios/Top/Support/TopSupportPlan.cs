using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top;

internal readonly partial struct TopSupportPlan
{
    private const uint WhiteMage = 24;
    private const uint Scholar = 28;
    private const uint Sage = 40;
    private TopRun Run
    {
        get;
    }
    private SimParty Party
    {
        get;
    }
    private SimCharacter Source
    {
        get;
    }
    private uint Job
    {
        get;
    }
    private PartyRole Role
    {
        get;
    }
    private TankDefenses90 Tank => CombatDefensiveActions.Tank90(Job);
    private uint Ranged => CombatDefensiveActions.Ranged(Job);
    private SimEnemy? Boss => Run.Boss;
    private SimCharacter? Holder => Boss is { } boss ? ((IPartyEnmitySource)Run).EnmityHolder(boss) : null;

    internal TopSupportPlan(TopRun run, SimParty party, SimCharacter source, uint job, PartyRole role)
    {
        Run = run;
        Party = party;
        Source = source;
        Job = job;
        Role = role;
    }

    private bool Injured(float ratio, int count = 1, bool includeShields = false)
    {
        foreach (var member in Party.ActiveMembers())
        {
            var current = member.Health + (includeShields ? member.ConfirmedShieldHp : 0);
            if (current < member.MaxHealth * ratio && --count == 0)
                return true;
        }
        return false;
    }

    private bool NeedsBarrier(float duration, int count = 1, bool skipTanks = false, float minimum = .075f)
    {
        foreach (var member in Party.ActiveMembers())
        {
            if (skipTanks && (member is not ISimPartyMember seat || seat.Role.IsTank()))
                continue;
            if (member.FindStatus(297, Source.GameObjectId) is { } shield && shield.RemainingTime > duration &&
                member.ConfirmedShieldHp >= member.MaxHealth * minimum)
                continue;
            if (--count == 0)
                return true;
        }
        return false;
    }

    private readonly record struct Window(float Start, float End, uint Action, bool AtCenter = false, bool WeaveOnly = false);

    // Overlapping windows are ordered by action priority, including a ground action before a weave.
    private sealed class Schedule(params Window[] windows)
    {
        internal IEnumerable<EncounterSupport90> At(float clock)
        {
            foreach (var window in windows)
                if (clock >= window.Start && clock < window.End)
                    yield return new(window.Action, window.AtCenter ? Vector3.Zero : null, window.WeaveOnly);
        }
    }
}
