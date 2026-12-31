using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Top.P6WaveCannon2;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P6;

// P6 timings use the first HP sample as zero. The linked target can be attacked
// for 1.31 seconds before that sample. A direct opening starts at zero.
internal sealed partial class TopP6(SimWorld world, SimEnemy boss, bool numerical, bool moveParty)
{
    internal const uint Health = 20_530_948;
    internal const float MemoryAt = 5.83f;
    internal const float ConversionAt = 14.13f;
    internal const float FirstUnlimited = 54.29f;
    internal const float SecondUnlimited = 130.84f;
    internal const float MeteorAt = 171.14f;
    internal const float MeteorCheck = 200.37f;
    internal const float FirstNumber = 206.51f;
    internal const float SecondNumber = 222.65f;
    internal const float RunAt = 236.84f;
    // The logged kill is well after the 16s release. The 30s end of the
    // damage window is an estimate until a terminal wipe is available.
    internal const float EnrageAt = RunAt + 30;
    private static readonly float[] AutoTimes = [15.95f, 19.10f, 50.07f, 53.18f, 92.78f,
        95.90f, 126.59f, 129.72f, 163.81f, 166.92f];
    private readonly TopMechanicObjects objects = new(world);
    private readonly List<SimEnemy> helpers = [];
    private TopP6Transition? transition;
    private TopP6WaveCannon2Scenario? waves;
    private readonly HashSet<Guid> observed = [];
    private float startedAt = float.PositiveInfinity;
    internal float Elapsed => world.Events.Elapsed - startedAt;
    internal bool Cleared { get; private set; }
    internal bool Expired { get; private set; }
    internal bool Opened => float.IsFinite(startedAt);
    internal int MagicNumbersResolved { get; private set; }
    internal int SecondDiveDirection { get; private set; }
    internal AiManager? Movement { get; } = moveParty ? new(world) : null;
    private SimCharacter? holder;
    private (SimCharacter Main, SimCharacter Far, float At)? pendingGale;
    private SimCharacter? FarthestMember => world.Party.ActiveMembers().MaxBy(m =>
        Vector3.DistanceSquared(m.Position, boss.Position));
    internal SimCharacter? Holder => PartyEnmity.Ordered(world, holder).FirstOrDefault().member;

    internal void Provoke(SimCharacter actor, uint global)
    {
        if (global == 0 || actor is not ISimPartyMember seat || !seat.Role.IsTank() || !actor.IsAlive() ||
            world.Party.Get(seat.Role) != actor || !boss.Targetable || !provokes.Add(global)) return;
        holder = actor;
        boss.SetTarget(holder, follow: false);
    }
    private readonly HashSet<uint> provokes = [];
    internal IReadOnlyList<SimEnemy> Targets()
    {
        if (!Opened || Expired || Cleared || !CombatAttackTarget.Available(boss)) return [];
        if (meteors.Count == 0) return [boss];
        return [boss, .. meteors.Where(CombatAttackTarget.Available)];
    }

    internal static SimEnemy? Spawn(SimWorld world, bool numerical) =>
        world.SpawnEnemy(OpeningConfig(numerical));

    internal static EnemySpawnConfig OpeningConfig(bool numerical) =>
        new(BNpcBaseId.AlphaOmega, BNpcNameId.AlphaOmega, Level, EnemyList: EnemyListMode.Always,
            LayoutId: BNpcLayoutId.AlphaOmega, Placement: new(Vector3.Zero, MathF.PI),
            MaxHealth: numerical ? Health : null);

    internal void Schedule(TopP6Transition? scene)
    {
        transition = scene;
        if (scene == null)
        {
            world.Party.ForEachActive(member => member.AddStatus(StatusId.QuickeningDynamis, stacks: 3));
            if (Movement != null) TopP6Ai.Regroup(Movement, .2f, 5);
            Open();
            return;
        }
        var remaining = MathF.Max(0, scene.OpensAt - world.Events.Elapsed);
        // The reference shows Sprint on recovery. From the south edge the
        // 16.5-yalm return needs about two seconds at the shared sprint speed.
        if (Movement != null) TopP6Ai.Regroup(Movement, remaining, remaining + 2.25f);
        world.Events.Add(remaining, Open);
    }

    private void Open()
    {
        if (transition != null && !transition.TryEngage())
        {
            transition = null;
            world.Fail("转场结束时未找到阿尔法欧米茄。", freeze: true);
            return;
        }
        startedAt = transition?.MechanicsStart ?? world.Events.Elapsed;
        transition = null;
        holder = world.Party.Get(PartyRole.MainTank);
        boss.SetTargetable(true);
        boss.WhenSpawned(() => boss.SetTarget(Holder, follow: false));
        if (Elapsed < 0) world.Events.Add(-Elapsed, StartMechanics);
        else StartMechanics();
    }

