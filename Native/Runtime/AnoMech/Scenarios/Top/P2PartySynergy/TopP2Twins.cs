using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

// The phase clock starts when the first form reaches its HP floor. Actor
// references stay fixed through Subject Simulation, but the two forms exchange.
internal sealed class TopP2Twins(SimWorld world, bool numerical, bool moveParty, Action<TopTwinDeparture> onDefeated)
{
    internal const uint TwinHealth = 4_314_620;
    internal const float TargetableAt = 3.4f;
    internal const float FirewallAt = 4.6f;
    // 31552/31553 release at 133.323. The first observed 3499 is at
    // 134.126. Snapshot the groups on the bar, reveal both filters together.
    internal const float FirewallActiveAt = FirewallAt + 3.8f;
    internal const float SolarRayAt = 10.8f;
    internal const float SynergyAt = 29.2f - 1.88f;
    internal const float LimitlessAt = 79.1f;
    internal SimEnemy? FirstM { get; private set; }
    internal SimEnemy? FirstF { get; private set; }
    internal TopP2PartySynergyScenario Synergy { get; } = new();
    internal AiManager? Movement { get; } = moveParty ? new(world) : null;
    internal TopP2Limitless? Limitless { get; private set; }
    private SimCharacter[]? firewallOrder;
    private TopTwinDeparture? departure;
    private SimCharacter? following;
    private bool pullingMale;
    private bool firstMDown, firstFDown, finished;
    private float start;
    private float synergyStart;
    private float openingAt;
    internal float Elapsed => world.Events.Elapsed - start;
    private float PassageTime => Limitless?.PassageTime ?? start + LimitlessAt + TopP2Limitless.PassageAt;
    internal float EnrageIn => MathF.Max(0, PassageTime + 60 - CastSpec.ActionEffectOffset - world.Events.Elapsed);

    internal float? TargetReturnsIn
    {
        get
        {
            if (!numerical || finished || FirstM?.Targetable == true || FirstF?.Targetable == true) return null;
            var now = world.Events.Elapsed;
            if (now < start + TargetableAt) return start + TargetableAt - now;
            if (Synergy.LastState == null) return null;
            var remaining = synergyStart + TopP2PartySynergyScenario.TargetableAgainAt - now;
            return remaining > 0 ? remaining : null;
        }
    }

    private float HideAt(SimEnemy target) => target == FirstM
        ? TopP2PartySynergyScenario.HideFirstM : TopP2PartySynergyScenario.HideFirstF;

    internal float UntargetableDurationAfterWindow(SimEnemy target) =>
        (target == FirstM || target == FirstF) && world.Events.Elapsed < synergyStart + HideAt(target)
            ? TopP2PartySynergyScenario.TargetableAgainAt - HideAt(target) : 0;

    internal float Remaining(SimEnemy target)
    {
        if (target != FirstM && target != FirstF || !target.Targetable) return 0;
        var now = world.Events.Elapsed;
        var hide = synergyStart + HideAt(target);
        if (now < hide) return hide - now;
        if (target == FirstM && now < PassageTime && FirstF?.Health > FirstF?.HealthFloor) return PassageTime - now;
        return EnrageIn;
    }

