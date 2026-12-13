using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Uwu.UwuConstants;

namespace AnoMech.Scenarios.Uwu;

// Checkpoint at the Spiny Plume's lethal hit. Its tank already holds two Cyclone stacks.
public sealed class UwuGarudaThermal : IScenario
{
    private sealed class CleansesAi : IScenarioAi { public string Name => "Staggered cleanses and tether intercepts"; }
    private static readonly EnemyAction Gigastorm = new(11078) { Effects = [Damage(Severity.Lethal)] };
    private static readonly EnemyAction Friction = new(11080) { Effects = [Damage(), ApplyStatus(StatusId.ThermalLow, 0)] };
    private static readonly EnemyAction Mesohigh = UwuActions.Mesohigh with
    {
        CaptureActorState = true,
        Effects = [Damage(ProtectedBy(StatusId.ThermalLow), Severity.Lethal), ApplyStatus(StatusId.MesohighProtection, 3f, delayToEffectResult: true)],
    };
    // UNVERIFIED: Gigastorm's persistent field radius is not in its Action row.
    private const float FieldRadius = 6f;
    private SimWorld world = null!;
    private SimEnemy garuda = null!, plume = null!;
    private Vector3 fieldCenter;
    private bool fieldOpen;
    private readonly HashSet<Guid> releasedMesohigh = [];

    internal void BindPlume(SimWorld owner, SimEnemy boss, SimEnemy spiny)
    {
        world = owner;
        garuda = boss;
        plume = spiny;
        fieldOpen = false;
        spiny.FinalActionOnLethalHit = Gigastorm;
    }

    public string Name => "Garuda awakening: Thermal Low";
    public IPhase Phase => UwuZone.Garuda;
    public IReadOnlyList<IScenarioAi> AiStrats { get; } = [new CleansesAi()];