    private void StartMechanics()
    {
        ExplainMechanics();
        for (var i = 0; i < 20; ++i)
        {
            if (objects.Track(TopRun.SpawnHelper(world)) is not { } helper) return;
            helpers.Add(helper);
        }
        world.Events.Add(MemoryAt, () => boss.Cast(TopActions.FinalMemory));
        world.Events.Add(ConversionAt, Transform);
        foreach (var at in AutoTimes)
            world.Events.Add(at, Auto);
        world.Events.Add(18.31f, () => BeginWaves(arrows: true, cannonAt: null));
        world.Events.Add(42.65f, EndWaves);
        ScheduleDive(35.34f, 43.34f);
        ScheduleUnlimited(FirstUnlimited, second: false);
        world.Events.Add(77.47f, () => BeginWaves(arrows: false, cannonAt: 0));
        world.Events.Add(90, EndWaves);
        world.Events.Add(95.11f, () => BeginWaves(arrows: true, cannonAt: 16.03f));
        world.Events.Add(124.5f, EndWaves);
        ScheduleUnlimited(SecondUnlimited, second: true);
        ScheduleDive(149.04f, 157.08f);
        ScheduleMeteors();
        world.Events.Add(FirstNumber, () => boss.Cast(TopActions.MagicNumber));
        world.Events.Add(SecondNumber, () => boss.Cast(TopActions.MagicNumber));
        world.Events.Add(RunAt, () => boss.Cast(ActionId.RunDynamis));
        world.Events.Add(EnrageAt, () =>
        {
            if (Cleared) return;
            Expired = true;
            boss.SetTargetable(false);
            if (!numerical) return;
            world.Party.WipeAllPlayers(ActionId.RunDynamis, "代码：＊能＊结束前未击破首领。");
        });
        if (moveParty) new TopP6Ai().Run(this, world);
    }

    private void ExplainMechanics()
    {
        void Call(float at, string title, Func<PartyRole, string> instruction) =>
            world.Teaching.Explain(at, 3, title, "按本轮点名处理", instruction);
        void Limit(float at, string title, PartyRole jobSeat, string other) =>
            Call(at, title, role => world.Party.SwapJobSeat(role) == jobSeat ? "准备开三级极限技" : other);
        Limit(MemoryAt, "宇宙记忆", PartyRole.MainTank, "宇宙记忆，准备减伤");
        foreach (var at in new[] { 18.31f, 95.11f })
            Call(at, "宇宙天箭", _ => "天箭，看第一排直线");
        foreach (var at in new[] { 35.34f, 149.04f })
            Call(at, "宇宙龙炎", role => role.IsTank() ? "双坦靠近，分开引导" : "远离双坦，六人分摊");
        foreach (var at in new[] { FirstUnlimited, SecondUnlimited })
            Call(at, "限制解除", _ => "从第一炮逆着转向退一个半标点，集合放脚下圈");
        foreach (var at in new[] { 77.47f, 111.14f })
        {
            Call(at, "波动炮", _ => "八方分散，引导波动炮");
            Call(at + 5.2f, "波动炮分摊", role => role.IsTank() ? "双坦站前面" : "坦克身后直线分摊");
        }
        Call(MeteorAt, "宇宙流星", _ => "中间集合，放脚下圈");
        Limit(176.45f, "流星分散", PartyRole.CasterDps, "八方分散，两轮流星");
        Limit(186.5f, "宇宙彗星", PartyRole.PhysRangedDps, "保持分散，等第二轮结束");
        Call(FlareAt + .2f, "流星点名", role => Flares.Contains(role) ? "你有陨石，去场边分散" : "避开陨石，五人分摊");
        Limit(FirstNumber, "第一次魔数", PartyRole.MainTank, "第一次魔数，集合减伤");
        Limit(FirstNumber + 6.5f, "第一次治疗极限技", PartyRole.ShieldHealer, "等治疗极限技");
        Limit(SecondNumber, "第二次魔数", PartyRole.OffTank, "第二次魔数，集合减伤");
        Limit(SecondNumber + 6.5f, "第二次治疗极限技", PartyRole.RegenHealer, "等治疗极限技");
    }

    private void Transform()
    {
        if (TopDynamis.Read(world.Party, 4) == null)
        {
            world.Fail("宇宙记忆后，八名存活队员都需要三层潜能量。", freeze: true);
            return;
        }
        boss.AddStatus(StatusId.CodeMi);
        world.Party.ForEachActive(member =>
        {
            member.RemoveStatus(StatusId.QuickeningDynamis);
            if (member.AddStatus(StatusId.BrilliantDynamis) != null)
                world.Party.LimitBreak.CreditEncounterGain(1125);
        });
    }

