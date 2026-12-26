using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Scenarios.Dragonsong;

internal sealed class DragonsongLimitBreak(SimWorld world)
{
    // P5 Starstorm's first damage was 3.734–3.738s after release. The shared
    // action handler applies a single impact time to the entire ground circle.
    internal static float CasterDelay(uint action) => action == 204 ? 3.736f : SimParty.CasterLimitBreakDelay;
    internal static uint Damage(uint action) =>
        LimitBreakHandler.DamageAtMeleeReference(action, LimitBreakHandler.MeleeThreeDamage);

    private IPhase? previous;
    private bool checkpointResetScheduled;

    internal void Enter(IPhase phase, bool atMeteors = false)
    {
        if (ReferenceEquals(previous, phase)) return;
        var initial = previous == null;
        previous = phase;
        Configure(phase);
        if (!initial) return;

        // A practice entry represents a party arriving with gauge earned in the preceding phases.
        var bars = phase == DragonsongZone.Nidhogg ? 1.496f
            : phase == DragonsongZone.Eyes ? 2.42f
            : phase == DragonsongZone.Rescue || phase == DragonsongZone.Dragons || phase == DragonsongZone.DragonKing ? 3f
            : phase == DragonsongZone.ThordanReturns ? (atMeteors ? 1.246f : .192f) : 0f;
        world.Party.LimitBreak.Set(bars);
    }

    internal void Observe(ActionReleased release)
    {
        if (previous != DragonsongZone.PureOfHeart || checkpointResetScheduled || release.Sequence == 0
            || release.Action.ActionId != DragonsongConstants.ActionId.PureOfHeart
            || release.Caster is not SimEnemy { BNpcBaseId: DragonsongConstants.BNpcBaseId.SerCharibert } caster
            || caster.Casting.ActionExecutionId != release.ExecutionId
            || ActionActorSnapshot.Capture(caster) is not { } original) return;
        checkpointResetScheduled = true;
        var context = world.DamageContext;
        world.Events.Add(MathF.Max(0, release.WorldTime + 3.16f - world.Events.Elapsed), () =>
        {
            if (!original.IsCurrent || world.DamageContext != context) return;
            Configure(DragonsongZone.Thordan);
            world.Party.LimitBreak.Set(0);
        });
    }

    private void Configure(IPhase phase)
    {
        var opening = phase == DragonsongZone.Knights || phase == DragonsongZone.PureOfHeart;
        world.Party.LimitBreak.ConfigureEncounterPassive(world.Party.FilledSlots()
                .Select(slot => new LimitBreakPartyMember(slot.member is SimPartyNpc npc ? npc.ClassJob : slot.member.Proxy?.ClassJob ?? 0, slot.role)),
            opening ? (byte)2 : (byte)3,
            opening ? (ushort)140 : phase == DragonsongZone.Rescue ? (ushort)110 : (ushort)220,
            world.Events.Elapsed);
    }

    internal void Tick() => world.Party.LimitBreak.AdvanceReferencePassive(world.Events.Elapsed, true);
}
