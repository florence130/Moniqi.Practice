using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using AnoMech.Scenarios.Top.P6;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P5;

// Time zero is the first damage window, estimated from the first HP update.
// Each fragment keeps its own relative clock and shares this one enemy.
internal sealed class TopP5(SimWorld world, SimEnemy boss, bool numerical, bool moveParty, Action<TopP6Transition>? onPassed = null,
    TopP5Practice? practice = null, TopP5Strategy strategy = TopP5Strategy.Standard)
{
    internal const uint Health = 13_707_136;
    internal const uint Provoke = 7533;
    internal const float Transition = 14.43f;
    internal const float DeltaAt = 19.26f - 2;
    internal const float SigmaAt = 101.18f - 3.75f;
    internal const float OmegaAt = 190.88f - 1.15f;
    internal const float BlindFaithAt = 274.26f;
    internal const float CheckAt = BlindFaithAt + 10;
    internal const float BlindFaithExit = 2.5f;
    internal bool BelowBlindFaithThreshold => 5UL * boss.Health < boss.MaxHealth;
    private static readonly float[] Departures = [DeltaAt + TopP5DeltaScenario.UntargetableAt,
        SigmaAt + TopP5SigmaScenario.UntargetableAt, OmegaAt + TopP5OmegaScenario.UntargetableAt, CheckAt];
    private float start;
    private float segmentStart;
    internal float Elapsed => world.Events.Elapsed - start;
    internal float SegmentElapsed => world.Events.Elapsed - segmentStart;
    internal float? TargetReturnsIn
    {
        get
        {
            if (!numerical || boss.Targetable || !boss.IsAlive() || Passed.HasValue || PracticeComplete) return null;
            var duration = Active switch
            {
                TopP5DeltaScenario => TopP5DeltaScenario.TargetableAgainAt,
                TopP5SigmaScenario => TopP5SigmaScenario.TargetableAgainAt,
                TopP5OmegaScenario => TopP5OmegaScenario.TargetableAgainAt,
                _ => 0
            };
            var remaining = segmentStart + duration - world.Events.Elapsed;
            return remaining > 0 ? remaining : null;
        }
    }

    internal float UntargetableDurationAfterWindow()
    {
        if (practice != null) return 0;
        var elapsed = Elapsed;
        if (elapsed < Departures[0]) return TopP5DeltaScenario.TargetableAgainAt - TopP5DeltaScenario.UntargetableAt;
        if (elapsed < Departures[1]) return TopP5SigmaScenario.TargetableAgainAt - TopP5SigmaScenario.UntargetableAt;
        if (elapsed < Departures[2]) return TopP5OmegaScenario.TargetableAgainAt - TopP5OmegaScenario.UntargetableAt;
        return 0;
    }

    internal float Remaining()
    {
        var elapsed = world.Events.Elapsed - start;
        if (practice != null)
            return MathF.Max(0, (elapsed < practice.Departure ? practice.Departure : practice.Duration) - elapsed);
        foreach (var departure in Departures)
            if (elapsed < departure) return departure - elapsed;
        return 0;
    }
    internal static readonly float[] RayTimes = [2.73f, 84.59f, 174.07f, 257.48f];
    private const float SecondRayAfter = 8.18f;
    private readonly HashSet<uint> provokes = [];
    private SimCharacter? holder;
    private SimCharacter? initialTank;
    private int rayIndex;
    internal SimCharacter? FirstRayTarget => initialTank ?? Holder;
    internal bool FinalRaysComplete => practice == null && rayIndex == RayTimes.Length - 1 && initialTank == null;
    private SimEnemy? helper, formerBoss, partner;
    private TopP6Transition? transition;
    private EventScheduler.Scope? segment;
    internal IScenario? Active { get; private set; }
    internal AiManager? Movement => Active switch
    {
        TopP5DeltaScenario delta => delta.Movement,
        TopP5SigmaScenario sigma => sigma.Movement,
        TopP5OmegaScenario omega => omega.Movement,
        _ => null
    };
    internal bool? Passed { get; private set; }
    internal bool PracticeComplete { get; private set; }
    internal bool HoldsFacing(SimCharacter member, float releaseIn) =>
        Active is TopP5DeltaScenario { LastState: { } state } &&
        SegmentElapsed + releaseIn >= TopP5DeltaAi.FaceAt &&
        world.Party.Get(state.PlayerMonitorRole) == member && world.Party.IsBotDriven(member) &&
        member.HasStatus(state.PlayerMonitorSide.MonitorDebuffId);

    internal SimCharacter? Holder => holder != null && holder.IsAlive() ? holder :
        PartyEnmity.Ordered(world, null).FirstOrDefault().member;

    internal static SimEnemy? Spawn(SimWorld world, bool numerical, bool transition, TopP5Practice? practice = null) =>
        world.SpawnEnemy(OpeningConfig(numerical, transition, practice));

    internal static EnemySpawnConfig OpeningConfig(bool numerical, bool transition, TopP5Practice? practice) =>
        new(BNpcBaseId.OmegaMDynamis, BNpcNameId.OmegaMDynamis, Level,
            InitialModeAttributeFlags: practice == null || practice == TopP5Practice.Delta ? (byte)0x10 : (byte)0x32,
            LayoutId: BNpcLayoutId.OmegaMDynamis,
            Visibility: transition ? SpawnVisibility.HiddenUntilShown : SpawnVisibility.Visible,
            EnemyList: transition ? EnemyListMode.OnlyWhenVisible : EnemyListMode.Always,
            Placement: transition ? new(new(-3, 0, 0), 0) : new(Vector3.Zero, MathF.PI),
            MaxHealth: numerical ? Health : null, InitialHealth: numerical ? practice?.InitialHealth : null);

    internal void Schedule(SimEnemy? previous)
    {
        if (numerical) boss.HealthFloor = 1;
        formerBoss = previous;
        if (previous == null) { Open(); return; }
        // The version clock is relative to targetability, including when
        // the previous phase consumed several minutes of the world clock.
        start = world.Events.Elapsed + Transition;
        // 2.5 seconds of the Blue Screen exit have already played.
        partner = world.SpawnEnemy(new(BNpcBaseId.OmegaFDynamis, BNpcNameId.OmegaFDynamis, Level,
            EnemyList: EnemyListMode.Never, LayoutId: BNpcLayoutId.OmegaFDynamis,
            Visibility: SpawnVisibility.HiddenUntilShown,
            InitialModeAttributeFlags: 0x10, Placement: new(new(3, 0, 0), 0)));
        if (partner == null) { world.Fail("无法生成欧米茄女性形态。", freeze: true); return; }
        if (moveParty) TopP5Ai.PrepareOpening(world);
        world.Events.Add(4.51f, () =>
        {
            world.Map.DirectorUpdate(0x8000001E, 0x2AC);
            world.Map.SetPhaseWeather(TopZone.P5.Weather, false);
        });
        world.Events.Add(4.65f, () =>
        {
            Reveal(boss, ActionId.DynamisAppearanceM);
            if (partner is { } female) Reveal(female, ActionId.DynamisAppearanceF);
        });
        static void Reveal(SimEnemy actor, uint id) => actor.WhenSpawned(() =>
            actor.Cast(new EnemyAction(id) { Cast = new() { ListSelf = true } }, actor));
        world.Events.Add(7.28f, () => { previous.Despawn(); formerBoss = null; });
        world.Events.Add(12.45f, () => { partner?.Despawn(); partner = null; });
        world.Events.Add(14.03f, () => { if (!Plugin.Config.SuppressBgm) world.PlayPhaseBgm(BgmId.TopP5); });
        world.Events.Add(Transition, Open);
    }

    private void Open()
    {
        start = world.Events.Elapsed;
        boss.SetPosition(new Placement(Vector3.Zero, MathF.PI));
        boss.SetEnemyListMode(EnemyListMode.Always);
        boss.SetTargetable(true);
        holder = world.Party.Get(PartyRole.MainTank);
        boss.WhenSpawned(() =>
        {
            if (practice == TopP5Practice.Omega)
            {
                boss.AddStatusParam(StatusId.OmegaF, 492);
                boss.SetModelState(0x0B);
            }
            else boss.AddStatus(StatusId.OmegaM);
            boss.SetTarget(Holder, follow: false);
        });
        if (practice != null)
        {
            OpenPractice(practice);
            return;
        }
        helper = TopRun.SpawnHelper(world);
        if (helper == null) { world.Fail("盲信判定对象生成失败。", freeze: true); return; }
        if (moveParty) new TopP5Ai().Run(this, world);
        TopAutoAttacks.Schedule(world, () => boss, ActionId.Unknown7c01, 13.90f, 16.94f, 95.82f, 98.86f);
        TopAutoAttacks.Schedule(world, () => boss, ActionId.Unknown7c02, 171.96f, 185.25f, 188.29f, 269.79f, 272.83f);
        for (var i = 0; i < RayTimes.Length; ++i)
        {
            var at = RayTimes[i];
            var index = i;
            world.Events.Add(at, () => FirstRay(index));
            world.Events.Add(at + SecondRayAfter, SecondRay);
        }
        world.Events.Add(18.05f, () => Center(ActionId.Teleport7b42));
        world.Events.Add(DeltaAt, BeginDelta);
        world.Events.Add(DeltaAt + TopP5Practice.Delta.Duration, EndSegment);
        world.Events.Add(SigmaAt, BeginSigma);
        world.Events.Add(SigmaAt + TopP5Practice.Sigma.Duration, EndSegment);
        world.Events.Add(189.49f, () => Center(ActionId.Teleport7b43));
        world.Events.Add(OmegaAt, BeginOmega);
        world.Events.Add(OmegaAt + TopP5Practice.Omega.Duration, EndSegment);
        world.Events.Add(273.05f, () =>
        {
            Center(ActionId.Teleport7b43, onPassed == null ? MathF.PI : 0);
            if (onPassed != null) transition = new TopP6Transition(world);
        });
        world.Events.Add(BlindFaithAt, () =>
        {
            if (onPassed == null) boss.Cast(ActionId.BlindFaith);
            else boss.Cast(TopActions.BlindFaithCast, boss);
        });
        world.Events.Add(CheckAt, ResolveBlindFaith);
    }

    private void OpenPractice(TopP5Practice selected)
    {
        if (selected == TopP5Practice.Delta) BeginDelta();
        else
        {
            var sigma = selected == TopP5Practice.Sigma;
            var higher = RoleList.Random(world.Rng, world.Party, sigma ? 6 : 4);
            foreach (var (role, member) in world.Party.FilledSlots())
            {
                var stacks = (sigma ? 0 : 1) + (higher.Contains(role) ? 1 : 0);
                if (stacks > 0) member.AddStatus(StatusId.QuickeningDynamis, stacks: stacks);
            }
            if (sigma)
            {
                TopAutoAttacks.Schedule(world, () => boss, ActionId.Unknown7c01, 1.43f);
                BeginSigma();
            }
            else BeginOmega();
        }
        world.Events.Add(selected.Duration, () =>
        {
            EndSegment();
            boss.SetTargetable(false);
            if (TopDynamis.Read(world.Party, selected.LastTransfer) == null)
            {
                world.Fail($"{selected.Name}结束时潜能量分配不正确。", freeze: true);
                return;
            }
            PracticeComplete = true;
        });
    }

    private void BeginDelta()
    {
        var delta = new TopP5DeltaScenario();
        Begin(delta, () => delta.Continue(world, boss, moveParty, strategy));
    }

    private void BeginSigma()
    {
        if (TopDynamis.Read(world.Party, 1) is not { } singles)
        {
            world.Fail("一传后应有六人各获得一层潜能量。", freeze: true);
            return;
        }
        var sigma = new TopP5SigmaScenario();
        Begin(sigma, () => sigma.Continue(world, boss, moveParty, singles, strategy));
    }

    private void BeginOmega()
    {
        if (TopDynamis.Read(world.Party, 2) is not { } doubles)
        {
            world.Fail("二传后应有四人一层、四人两层潜能量。", freeze: true);
            return;
        }
        var omega = new TopP5OmegaScenario();
        Begin(omega, () => omega.Continue(world, boss, moveParty, doubles, Holder, strategy));
    }

    private void Center(uint action, float facing = MathF.PI)
    {
        boss.Follow();
        boss.Cast(action, Vector3.Zero);
        world.Events.Add(.75f, () => boss.SetPosition(new Placement(Vector3.Zero, facing)));
    }

    private void FirstRay(int index)
    {
        rayIndex = index;
        initialTank = Holder;
        if (initialTank == null) { world.Fail("太阳射线没有可用目标。"); return; }
        boss.SetTarget(initialTank, follow: false);
        boss.Cast(boss.HasStatus(StatusId.OmegaF) ? TopActions.DynamisRayF : TopActions.DynamisRayM, initialTank);
    }

    private void SecondRay()
    {
        initialTank = null;
        if (Holder is not { } target) { world.Fail("太阳射线第二击没有可用目标。"); return; }
        boss.Cast(boss.HasStatus(StatusId.OmegaF) ? TopActions.DynamisRaySecondF : TopActions.DynamisRaySecondM, target);
    }

    internal bool NeedsSwap(SimCharacter source)
    {
        if (numerical && practice == null && moveParty && boss.Targetable && Elapsed >= 0 &&
            Elapsed < RayTimes[0] && world.Numbers?.ConfirmsIncomingDamage == true &&
            TopP5Ai.TakeOpeningRay(world.Party, Holder, source)) return true;
        if (initialTank == null || Holder != initialTank || TopP5Ai.OtherTank(world.Party, initialTank) != source ||
            !source.IsAlive() || !boss.Targetable) return false;
        if (world.Numbers?.ConfirmsIncomingDamage != true) return true;
        var sinceCast = Elapsed - RayTimes[rayIndex];
        if (IncomingDamage.SelfProtectionLasts(initialTank, SecondRayAfter - sinceCast)) return false;
        return rayIndex % 2 != 0 || !world.Party.IsBotDriven(initialTank) || sinceCast >= 3.75f;
    }

    internal void ConfirmProvoke(SimCharacter source, uint global)
    {
        if (!numerical || global == 0 || !boss.Targetable || !boss.IsActive || !source.IsAlive() ||
            source is not ISimPartyMember seat || !seat.Role.IsTank() || world.Party.Get(seat.Role) != source ||
            !provokes.Add(global)) return;
        SetHolder(source);
    }

    internal void PracticeSwap()
    {
        if (!numerical && initialTank != null && TopP5Ai.OtherTank(world.Party, initialTank) is { } tank &&
            world.Party.IsBotDriven(tank) && NeedsSwap(tank)) SetHolder(tank);
    }

    private void SetHolder(SimCharacter source)
    {
        holder = source;
        boss.SetTarget(source, follow: false);
    }

    private void Begin(IScenario next, Action start)
    {
        Active = next;
        segmentStart = world.Events.Elapsed;
        segment = world.Events.CreateScope();
        segment.Run(() =>
        {
            start();
            ExplainSegment(next);
        });
    }

    private void ExplainSegment(IScenario next)
    {
        void Call(float at, string title, Func<PartyRole, string> instruction) =>
            world.Teaching.Explain(at, 3, title, "按本轮点名处理", instruction);
        static string Transfer(PartyRole role, RoleList targets, int first, string other) =>
            role == targets.List[first] ? "你是近传，去近传位" :
            role == targets.List[first + 1] ? "你是远传，去远传位" : other;
        switch (next)
        {
            case TopP5DeltaScenario { LastState: { } delta }:
                Call(10.5f, "一运 · 连线", role => delta.TetherOrder.Take(4).Contains(role)
                    ? "蓝线，看眼睛分组" : "红绿线，看眼睛分组");
                Call(19.2f, "一运 · 火箭飞拳", _ => "看拳头颜色，调整站位");
                Call(30.7f, "一运 · 小电视", role => role == delta.PlayerMonitorRole
                    ? "你带小电视，注意朝向" :
                    role == delta.TetherOrder[4] || role == delta.TetherOrder[5] ? "内侧绿线，引导靠场中的转转手" :
                    role == delta.TetherOrder[6] || role == delta.TetherOrder[7] ? "外侧绿线，引导甲虫欧米茄一侧的转转手" :
                    "躲拳头，准备引导手臂");
                Call(43.8f, "一运 · 一传", role => role == delta.TetherOrder[delta.NearWorldTetherIndex]
                    ? "一传，你是近传" : role == delta.TetherOrder[delta.FarWorldTetherIndex]
                    ? "一传，你是远传" : "一传，准备接毒");
                break;
            case TopP5SigmaScenario { LastState: { } sigma }:
                Call(14, "二运 · 协作程序", _ => "找男人，看图形排队");
                Call(22.2f, "二运 · 波动炮", role => sigma.WaveCannonTargets.List.Contains(role)
                    ? "你有炮，注意连线距离" : "你没炮，注意连线距离");
                Call(36, "二运 · 击退", _ => "对准塔，准备击退");
                Call(TopP5SigmaAi.LaserLaneAt, "二运 · 尾巴", _ => "看尾巴转向，跟进安全区");
                Call(62, "二运 · 二传", role => Transfer(role, sigma.HelloWorldTargets, 0, "二传，按标记站位"));
                break;
            case TopP5OmegaScenario { LastState: { } omega }:
                Call(16, "三运 · 双体", _ => "看男女武器，找第一安全区");
                Call(24.7f, "三运 · 换位", _ => "看下一组，第一轮后换位");
                Call(32, "三运 · 三传", role => Transfer(role, omega.HelloWorldTargets, 0, "三传，注意小电视"));
                Call(47, "三运 · 四传", role => Transfer(role, omega.HelloWorldTargets, 2, "四传，注意接线"));
                break;
        }
    }

    internal void Forward(Action<IWorldEventListener> send)
    {
        if (Active is { } current) segment?.Run(() => send(current));
    }

    private void EndSegment()
    {
        segment?.Dispose();
        segment = null;
        Active?.OnRunEnd(world);
        Active = null;
    }

    private void ResolveBlindFaith()
    {
        Passed = !numerical || BelowBlindFaithThreshold;
        boss.SetTargetable(false);
        world.Events.Add(BlindFaithExit, () => { helper?.Despawn(); helper = null; });
        if (Passed.Value && onPassed != null && transition is { } scene)
        {
            scene.Start(boss);
            // The helper's 1.2 s cast releases 1.25 s after 31623.
            world.Events.Add(.05f, () =>
                helper?.Cast(TopActions.BlindFaithTransition with { OnNativeRelease = scene.OnBlindFaith }));
            world.Events.Add(BlindFaithExit, () =>
            {
                transition = null;
                onPassed(scene);
            });
            return;
        }
        helper?.Cast(Passed.Value ? TopActions.BlindFaith : TopActions.BlindFaithWipe);
        CancelTransition();
    }

    private void CancelTransition()
    {
        transition?.Retire();
        transition?.Boss?.Despawn();
        transition = null;
    }

    internal void Retire()
    {
        EndSegment();
        CancelTransition();
        if (practice != null)
            foreach (var member in world.Party.AllMembers()) member.RemoveStatus(StatusId.QuickeningDynamis);
        formerBoss?.Despawn();
        partner?.Despawn();
        helper?.Despawn();
    }
}