    private void BeginWaves(bool arrows, float? cannonAt)
    {
        waves = new();
        var state = waves.Continue(world, boss, arrows, cannonAt);
        if (!moveParty || !arrows) return;
        TopP6Ai.Arrow(Movement!, state, cannonAt != null);
    }

    private void EndWaves()
    {
        waves?.OnRunEnd(world);
        waves = null;
    }

    internal (uint Action, float In)? UpcomingDamage(PartyRole role)
    {
        var clock = Elapsed;
        if (world.Party.Get(role) is { } member)
        {
            if (pendingGale is { } gale && gale.At > clock && (gale.Main == member || gale.Far == member))
                return (ActionId.FlashGale, gale.At - clock);
            foreach (var at in AutoTimes)
                if (clock >= at - 3 && clock < at && (Holder == member || FarthestMember == member))
                    return (ActionId.FlashGale, at + .8f + TopActions.FlashGale.Timing.DamageDelay - clock);
        }
        var dive = role.IsTank() ? TopActions.CosmoDiveTank : TopActions.CosmoDiveStack;
        var diveAt = (clock < 50 ? 43.34f : 157.08f) + dive.Timing.DamageDelay;
        if (clock >= (clock < 50 ? 35.34f : 149.04f) && clock < diveAt)
            return (dive.ActionId, diveAt - clock);
        if (waves?.LastState is { } state)
        {
            var elapsed = clock - (clock < 90 ? 77.47f : 111.14f);
            var beam = (state.ProteanOrder.List.Take(4).Contains(role) ? 3.04f : 5.04f) +
                TopActions.WaveCannonProtean.Timing.DamageDelay;
            var stack = 11.37f + TopActions.WaveCannonWildCharge.Timing.DamageDelay;
            if (elapsed >= 0 && elapsed < beam) return (ActionId.WaveCannonProtean, beam - elapsed);
            if (elapsed >= beam && elapsed < stack) return (ActionId.WaveCannonWildCharge, stack - elapsed);
        }
        if (clock >= 176.16f)
            foreach (var wave in meteorWaves)
            {
                var remaining = wave.At + TopActions.MeteorSpread.Timing.DamageDelay - clock;
                if (remaining is > 0 and <= 6.2f && wave.Targets.Contains(role))
                    return (ActionId.MeteorSpread, remaining);
            }
        var meteor = Flares.Contains(role) ? TopActions.MeteorFlare : TopActions.MeteorStack;
        var hitAt = FlareHit + meteor.Timing.DamageDelay;
        if (clock >= FlareAt && clock < hitAt) return (meteor.ActionId, hitAt - clock);
        return null;
    }

    private void Auto()
    {
        if (Holder is not { } main || FarthestMember is not { } far)
        {
            world.Fail("闪电烈风缺少目标。", freeze: true);
            return;
        }
        pendingGale = (main, far, Elapsed + .8f + TopActions.FlashGale.Timing.DamageDelay);
        boss.Cast(ActionId.AlphaOmegaAutoAttack, boss);
        world.Events.Add(.8f, () =>
        {
            helpers[0].Cast(TopActions.FlashGale, main);
            helpers[1].Cast(TopActions.FlashGale, far);
            world.Events.Add(TopActions.FlashGale.Timing.DamageDelay, () => pendingGale = null);
        });
    }

    private void ScheduleDive(float at, float impact)
    {
        world.Events.Add(at, () => boss.Cast(ActionId.CosmoDive));
        world.Events.Add(impact, () =>
        {
            var ordered = world.Party.ActiveMembers().OrderBy(member =>
                Vector3.DistanceSquared(member.Position, boss.Position)).ToArray();
            if (ordered.Length != 8) { world.Fail("宇宙龙炎需要八人存活。", freeze: true); return; }
            helpers[0].Cast(TopActions.CosmoDiveTank, ordered[0]);
            helpers[1].Cast(TopActions.CosmoDiveTank, ordered[1]);
            helpers[2].Cast(TopActions.CosmoDiveStack, ordered[2]);
        });
    }