    internal void Schedule(bool transition)
    {
        start = world.Events.Elapsed;
        synergyStart = start + SynergyAt;
        var staged = world.HasStagedEnemy(BNpcBaseId.OmegaM);
        openingAt = staged ? 0 : TargetableAt;
        world.Teaching.Explain(openingAt + .2f, 3, "防火墙", "按距离分组",
            role => TopP2TwinsAi.West(role) ? "靠近男性，左侧双目标" : "靠近女性，右侧双目标");
        world.Teaching.Explain(SynergyAt + 1.9f, 3, "协作程序", "先看男女形态", _ => "认准图形，就近找安全区");
        world.Teaching.Explain(LimitlessAt + 8.3f, 3, "协作程序二", "留意连线",
            role => role.IsTank() ? "A 和 1 之间集合，准备接线" : "A 和 1 之间集合，引导天箭后避开");
        if (staged) Spawn(false);
        else world.Events.Add(1.05f, () => Spawn(transition));
        // The same actors trade forms during Party Synergy.
        TopAutoAttacks.Schedule(world, () => FirstM, ActionId.Unknown7bfe, 20.43f, 23.47f, 26.51f);
        TopAutoAttacks.Schedule(world, () => FirstF, ActionId.Unknown7bff, 20.43f, 23.47f, 26.51f);
        TopAutoAttacks.Schedule(world, () => FirstF, ActionId.Unknown7bfe, 65.71f, 68.75f, 71.79f);
        TopAutoAttacks.Schedule(world, () => FirstM, ActionId.Unknown7bff, 65.76f, 68.80f, 71.83f, 74.87f, 77.91f);
        world.Events.Add(openingAt, () =>
        {
            if (FirstM == null || FirstF == null) return;
            FirstM.AddStatus(StatusId.OmegaM_D7E, stacks: 490, overrideStacks: true);
            FirstF.AddStatus(StatusId.OmegaF, stacks: 491, overrideStacks: true);
            FirstM.SetTargetable(true);
            FirstF.SetTargetable(true);
        });
        world.Events.Add(FirewallAt, () =>
        {
            if (FirstM == null || FirstF == null) return;
            FirstM.Cast(Filter(true));
            FirstF.Cast(Filter(false));
        });
        world.Events.Add(SolarRayAt, () =>
        {
            SolarRay(FirstM, TopActions.SolarRayM);
            SolarRay(FirstF, TopActions.SolarRayF);
        });
        world.Events.Add(SynergyAt, () =>
        {
            if (FirstM == null || FirstF == null) return;
            // Nested events use the frame on which the callback runs.
            synergyStart = world.Events.Elapsed;
            Synergy.Continue(world, FirstM, FirstF, moveParty);
            if (Movement != null && Synergy.LastState is { } state)
                TopP2TwinsAi.Regroup(Movement, state, numerical, () => Holder(FirstF) as ISimPartyMember);
        });
        if (Movement != null) TopP2TwinsAi.Opening(Movement, world.Party);
        world.Events.Add(65.71f, () =>
        {
            Synergy.RetireSupport();
            pullingMale = true;
            Tick();
        });
        world.Events.Add(72.86f, () =>
        {
            pullingMale = false;
            following = null;
            FirstF?.Follow(null);
            FirstF?.Cast(ActionId.SyntheticShield);
        });
        world.Events.Add(73.86f, () => OmegaAttack.Shield.Reshape(FirstF));
        world.Events.Add(LimitlessAt, () =>
        {
            if (FirstM == null || FirstF == null) return;
            Limitless = new(world, FirstF, FirstM, numerical);
            Limitless.Schedule(Movement, ClearFilters, CheckDefeat, EndExercise);
        });
    }

    internal void Tick()
    {
        // The original female is now M. Follow the current enmity holder up
        // to melee reach. A manual tank can leave him out or change the pull.
        if (!pullingMale || FirstF == null) return;
        var holder = Holder(FirstF);
        if (holder == following) return;
        following = holder;
        FirstF.SetTarget(holder, follow: false);
        FirstF.Follow(holder, 3.1f);
    }

    private void Spawn(bool entering)
    {
        uint? health = numerical ? TwinHealth : null;
        SimEnemy? Form(bool male)
        {
            var config = TopP2PartySynergyScenario.Twin(male, false, health);
            if (entering) config = config with
            {
                Visibility = SpawnVisibility.HiddenUntilShown,
                Placement = new(config.Placement.Position, 0)
            };
            var form = world.SpawnEnemy(config);
            if (entering && form != null)
                form.WhenSpawned(() => form.PlayActionTimeline(ActionTimelineId.WarpEnd));
            return form;
        }
        FirstM = Form(true);
        FirstF = Form(false);
        if (FirstM == null || FirstF == null)
        {
            world.Fail("无法生成欧米茄双体。", freeze: true);
            return;
        }
        if (numerical) FirstM.HealthFloor = FirstF.HealthFloor = 1;
    }

