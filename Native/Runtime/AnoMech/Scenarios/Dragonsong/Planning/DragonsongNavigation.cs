using System.Collections.Generic;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight : IPartyNavigation
{
    bool IPartyNavigation.UseSteeredArrival => SourceOwnsActions &&
        (Phase == "P6" && SourceOwnsP6Healing || Phase == "P1" && SourceOwnsP1Support);

    bool IPartyNavigation.UsesCasterArrival(SimParty party, SimCharacter member) => UsesCasterArrival(party, member);

    private bool UsesCasterArrival(SimParty party, SimCharacter member) =>
        SourceOwnsActions && (HasFinalRaidPlan90 || SourceOwnsP1Support) && member is SimPartyNpc npc &&
        party.SwapJobSeat(npc.Role) is PartyRole.CasterDps or PartyRole.RegenHealer or PartyRole.ShieldHealer;

    float? IPartyNavigation.CastDeadline(SimParty party, SimCharacter member, float? casterArrival, float? arrival)
    {
        if (UsesCasterArrival(party, member)) return casterArrival ?? (HasFinalRaidPlan90 ? arrival : null);
        // Only an already-started Iaijutsu may use the P5 opening stack's explicit deadline.
        if (Phase == "P5" && SourceOwnsActions && SourceOwnsP1Support &&
            member is SimPartyNpc { ClassJob: 34, Casting.IsCasting: true }) return casterArrival;
        return null;
    }

    float? IPartyNavigation.TravelSpeed(SimWorld world, SimCharacter member, float distance, bool sprint) =>
        SourceOwnsActions && SourceOwnsP1Support ? NavigationSpeed(world, member, distance, sprint) : null;

    // Action 3 has one charge and a 60s recast. Each AI seat carries its timer across mechanic blocks.
    private readonly Dictionary<SimCharacter, float> sprintReadyAt = [];
    internal float NavigationSpeed(SimWorld world, SimCharacter member, float distance, bool requestSprint)
    {
        member.LimitSprintSpeed = true;
        if (member.HasStatus(50)) return AiManager.SprintSpeed;
        var now = world.Events.Elapsed;
        if (member.SimulatedWalk is { AssignToOwner: true } walk)
        {
            if (!requestSprint || distance <= .4f) return AiManager.RunSpeed;
            walk.RequestSprint(now);
            return AiManager.SprintSpeed;
        }
        if (requestSprint && distance > .4f && member is ISimPartyMember seat && world.Party.IsBotDriven(member) &&
            member is not SimPartyNpc { AiEnabled: false } && member.IsAlive() && !member.MovementLocked &&
            !member.ActionsLocked && !member.Casting.IsBusy && !world.Party.IsUsingLimitBreak(member) && now >= sprintReadyAt.GetValueOrDefault(member))
        {
            seat.UseSprint(10f);
            if (member.HasStatus(50))
            {
                sprintReadyAt[member] = now + 60f;
                return AiManager.SprintSpeed;
            }
        }
        return AiManager.RunSpeed;
    }
}