    private void ScheduleUnlimited(float at, bool second)
    {
        var first = world.Rng.Next(8);
        var turn = world.Rng.NextBool() ? 1 : -1;
        if (second) SecondDiveDirection = first + 2 * turn;
        world.Events.Add(at, () =>
        {
            boss.Cast(ActionId.UnlimitedWaveCannon);
            if (Movement != null) TopP6Ai.Unlimited(Movement, first, turn, second);
        });
        for (var line = 0; line < 4; ++line)
        {
            var helper = helpers[line];
            var heading = first + line * turn;
            void Burst(int step)
            {
                var point = TopP6Ai.Point(heading, 24 - 8 * step);
                helper.SetPosition(new Placement(new(point.X, 0, point.Y), -heading * MathF.PI / 4));
                helper.Cast(step == 0 ? TopActions.UnlimitedFirst : TopActions.UnlimitedNext);
            }
            world.Events.Add(at + line, () => Burst(0));
            for (var step = 1; step <= 6; ++step)
            {
                var index = step;
                world.Events.Add(at + line + 12.1f + step, () => Burst(index));
            }
        }
        for (var i = 0; i < 6; ++i)
        {
            var offset = 4 + i % 2 * 8;
            world.Events.Add(at + 10 + 2 * i, () => Puddles(offset, TopActions.UnlimitedPuddle));
        }
        world.Events.Add(at + 22, () =>
        {
            for (var i = 0; i < 4; ++i) helpers[i].SetPosition(Vector3.Zero);
        });
    }

    private void Puddles(int offset, Core.EnemyActions.EnemyAction action)
    {
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (!member.IsAlive()) continue;
            var helper = helpers[offset + (int)role];
            helper.SetPosition(new Placement(member.Position, 0));
            helper.Cast(action, helper);
        }
    }

    internal void Resolved(ActionResolved resolved)
    {
        if (Cleared || Expired || resolved.Caster is not SimEnemy caster ||
            resolved.ExecutionId is not { } execution || !observed.Add(execution)) return;
        var id = resolved.Action.ActionId;
        if (id is not (ActionId.CosmoMemory or ActionId.CosmoDive_7BA7 or ActionId.CosmoDive_7BA8 or
            ActionId.WaveCannonWildCharge or ActionId.WaveCannonProtean or ActionId.FlashGale or
            ActionId.MagicNumber or ActionId.MeteorSpread or ActionId.MeteorStack or ActionId.MeteorFlare)) return;
        if (caster != boss && !helpers.Contains(caster) && waves?.OwnsHelper(caster) != true) return;
        if (caster == boss && id == ActionId.MagicNumber && resolved.Hits.Count != 0)
            ++MagicNumbersResolved;
        foreach (var member in resolved.Hits)
        {
            if (member is not ISimPartyMember) continue;
            if (id != ActionId.CosmoMemory && !member.HasStatus(StatusId.BrilliantDynamis) &&
                !member.HasStatus(StatusId.SparkOfDynamis))
            {
                member.Die(id, "失去潜能量后无法承受欧米茄的攻击。");
                continue;
            }
            if (id is ActionId.CosmoMemory or ActionId.CosmoDive_7BA7 or ActionId.CosmoDive_7BA8 or
                ActionId.WaveCannonWildCharge or ActionId.WaveCannonProtean && !resolved.Killed.Contains(member))
                world.Party.LimitBreak.CreditEncounterGain(300);
        }
    }

    internal void Lost(StatusLost lost)
    {
        if (!Cleared && lost is { StatusId: StatusId.MagicNumber, Reason: StatusLossReason.Expired } &&
            lost.Holder.IsAlive()) lost.Holder.Die(ActionId.MagicNumber, "魔数结束前未受到治疗三级极限技。");
    }

    internal void Victory(bool preview = false)
    {
        if (Cleared) return;
        Cleared = true;
        Retire();
        world.SimEvents.Meter.Finish();
        world.Events.AddUnowned(SimEnemy.DefaultCorpseFadeDelay, () =>
        {
            if (!Plugin.Config.SuppressBgm) world.FadeOutBgm(SimEnemy.CorpseFadeDuration);
        });
        world.Events.AddUnowned(SimEnemy.DefaultCorpseFadeDelay + SimEnemy.CorpseFadeDuration, () =>
        {
            if (boss.IsActive) boss.Despawn();
            world.Map.AddEffect(0x00080004, 0);
            world.Map.SetPhaseWeather(TopZone.P6.Weather, false);
            DutyVictory.Present(world, TopZone.Instance.TerritoryId, preview);
        });
    }

    internal void Retire()
    {
        EndWaves();
        transition?.Retire();
        transition = null;
        objects.Retire();
        helpers.Clear();
        meteors.Clear();
        foreach (var member in world.Party.AllMembers())
        {
            member.RemoveStatus(StatusId.QuickeningDynamis);
            member.RemoveStatus(StatusId.BrilliantDynamis);
            member.RemoveStatus(StatusId.SparkOfDynamis);
            member.RemoveStatus(StatusId.MagicNumber, boss.GameObjectId);
        }
    }
}
