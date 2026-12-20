#nullable enable
using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using Fight = AnoMech.Scenarios.Dragonsong.DragonsongFight;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private bool UsesP6SupportPlan(NpcCombatPreset preset)
        => preset.Profile.Level == 90 && Fight.Of(game.World) is { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true };
    private bool UsesP6HealerSupport(SimPartyNpc source, NpcCombatPreset preset)
        => UsesP6SupportPlan(preset) && source.ClassJob is 24 or 28 && Fight.Of(game.World)?.LogTime(game.World) is >= 60f and <= 82.5f;

    private bool CanDeferP6OpeningTankHeal(SimCharacter target, CombatJobModelBridge model, uint action)
    {
        if (target is not SimPartyNpc tank || !Core.EnemyActions.DamageCheck.IsTank(tank) ||
            Fight.Of(game.World) is not { Phase: "P6", SourceOwnsActions: true, SourceOwnsP6Healing: true } fight ||
            fight.LogTime(game.World) is not { } now || now <= DragonsongP6State.Breaths1At ||
            now >= DragonsongP6State.AkhAfah1At || game.World.Numbers is not { } numbers) return false;
        var offTank = tank.Role == Core.Game.Party.PartyRole.OffTank;
        var claw = offTank ? DragonsongAutoAttack.Id.HraesvelgrP6 : DragonsongAutoAttack.Id.NidhoggP6;
        var swings = offTank ? DragonsongAutoAttack.Times.P6Hraesvelgr : DragonsongAutoAttack.Times.P6Nidhogg;
        var lastClaw = swings.Last(t => t < DragonsongP6State.AkhAfah1CastAt) + DragonsongAutoAttack.Swing(claw).Timing.DamageDelay;
        var damageScale = numbers.HpScale(tank) * (1 + Core.EnemyActions.IncomingDamage.Variance);
        if (action == 189)
            return now >= lastClaw - 2.5f && now < lastClaw &&
                tank.Health > DragonsongNumbers.Unmitigated("P6", claw)!.Value.For(tank) * damageScale &&
                transport != null && transport.TryBind(tank, out var token) && model.AwaitingExcogitation(token!);

        // After this tank's last claw the only upcoming tank hit is its four-person Akh Afah.
        var first = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.AkhAfahNidhoggAoe)!.Value.For(tank);
        var second = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.AkhAfahHraesvelgrAoe)!.Value.For(tank);
        return now > lastClaw + .4f && tank.Health > Math.Ceiling(Math.Max(first, second) * damageScale);
    }

    private bool TryPreparePostPlumeTankRecovery(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (source.ClassJob is not (24 or 28) || Fight.Of(game.World)?.LogTime(game.World) is not { } now ||
            game.World.Numbers is not { } numbers || transport == null) return false;
        // Top up the first bait pair after Akh Afah, before they separate beyond heal range.
        var first = now >= DragonsongP6State.Wings1CastAt - 1.5f && now < DragonsongP6State.Wings1At - 5f;
        if (first && source.ClassJob != 28) return false;
        var plume = (first ? DragonsongP6State.Wings1At : DragonsongP6State.Wings2At) + DragonsongActions.HallowedPlume.Timing.DamageDelay;
        var preparing = first || now >= DragonsongP6State.Wings2CastAt - 1.5f && now < plume - 1.2f;
        if (!preparing && (now < DragonsongP6State.Wings2At + 1.1f || now >= DragonsongP6State.Breaths2At - 8f)) return false;
        var tanks = game.World.Party.ActiveMembers().OfType<SimPartyNpc>().Where(t =>
            t.Role is Core.Game.Party.PartyRole.MainTank or Core.Game.Party.PartyRole.OffTank && t.IsAlive() && t.MaxHealth > 0)
            .OrderBy(t => (t.Health + (decimal)t.ConfirmedShieldHp) / t.MaxHealth);
        foreach (var tank in tanks)
        {
            if (!transport.TryBind(tank, out var token)) continue;
            var main = tank.Role == Core.Game.Party.PartyRole.MainTank;
            var swings = main ? DragonsongAutoAttack.Times.P6Nidhogg : DragonsongAutoAttack.Times.P6Hraesvelgr;
            var claw = main ? DragonsongAutoAttack.Id.NidhoggP6 : DragonsongAutoAttack.Id.HraesvelgrP6;
            var nextClaw = swings.Where(t => t >= DragonsongP6State.Wings2At).Select(t => t + DragonsongAutoAttack.Swing(claw).Timing.DamageDelay)
                .FirstOrDefault(t => t > now);
            if (nextClaw == 0) continue;
            var remaining = (preparing ? plume : nextClaw) - now;
            var expected = DragonsongNumbers.Unmitigated("P6", preparing ? DragonsongConstants.ActionId.HallowedPlume : claw)!.Value.For(tank)
                * numbers.HpScale(tank) * (1 + Core.EnemyActions.IncomingDamage.Variance);
            var hp = tank.Health + (long)transport.ExactShieldHp(token!, game.World.Events.Elapsed + remaining);
            if (tank.Health >= tank.MaxHealth || first && hp >= tank.MaxHealth) continue;
            if (hp > expected)
            {
                if (preparing || source.ClassJob == 28 || hp >= .6m * tank.MaxHealth) continue;
                var following = swings.Select(t => t + DragonsongAutoAttack.Swing(claw).Timing.DamageDelay).FirstOrDefault(t => t > nextClaw + .01f);
                remaining = MathF.Min(following > 0 ? following : DragonsongP6State.Breaths2At, DragonsongP6State.Breaths2At) - now;
            }
            if (TryPrepareDirectHealerRecovery(source, model, tank, out support, remaining)) return true;
        }
        return false;
    }

    private static double VowDamageBefore(SimCharacter member, float remaining) =>
        DragonsongP6Vows.VowOn(member) is { } vow
            ? Math.Ceiling(Math.Min(vow.RemainingTime, remaining) / DragonsongP6Vows.TickSeconds)
                * member.MaxHealth * DragonsongP6Vows.TickFraction * (1 + DragonsongP6Vows.TickVariance)
            : 0;

    // The party can still be hurt from Akh Afah and the third handoff when
    // it splits for the six cones. Do not wait for the Vow holder to drop
    // below the ordinary emergency threshold, by then they can be out of range.
    private bool TryPrepareBreathAndDiveRecovery(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        if (Fight.Of(world)?.LogTime(world) is not { } now || now < DragonsongP6State.Wings2At ||
            now >= DragonsongP6State.PyreticAt || world.Numbers is not { } numbers || transport == null) return false;
        var dive = now >= DragonsongP6State.Breaths2At + DragonsongActions.WyrmsbreathDamageDelay;
        var remaining = (dive ? DragonsongP6State.CauterizeBothCastAt + DragonsongP6State.CauterizeLands
                + DragonsongActions.CauterizeLaneNidhogg.Timing.DamageDelay
            : DragonsongP6State.Breaths2At + DragonsongActions.WyrmsbreathDamageDelay) - now;
        var impact = world.Events.Elapsed + remaining;
        var flame = DragonsongNumbers.Unmitigated("P6", dive ? DragonsongConstants.ActionId.CauterizeNidhogg : DragonsongConstants.ActionId.FlameBreath)!.Value;
        var ice = DragonsongNumbers.Unmitigated("P6", dive ? DragonsongConstants.ActionId.CauterizeHraesvelgr : DragonsongConstants.ActionId.IceBreath)!.Value;
        var landing = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.TouchdownAoe)!.Value;

        double Margin(SimCharacter member)
        {
            var shield = transport.TryBind(member, out var token) ? transport.ExactShieldHp(token!, impact) : 0;
            // There is little casting time between losing Deep Freeze and
            // Touchdown. Prepare for the two landings while still mobile.
            var incoming = (Math.Max(flame.LostFor(member), ice.LostFor(member)) +
                (dive ? 2 * landing.LostFor(member) / .9 : 0)) * numbers.HpScale(member) *
                (1 + Core.EnemyActions.IncomingDamage.Variance);
            return member.Health + (long)shield - incoming - VowDamageBefore(member, remaining);
        }

        var patients = world.Party.ActiveMembers().Where(m => m.IsAlive() && m.Health < m.MaxHealth &&
                !Core.EnemyActions.DamageCheck.IsTank(m))
            .Select(m => (Member: m, Margin: Margin(m))).Where(p => p.Margin <= 0)
            .OrderBy(p => p.Margin).Select(p => p.Member).ToArray();
        // Land the heal before Pyretic or Deep Freeze prevents further casts.
        var deadline = dive ? DragonsongP6State.PyreticAt - now : remaining;
        return TryPrepareRaidwideRecovery(source, model, patients, out support, splitParty: true, timeToImpact: deadline, coverFirst: true);
    }

    private bool TryPrepareSharedOrbRecovery(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (Fight.Of(game.World)?.TankBreathRecovery is not { } window) return false;
        var remaining = window.Impact - game.World.Events.Elapsed;
        if (remaining <= 0)
        {
            if (window.Claw is not { } claw || claw.At <= game.World.Events.Elapsed ||
                game.World.Numbers is not { } numbers || transport == null) return false;
            var untilClaw = claw.At - game.World.Events.Elapsed;
            var tank = window.Tanks.FirstOrDefault(t => t is ISimPartyMember seat && seat.Role == window.Solo && t.IsAlive());
            if (tank == null || !transport.TryBind(tank, out var token)) return false;
            var damage = DragonsongNumbers.Unmitigated("P6", claw.Action)!.Value.For(tank) * numbers.HpScale(tank) *
                (1 + Core.EnemyActions.IncomingDamage.Variance);
            if (tank.Health + (long)transport.ExactShieldHp(token!, claw.At) > Math.Ceiling(damage)) return false;
            return TryPrepareDirectHealerRecovery(source, model, tank, out support, untilClaw);
        }
        if (window.Solo.HasValue && source.ClassJob == 28 && remaining > 5.5f &&
            (window.Second || source.PlannedDepartureAt is not { } departure || departure >= window.Impact)) return false;
        bool NeedsRecovery(SimCharacter tank)
        {
            if (!window.Second && !window.Solo.HasValue) return tank.Health + (long)tank.ConfirmedShieldHp < tank.MaxHealth;
            if (game.World.Numbers is not { } numbers || transport == null || !transport.TryBind(tank, out var token)) return false;
            var dark = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.DarkOrb)!.Value;
            var holy = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.HolyOrb)!.Value;
            var impact = window.Impact + Math.Max(DragonsongActions.DarkOrb.Timing.DamageDelay, DragonsongActions.HolyOrb.Timing.DamageDelay);
            var raw = window.Solo.HasValue
                ? DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.StaggeringBreath)!.Value.For(tank)
                : dark.For(tank) + holy.For(tank);
            var amount = raw * numbers.HpScale(tank) * (1 + Core.EnemyActions.IncomingDamage.Variance);
            foreach (var id in tank.ActiveStatusSnapshot.Where(s => s.RemainingTime > impact - game.World.Events.Elapsed).Select(s => s.StatusId).Distinct())
            {
                if (id is 82 or 1836 || Core.EnemyActions.IncomingDamage.GivesHpFloor(id)) return false;
                if (Core.UserActions.Mitigation.ByStatusId.TryGetValue(id, out var effect)) amount *= 1f - effect.Damage;
            }
            return tank.Health + (long)transport.ExactShieldHp(token!, impact) <= MathF.Ceiling(amount);
        }
        // full271: two shared orbs plus the following swing cost roughly a full tank HP bar.
        foreach (var tank in window.Tanks.Where(t => t.IsAlive() && t.MaxHealth > 0 &&
                     NeedsRecovery(t))
                 .OrderBy(t => (t.Health + (decimal)t.ConfirmedShieldHp) / t.MaxHealth))
        {
            if (source.ClassJob == 24)
            {
                if ((window.Second || window.Solo.HasValue) && tank.Health < .4m * tank.MaxHealth &&
                    NpcModelActionMetadata(source, 140) is { CanTargetParty: true } row &&
                    Vector3.Distance(source.Position, tank.Position) <= row.EffectiveRange + source.HitboxRadius + tank.HitboxRadius &&
                    model.Actions(140).FirstOrDefault(a => a.Ready && a.CastSeconds + .98f < remaining) is { } bene &&
                    BuildModelPlan(source, tank, model, bene, true, out var instant))
                { support = ModelSupport(instant!); return true; }
                if (tank.Health < tank.MaxHealth && TryPrepareDirectHealerRecovery(source, model, tank, out support, remaining)) return true;
            }
            else if (model.Resource("EMERGENCY_TACTICS") == 0 && tank.FindStatus(297, source.GameObjectId) == null && source.MoveDestination == null &&
                NpcModelActionMetadata(source, 185) is { CanTargetParty: true } row &&
                Vector3.Distance(source.Position, tank.Position) <= row.EffectiveRange + source.HitboxRadius + tank.HitboxRadius &&
                model.Actions(185).FirstOrDefault(a => a.Ready && a.CastSeconds + .98f < remaining &&
                    (source.PlannedDepartureAt is not { } move || game.World.Events.Elapsed + a.CastSeconds - .5f <= move)) is { } adlo &&
                BuildModelPlan(source, tank, model, adlo, true, out var cast))
            {
                support = ModelSupport(cast!);
                return true;
            }
        }
        return false;
    }

    private bool TryPrepareP6InterludeRecovery(SimPartyNpc source, CombatJobModelBridge model,
        (float At, Core.EnemyActions.IncomingHit Hit) window, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        if (transport == null || world.Numbers == null) return false;
        var remaining = window.At - world.Events.Elapsed;
        if (remaining <= 0) return false;

        double Margin(SimCharacter member, uint shield)
        {
            var damage = window.Hit.LostFor(member) * world.Numbers.HpScale(member) *
                (1 + Core.EnemyActions.IncomingDamage.Variance) / window.Hit.RetailThrough;
            foreach (var id in member.ActiveStatusSnapshot.Where(s => s.RemainingTime > remaining).Select(s => s.StatusId).Distinct())
                if (Core.UserActions.Mitigation.ByStatusId.TryGetValue(id, out var effect)) damage *= 1 - effect.Damage;
            return member.Health + (long)shield - Math.Ceiling(damage);
        }

        var threatened = world.Party.ActiveMembers().Where(m => m.IsAlive() && m.MaxHealth > 0)
            .Select(m => (Member: m, Shield: transport.TryBind(m, out var token) ? transport.ExactShieldHp(token!, window.At) : 0u))
            .Select(s => (s.Member, s.Shield, Margin: Margin(s.Member, s.Shield)))
            .Where(s => s.Margin <= 0).OrderBy(s => s.Margin).ToArray();
        if (source.ClassJob == 28 && source.MoveDestination == null && model.Resource("EMERGENCY_TACTICS") == 0 &&
            NpcModelActionMetadata(source, 186) is { EffectRange: > 0 } area &&
            threatened.Any(s => s.Shield == 0 && Vector3.Distance(source.Position, s.Member.Position) <= area.EffectRange) &&
            model.Actions(186).FirstOrDefault(a => a.Ready && a.CastSeconds + .98f < remaining) is { } succor &&
            BuildModelPlan(source, source, model, succor, true, out var barrier, observedGroupRecovery: true))
        { support = ModelSupport(barrier!); return true; }

        var wounded = threatened.Where(s => s.Member.Health < s.Member.MaxHealth).Select(s => s.Member).ToArray();
        return TryPrepareRaidwideRecovery(source, model, wounded, out support, splitParty: true, timeToImpact: remaining, coverFirst: true);
    }

    // The two-person share can leave the next Vow holder below the cost of
    // the remaining claws and the handoff, before the second Akh Afah cast.
    private bool TryPrepareWrothTankRecovery(SimPartyNpc source, CombatJobModelBridge model, float now, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        if (transport == null || world.Numbers is not { } numbers) return false;
        foreach (var tank in world.Party.ActiveMembers().Where(m => m.IsAlive() && Core.EnemyActions.DamageCheck.IsTank(m)))
        {
            var offTank = tank is ISimPartyMember { Role: Core.Game.Party.PartyRole.OffTank };
            var swings = offTank ? DragonsongAutoAttack.Times.P6Hraesvelgr : DragonsongAutoAttack.Times.P6Nidhogg;
            var claw = offTank ? DragonsongAutoAttack.Id.HraesvelgrP6 : DragonsongAutoAttack.Id.NidhoggP6;
            var delay = DragonsongAutoAttack.Swing(claw).Timing.DamageDelay;
            var last = swings.Last(t => t < DragonsongP6State.AkhAfah2CastAt) + delay;
            if (now >= last || tank.Health >= tank.MaxHealth || !transport.TryBind(tank, out var token)) continue;
            var count = swings.Count(t => t + delay > now && t + delay <= last);
            var raw = count * DragonsongNumbers.Unmitigated("P6", claw)!.Value.For(tank);
            var untilClaw = last - now;
            var vow = VowDamageBefore(tank, untilClaw);
            if (offTank && now < DragonsongP6State.PassAt[1] + DragonsongActions.MortalVowPassDelay)
            {
                raw += DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.MortalVowPass)!.Value.LostFor(tank);
                vow = tank.MaxHealth * DragonsongP6Vows.TickFraction * (1 + DragonsongP6Vows.TickVariance);
            }
            var budget = raw * numbers.HpScale(tank) * (1 + Core.EnemyActions.IncomingDamage.Variance) + vow;
            if (tank.Health + (long)transport.ExactShieldHp(token!, world.Events.Elapsed + untilClaw) > budget) continue;
            if (TryPrepareDirectHealerRecovery(source, model, tank, out support, untilClaw) ||
                TryPrepareEmergencyBenediction(source, model, tank, untilClaw, out support)) return true;
        }
        return false;
    }

    private bool TryPrepareAfahRecovery(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        if (Fight.Of(world)?.LogTime(world) is not { } now || transport == null || world.Numbers is not { } numbers) return false;
        var first = now is >= DragonsongP6State.VowApplyAt and < DragonsongP6State.AkhAfah1At;
        if (!first && (now < DragonsongP6State.FlamesResolveAt + DragonsongActions.EntangledFlames.Timing.DamageDelay ||
            now >= DragonsongP6State.AkhAfah2At)) return false;
        var remaining = (first ? DragonsongP6State.AkhAfah1At : DragonsongP6State.AkhAfah2At)
            - now + DragonsongActions.AkhAfahHraesvelgrAoe.Timing.DamageDelay;
        var impact = world.Events.Elapsed + remaining;
        var nidhogg = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.AkhAfahNidhoggAoe)!.Value;
        var hraesvelgr = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.AkhAfahHraesvelgrAoe)!.Value;
        if (!first && now < DragonsongP6State.AkhAfah2CastAt)
        {
            if (TryPrepareWrothTankRecovery(source, model, now, out support)) return true;
            if (now < DragonsongP6State.PassAt[1] + .4f) return false;
        }
        // Include the current holder and all ticks that can arrive before the stack.
        double Margin(SimCharacter m) => m.Health +
            (long)(transport.TryBind(m, out var token) ? transport.ExactShieldHp(token!, impact) : 0)
            - Math.Max(nidhogg.LostFor(m), hraesvelgr.LostFor(m)) * numbers.HpScale(m) *
                (1 + Core.EnemyActions.IncomingDamage.Variance) - VowDamageBefore(m, remaining);
        var patients = world.Party.ActiveMembers().Where(m => m.IsAlive() && m.Health < m.MaxHealth)
            .Select(m => (Member: m, Margin: Margin(m))).Where(p => p.Margin <= 0)
            .OrderBy(p => p.Margin).Select(p => p.Member).ToArray();
        return TryPrepareRaidwideRecovery(source, model, patients, out support, splitParty: true, timeToImpact: remaining, coverFirst: true);
    }

    private bool TryPrepareTouchdownRecovery(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        var world = game.World;
        if (Fight.Of(world)?.LogTime(world) is not { } now || now < 143.8f || transport == null || world.Numbers is not { } numbers) return false;
        var remaining = DragonsongP6State.TouchdownAoeAt + DragonsongActions.TouchdownAoe.Timing.DamageDelay - now;
        if (now >= DragonsongP6State.PyreticEndAt)
        {
            // Holmgang can leave a front tank at 1 HP. Burns/Frostbite keep
            // ticking while the group moves to Touchdown and the last pass.
            var tick = DragonsongP6State.DiveTickSeconds;
            var untilNext = tick - world.Events.Elapsed % tick;
            var landing = DragonsongNumbers.Unmitigated("P6", DragonsongConstants.ActionId.TouchdownAoe)!.Value;
            double Margin(SimCharacter member)
            {
                var status = member.ActiveStatuses.FirstOrDefault(s =>
                    s.StatusId is DragonsongConstants.StatusId.Burns or DragonsongConstants.StatusId.Frostbite &&
                    s.DamageOrigin != null && s.RemainingTime >= untilNext);
                var ticks = status == null ? 0 : status.RemainingTime >= untilNext + tick ? 2 : 1;
                var horizon = MathF.Max(remaining, ticks == 0 ? 0f : untilNext + (ticks - 1) * tick);
                var effective = member.Health + (long)(transport.TryBind(member, out var token)
                    ? transport.ExactShieldHp(token!, world.Events.Elapsed + horizon) : 0);
                var hits = remaining > 0 ? 2 * landing.LostFor(member) / .9 : 0;
                var scale = numbers.HpScale(member) * (1 + Core.EnemyActions.IncomingDamage.Variance);
                return effective - (hits + ticks * DragonsongP6State.DiveTickDamage) * scale
                    - VowDamageBefore(member, horizon);
            }
            var injured = world.Party.ActiveMembers().Where(m => m.IsAlive() && m.Health < m.MaxHealth)
                .Select(m => (Member: m, Margin: Margin(m))).Where(p => p.Margin <= 0)
                .OrderBy(p => p.Margin).Select(p => p.Member).ToArray();
            if (injured.Length == 0) return false;
            var first = injured[0];
            // The Scholar's first group heal must cover the other lane as
            // well. A still-active Holmgang gives the White Mage time to weave.
            if (Core.EnemyActions.DamageCheck.IsTank(first) &&
                TryPrepareEmergencyBenediction(source, model, first, untilNext + tick, out support)) return true;
            return TryPrepareRaidwideRecovery(source, model, injured, out support, splitParty: true,
                timeToImpact: remaining > 0 ? remaining : untilNext + tick, coverFirst: true);
        }
        if (remaining <= 0) return false;
        // TH9/10 and tVrc/10 place Soil at 144.4 / 144.8, then Indom at 154.0 / 153.1.
        if (source.ClassJob == 28)
        {
            if (model.Resource("AETHERFLOW") == 0 && model.Actions(166).FirstOrDefault(a => a.Ready) is { } refill &&
                BuildModelPlan(source, source, model, refill, true, out var flow))
            { support = ModelSupport(flow!); return true; }
            if (now is >= 144.4f and <= 149f && model.Actions(188).FirstOrDefault(a => a.Ready) is { } soil &&
                CombatGroundEffectRules.Embedded.Placement("SCH", 188, 90) is { } rule && source.Proxy is { Exists: true } proxy)
            {
                var center = world.Coordinates.ToGlobal(new Vector3(0, 0, -12f));
                if (Vector3.Distance(proxy.Position, center) <= rule.PlacementRange &&
                    BuildModelPlan(source, source, model, soil, true, out var field, center))
                { support = ModelSupport(field!); return true; }
            }
        }
        return false;
    }

    private double P6GcdRemaining(CombatJobModelBridge model)
    {
        var gcd = model.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "cd_GCD");
        if (gcd.GetProperty("stacks").GetInt32() > 0) return 0;
        var age = Math.Max(0, ModelSourceEventTime(model, game.World.Events.Elapsed) - model.Snapshot.GetProperty("time").GetDouble());
        return Math.Max(0, gcd.GetProperty("nextStack").GetDouble() - age);
    }
    internal static bool CanWeaveP6Support(double gcdRemaining, float now, float preferred, float until)
        => double.IsFinite(gcdRemaining) && gcdRemaining >= 0 &&
            (gcdRemaining >= .8 || now >= until - .8f && gcdRemaining > .05);

    private bool CanSubmitP6Support(Fight fight, Fight.P6SupportEntry entry, double gcdRemaining, float now)
    {
        if (CanWeaveP6Support(gcdRemaining, now, entry.Step.Preferred, entry.Step.Until)) return true;
        if (!double.IsFinite(gcdRemaining) || gcdRemaining < 0 || now < entry.Step.Preferred) return false;
        // Casted filler can leave less than one animation lock before the next GCD. Protect the
        // assigned tank while in range. The usual actor, cooldown and release checks still apply.
        if (entry.Action is 7432 or 25861 && entry.Step.Key.StartsWith("plume", StringComparison.Ordinal)) return true;
        // The plume bait can be outside every weaponskill's range. A ready GCD must not block self-defense.
        if (gcdRemaining <= .05 && entry.Step.Key.StartsWith("plume", StringComparison.Ordinal) &&
            entry.Step.Role is Core.Game.Party.PartyRole.MainTank or Core.Game.Party.PartyRole.OffTank) return true;
        if (entry.Step.Move is Fight.Move.Feint or Fight.Move.MagickBarrier or Fight.Move.RangedParty) return true;
        if (entry.Action == 7560 && entry.Owner?.Actor is SimPlayer { IsMoving: true }) return true;
        if (entry.Action is 7560 or 16536 or 188 or 25862 && now >= entry.Step.Until - 2.5f) return true;
        return entry.Action == 16545 || entry.Action == 16546 &&
            (gcdRemaining >= .7 || fight.TryObserveP6AkhMorn(game.World, float.PositiveInfinity, out _, out _) ||
             game.World.Party.ActiveMembers().Count(m => m.IsAlive() && m.Health < .9m * m.MaxHealth) >= 2);
    }

    private bool P6HealingFallbackNeeded(SimCharacter endangered)
    {
        if (endangered.MaxHealth == 0) return false;
        var health = endangered.Health / (decimal)endangered.MaxHealth;
        if (health <= .3m) return true;
        var fight = Fight.Of(game.World);
        if (fight == null) return false;
        var next = fight.P6NextPlannedHit(game.World);
        return health < .7m && fight.P6CoreCoverageMissing(game.World) ||
            health < .6m && next is >= 0 and <= 1.5f;
    }

    private bool TryPrepareP6HealerSupport(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (Fight.Of(game.World) is not { } fight) return false;
        var entries = fight.PlannedP6Support(game.World, source, out var now);
        foreach (var entry in entries)
        {
            var groupRecovery = Fight.NeedsP6GroupRecovery(game.World, entry.Action);
            var readiness = fight.EvaluateP6Support(game.World, source, model, entry, now, out var reason);
            if (readiness == Fight.P6SupportReadiness.Skip) { fight.SkipP6Support(entry, reason); continue; }
            if (readiness != Fight.P6SupportReadiness.Ready) continue;
            var gcdRemaining = P6GcdRemaining(model);
            if (!(groupRecovery && now >= entry.Step.Preferred) &&
                !CanSubmitP6Support(fight, entry, gcdRemaining, now)) continue;
            var action = model.Actions(entry.Action).FirstOrDefault(a => a.Ready && a.ComboReady && a.Kind == "ability" &&
                a.CastSeconds == 0 && a.CooldownKey != "cd_GCD" && a.SecondaryCooldownKey != "cd_GCD");
            if (action == null || NpcModelActionMetadata(source, entry.Action) is not { } metadata) continue;
            var ground = CombatGroundEffectRules.Embedded.Placement(CombatJobCatalog.Find(source.ClassJob)!.Key, entry.Action, 90);
            if (ground != null && SelectGroundProbeAction(model.Actions(entry.Action), id => NpcModelActionMetadata(source, id),
                CombatJobCatalog.Find(source.ClassJob)!.Key, entry.Action, 90) == null) continue;
            Vector3? placement = null;
            if (ground != null)
            {
                if (!fight.TryPrepareP6GroundPosition(game.World, source, entry, ground, out var point)) continue;
                placement = point;
            }
            var hostile = metadata.CanTargetHostile && !metadata.CanTargetSelf && !metadata.CanTargetParty;
            // Ground range/radius is validated above. Targeted support retains its assigned actor.
            SimCharacter? target = source;
            if (ground == null && !fight.TryP6SupportTarget(game.World, source, entry, metadata, out target)) continue;
            if (target == null || !BuildModelPlan(source, target, model, action, !hostile, out var cast, placement)) continue;
            var intendedTarget = target;
            bool TargetCurrent() => ground != null || fight.TryP6SupportTarget(game.World, source, entry, metadata, out var current) && ReferenceEquals(current, intendedTarget);
            var reservation = fight.ReserveP6Support(game.World, entry, Math.Max(0, .7 - gcdRemaining), TargetCurrent);
            if (reservation == null) { modelPlans.Remove(cast!); continue; }
            entry.GroundPosition = placement;
            var prepared = modelPlans[cast!];
            if (entry.Step.Key == "whm-temperance")
                entry.MitigationCoverage = (until, ids) => model.HasDsrTemperanceCoverage(prepared.Sequence, until, ids);
            modelPlans[cast!] = prepared with { ConfirmAtRelease = true, Valid = reservation.Current,
                OnResolved = accepted => fight.ResolveP6Support(game.World, reservation, accepted,
                    () => model.HasConfirmedPlannedInput(prepared.Sequence), () => model.Faulted) };
            support = ModelSupport(cast!);
            return true;
        }
        // Save a real emergency input between the stack impacts when the planned abilities leave a deficit.
        if (source.ClassJob is not (24 or 28) || now < DragonsongP6State.AkhMornAt[0] ||
            now > DragonsongP6State.AkhMornAt[^1] + 1f || fight.CurrentP6SupportPath(game.World).Count != 4) return false;
        var impacts = Fight.P6AkhMornImpacts();
        if (impacts.Count != 4 || now < impacts[0] || now >= impacts[^1] - .7f) return false;
        if (source.ClassJob == 28)
        {
            if (model.Resource("AETHERFLOW") != 0 || model.Resource("RECITATION") > 0 ||
                now > impacts[^1] - 1.5f || Fight.SecondsToSourceCooldown(model, "cd_INDOMITABILITY") > impacts[^1] - now - .7f ||
                model.Actions(16542).FirstOrDefault(a => a.Ready) is not { } recitation ||
                !BuildModelPlan(source, source, model, recitation, true, out var prime)) return false;
            support = ModelSupport(prime!);
            return true;
        }
        bool NeedsRapture(SimCharacter member)
        {
            if (member.Health + (long)member.ConfirmedShieldHp <= .75m * member.MaxHealth) return true;
            // Rapture can land after a snapshotted stack and before the next one while the HUD still shows pre-hit HP.
            return fight.PendingHits(member, game.World.Events.Elapsed).Any(p => p.Action == DragonsongConstants.ActionId.AkhMornRest &&
                p.Remaining <= .55f && member.Health + (long)member.ConfirmedShieldHp -
                    DragonsongNumbers.Unmitigated("P6", p.Action)!.Value.LostFor(member) <= .75m * member.MaxHealth);
        }
        if (model.Resource("LILLIES") < 1 || NpcModelActionMetadata(source, 16534) is not { EffectRange: > 0 } area ||
            game.World.Party.ActiveMembers().Count(m => m.IsAlive() && m.MaxHealth > 0 &&
                Vector3.Distance(source.Position, m.Position) <= area.EffectRange && NeedsRapture(m)) < 2 ||
            model.Actions(16534).FirstOrDefault(a => a.Ready) is not { } rapture ||
            !BuildModelPlan(source, source, model, rapture, true, out var groupHeal)) return false;
        support = ModelSupport(groupHeal!);
        return true;
    }

    private bool TryPrepareP6Consolation(SimPartyNpc source, CombatJobModelBridge model, out DsrNpcSupportPlan? support)
    {
        support = null;
        if (Fight.Of(game.World) is not { } fight || model.Resource("SERAPH_SUMMON_TIMER") <= 0 || !model.Summons.Any(p => p.PetRow == 15 && p.State == "ready") ||
            model.Actions(16546).FirstOrDefault(a => a.Ready && a.ComboReady && a.Kind == "ability" && a.CastSeconds == 0 &&
                a.CooldownKey != "cd_GCD" && a.SecondaryCooldownKey != "cd_GCD") is not { } action ||
            !BuildModelPlan(source, source, model, action, true, out var cast)) return false;
        var generation = fight.PhaseGeneration;
        var context = game.World.DamageContext;
        var owner = Core.Game.ActionActorSnapshot.Capture(source);
        modelPlans[cast!] = modelPlans[cast!] with { ConfirmAtRelease = true, Valid = () =>
            owner is { IsCurrent: true } && ReferenceEquals(Fight.Of(game.World), fight) && fight.Phase == "P6" && fight.PhaseGeneration == generation &&
            fight.SourceOwnsP6Healing && fight.SourceOwnsActions && game.World.DamageContext == context };
        support = ModelSupport(cast!);
        return true;
    }
}
