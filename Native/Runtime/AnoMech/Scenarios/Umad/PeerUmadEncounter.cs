using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using static AnoMech.Scenarios.Umad.UmadConstants;

namespace AnoMech.Scenarios.Umad;

// A peer only binds the handles announced by the host. A clone can share the original's base row.
internal sealed class PeerUmadEncounter(SimWorld world, UmadRun run) : ILiveCombatEncounter100
{
    CombatJobSync ICombatEncounter100.GearContract => UmadRun.Equipment;
    public bool LocalSeatOnly => true;
    public IDutyNumbers ObservedNumbers { get; } = new UmadNumbers(world);
    public PartyDefenseWindow DefenseWindow => run.Mirror(world)?.Defense ?? default;
    public (PartyRole Role, float At)? TankLimitBreak => run.Stage == 3 && run.Mirror(world) is { TankAt: > 0 } plan
        ? (plan.TankSeat, plan.TankAt) : null;
    public bool PartyPreparation => Plugin.Game.ActiveScenario == null || run.Mirror(world) is null or { Preparing: true };
    public bool PartyEngaged => !PartyPreparation && run.Mirror(world) is { Cleared: false };
    public float? CountdownRemaining => run.Mirror(world) is { Preparing: true } ? PullCountdown.Remaining(Plugin.Game) : null;
    public SimEnemy? CountdownTarget => run.Mirror(world) is { Preparing: true } frame ? Boss(frame.First, 0, opening: true) : null;
    public bool CanPrecast(SimCharacter source, SimEnemy target, uint action, float castSeconds) =>
        UmadRun.CanOpen(world, source, target, CountdownTarget, action, castSeconds, CountdownRemaining);
    public bool NeedsFullHealth => run.Stage == 3 && UmadNumbers.WhiteHolePending(DamageTargets);
    public bool HoldInput(SimCharacter actor) => UmadNumbers.HoldInput(actor);
    public int ReceivedHealingPercent(SimCharacter target) => UmadNumbers.HealingPercent(target);
    public (bool Ordered, SimCharacter? Target) RecoveryOrder =>
        UmadNumbers.RecoveryOrder(world, run.Stage, run.Mirror(world)?.NextHealing ?? 0);
    public uint Raidwide(uint cast) => UmadNumbers.Raidwide(cast);

    private SimEnemy? Boss(RoomBossRef reference, int index, bool opening = false)
    {
        if (Plugin.Multiplayer?.LiveBoss(reference) is not { IsActive: true } enemy) return null;
        if (run.Stage == 3)
        {
            if (index == 0 && (enemy.BNpcBaseId != BNpcBaseId.ChaosP3 || enemy.SpawnConfig.LayoutId != BNpcLayoutId.ChaosP3) ||
                index == 1 && (enemy.BNpcBaseId != BNpcBaseId.Exdeath || enemy.SpawnConfig.LayoutId != BNpcLayoutId.Exdeath)) return null;
        }
        else
        {
            var expected = UmadRun.BossConfig(run.Stage);
            if (index != 0 || enemy.BNpcBaseId != expected.BNpcBaseId || enemy.SpawnConfig.LayoutId != expected.LayoutId) return null;
            if (opening) return enemy.IsAlive() && enemy.Targetable && enemy.Proxy is { Exists: true } ? enemy : null;
            enemy.HealthFloor = run.Stage == 5 ? 0u : 1u;
        }
        return CombatAttackTarget.Available(enemy) ? enemy : null;
    }

    public IReadOnlyList<SimEnemy> DamageTargets
    {
        get
        {
            if (run.Mirror(world) is not { Cleared: false, Preparing: false } frame) return [];
            var a = Boss(frame.First, 0);
            var b = run.Stage == 3 ? Boss(frame.Second, 1) : null;
            return a == null ? b == null ? [] : [b] : b == null ? [a] : [a, b];
        }
    }

    public bool CanApplyPartyDamage(SimWorld arena, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext accepted) =>
        PartyEngaged && arena == world && arena.DamageContext == accepted && run.Mirror(arena) is { Cleared: false } frame &&
        (Boss(frame.First, 0) == target || run.Stage == 3 && Boss(frame.Second, 1) == target) &&
        UmadRun.CanHit(arena, source, target);
}