    public void Run(SimWorld world, int? selectedAi)
    {
        this.world = world;
        releasedMesohigh.Clear();
        fieldOpen = false;
        garuda = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Garuda, BNpcNameId.Garuda, Level: 70,
            Placement: new(new(-6, 0, 0), MathF.PI / 2), MaxHealth: 1664845))!;
        plume = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SpinyPlume, BNpcNameId.SpinyPlume, Level: 70, MaxHealth: 71878, InitialHealth: 1))!;
        world.Party.Get(PartyRole.OffTank)?.AddStatus(StatusId.ThermalLow, stacks: 2);
        world.Events.Add(0, () => plume.Cast(Gigastorm));
        world.Events.Add(29f, CloseField);
        ScheduleFriction(12.468f, 18.571f);
        ExplainThermal(world);
        ScheduleTethers(33f, 18f, selectedAi.HasValue);
        if (selectedAi.HasValue)
        {
            var moves = new AiManager(world);
            moves.Move(0, () => AiMove.All(new(7.5f, 0)), jitter: 0);
            moves.Move(8.2f, () => AiMove.Single(PartyRole.OffTank, new(4.5f, 0)), jitter: 0);
            ScheduleCleanses(moves, 10f, 16.4f, 22f, 26f);
        }
    }

    internal static void ExplainThermal(SimWorld world)
    {
        world.Teaching.Explain(0, 9, "风神 · 羽毛", "", role => role == PartyRole.OffTank
            ? "先去东侧圈外，等羽毛炸完再独自进圈消两层，消完立刻出圈。"
            : "去东侧圈外躲羽毛，等 ST 独自消完两层。");
        world.Teaching.Explain(9, 7, "风神 · 第一轮低气压", "", role => role switch
        {
            PartyRole.OffTank => "回东侧圈外，留两轮低气压接东线。",
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB => "留在东侧圈外，攒两层后按 D1、D2 顺序消。",
            _ => "ST 出圈后进圈，等第一轮低气压消掉再出圈。",
        });
        world.Teaching.Explain(16, 5, "风神 · 第二轮低气压", "", _ => "东侧圈外集合吃第二轮低气压，等近战依次消层。");
        world.Teaching.Explain(21, 4, "风神 · 近战消层", "", role => role == PartyRole.MeleeDpsA ? "D1 先进圈消两层。" : "");
        world.Teaching.Explain(25, 4, "风神 · 近战消层", "", role => role == PartyRole.MeleeDpsB ? "D2 等 D1 旋风结束再进圈消两层。" : "");
        world.Teaching.Explain(29, 9, "风神 · 姐妹接线", "", role => role switch
        {
            PartyRole.OffTank => "回场中，出线后向东截线，保持到命中消两层。",
            PartyRole.CasterDps => "回场中，出线后向西截线，保持到命中消一层。",
            _ => "回场中站定，让 ST 接东线、D4 接西线。",
        });
    }

    // The pull clock keeps running while the original plume is engaged or releasing Gigastorm.
    internal void ScheduleOpening(bool ai)
    {
        float now = world.Events.Elapsed;
        ScheduleFriction(49.624f - now, 55.727f - now);
        ScheduleTethers(120.523f - now, 15f, ai);
        if (!ai) return;
        var moves = new AiManager(world);
        moves.Move(49.15f - now, () => AiMove.All(FieldSpot(7.5f)), jitter: 0);
        ScheduleCleanses(moves, 52f - now, 55f - now, 59.2f - now, 63f - now);
        moves.Move(65.5f - now, () => AiMove.All(FieldSpot(7.5f)), jitter: 0);
        moves.Move(71.39f - now, () =>
        {
            var outside = FieldSpot(7.5f);
            var inward = Vector2.Normalize(outside - new Vector2(fieldCenter.X, fieldCenter.Z));
            return AiMove.All(outside + new Vector2(-inward.Y, inward.X) * 6.5f);
        }, jitter: 0);
    }

    private Vector2 FieldSpot(float distance)
    {
        var center = new Vector2(fieldCenter.X, fieldCenter.Z);
        var inward = center.LengthSquared() > 1 ? -Vector2.Normalize(center) : Vector2.UnitX;
        return center + distance * inward;
    }

    private void ScheduleCleanses(AiManager moves, float split, float restack, float firstMelee, float secondMelee)
    {
        void Seat(float time, PartyRole role, float distance) =>
            moves.Move(time, () => AiMove.Single(role, FieldSpot(distance)), jitter: 0);
        Seat(split, PartyRole.OffTank, 7.5f);
        foreach (var role in new[] { PartyRole.MainTank, PartyRole.RegenHealer, PartyRole.ShieldHealer,
                     PartyRole.PhysRangedDps, PartyRole.CasterDps }) Seat(split, role, 4.5f);
        moves.Move(restack, () => AiMove.All(FieldSpot(7.5f)), jitter: 0);
        Seat(firstMelee, PartyRole.MeleeDpsA, 4.5f);
        Seat(secondMelee, PartyRole.MeleeDpsB, 4.5f);
    }

    private void ScheduleFriction(float first, float second)
    {
        foreach (float time in new[] { first, second })
            world.Events.Add(time, () =>
            {
                var target = world.Party.Find.RandomMember(world.Rng);
                if (target != null) garuda.Cast(Friction, target);
            });
    }

    private void ScheduleTethers(float time, float distance, bool ai)
    {
        world.Events.Add(time, () => StartTethers(distance));
        world.Events.Add(time + 7f, () =>
        {
            if (!garuda.HasStatus(StatusId.Woken)) world.Fail("迦楼罗未觉醒，双层低气压消除次数不足四次。");
        });
        if (!ai) return;
        var moves = new AiManager(world);
        moves.Move(time - 3f, () => AiMove.All(Vector2.Zero), jitter: 0);
        moves.Move(time + .5f, () => AiMove.Single(PartyRole.OffTank, new(9, 0)), jitter: 0);
        moves.Move(time + .5f, () => AiMove.Single(PartyRole.CasterDps, new(-9, 0)), jitter: 0);
    }

    public void OnActionResolved(ActionResolved resolved)
    {
        if (resolved.Action != Mesohigh || resolved.TargetSnapshots == null || resolved.ExecutionId is not { } execution) return;
        var holders = resolved.TargetSnapshots.Select(hit => (hit, low: hit.Actor.FindStatus(StatusId.ThermalLow))).ToArray();
        world.Events.Add(Mesohigh.Timing.DamageDelay, () =>
        {
            if (!releasedMesohigh.Remove(execution)) return;
            foreach (var (hit, low) in holders)
                if (hit.IsCurrent && low?.IsActive == true) Cleanse(hit.Actor);
        });
    }

    public void Tick(float delta, float elapsed)
    {
        if (!fieldOpen) return;
        foreach (var member in world.Party.AllMembers().Where(m => m.IsAlive()))
        {
            var p = member.Position - fieldCenter;
            if (p.X * p.X + p.Z * p.Z <= FieldRadius * FieldRadius)
            {
                if (!member.HasStatus(StatusId.ThermalHigh)) member.AddStatus(StatusId.ThermalHigh);
                Cleanse(member);
            }
            else if (member.HasStatus(StatusId.ThermalHigh)) member.RemoveStatus(StatusId.ThermalHigh);
        }
    }

    internal void CloseField()
    {
        fieldOpen = false;
        foreach (var member in world.Party.AllMembers()) member.RemoveStatus(StatusId.ThermalHigh);
    }

    private void StartTethers(float distance)
    {
        var initialHolders = world.Party.AllMembers().Where(m => m.IsAlive()).ToList();
        foreach (bool east in new[] { true, false })
        {
            if (initialHolders.Count == 0) return;
            int index = world.Rng.Next(initialHolders.Count);
            var sister = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.SuparnaChirada,
                east ? BNpcNameId.Suparna : BNpcNameId.Chirada, Level: 70,
                Placement: new(new(east ? distance : -distance, 0, 0), east ? -MathF.PI / 2 : MathF.PI / 2)))!;
            var tether = world.Tether(sister, End.Passable(initialHolders[index]), TetherId.Mesohigh);
            initialHolders.RemoveAt(index);
            world.Events.Add(5.079f, () =>
            {
                if (tether.IsActive && tether.B is { } recipient) sister.Cast(Mesohigh, recipient);
                tether.Despawn();
            });
        }
    }

    private void Cleanse(SimCharacter holder)
    {
        if (holder.FindStatus(StatusId.ThermalLow) is not { Stacks: > 0 } low) return;
        int stacks = low.Stacks;
        holder.RemoveStatus(StatusId.ThermalLow);
        var helper = world.SpawnEnemy(new EnemySpawnConfig(BNpcBaseId.Dummy, BNpcNameId.Dummy, Level: 70,
            EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper));
        if (helper == null)
        {
            world.Fail("无法生成低气压旋风。", freeze: true);
            return;
        }
        helper.SetPosition(holder.Position);
        world.Events.Add(.07f, () => helper.Cast(UwuActions.SuperCyclone(stacks), helper.Position));
        world.Events.Add(3f, helper.Despawn);
    }

    public void OnActionReleased(ActionReleased released)
    {
        if (released.Action == Mesohigh) releasedMesohigh.Add(released.ExecutionId);
        if (released.Caster == plume && released.Action == Gigastorm)
        {
            fieldCenter = plume.Position;
            fieldOpen = true;
            plume.Defeat();
            return;
        }
        if (released.Action != UwuActions.SuperCyclone(2)) return;
        world.Events.Add(released.Action.Timing.DamageDelay, ApplyCharge);
    }

    private void ApplyCharge()
    {
        if (!garuda.IsAlive() || garuda.HasStatus(StatusId.Woken)) return;
        if (garuda.FindStatus(StatusId.AetheriallyCharged)?.Stacks == 3)
        {
            garuda.RemoveStatus(StatusId.AetheriallyCharged);
            new UwuUtils(world).Awaken(garuda, false);
        }
        else garuda.AddStatus(StatusId.AetheriallyCharged);
    }
}
