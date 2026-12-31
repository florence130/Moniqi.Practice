using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;

namespace AnoMech.Core.Combat;

internal sealed partial class LiveCombatParty100
{
    private readonly record struct SupportChoice(CombatJobModelAction Action, SimCharacter Recipient);

    // One read-only decision. Claims are recorded by the caller only after a successful submission.
    private sealed class SupportTurn(LiveCombatParty100 party, SimCharacter actor, CombatJobModelBridge model,
        CombatJobIdentity job, float now, Func<CombatJobModelAction, bool> held)
    {
        private PartyDefenseWindow Plan => party.planned;
        private ILiveCombatEncounter100 Encounter => party.encounter;

        internal SupportChoice? Select(bool emergencyOnly)
        {
            if (job.Role == "tank" && SelfDefense() is { } personal) return personal;

            var main = NeedsCover(Plan.Main);
            var off = NeedsCover(Plan.Off);
            if (!emergencyOnly && CoverTank(main, off) is { } cover) return cover;
            if (job.Role == "healer")
            {
                var order = Encounter.RecoveryOrder;
                var heal = Heal(order, emergencyOnly);
                if (heal != null || emergencyOnly || order.Ordered) return heal;
            }

            return party.raidwide is { } raid ? ProtectParty(raid) : ProtectBothTanks(main, off);
        }

        private SupportChoice? Ready(uint id, SimCharacter target, float left)
        {
            if (id == 0 || left <= 0 || Claimed(id) || party.Metadata(actor, id) is not { } row) return null;
            if (target is SimEnemy enemy)
            {
                if (!row.CanTargetHostile || !CanHit(enemy, id, row.EffectiveRange)) return null;
            }
            else if (!PartyRecovery.Reaches(actor, target, row)) return null;
            foreach (var action in model.Actions(id))
                if (action.ActionId == id && !held(action) && PartyRecovery.Fits(action, actor, now, left))
                    return new(action, target);
            return null;
        }

        private bool Claimed(uint id) => party.defenses.TryGetValue(SharedCooldown(id), out var claim) &&
            claim.Until > now && claim.Source.IsAlive() && claim.Life == claim.Source.LifeRevision;

        private bool CanHit(SimEnemy enemy, uint id, float range) => CombatAttackTarget.InRange(actor, enemy, range) &&
            Encounter.CanApplyPartyDamage(party.world, actor, enemy, id, party.context);

        private static bool Current(Incoming cast) => cast.Boss.IsAlive() && (cast.Revision == null ||
            cast.Boss.Casting.IsCasting && cast.Boss.Casting.Revision == cast.Revision);

        private SupportChoice? SelfDefense()
        {
            var window = actor is ISimPartyMember seat ? seat.Role switch
            {
                PartyRole.MainTank => Plan.Main,
                PartyRole.OffTank => Plan.Off,
                _ => default
            } : default;
            if (window.At > now) return PlannedDefense(window);
            if (actor.HasStatus(1191)) return null;
            foreach (var cast in party.busters)
                if (cast.Target == actor && Current(cast) && Ready(7531, actor, cast.Impact - now) is { } rampart)
                    return rampart;
            return null;
        }

        private SupportChoice? PlannedDefense(TankHitWindow window)
        {
            var left = window.At - now;
            if (IncomingDamage.SelfProtectionLasts(actor, left)) return null;
            var (immune, major, majorStatus, shortAction, shortStatus) = job.JobId switch
            {
                19 => (30u, 36920u, (ushort)3829, 25746u, (ushort)2674),
                21 => (43u, 36923u, (ushort)3832, 25751u, (ushort)2678),
                32 => (3638u, 36927u, (ushort)3835, 7393u, (ushort)1178),
                37 => (16152u, 36935u, (ushort)3838, 25758u, (ushort)2683),
                _ => default
            };
            // Wait for the immunity window without falling back to a different personal cooldown.
            if (window.Defense == TankDefense.Invulnerability && immune != 0 &&
                model.Actions(immune).Any(a => a.ActionId == immune && a.Ready))
                return left <= 2.4f ? Ready(immune, actor, left) : null;

            SupportChoice? Personal(uint id, ushort status, float lead) =>
                id == 0 || left > lead || actor.HasStatus(status) ? null : Ready(id, actor, left);
            var heavy = window.Defense != TankDefense.Shared;
            var personal = heavy ? Personal(major, majorStatus, 6) : null;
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
            return personal;
        }

        private bool NeedsCover(TankHitWindow hit) => hit.Defense is TankDefense.Shared or TankDefense.Heavy &&
            hit.At > now && hit.At <= now + 4.5f;

        private SupportChoice? CoverTank(bool main, bool off)
        {
            if ((!main && !off) || actor is not ISimPartyMember helper || job.Role is not ("healer" or "tank")) return null;
            // Split healer seats when both tanks prepare for the same hit, even at full HP.
            var coverMain = main && (!off || helper.Role is PartyRole.RegenHealer or PartyRole.OffTank);
            var left = (coverMain ? Plan.Main : Plan.Off).At - now;
            var ally = party.world.Party.Get(coverMain ? PartyRole.MainTank : PartyRole.OffTank);
            if (ally == null || actor == ally || !ally.IsAlive() || IncomingDamage.SelfProtectionLasts(ally, left)) return null;

            SupportChoice? Assist(uint id, ushort status) =>
                ally.HasStatus(status) ? null : Ready(id, ally, left);
            return job.JobId switch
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
        }

        private bool Covered(SimCharacter patient) => party.healing.TryGetValue(patient, out var pending) &&
            pending.Until > now && pending.Healer.IsAlive() && pending.Healer.LifeRevision == pending.Life &&
            pending.RecipientLife == patient.LifeRevision;

        private PartyRecovery.Risk[] Patients((bool Ordered, SimCharacter? Target) order, bool emergencyOnly, out bool urgent)
        {
            var forecast = party.risks.Where(r => r.Target.IsAlive() && r.Target.Health < r.Target.MaxHealth &&
                (!order.Ordered || order.Target == r.Target || Encounter.ReceivedHealingPercent(r.Target) == 100) &&
                r.In > now - party.forecastAt && (!Covered(r.Target) || party.healing[r.Target].Until >= party.forecastAt + r.In)).ToArray();
            var full = Encounter.NeedsFullHealth;
            urgent = full || forecast.Length > 0;
            if (forecast.Length > 0) return forecast;
            if (order is { Ordered: true, Target: { } next } && !Covered(next))
                return [new(next, float.PositiveInfinity, 0)];
            if (full && !order.Ordered)
                return party.world.Party.ActiveMembers().Where(m => m.Health > 0 && m.Health < m.MaxHealth && !Covered(m))
                    .OrderBy(m => (double)m.Health / m.MaxHealth).Select(m => new PartyRecovery.Risk(m, float.PositiveInfinity, 0)).ToArray();

            // A waiting or covered order must not promote routine injury care ahead of a raise.
            var priority = emergencyOnly && !full ? 0 : Math.Max(1, PartyRecovery.Priority);
            return PartyRecovery.Injuries(party.world, priority,
                m => Covered(m) || order.Ordered && Encounter.ReceivedHealingPercent(m) < 100);
        }

        private SupportChoice? Heal((bool Ordered, SimCharacter? Target) order, bool emergencyOnly)
        {
            var patients = Patients(order, emergencyOnly, out var urgent);
            if (!order.Ordered && patients.Length >= (urgent ? 2 : 3) && AreaHeal(patients) is { } area) return area;
            foreach (var patient in patients)
            {
                var left = patient.In - (now - party.forecastAt);
                if (job.JobId == 24 && (order.Target == patient.Target || PartyRecovery.Critical(patient.Target)) &&
                    Ready(140, patient.Target, left) is { } benediction) return benediction;
                foreach (var id in PartyRecovery.Direct(job.JobId))
                    if (Ready(id, patient.Target, left) is { } direct) return direct;
            }
            return null;
        }

        private SupportChoice? AreaHeal(PartyRecovery.Risk[] patients)
        {
            foreach (var id in PartyRecovery.Area(job.JobId, 100))
                if (party.Metadata(actor, id) is { EffectRange: > 0 } area &&
                    Vector3.Distance(actor.Position, patients[0].Target.Position) <= area.EffectRange &&
                    patients.Count(p => Vector3.Distance(actor.Position, p.Target.Position) <= area.EffectRange) >= 2 &&
                    Ready(id, actor, patients[0].In - (now - party.forecastAt)) is { } group) return group;
            return null;
        }

        private SupportChoice? ProtectBothTanks(bool main, bool off)
        {
            // Without a raidwide cast, Reprisal or Feint may cover a double tank hit.
            if (!main || !off || Plan.Main.Defense != TankDefense.Heavy || Plan.Off.Defense != TankDefense.Heavy ||
                job.Role is not ("tank" or "melee") || Encounter.DamageTargets is not [var source]) return null;
            var left = Math.Min(Plan.Main.At, Plan.Off.At) - now;
            var tank = job.Role == "tank";
            if (!(left > .65f) || source.HasStatus(tank ? (ushort)1193 : (ushort)1195) ||
                tank && !CanHit(source, 7535, 5)) return null;
            return tank ? Ready(7535, actor, left) : Ready(7549, source, left);
        }

        private SupportChoice? ProtectParty(Incoming raid)
        {
            if (!Current(raid) || raid.Impact - now < .65f) return null;
            var boss = raid.Boss;
            var remaining = raid.Impact - now;
            bool Protected(SimCharacter source, ushort id) => Lasts(source, id, remaining);
            var ranged = Protected(actor, 1934) || Protected(actor, 1951) || Protected(actor, 1826);
            uint defense = job.Role switch
            {
                "tank" when !Protected(boss, 1193) && CanHit(boss, 7535, 5) => 7535,
                "melee" when !Protected(boss, 1195) => 7549,
                "caster" when !Protected(boss, 1203) => 7560,
                "ranged" when !ranged => CombatDefensiveActions.Ranged(job.JobId),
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
            if (Ready(defense, to, remaining) is { } mitigation) return mitigation;
            uint partyGuard = job.JobId switch
            {
                19 when !Protected(actor, 1362) => 3540,
                21 when !Protected(actor, 1457) && !actor.HasStatus(3832) && !actor.HasStatus(87) && !actor.HasStatus(2678) => 7388,
                32 when !Protected(actor, 1894) => 16471,
                37 when !Protected(actor, 1839) => 16160,
                _ => 0
            };
            return Ready(partyGuard, actor, remaining) ?? PartyShield(remaining);
        }

        private SupportChoice? PartyShield(float remaining)
        {
            if (job.JobId is not (28 or 33 or 40) ||
                party.defenses.TryGetValue(37013, out var pendingShield) && pendingShield.Until > now && pendingShield.Source.IsAlive()) return null;
            uint shield = job.JobId switch
            {
                28 => 37013,
                33 when model.Resource("NEUTRAL_SECT") > 0 => 37030,
                40 when model.Resource("EUKRASIA") > 0 => 37034,
                40 when remaining > 1.7f => 24290,
                _ => 0
            };
            if (shield == 0 || party.Metadata(actor, shield == 24290 ? 37034u : shield) is not { EffectRange: > 0 } row ||
                party.world.Party.ActiveMembers().Count(m => m.IsAlive() && Vector3.Distance(actor.Position, m.Position) <= row.EffectRange &&
                    (job.JobId == 33 || m.ConfirmedShieldHp == 0 || !Lasts(m, 297, remaining) && !Lasts(m, 2607, remaining) && !Lasts(m, 2609, remaining))) < 2) return null;
            return Ready(shield, actor, remaining);
        }

        private static bool Lasts(SimCharacter source, ushort id, float remaining) =>
            source.FindStatus(id) is { } status && status.RemainingTime > remaining;
    }
}