    private EnemyAction Filter(bool fromMale) => new(fromMale ? ActionId.Firewall : ActionId.Firewall_7B41)
    {
        Timing = new() { DamageDelay = FirewallActiveAt - FirewallAt - (3 - CastSpec.ActionEffectOffset) },
        // One shared release snapshot. Sort M's side from nearest to farthest
        // and F's side in reverse, keeping the closest four on a crowded side.
        Area = new()
        {
            AdjustTargets = (_, _) =>
            {
                firewallOrder ??= world.Party.ActiveMembers().Select(member =>
                        (member, m: Vector3.DistanceSquared(member.Position, FirstM!.Position),
                            f: Vector3.DistanceSquared(member.Position, FirstF!.Position)))
                    .OrderBy(p => p.m.CompareTo(p.f))
                    .ThenBy(p => p.m <= p.f ? p.m : -p.f)
                    .ThenBy(p => ((ISimPartyMember)p.member).Role).Select(p => p.member).ToArray();
                return fromMale ? firewallOrder.Skip(4).ToArray() : firewallOrder.Take(4).ToArray();
            }
        },
        Effects = [EnemyActionEffects.ApplyStatus(fromMale ? StatusId.PacketFilterM : StatusId.PacketFilterF,
            9999, delayToEffectResult: true)],
    };

    private static bool Filtered(SimCharacter member, ushort id) => member.FindStatus(id) is { Hidden: false };

    internal float OpeningCleaveRemaining(SimCharacter member)
    {
        var remaining = MathF.Min(openingAt + 5, FirewallActiveAt) - Elapsed;
        return remaining > 0 && SecondTargetIn(member) == 0 ? remaining : 0;
    }

    internal float? SecondTargetIn(SimCharacter member)
    {
        if (!finished && numerical && Elapsed < openingAt) return openingAt - Elapsed;
        if (finished || FirstM?.Targetable != true || FirstF?.Targetable != true ||
            Limitless?.PassageStarted == true || member is not ISimPartyMember) return null;
        if (Allowed(member, FirstM) && Allowed(member, FirstF)) return 0;
        var remaining = LimitlessAt + TopP2Limitless.FilterEnd - Elapsed;
        return remaining > 0 && (Filtered(member, StatusId.PacketFilterF) || Filtered(member, StatusId.PacketFilterM))
            ? remaining : null;
    }

    // Practice uses the shared ordinal tank priority, scoped to each eligible group.
    internal SimCharacter? Holder(SimEnemy enemy) =>
        PartyEnmity.Ordered(world, null).Select(slot => slot.member).FirstOrDefault(member =>
            enemy.IsActive && enemy.Targetable && MatchesForm(member, enemy) &&
            (Filtered(member, StatusId.PacketFilterF) || Filtered(member, StatusId.PacketFilterM)
                || Limitless != null || TopP2TwinsAi.West(((ISimPartyMember)member).Role) == ReferenceEquals(enemy, FirstM)));

    private void SolarRay(SimEnemy? enemy, EnemyAction action)
    {
        if (enemy == null || Holder(enemy) is not { } target)
        {
            world.Fail("太阳射线没有可用目标。");
            return;
        }
        target.AttachLockonVfx(LockonId.X_157);
        enemy.SetTarget(target, follow: false);
        enemy.Face(target);
        enemy.Cast(action, target);
    }

    // Reaching the damage floor does not move the solar-ray assignment to the
    // other group. Both forms still participate in the scripted exchange.
    private bool MatchesForm(SimCharacter member, SimEnemy enemy)
    {
        if (enemy != FirstM && enemy != FirstF || Limitless is { Enraged: true } || finished) return false;
        if (enemy.HasStatus(StatusId.OmegaM_D7E)) return !Filtered(member, StatusId.PacketFilterM);
        if (enemy.HasStatus(StatusId.OmegaF)) return !Filtered(member, StatusId.PacketFilterF);
        return false;
    }

