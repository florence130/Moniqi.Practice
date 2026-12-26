using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.Combat;

internal sealed partial class LiveCombatParty100
{
    private readonly record struct Incoming(SimEnemy Boss, long? Revision, float Impact, SimCharacter? Target);
    private Incoming? raidwide;
    private readonly List<Incoming> busters = [];
    private PartyDefenseWindow planned;
    private readonly Dictionary<uint, (SimCharacter Source, long Life, float Until)> defenses = [];
    private readonly Dictionary<SimCharacter, (SimCharacter Healer, long Life, long RecipientLife, float Until)> healing = [];

    private void ClearSupport()
    {
        forecastAt = float.NegativeInfinity;
        raidwide = null;
        busters.Clear();
        planned = default;
        defenses.Clear();
        healing.Clear();
        risks = [];
    }

    private void Forecast(float now)
    {
        forecastAt = now;
        risks = PartyRecovery.Forecast(world, transport, encounter.Raidwide, observed: CombatNumbers);
        raidwide = null;
        busters.Clear();
        planned = encounter.DefenseWindow;
        if (planned.GroupAt > now && planned.GroupAt <= now + 5 &&
            encounter.DamageTargets.FirstOrDefault(b => b.IsAlive()) is { } owner)
            raidwide = new(owner, null, planned.GroupAt, null);
        // Full-HP members are absent from the lethal forecast. Prepare mitigation for an
        // actual cast on the current boss, with the same visibility limit on a room peer.
        foreach (var boss in encounter.DamageTargets)
        {
            var cast = boss.Casting;
            if (!boss.IsAlive() || !cast.IsBusy || !cast.IsCasting || boss.Proxy?.CastActionId != cast.ActionId) continue;
            var left = cast.Total * (1 - cast.Progress);
            if (!(left > 0 && left <= 5)) continue;
            if (encounter.Raidwide(cast.ActionId) != 0)
            {
                if (raidwide == null || now + left < raidwide.Value.Impact)
                    raidwide = new(boss, cast.Revision, now + left, null);
            }
            else if (cast.TargetId != null && CombatNumbers?.Hit(new(cast.ActionId), boss) is { ReferenceRecipients: 0 } &&
                world.Party.ActiveMembers().FirstOrDefault(a => a.GameObjectId == cast.TargetId) is { } victim)
                busters.Add(new(boss, cast.Revision, now + left, victim));
        }
    }

    private static uint SharedCooldown(uint id) => id switch
    {
        7405 or 16889 or 16012 => 7405,
        37013 or 37034 => 37013,
        _ => id
    };

    private void RememberSupport(SimCharacter actor, CombatJobModelAction action, SimCharacter target, float now)
    {
        var id = action.ActionId;
        if (id is 7535 or 7549 or 7560 or 7405 or 16889 or 16012 or 16536 or 25868 or 24298 or 16559 or 37013 or 37034 or 37030
            or 3540 or 7388 or 16471 or 16160)
            defenses[SharedCooldown(id)] = (actor, actor.LifeRevision, Math.Max(now + 1, raidwide?.Impact ?? now));
        if (actor.Proxy is not { ClassJob: 24 or 28 or 33 or 40 } caster ||
            id != 140 && !PartyRecovery.Direct(caster.ClassJob).Contains(id) && !PartyRecovery.Area(caster.ClassJob, 100).Contains(id)) return;
        var until = now + Math.Max(action.CastSeconds, action.Availability.GetProperty("timeTillDamageApplication").GetSingle()) +
            (float)CombatAutomaticInput.ModelBatchSeconds;
        if (PartyRecovery.Area(caster.ClassJob, 100).Contains(id) && Metadata(actor, id) is { } row)
        {
            foreach (var ally in world.Party.ActiveMembers())
                if (ally.Health < ally.MaxHealth && Vector3.Distance(actor.Position, ally.Position) <= row.EffectRange)
                    healing[ally] = (actor, actor.LifeRevision, ally.LifeRevision, until);
        }
        else healing[target] = (actor, actor.LifeRevision, target.LifeRevision, until);
    }

