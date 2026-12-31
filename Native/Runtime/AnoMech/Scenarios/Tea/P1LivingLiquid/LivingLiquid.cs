using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.EnemyActions.EnemyActionEffects;
using static AnoMech.Scenarios.Tea.TeaArena;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid(SimWorld world, bool numerical, bool route) : TeaBossStage(world, numerical, route)
{
    protected override float EnrageAt => 142.1f;
    protected override uint HelperName => BNpcNameId.LivingLiquid;
    private const float RegroupAt = 57.5f;
    private const float FirstWave = 66.8f;
    private const float SecondWave = 104;
    private const float WaveLead = 4.2f;
    private const ushort Throttle = 700;
    private readonly List<SimEnemy> tornadoes = [];
    private readonly Doll?[] dolls = new Doll?[4];
    private SimEnemy liquid = null!;
    private SimEnemy? hand;
    private float north;
    private bool mustSeparate;
    private Vector2 Relative(float angle, float distance) => Clock(north + angle, distance);
    internal override float? SecondTargetIn => Time < 19.5f ? 19.5f - Time : null;
    internal override float Downtime(SimEnemy target) => 33.1f;

    internal override void Start()
    {
        var rng = World.Stream("tea.liquid");
        north = rng.Next(8) * 45;
        dollOffset = rng.Next(2) == 0 ? -22.5f : 22.5f;
        water.Start(World, null);
        if (Spawn(BNpcBaseId.LivingLiquid, HelperName, Vector2.Zero, true, rotation: MathF.PI) is not { } boss) return;
        liquid = boss;
        AssignBoss(liquid, 0);
        liquid.SetTarget(Tank(liquid), follow: false);
        AutoAttacks(liquid, TeaSkill.LiquidAttack, 2, 10);
        At(11.4f, Swing);
        At(15.5f, () => liquid.Cast(TeaHits.Hit(TeaSkill.Cascade)));
        At(19.5f, Split);
        At(30.6f, BaitHands);
        At(34.7f, SummonDolls);
        At(35.8f, CheckHands);
        ScheduleTornadoes(33.7f);
        At(37.7f, Swing);
        At(39.7f, Exhaust);
        At(41.6f, LaunchOrbs);
        At(50.3f, Exhaust);
        At(56.7f, Swing);
        ScheduleWaves(FirstWave);
        Splashes(81.1f);
        At(78.6f, Drainage);
        At(87.7f, () => liquid.Cast(TeaHits.Hit(TeaSkill.Cascade)));
        At(91.7f, ReplaceTornadoes);
        At(95.9f, Throttles);
        ScheduleWaves(SecondWave);
        ScheduleTornadoes(110);
        At(115.3f, PullHands);
        At(119.1f, BaitHands);
        At(119.1f, LaunchOrbs);
        At(124.2f, CheckHands);
        Splashes(127.4f);
        At(134.1f, Swing);
        foreach (var pain in new[] { 42.8f, 70, 89.1f, 109, 129.3f }) At(pain - 3, HandOfPain);
        if (Numerical) At(EnrageAt - 4, () => liquid.Cast(TeaHits.Enrage(TeaSkill.CascadeEnrage)));
        else At(137, Finish);
        PlanRoute();
    }

    private void Split()
    {
        uint? donated = Numerical ? liquid.SplitCurrentHealth() : null;
        if (donated == 0) { Fail("活水分裂时无法确认本体血量。"); return; }
        hand = Spawn(BNpcBaseId.LiquidHand, BNpcNameId.LiquidHand, Flat(liquid), true,
            maximum: Numerical ? liquid.MaxHealth : null, initial: donated);
        if (hand == null) return;
        AssignBoss(hand, 1);
        SpawnTornadoes();
        PullHands();
        foreach (var (start, end) in new[] { (22f, 32f), (45f, 55f), (59f, 66f), (93f, 104f), (116f, 123f) })
        {
            AutoAttacks(liquid, TeaSkill.LiquidAttack, start, end);
            AutoAttacks(hand, TeaSkill.HandAttack, start, end, 2.5f);
        }
        ScheduleSwaps();
        At(RegroupAt, Regroup);
    }

    // The hand asks for the opposite of the distance it saw at the tell. The
    // strategy picks tank destinations independently of the mechanic's result.
    private bool HandsApart => hand != null && Vector3.DistanceSquared(hand.Position, liquid.Position) >= 8 * 8;
    private void BaitHands()
    {
        mustSeparate = !HandsApart;
        hand?.SetModelState(mustSeparate ? (byte)19 : (byte)20);
    }

    private void Regroup()
    {
        liquid.MoveTo(Vector3.Zero, finalRotation: Heading(Vector2.Zero, Relative(0, 1)));
        hand?.MoveTo(Vector3.Zero);
    }

    private void CheckHands()
    {
        if (hand == null) return;
        hand.SetModelState(0);
        var skill = mustSeparate ? TeaSkill.Parting : TeaSkill.Prayer;
        hand.Cast(TeaHits.Hit(skill, HandsApart == mustSeparate ? null : Severity.Lethal) with
        {
            DeathExplanation = mustSeparate ? "双手发光时相距过近，判定前需要拉开。" : "双手发光时相距较远，判定前需要拉近。"
        });
    }

    private void HandOfPain()
    {
        if (hand == null) return;
        bool Imbalanced() => Numerical && ImbalancedHealth(liquid.Health, hand.Health, liquid.MaxHealth);
        hand.Cast(TeaHits.Hit(TeaSkill.Pain) with
        {
            Effects = [new FilteredEffect([Damage(Severity.Lethal)], (_, hits) => Imbalanced() ? hits : []),
                new FilteredEffect([Damage()], (_, hits) => Imbalanced() ? [] : hits)],
            DeathExplanation = "苦痛之手结算时本体与手的血量差达到 5% 或以上。"
        });
    }

    internal static bool ImbalancedHealth(uint body, uint arm, uint maximum) =>
        maximum > 0 && Math.Abs((long)body - arm) * 20 >= maximum;

    private void Splashes(float start)
    {
        for (var i = 0; i < 6; i++) At(start + 1.1f * i, () => liquid.Cast(TeaHits.Hit(TeaSkill.Splash)));
    }

    internal override void Defeated(SimEnemy enemy)
    {
        if (enemy == liquid) Finish();
        else if (enemy == hand) hand.SetTargetable(false);
        else if (FindDoll(enemy) != null) Fail("狩猎人偶被击倒了。请压至四分之一血以下，再带给活水。");
    }

    internal override void End()
    {
        ClearTornadoes();
        ClearStatuses(Throttle, LuminousAetheroplasm, Sludge, StatusId.MagicVulnerabilityUp);
    }
}