    private bool Allowed(SimCharacter member, SimEnemy enemy) =>
        CombatAttackTarget.Available(enemy) && !enemy.HasStatus(StatusId.Invincibility) && MatchesForm(member, enemy);

    internal IReadOnlyList<SimEnemy> AreaTargetsFor(SimCharacter member)
    {
        var targets = TargetsFor(member);
        if (finished || Limitless is { Enraged: true } || FirstM == null || FirstF == null || targets.Count == 2)
            return targets;
        // Keep the legal primary first. The ordinary area query checks range and
        // the damage quote emits the native immune result on the same release.
        var result = new List<SimEnemy>(targets);
        foreach (var enemy in new[] { FirstM, FirstF })
            if (!result.Contains(enemy) && CombatAttackTarget.Available(enemy) &&
                (enemy.HasStatus(StatusId.Invincibility) ||
                 enemy.HasStatus(StatusId.OmegaM_D7E) && Filtered(member, StatusId.PacketFilterM) ||
                 enemy.HasStatus(StatusId.OmegaF) && Filtered(member, StatusId.PacketFilterF)))
                result.Add(enemy);
        return result;
    }

    internal IReadOnlyList<SimEnemy> TargetsFor(SimCharacter member)
    {
        if (FirstM == null || FirstF == null || member is not ISimPartyMember seat) return [];
        var (first, second) = TopP2TwinsAi.West(seat.Role) ? (FirstM, FirstF) : (FirstF, FirstM);
        // When Firewall expires the forms have already traded places. Keep
        // the previous legal target until Passage forces a change.
        if (Limitless != null && firewallOrder != null)
            (first, second) = Array.IndexOf(firewallOrder, member) is >= 0 and < 4 ? (FirstF, FirstM) : (FirstM, FirstF);
        if (Allowed(member, first)) return Allowed(member, second) ? [first, second] : [first];
        return Allowed(member, second) ? [second] : [];
    }

    internal void ReachedFloor(SimEnemy enemy)
    {
        if (finished || Limitless is { Enraged: true } || enemy.HasStatus(StatusId.Invincibility)) return;
        if (enemy == FirstM) firstMDown = true;
        else if (enemy == FirstF) firstFDown = true;
        else return;
        CheckDefeat();
    }

    private void CheckDefeat()
    {
        if (finished || Limitless is not { PassageStarted: true, Enraged: false } || FirstM == null || FirstF == null) return;
        if (firstFDown && FirstF.Targetable)
        {
            FirstF.SetTargetable(false);
            FirstF.RemoveStatus(StatusId.PassageOfArms);
            departure = new(world, FirstF, FirstM);
            departure.StartMale();
            FirstM.RemoveStatus(StatusId.Invincibility);
        }
        if (!firstMDown || !firstFDown || departure == null) return;
        finished = true;
        FirstM.CancelCast(CastCancelReason.Interrupted);
        FirstM.SetTargetable(false);
        departure.StartFemale();
        var scene = departure;
        departure = null;
        RetireMechanics();
        onDefeated(scene);
    }

    private void EndExercise()
    {
        FirstF?.RemoveStatus(StatusId.PassageOfArms);
        FirstM?.RemoveStatus(StatusId.Invincibility);
        FirstM?.SetTargetable(false);
        FirstF?.SetTargetable(false);
        ClearFilters();
    }

    private void ClearFilters()
    {
        foreach (var member in world.Party.AllMembers())
        {
            member.RemoveStatus(StatusId.PacketFilterM);
            member.RemoveStatus(StatusId.PacketFilterF);
        }
    }

    private void RetireMechanics()
    {
        Synergy.RetireSupport();
        Limitless?.Retire();
        ClearFilters();
    }

    internal void Retire()
    {
        RetireMechanics();
        departure?.Retire();
        departure = null;
        FirstM?.Despawn();
        FirstF?.Despawn();
    }
}
