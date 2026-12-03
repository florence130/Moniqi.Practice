using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong;

internal sealed class DragonsongProgression(SimWorld world, DragonsongFight fight, DragonsongPhaseActors actors,
    Func<DamageApplied, bool>? mechanicDefeat = null)
{
    private readonly int generation = fight.PhaseGeneration;
    private readonly string phase = fight.Phase;
    private uint Primary => phase switch { "P2" => BNpcBaseId.KingThordan, "P3" => BNpcBaseId.Nidhogg, "P4" => BNpcBaseId.LeftEye, "P5" => BNpcBaseId.KingThordanP5, "P6" => BNpcBaseId.NidhoggP6, "P7" => BNpcBaseId.DragonKingThordan, _ => 0 };
    private uint Enrage => phase switch { "P2" => ActionId.AethericBurstP2, "P3" => ActionId.RevengeOfTheHordeP3, "P5" => ActionId.AethericBurstP5, "P6" => ActionId.RevengeOfTheHordeP6, _ => 0 };
    private bool retired;
    private readonly Dictionary<uint, DamageApplied> defeated = [];
    private readonly Dictionary<uint, float> defeatedTimes = [];
    private readonly HashSet<SimEnemy> enrageStarted = [];
    internal bool IsCurrent => !retired && ReferenceEquals(world.Numbers, fight)
        && ReferenceEquals(fight.Progression, this) && fight.PhaseGeneration == generation && fight.Phase == phase && Primary != 0;
    internal bool Defeated { get; private set; }
    internal bool Failed { get; private set; }
    internal float DefeatedAt { get; private set; }
    internal SimEnemy? DefeatedActor { get; private set; }
    internal bool Surrendered { get; private set; }
    internal float SurrenderedAt { get; private set; }
    internal SimEnemy? SurrenderedActor { get; private set; }
    internal bool HasSurrenderGate => IsCurrent && phase == "P5";

    private bool PhaseBoss(uint npc) => npc == Primary || phase == "P4" && npc == BNpcBaseId.RightEye
        || phase == "P6" && npc == BNpcBaseId.HraesvelgrP6;

    internal float? TwinEnrageRemaining()
    {
        if (phase != "P6" || !IsCurrent || Failed || Defeated || enrageStarted.Count != 2) return null;
        float? remaining = null;
        foreach (var dragon in enrageStarted)
        {
            if (defeated.ContainsKey(dragon.BNpcBaseId)) continue;
            if (!dragon.IsAlive() || !dragon.Casting.IsCasting || dragon.Casting.ActionId != Enrage) return null;
            var time = dragon.Casting.Total * (1f - dragon.Casting.Progress);
            remaining = MathF.Min(remaining ?? time, time);
        }
        return remaining;
    }

    internal bool PermitsDeath(uint npc) => IsCurrent && phase != "P5" && PhaseBoss(npc)
        && (phase != "P6" || enrageStarted.Any(actor => actor.BNpcBaseId == npc));

    internal void ObserveStart(EnemyAction action, SimCharacter caster)
    {
        if (!IsCurrent || phase != "P6" || Failed || Defeated || action.ActionId != Enrage
            || caster is not SimEnemy dragon || !PhaseBoss(dragon.BNpcBaseId) || !dragon.IsAlive()
            || !DragonsongPhaseActors.Owns(world, dragon) || dragon.Proxy is not { Exists: true }
            || dragon.Casting.ActionId != Enrage || dragon.Casting.Total <= 0
            || dragon.Casting.ActionExecutionId is not { } execution || execution == Guid.Empty) return;
        enrageStarted.Add(dragon);
        dragon.HealthFloor = 0;
    }

    internal bool TryDefeat(uint npc, out SimEnemy? actor, out float at)
    {
        actor = null;
        at = 0;
        if (!IsCurrent || !defeated.TryGetValue(npc, out var damage) || !actors.RemainsDefeated(damage)) return false;
        actor = (SimEnemy)damage.Target.Actor;
        at = defeatedTimes[npc];
        return true;
    }

    internal void Observe(DamageApplied damage)
    {
        if (!IsCurrent || Defeated || Surrendered || Failed || world.DamageContext != damage.Context
            || damage.Target.Actor is not SimEnemy target) return;
        var party = damage.Source is { } source && world.Party.AllMembers().Any(member => ReferenceEquals(member, source.Actor)
            && member.Proxy is { Exists: true } proxy && proxy.EntityId == source.EntityId
            && proxy.GameObjectId.Id == source.GameObjectId);
        if (phase == "P5")
        {
            if (!party || target.BNpcBaseId != Primary || !DragonsongPhaseActors.Owns(world, target)
                || !target.IsAlive() || target.Proxy is not { Exists: true } proxy
                || proxy.EntityId != damage.Target.EntityId || proxy.GameObjectId.Id != damage.Target.GameObjectId
                || damage.HealthAfter == 0 || damage.HealthBefore <= damage.HealthAfter
                || damage.ActualDelta != damage.HealthBefore - damage.HealthAfter
                || target.Health > damage.HealthAfter || (ulong)damage.HealthAfter * 100 >= (ulong)target.MaxHealth * 3) return;
            Surrendered = true;
            SurrenderedAt = world.Events.Elapsed;
            SurrenderedActor = target;
            return;
        }
        if (!PermitsDeath(target.BNpcBaseId) || !actors.DefeatedBy(damage)
            || !party && mechanicDefeat?.Invoke(damage) != true) return;
        defeated[target.BNpcBaseId] = damage;
        defeatedTimes[target.BNpcBaseId] = world.Events.Elapsed;
        var second = phase == "P4" ? BNpcBaseId.RightEye : BNpcBaseId.HraesvelgrP6;
        if (phase is "P4" or "P6" && !(defeated.ContainsKey(Primary) && defeated.ContainsKey(second)
            && defeated.Values.All(actors.RemainsDefeated))) return;
        Defeated = true;
        DefeatedAt = world.Events.Elapsed;
        DefeatedActor = target;
    }

    internal void Observe(ActionReleased release)
    {
        if (!IsCurrent || Defeated || Surrendered || Failed || Enrage == 0 || release.Sequence == 0
            || release.Action.ActionId != Enrage
            || release.Caster is not SimEnemy caster || !PhaseBoss(caster.BNpcBaseId)
            || !DragonsongPhaseActors.Owns(world, caster)
            || caster.Casting.ActionExecutionId != release.ExecutionId) return;
        Fail(phase is "P3" or "P6" ? "Revenge of the Horde: an original dragon was not defeated before the phase enrage."
            : "Aetheric Burst: Thordan was not defeated before the phase enrage.");
    }

    // Under GodMode a run is watched, not cleared: like a would-be death, a phase enrage is only logged and the
    // boss still dies to the party, so a protected P2-P7 run does not wait in P2 forever after Aetheric Burst
    // (game runs 2026-11-13 23:14, 23:40, 23:58).
    private bool protectedFailureLogged;
    internal void Fail(string reason)
    {
        if (!IsCurrent || Defeated || Surrendered || Failed) return;
        if (AnoMech.Plugin.Game?.GodMode == true)
        {
            if (!protectedFailureLogged) Core.DiagnosticLog.Warn($"[DragonsongProgression] Protected run, would have failed: {reason}");
            protectedFailureLogged = true;
            return;
        }
        Failed = true;
        world.Fail(reason, freeze: true);
    }

    internal void Retire()
    {
        retired = true;
        if (ReferenceEquals(fight.Progression, this)) fight.Progression = null;
    }
}

public sealed partial class DragonsongFight
{
    internal DragonsongProgression? Progression { get; set; }
}
