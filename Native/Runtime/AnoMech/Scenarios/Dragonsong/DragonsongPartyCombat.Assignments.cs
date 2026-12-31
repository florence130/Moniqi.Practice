#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongPartyCombat
{
    private readonly Dictionary<SimPartyNpc, string> refusals = [];
    internal string? RefusalOf(SimPartyNpc bot) => refusals.GetValueOrDefault(bot);

    private bool Refuse(SimPartyNpc bot, string why)
    {
        refusals[bot] = why;
        return false;
    }

    private sealed record Planned(DragonsongFight Fight, int Generation, DragonsongFight.Move Move, SimEnemy? Boss) : IAssignment
    {
        public bool Current(SimWorld world) => ReferenceEquals(DragonsongFight.Of(world), Fight) && Fight.PhaseGeneration == Generation;
        public void Confirm(SimPartyNpc source, float now) => Fight.ConfirmPlannedAction(source, Move, Boss, now);
    }

    private protected override void PressAssignments(SimWorld world, HashSet<SimPartyNpc> pressed)
    {
        if (DragonsongFight.Of(world) is not { } fight) return;
        fight.PressDue(world, FreeForAssignment, resolver.OwnsRequiredActions
            ? (bot, move, enemy, target) => TryBeginRequired(world, fight, bot, move, enemy, target)
            : null, RefusalOf, pressed);
        if (fight.FinalLimitBreakUser(world) is SimPartyNpc { AiEnabled: true } melee && !pressed.Contains(melee) &&
            ReadyForLimitBreak(melee, world.Events.Elapsed) &&
            Target(world, melee) is { BNpcBaseId: DragonsongConstants.BNpcBaseId.DragonKingThordan } king &&
            world.Party.UseMeleeLimitBreak(melee.Role, king)) pressed.Add(melee);
    }

    internal (uint Action, SimEnemy Knight, Guid Execution)? ObservedP1Interrupt(SimWorld world, uint job, PartyRole? sourceSeat = null)
    {
        if (!resolver.OwnsRequiredActions || DragonsongFight.Of(world)?.Phase != "P1") return null;
        var action = job switch { 19 or 21 or 32 or 37 => 7538u, 23 or 31 or 38 => 7551u, _ => 0u };
        if (action == 0 || world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.IsActive && !e.Dead && e.Targetable
                && e.BNpcBaseId == DragonsongConstants.BNpcBaseId.SerAdelphel && e.IsCasting
                && e.Casting.ActionId == DragonsongConstants.ActionId.HoliestHallowing) is not { } knight
            || knight.Casting.ActionExecutionId is not { } execution
            || InterruptPending(execution)) return null;
        if (DragonsongFight.Of(world) is { SourceOwnsP1Support: true } fight &&
            knight.Casting.Total * (1f - knight.Casting.Progress) > 1.8f &&
            P1Knights.DragonsongP1KnightsMoguAi.InterruptSeat(world, fight.LogTime(world)) is { } lead &&
            (sourceSeat ?? world.Party.PlayerRole) != lead && world.Party.Get(lead) is { } assigned &&
            assigned.IsAlive() && !assigned.ActionsLocked &&
            assigned.Proxy?.ClassJob is 19 or 21 or 32 or 37 or 23 or 31 or 38) return null;
        return (action, knight, execution);
    }

    private protected override bool TryInterrupt(SimWorld world, SimPartyNpc source, NpcCombatPreset preset)
    {
        if (ObservedP1Interrupt(world, source.ClassJob, source.Role) is not { } observed) return false;
        var (action, knight, execution) = observed;
        if (!resolver.TryPrepareRequiredAction(world, source, preset, new(action, knight, "Interrupt Holiest Hallowing"), out var plan)
            || plan is null) return false;
        if (plan.ActionId != action || plan.CastSeconds != 0 || !plan.SourceOwnedMana)
        {
            resolver.CancelPrepared(source, plan);
            return false;
        }
        return Begin(world, source, knight, preset, plan, false, interruptCast: new(DragonsongConstants.ActionId.HoliestHallowing, execution));
    }

    private bool TryBeginRequired(SimWorld world, DragonsongFight fight, SimPartyNpc source, DragonsongFight.Move move,
        SimEnemy? boss, SimCharacter? on)
    {
        if (!NpcCombatPresets.TryGet(source.ClassJob, out var preset) || preset == null) return Refuse(source, "no preset");
        if (DragonsongFight.Intent(source, move, boss, on) is not { } intent) return Refuse(source, "no intent (kit or target)");
        if (!resolver.TryPrepareRequiredAction(world, source, preset, intent, out var plan) || plan == null)
            return Refuse(source, $"source refused {intent.ActionId}: {resolver.RequiredRefusal ?? "unknown"}");
        if (plan.ActionId != intent.ActionId || plan.CastSeconds != 0)
        {
            resolver.CancelPrepared(source, plan);
            return Refuse(source, $"source planned {plan.ActionId} cast {plan.CastSeconds}s for {intent.ActionId}");
        }
        return Begin(world, source, intent.Target, preset, plan, intent.Target is not SimEnemy,
            new Planned(fight, fight.PhaseGeneration, move, boss)) || Refuse(source, LastRefusal(source));
    }
}