    private void ForgetSupport(SimPartyNpc actor, uint action)
    {
        var id = SharedCooldown(action);
        if (defenses.TryGetValue(id, out var defense) && defense.Source == actor) defenses.Remove(id);
        foreach (var entry in healing.Where(p => p.Value.Healer == actor).ToArray()) healing.Remove(entry.Key);
    }

    private CombatJobModelAction? Support(SimCharacter actor, CombatJobModelBridge model, CombatJobIdentity job,
        float now, Func<CombatJobModelAction, bool> held, out SimCharacter? recipient)
    {
        recipient = null;
        CombatJobModelAction? Ready(uint id, SimCharacter target, float left)
        {
            if (left <= 0 || defenses.TryGetValue(SharedCooldown(id), out var claim) && claim.Until > now &&
                claim.Source.IsAlive() && claim.Life == claim.Source.LifeRevision ||
                Metadata(actor, id) is not { } row) return null;
            if (target is SimEnemy enemy)
            {
                if (!row.CanTargetHostile || !CombatAttackTarget.InRange(actor, enemy, row.EffectiveRange) ||
                    !encounter.CanApplyPartyDamage(world, actor, enemy, id, context)) return null;
            }
            else if (!PartyRecovery.Reaches(actor, target, row)) return null;
            return model.Actions(id).FirstOrDefault(a => a.ActionId == id && !held(a) && PartyRecovery.Fits(a, actor, now, left));
        }

        static bool Current(Incoming cast) => cast.Boss.IsAlive() && (cast.Revision == null ||
            cast.Boss.Casting.IsCasting && cast.Boss.Casting.Revision == cast.Revision);
        var window = actor is ISimPartyMember seat ? seat.Role switch
        {
            PartyRole.MainTank => planned.Main,
            PartyRole.OffTank => planned.Off,
            _ => default
        } : default;
        if (job.Role == "tank" && window.At > now)
        {
            var left = window.At - now;
            CombatJobModelAction? Personal(uint id, ushort status, float lead) =>
                id == 0 || left > lead || actor.HasStatus(status) ? null : Ready(id, actor, left);

            // Only submit normal job inputs. A planned solo soak cannot confer immunity.
            if (!IncomingDamage.SelfProtectionLasts(actor, left))
            {
                var (immune, major, majorStatus, shortAction, shortStatus) = job.JobId switch
                {
                    19 => (30u, 36920u, (ushort)3829, 25746u, (ushort)2674),
                    21 => (43u, 36923u, (ushort)3832, 25751u, (ushort)2678),
                    32 => (3638u, 36927u, (ushort)3835, 7393u, (ushort)1178),
                    37 => (16152u, 36935u, (ushort)3838, 25758u, (ushort)2683),
                    _ => default
                };
                CombatJobModelAction? personal = null;
                if (window.Defense == TankDefense.Invulnerability && immune != 0 &&
                    model.Actions(immune).Any(a => a.ActionId == immune && a.Ready))
                {
                    if (left <= 2.4f) personal = Ready(immune, actor, left);
                }
                else
                {
                    var heavy = window.Defense != TankDefense.Shared;
                    if (heavy) personal = Personal(major, majorStatus, 6);
                    personal ??= Personal(7531, 1191, heavy ? 5 : 2.1f);
                    personal ??= job.JobId switch
                    {
                        19 => Personal(22, 77, 4),
                        21 => Personal(40, 87, 4),
                        32 => Personal(3634, 746, 4) ?? Personal(25754, 2682, 3),
                        37 => Personal(16140, 1832, 4),
                        _ => null
                    };
                    personal ??= Personal(shortAction, shortStatus, 2.6f);
                }
                if (personal != null)
                {
                    recipient = actor;
                    return personal;
                }
            }
        }
        else if (job.Role == "tank" && !actor.HasStatus(1191))
            foreach (var cast in busters)
                if (cast.Target == actor && Current(cast) && Ready(7531, actor, cast.Impact - now) is { } rampart)
                {
                    recipient = actor;
                    return rampart;
                }

        // Single-target assistance uses the assigned tank even while at full HP.
        // Split the two healer seats when both tanks are preparing for the same hit.
        bool NeedsCover(TankHitWindow hit) => hit.Defense is TankDefense.Shared or TankDefense.Heavy &&
            hit.At > now && hit.At <= now + 4.5f;
        var main = NeedsCover(planned.Main);
        var off = NeedsCover(planned.Off);
        if ((main || off) && actor is ISimPartyMember helper && job.Role is "healer" or "tank")
        {
            var coverMain = main && (!off || helper.Role is PartyRole.RegenHealer or PartyRole.OffTank);
            var cover = coverMain ? planned.Main : planned.Off;
            var left = cover.At - now;
            if (world.Party.Get(coverMain ? PartyRole.MainTank : PartyRole.OffTank) is { } ally &&
                actor != ally && ally.IsAlive() && !IncomingDamage.SelfProtectionLasts(ally, left))
            {
                CombatJobModelAction? Assist(uint id, ushort status) =>
                    ally.HasStatus(status) ? null : Ready(id, ally, left);
                var support = job.JobId switch
                {
                    24 => Assist(25861, 2708) ?? Assist(7432, 1218),
                    28 => Assist(25867, 2710) ??
                        (!ally.HasStatus(2607) && !ally.HasStatus(2609) ? Assist(185, 297) : null),
                    33 => Assist(25873, 2717),
                    40 when !ally.HasStatus(2618) => Assist(24303, 2619),
                    19 when !main || !off => Assist(7382, 1174),
                    21 when !main || !off => Assist(16464, 1858),
                    32 => Assist(25754, 2682),
                    37 when !main || !off => Assist(25758, 2683),
                    _ => null
                };
                if (support != null)
                {
                    recipient = ally;
                    return support;
                }
            }
        }

        if (job.Role == "healer")
        {
            var order = encounter.RecoveryOrder;
            bool Covered(SimCharacter patient) => healing.TryGetValue(patient, out var pending) &&
                pending.Until > now && pending.Healer.IsAlive() && pending.Healer.LifeRevision == pending.Life &&
                pending.RecipientLife == patient.LifeRevision;
            var forecast = risks.Where(r => r.Target.IsAlive() && r.Target.Health < r.Target.MaxHealth &&
                (!order.Ordered || order.Target == r.Target || encounter.ReceivedHealingPercent(r.Target) == 100) &&
                r.In > now - forecastAt && (!Covered(r.Target) || healing[r.Target].Until >= forecastAt + r.In)).ToArray();
            var full = encounter.NeedsFullHealth;
            var patients = forecast.Length > 0 ? forecast :
                order is { Ordered: true, Target: { } next } && !Covered(next) ? [new PartyRecovery.Risk(next, float.PositiveInfinity, 0)] :
                full && !order.Ordered ? world.Party.ActiveMembers().Where(m => m.Health > 0 && m.Health < m.MaxHealth && !Covered(m))
                    .OrderBy(m => (double)m.Health / m.MaxHealth).Select(m => new PartyRecovery.Risk(m, float.PositiveInfinity, 0)).ToArray() :
                PartyRecovery.Injuries(world, Math.Max(1, PartyRecovery.Priority),
                    m => Covered(m) || order.Ordered && encounter.ReceivedHealingPercent(m) < 100);
            if (patients.Length > 0)
            {
                var urgent = full || forecast.Length > 0;
                if (!order.Ordered && patients.Length >= (urgent ? 2 : 3))
                    foreach (var id in PartyRecovery.Area(job.JobId, 100))
                        if (Metadata(actor, id) is { EffectRange: > 0 } area &&
                            Vector3.Distance(actor.Position, patients[0].Target.Position) <= area.EffectRange &&
                            patients.Count(p => Vector3.Distance(actor.Position, p.Target.Position) <= area.EffectRange) >= 2 &&
                            Ready(id, actor, patients[0].In - (now - forecastAt)) is { } group)
                        {
                            recipient = actor;
                            return group;
                        }
                foreach (var patient in patients)
                {
                    var left = patient.In - (now - forecastAt);
                    if (job.JobId == 24 && (order.Target == patient.Target || PartyRecovery.Critical(patient.Target)) &&
                        Ready(140, patient.Target, left) is { } benediction)
                    {
                        recipient = patient.Target;
                        return benediction;
                    }
                    foreach (var id in PartyRecovery.Direct(job.JobId))
                        if (Ready(id, patient.Target, left) is { } direct)
                        {
                            recipient = patient.Target;
                            return direct;
                        }
                }
            }
            if (order.Ordered) return null;
        }

        // Save raidwide cooldowns for the group. Reprisal and Feint can cover
        // a double tank hit even when the boss has no raidwide cast bar.
        if (raidwide == null && main && off && planned.Main.Defense == TankDefense.Heavy &&
            planned.Off.Defense == TankDefense.Heavy && job.Role is "tank" or "melee" &&
            encounter.DamageTargets is [var source])
        {
            var left = Math.Min(planned.Main.At, planned.Off.At) - now;
            var tank = job.Role == "tank";
            if (left > .65f && !source.HasStatus(tank ? (ushort)1193 : (ushort)1195) &&
                (!tank || CombatAttackTarget.InRange(actor, source, 5) &&
                    encounter.CanApplyPartyDamage(world, actor, source, 7535, context)))
            {
                var target = tank ? actor : source;
                if (Ready(tank ? 7535u : 7549u, target, left) is { } support)
                {
                    recipient = target;
                    return support;
                }
            }
        }
        if (raidwide is not { } raid || !Current(raid) || raid.Impact - now < .65f) return null;
        var boss = raid.Boss;
        var remaining = raid.Impact - now;
        bool Protected(SimCharacter source, ushort id) => source.FindStatus(id) is { } status && status.RemainingTime > remaining;
        var ranged = Protected(actor, 1934) || Protected(actor, 1951) || Protected(actor, 1826);
        uint defense = job.Role switch
        {
            "tank" when !Protected(boss, 1193) && CombatAttackTarget.InRange(actor, boss, 5) &&
                encounter.CanApplyPartyDamage(world, actor, boss, 7535, context) => 7535,
            "melee" when !Protected(boss, 1195) => 7549,
            "caster" when !Protected(boss, 1203) => 7560,
            "ranged" when !ranged => job.JobId switch { 23 => 7405, 31 => 16889, 38 => 16012, _ => 0 },
            "healer" => job.JobId switch
            {
                24 when !Protected(actor, 1872) => 16536,
                28 when !Protected(actor, 2711) => 25868,
                33 when remaining > 2.4f && model.Resource("NEUTRAL_SECT") == 0 => 16559,
                40 when !Protected(actor, 2618) => 24298,
                _ => 0
            },
            _ => 0
        };
        SimCharacter to = defense is 7549 or 7560 ? boss : actor;
        if (defense != 0 && Ready(defense, to, remaining) is { } mitigation)
        {
            recipient = to;
            return mitigation;
        }
        uint partyGuard = job.JobId switch
        {
            19 when !Protected(actor, 1362) => 3540,
            21 when !Protected(actor, 1457) && !actor.HasStatus(3832) && !actor.HasStatus(87) && !actor.HasStatus(2678) => 7388,
            32 when !Protected(actor, 1894) => 16471,
            37 when !Protected(actor, 1839) => 16160,
            _ => 0
        };
        if (partyGuard != 0 && Ready(partyGuard, actor, remaining) is { } guard)
        {
            recipient = actor;
            return guard;
        }
        if (job.JobId is not (28 or 33 or 40) ||
            defenses.TryGetValue(37013, out var pendingShield) && pendingShield.Until > now && pendingShield.Source.IsAlive()) return null;
        uint shield = job.JobId switch
        {
            28 => 37013,
            33 when model.Resource("NEUTRAL_SECT") > 0 => 37030,
            40 when model.Resource("EUKRASIA") > 0 => 37034,
            40 when remaining > 1.7f => 24290,
            _ => 0
        };
        if (shield == 0 || Metadata(actor, shield == 24290 ? 37034u : shield) is not { EffectRange: > 0 } row ||
            world.Party.ActiveMembers().Count(m => m.IsAlive() && Vector3.Distance(actor.Position, m.Position) <= row.EffectRange &&
                (job.JobId == 33 || m.ConfirmedShieldHp == 0 || !Protected(m, 297) && !Protected(m, 2607) && !Protected(m, 2609))) < 2 ||
            Ready(shield, actor, remaining) is not { } barrier) return null;
        recipient = actor;
        return barrier;
    }
}
