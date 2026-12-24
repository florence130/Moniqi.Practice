using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat.ActionCombat;

// Status ids are the installed CN rows. Potency and HP percentages use the
// practice ruleset and the same i735 settlement as the rest of the arena.
internal sealed class PvpEffects
{
    private readonly SimPlayer player;
    private readonly ActionKit kit;
    private readonly SimWorld world;
    private readonly HashSet<SimStatus> owned = [];
    private sealed record Pulse(uint Action, SimEnemy? Target, int Potency, uint Heal, float End, float Interval,
        Vector3? Center = null, float Radius = 0)
    {
        internal float Next { get; set; }
    }
    private readonly List<Pulse> pulses = [];
    private uint stored, wildHits;
    private float now;
    private bool cleared;
    private SoloCombat100? shieldOwner;
    private readonly Dictionary<SimEnemy, float> plunge = [];
    private float earthEnd;
    internal Vector3? Earth { get; private set; }

    internal PvpEffects(SimPlayer owner, ActionKit kit, SimWorld world)
    {
        player = owner;
        this.kit = kit;
        this.world = world;
        world.EnemyDamageConfirmed += Incoming;
    }
    private bool Has(ushort status) => player.FindStatus(status, player.GameObjectId) != null;
    private bool Marked(SimCharacter target, ushort status) => target.FindStatus(status, player.GameObjectId) != null;
    private void Grant(SimCharacter actor, ushort status, float duration, ushort param = 0)
    {
        if (actor.Dead || !actor.IsActive) return;
        if (actor.GrantFrom(status, duration, param, player.GameObjectId) is { } applied) owned.Add(applied);
    }
    private void Buff(ushort status, float seconds, ushort param = 0) => Grant(player, status, seconds, param);
    private void Remove(ushort status) => player.RemoveStatus(status, player.GameObjectId);
    private uint Percent(int amount) => (uint)((ulong)player.MaxHealth * (uint)amount / 100);
    private bool Cleanse(bool movementOnly = false, bool one = false)
    {
        bool removed = false;
        foreach (var status in player.ActiveStatuses)
            if (status.StatusId is 13 or 14 or 1344 or 1345 || !movementOnly && status.StatusId is 2 or 7 or 1343 or 1347 or 3219 or 3085)
            {
                status.Despawn();
                removed = true;
                if (one) break;
            }
        return removed;
    }

    internal int HealingBonus => (Has(2178) ? 25 : 0) - (kit.Book!.Adventure && Has(2326) ? 30 : 0);
    private int Stacks(ushort status) => player.FindStatus(status, player.GameObjectId)?.Stacks ?? 0;
    private int edgeStage;
    private float edgeNext;
    private uint bellHeal;

    internal void ReadyJob(float at)
    {
        switch (player.Proxy!.ClassJob)
        {
            case 22: Buff(3178, 10); kit.Book!.Rotation.ReadyFollowup(29494, 29495, at + 10); break;
            case 23: Buff(3137, 10); kit.Book!.Rotation.ReadyFollowup(29391, 29392, at + 10); break;
            case 32: Buff(3034, 15); break;
        }
    }

    internal bool GrantRelic(ushort status, float seconds, SoloCombat100 combat, float at)
    {
        if (status == 3031) return combat.Barrier(status, Percent(20), seconds);
        now = at;
        Buff(status, seconds);
        if (!Has(status)) return false;
        if (status == 158) PulseAt(137, null, 0, Percent(4), seconds, 3);
        return true;
    }

    internal void BetweenBattles()
    {
        // Only activated opening skills span battles. Job replacements, enemy
        // marks, persistent areas, relics and delayed hits belong to the old fight.
        foreach (var status in owned)
            if (status.IsActive && status.StatusId is not (1677 or 4237 or 1653)) status.Despawn();
        owned.RemoveWhere(s => !s.IsActive);
        plunge.Clear();
        pulses.Clear();
        Earth = null;
        stored = wildHits = bellHeal = 0;
    }

    private void TickEdge(float at)
    {
        while (edgeStage > 0 && at >= edgeNext && !player.Dead)
        {
            uint loss = player.ApplyDamage((uint)(360 * edgeStage), ActionLoadout.DoubleEdge, source: player);
            if (loss > 0) player.ActorControl.PeriodicHealthTick(loss, false);
            if (edgeStage == 16 || player.Dead)
            {
                edgeStage = 0;
                Remove(1653);
                break;
            }
            edgeNext += 3;
            edgeStage++;
            Buff(1653, Math.Max(.001f, edgeNext + 3 * (16 - edgeStage) - at), (ushort)edgeStage);
        }
    }
    internal uint Cost(uint action) => action switch
    {
        29091 when !Has(3034) => 12000,
        29097 => player.Health - 1,
        _ => 0
    };

    private void Broken(CombatConfirmedShieldBreak receipt)
    {
        if (!cleared && receipt.StatusId == 1308 && receipt.Absorbed > 0 && receipt.Source == receipt.Target &&
            receipt.Target.GameObjectId == player.GameObjectId.Id) Buff(3034, 15);
    }

    private void UpdateEarth(IReadOnlyList<SimEnemy> enemies)
    {
        if (Earth is not { } center) return;
        void Update(SimCharacter actor, ushort id, float radius)
        {
            bool inside = now < earthEnd && !actor.Dead && Vector3.Distance(actor.Position, center) <= radius;
            if (inside && !Marked(actor, id)) Grant(actor, id, earthEnd - now);
            else if (!inside && Marked(actor, id)) actor.RemoveStatus(id, player.GameObjectId);
        }
        Update(player, 3037, 5);
        foreach (var enemy in enemies) Update(enemy, 3038, 5 + enemy.HitboxRadius);
        if (now >= earthEnd) Earth = null;
    }

    internal uint IncomingDamage(SimCharacter caster, uint damage)
    {
        if (Has(1302) || Has(3180)) return 0;
        float scale = Has(3177) ? 1.15f : 1;
        if (Marked(caster, 3179)) scale *= .5f;
        if (Marked(caster, 4333) || Marked(caster, 4480)) scale *= .67f;
        if (Marked(caster, 3090) || Marked(caster, 3166)) scale *= .9f;
        if (Has(1191) || Has(4096) || Has(4320)) scale *= .5f;
        if (Has(4479) || Has(3052) || Has(3162) || Has(3224) || Has(4116) || Has(2178)) scale *= .75f;
        if (Has(3037) || Has(4316) || Has(2052)) scale *= .8f;
        if (Has(3088) || Has(4295) || Has(4328)) scale *= .9f;
        if (Has(3187) || Has(3188)) scale *= .85f;
        if (Has(1240)) scale *= .67f;
        if (Has(3039)) return Math.Min((uint)(damage * scale), player.Health > 0 ? player.Health - 1 : 0);
        return (uint)(damage * scale);
    }
    private void Incoming(IReadOnlyList<EnemyDamageConfirmation> hits)
    {
        foreach (var hit in hits)
        {
            if (!ReferenceEquals(hit.Target.Actor, player) || !hit.IsCurrent(world) || hit.HealthBefore <= hit.HealthAfter) continue;
            if (kit.Book!.Adventure && hit.Source.Actor is SimEnemy)
            {
                if (Has(4251)) Buff(4252, 30, (ushort)Math.Min(8, Stacks(4252) + 1));
                if (Has(4257)) bellHeal += Percent(4);
            }
            if (Has(3171) || Has(3104)) stored += hit.HealthBefore - hit.HealthAfter;
            if (Has(1316)) Remove(1316);
            if (hit.Source.Actor is SimEnemy counterTarget && Has(1240)) Grant(counterTarget, 3202, 4);
            if (hit.Source.Actor is SimEnemy foe && (Has(1240) || Has(4316) || Has(3051)))
                PulseAt(Has(1240) ? 29533u : Has(4316) ? 41478u : 41511u, foe, 160, 0, .1f, .1f);
        }
    }

    internal int Potency(ActionMove move, SimEnemy target, float at, bool primary = true)
    {
        if (move.Potency == 0) return 0;
        float distance = Vector3.Distance(player.Position, target.Position);
        float hp = target.Health / (float)Math.Max(target.MaxHealth, 1);
        float own = player.Health / (float)Math.Max(player.MaxHealth, 1);
        float scale = move.SheetId switch
        {
            29492 or 29128 => 1 + Math.Clamp((1 - hp) * 2, 0, 1),
            29495 => 1 + Math.Clamp(distance / 15, 0, 1),
            29499 or 29423 when distance <= 5 => 2,
            29079 or 29080 => Math.Max(.1f, own),
            41434 or 41435 or 41436 or 41438 => 2 - own,
            29097 => 1 + 2 * own,
            29077 or 29084 or 41432 or 29736 when Has(1303) => 1.5f,
            29405 when Has(3158) => 2,
            29406 or 29407 when Has(3158) => 1.5f,
            29392 when !primary => .5f,
            41464 => kit.Charges(41464, at) switch { 4 => .5f, 3 => 5f / 9, 2 => 2f / 3, _ => 1 },
            41470 => 1 + Math.Min(wildHits, 3) * .33f,
            29483 => 1 + stored / (float)Math.Max(1, player.MaxHealth),
            29658 when own < .5f => .67f,
            43248 => 1 + 2 * Math.Clamp((1 - hp) / .75f, 0, 1),
            29515 when hp < .5f => 3,
            41458 when hp < .25f => 3,
            29537 when Marked(target, 3202) => 2,
            _ => 1
        };
        if (kit.Book!.Adventure)
        {
            scale = AdventureBalance.Condition(move.SheetId, scale);
            // Pitch Perfect already has its own, steeper secondary falloff.
            if (!primary && move.SheetId != 29392) scale *= AdventureBalance.SecondaryPercent / 100f;
        }
        if (Has(3177)) scale *= 1.25f;
        if (Has(3138)) scale *= 1.05f;
        if (Has(1982) || Has(4479)) scale *= 1.25f;
        if (Has(3170)) scale *= 1.5f;
        if (Has(3042) || Has(3093) || Has(3144) || Has(4314) || Has(4119)) scale *= 1.1f;
        if (Has(3129) || Has(4109)) scale *= 1.2f;
        if (Has(3243)) scale *= 1.15f;
        if (Has(2010) || Has(4315)) scale *= 1.35f;
        if (kit.Book!.Adventure)
        {
            int bonus = (Has(1646) ? 15 : 0) + (Has(2326) ? 35 : 0) + (Has(2323) ? 5 : 0)
                + 5 * Stacks(4252) + 10 * Stacks(4237);
            // CN ActionTransient explicitly calls these magic even when the
            // Action row leaves AttackType at zero or inherits the weapon type.
            if (kit.Book.Row(move.SheetId).AttackType != 5 && move.SheetId is not (29095 or 41437 or 29496))
                bonus += AdventureBalance.EdgePercent * Stacks(1653);
            scale *= 1 + bonus / 100f;
        }
        if (Marked(target, 3029) || Marked(target, 4283) || Marked(target, 4303) || Marked(target, 3113) || Marked(target, 4329)) scale *= 1.1f;
        if (Marked(target, 4476) || Marked(target, 3085) || Marked(target, 3202)) scale *= 1.25f;
        if (Marked(target, 64)) scale *= 1.05f;
        return Math.Max(1, (int)(move.Potency * scale));
    }
    internal int Drain(uint id) => (id switch
    {
        29490 => kit.Book!.Adventure ? 55 : 200,
        29087 or 41438 when kit.Book!.Adventure => 55,
        29076 or 29087 or 41438 or 41577 or 39166 or 39167 or 39173 => 100,
        29543 or 29544 or 29545 or 39186 or 39190 => 50,
        29658 => player.Health < player.MaxHealth / 2 ? 200 : 50,
        29078 => 25,
        _ => 0
    }) + (Has(3030) || Has(3039) && kit.Book!.Row(id).ActionCategory == 3 ? 100 :
        Has(1982) ? kit.Book!.Adventure ? 25 : 100 : 0)
       + (kit.Book!.Adventure ? (Has(1677) ? 25 : 0) + (Has(2323) ? 10 : 0) : 0);
    internal uint Recovery(uint id) => id switch
    {
        29225 or 39216 => Percent(25),
        29062 or 29232 or 29243 or 29247 or 41504 => Percent(10),
        29071 or 29072 or 29073 or 42194 or 41454 or 41455 or 41501 or 29508 or 43255 => Percent(14),
        29224 or 29429 or 41495 or 41498 or 29083 => Percent(20),
        29254 or 29483 => Percent(10) + stored / 4,
        29256 when Has(2871) => Percent(7),
        _ => 0
    };

    private void PulseAt(uint action, SimEnemy? enemy, int potency, uint heal, float duration, float interval = 2,
        Vector3? center = null, float radius = 0)
    {
        pulses.RemoveAll(p => p.Action == action && p.Target == enemy);
        pulses.Add(new(action, enemy, potency, heal, now + duration, interval, center, radius) { Next = now + interval });
    }
    internal void Tick(float at, IReadOnlyList<SimEnemy> enemies, Action<uint, SimEnemy?, int, uint> settle)
    {
        now = at;
        if (edgeStage > 0) TickEdge(at);
        if (player.Dead || player.Health == 0) return;
        if (bellHeal > 0)
        {
            // Periodic healing uses the status owner's native HP tick, without a second cast.
            settle(137, null, 0, bellHeal);
            bellHeal = 0;
        }
        if (Has(3143) && Cleanse(one: true)) { Remove(3143); Buff(2178, 5, 25); }
        UpdateEarth(enemies);
        if (plunge.Count > 0)
            foreach (var enemy in enemies)
            {
                if (!plunge.TryGetValue(enemy, out var until)) continue;
                if (!enemy.Dead && enemy.Health > 0 && at < until) continue;
                plunge.Remove(enemy);
                if (at >= until || !enemy.Dead && enemy.Health > 0 || !enemy.IsActive) continue;
                kit.Reset(29092);
                player.RestoreMana(player.Proxy!.MaxMana * 15 / 100);
                settle(29092, null, 0, Percent(15));
            }
        for (int i = pulses.Count - 1; i >= 0; i--)
        {
            var pulse = pulses[i];
            if (pulse.Target != null && !CombatAttackTarget.Available(pulse.Target)) { pulses.RemoveAt(i); continue; }
            if (pulse.Next > pulse.End + .001f) { pulses.RemoveAt(i); continue; }
            if (at < pulse.Next) continue;
            if (pulse.Center is { } point)
            {
                foreach (var foe in enemies)
                    if (CombatAttackTarget.Available(foe) && Vector3.Distance(foe.Position, point) <= pulse.Radius + foe.HitboxRadius)
                        settle(pulse.Action, foe, pulse.Potency, 0);
                if (pulse.Heal > 0 && Vector3.Distance(player.Position, point) <= pulse.Radius) settle(pulse.Action, null, 0, pulse.Heal);
            }
            else settle(pulse.Action, pulse.Target, pulse.Potency, pulse.Heal);
            pulse.Next += pulse.Interval;
            if (pulse.Next > pulse.End + .001f) pulses.RemoveAt(i);
        }
        if (owned.Count > 48) owned.RemoveWhere(s => !s.IsActive);
    }

    internal void Apply(uint id, IReadOnlyList<SimEnemy> victims, SoloCombat100 combat, float at, Vector3? ground = null)
    {
        now = at;
        void Shield(ushort status, int percent, float seconds)
        {
            if (!combat.Barrier(status, Percent(percent), seconds))
                DiagnosticLog.Warn($"[PracticeAction] Barrier {status} unavailable on {id}.");
        }
        void Mark(ushort status, float duration, ushort param = 0)
        {
            foreach (var enemy in victims) Grant(enemy, status, duration, param);
        }
        void Dot(ushort status, int potency, float duration)
        {
            Mark(status, duration);
            foreach (var enemy in victims) PulseAt(id, enemy, potency, 0, duration);
        }
        void Field(int potency, float radius, float seconds, int heal = 0, uint action = 0) =>
            PulseAt(action == 0 ? id : action, null, potency, Percent(heal), seconds, 2, ground ?? player.Position, radius);
        void Regen(int hp, float duration) => PulseAt(id, null, 0, Percent(hp), duration);
        if (id != ActionLoadout.Sprint) Remove(1342);
        if (victims.Count > 0 && ActionLoadout.Potency(id) > 0)
        {
            Remove(3170); Remove(3243);
            if (Has(2010) && player.FindStatus(2010, player.GameObjectId) is { } clone)
            {
                if (clone.Stacks <= 1) Remove(2010); else Buff(2010, clone.RemainingTime, (ushort)(clone.Stacks - 1));
            }
            if (Marked(victims[0], 1323)) wildHits++;
            if (Marked(victims[0], 3025)) PulseAt(41431, null, 0, Percent(5), .1f, .1f);
        }
        switch (id)
        {
            case ActionLoadout.Bloodbath: Buff(1677, 45); break;
            case ActionLoadout.Kick: Buff(4237, 40, (ushort)Math.Min(3, Stacks(4237) + 1)); break;
            case ActionLoadout.DoubleEdge:
                edgeStage = 1;
                edgeNext = at + 3;
                Buff(1653, 48, 1);
                break;
            case ActionLoadout.Sprint: Buff(1342, 8, 50); break;
            case ActionLoadout.Stone: if (world.Stream("actionlab.stone").NextDouble() < .2) Mark(1, 2); break;
            case ActionLoadout.Flare: Mark(64, 10, 5); Buff(3129, 10, 5); break;
            case 29491: Buff(3177, 10); Buff(4404, 10); Buff(4302, 10); break;
            case 29492: Remove(3177); Remove(4404); Remove(4302); break;
            case 41450: Remove(4302); break;
            case 29493: Buff(3176, 10); break;
            case 29489: Remove(3176); break;
            case 29494: Cleanse(true); Buff(3209, 5, 25); Buff(3178, 10); break;
            case 29495: Remove(3178); break;
            case 29496: Mark(3179, 10); break;
            case 29497: Cleanse(true); Buff(3180, 4); break;
            case 29499: Remove(3180); Shield(3181, 30, 10); break;
            case 29065: case 29084: case 29485: case 29510: case 29707: case 29535:
            case 29230: case 41508: case 39783: case 41493: case 29469:
                Mark(1343, 2);
                if (id == 29230) Regen(6, 10);
                if (id == 29485) Dot(3174, 160, 6);
                if (id == 29510) Buff(3211, 5);
                if (id == 29707) Remove(3211);
                if (id == 29535) Mark(3202, 4);
                if (id == 29469) pulses.RemoveAll(p => p.Action == 29130);
                break;
            case 41430: Mark(4283, 10); break;
            case 41431: Mark(3025, 10); Buff(3028, 15); break;
            case 42194: Remove(3028); break;
            case 29067: Shield(3026, 15, 4); Buff(3188, 8); break;
            case 29069: Buff(1302, 10); break;
            case 29079: Mark(3029, 10); break;
            case 29080: Mark(3166, 10); break;
            case 29081: Mark(1344, 2, 75); Buff(4284, 15); break;
            case 29082: Buff(3030, 10); Shield(3031, 20, 10); break;
            case 29083: Buff(1303, 15); Mark(3021, 15); break;
            case 29091: Remove(3034); Buff(3033, 10); break;
            case 41434: Remove(3033); Buff(4288, 0); break;
            case 41435: Remove(3033); Remove(4288); Buff(4289, 0); break;
            case 41436: Remove(3033); Remove(4289); break;
            case 41437: Remove(4290); break;
            case 29092:
                Mark(1306, 12);
                foreach (var enemy in victims) plunge[enemy] = now + 12;
                break;
            case 29093:
                if (shieldOwner == null) { shieldOwner = combat; combat.ShieldBroken += Broken; }
                Shield(1308, 18, 8);
                break;
            case 29094:
                Earth = ground ?? player.Position;
                earthEnd = at + 10;
                Field(180, 5, 10, 5);
                Buff(3036, 10);
                UpdateEarth(victims);
                break;
            case 29095: case 29259: case 29548: Mark(1345, 2); break;
            case 29097: Buff(3039, 10); Buff(3033, 10); Buff(4290, 15); break;
            case 29123: Buff(3042, 8); break;
            case 29130: Buff(3052, 4); Field(180, 5, 4); break;
            case 41511: Buff(3051, 8); break;
            case 41442: Shield(4294, 13, 6); Mark(1344, 3, 75); break;
            case 41443: Buff(4295, 10); PulseAt(id, null, 0, Percent(20), 10, 10); break;
            case 29481: Buff(3170, 10); break;
            case 29482: stored = 0; Buff(3171, 10); break;
            case 29483: Remove(3171); stored = 0; break;
            case 29484: Shield(3173, 14, 5); break;
            case 41509: Buff(2007, 8); break;
            case 29507: Buff(1317, 10); break;
            case 29508: Cleanse(); Buff(3189, 12); Regen(6, 12); break;
            case 29511: Buff(2010, 20, 5); Shield(2011, 13, 10); break;
            case 29512: Shield(3186, 15, 10); Buff(1342, 5, 25); break;
            case 29513: Buff(1316, 4); break;
            case 29503: Remove(1316); break;
            case 29514: Field(120, 5, 10); Buff(3187, 10); break;
            case 41451: Mark(4303, 10); break;
            case 29532: Buff(3201, 10); break;
            case 29526: case 29527: case 29528: Remove(3201); break;
            case 29530: case 29531: if (victims.Count > 1) Shield(id == 29530 ? (ushort)3199 : (ushort)3200, 13, 8); break;
            case 29533: Buff(1240, 4); break;
            case 29536: Cleanse(); Buff(3248, 3); Buff(3203, 10); break;
            case 41454: Remove(3203); break;
            case 29547: Mark(1344, 3, 75); Buff(4307, 10); break;
            case 41456: Remove(4307); Buff(3204, 15); break;
            case 29549: Mark(3206, 8); break;
            case 29550: Buff(2860, 10); Buff(3207, 5, 25); break;
            case 29551: Remove(2860); break;
            case 29552: Shield(2861, 20, 10); break;
            case 29553: Buff(2863, 20, 5); Mark(3023, 2); break;
            case 29554: Remove(2863); Buff(4309, 10); break;
            case 41458: Remove(4309); break;
            case 39184: Buff(4095, 5, 50); break;
            case 39185: Buff(4096, 4); Shield(4097, 8, 4); break;
            case 39186: Remove(4096); break;
            case 39190: Buff(4094, 20); Mark(4099, 8); break;
            case 39173: Remove(4094); break;
            case 29392: Remove(3137); break;
            case 29393: Buff(3138, 30); Buff(3142, 20); break;
            case 29394: Remove(3142); break;
            case 29395: Mark(1347, 2); Buff(3137, 10); break;
            case 29399: Mark(1345, 3); Buff(3137, 10); break;
            case 41492: case 39782: Mark(1347, 2); break;
            case 29400:
                if (Cleanse(one: true)) Buff(2178, 5, 25);
                else Buff(3143, 10);
                break;
            case 29401: Buff(3144, 30, 25); Buff(4312, 30); break;
            case 41467: Remove(4312); break;
            case 29406: Dot(3071, Has(3158) ? 180 : 120, 10); break;
            case 29407: Mark(Has(3158) ? (ushort)1343 : (ushort)1345, 3); break;
            case 29408: if (Has(3158)) Mark(4476, 6); break;
            case 29409: wildHits = 0; Mark(1323, 8); break;
            case 41470: foreach (var foe in victims) foe.RemoveStatus(1323, player.GameObjectId); break;
            case 29412: Field(320, 5, 10, action: 29413); Shield(3156, 12, 6); break;
            case 29414: Buff(3158, 10); break;
            case 41469: Buff(3149, 10); break;
            case 29420: case 41472: Buff(4314, 10); break;
            case 29421: Buff(3161, 5); break;
            case 29422: Buff(3162, 4); Field(180, 5, 4); break;
            case 29423: pulses.RemoveAll(p => p.Action == 29422); Remove(3162); Shield(3164, 14, 10); break;
            case 29428: Buff(2052, 6); break;
            case 29432: Mark(3024, 2); break;
            case 29657: Shield(3221, 20, 10); break;
            case 41510: Mark(4333, 5); Mark(1344, 5, 75); break;
            case 29662: Buff(3222, 30, 6); Buff(4317, 60); break;
            case 41476: Buff(4315, 10); break;
            case 41478: Buff(4316, 10); break;
            case 41480: Remove(4317); Dot(3218, 160, 10); break;
            case 41481: Remove(4317); Mark(3219, 2); break;
            case 29669: Field(120, 5, 8); break;
            case 29670: Shield(3224, 18, 10); break;
            case 29673: Buff(3228, 20); Field(320, 15, 20, action: 29676); break;
            case 29678: Buff(3229, 20); Field(160, 15, 20, 5, 29681); break;
            case 41483: Buff(4399, 10); break;
            case 41482: Remove(4399); break;
            case 41485: Mark(3179, 10); break;
            case 41488: case 41489: case 41490: Shield(3234, 7, 6); break;
            case 41491: Dot(4319, 120, 8); break;
            case 41494: Buff(3093, 10); Buff(3088, 10); break;
            case 41496: Shield(4320, 8, 5); break;
            case 29700: Buff(3243, 10); break;
            case 29227: Cleanse(); Shield(3086, 16, 10); break;
            case 29228: Mark(3085, 2); break;
            case 29229: Buff(3088, 10); Buff(4326, 15, 3); Buff(3083, 15); break;
            case 29225: Remove(3083); break;
            case 29232: Shield(3087, Has(3094) ? 14 : 7, 12); Buff(3088, 12); break;
            case 29233: Dot(3089, Has(3094) ? 180 : 120, 12); Mark(3090, 12); break;
            case 29234:
                if (victims.Count > 0 && victims[0].FindStatus(3089, player.GameObjectId) is { } infection)
                    foreach (var target in victims)
                    {
                        if (target == victims[0]) continue;
                        Grant(target, 3089, infection.RemainingTime);
                        Grant(target, 3090, infection.RemainingTime);
                        PulseAt(29233, target, 120, 0, infection.RemainingTime);
                    }
                break;
            case 29716: Mark(4283, 10); break;
            case 29236: Buff(3092, 10); Buff(3093, 10); Buff(3094, 20); break;
            case 29237: Buff(4402, 20); Regen(8, 20); break;
            case 41502: Cleanse(); Buff(4327, 15); Buff(3094, 20); break;
            case 41501: Shield(3098, 13, 10); break;
            case 29243: case 29247: Buff(3099, 6); Regen(5, 6); if (id == 29247) Shield(3100, 10, 12); break;
            case 29244: Mark(1344, 3, 75); break;
            case 29248: Mark(1345, 3); break;
            case 29253: stored = 0; Buff(3104, 10); break;
            case 29254: Remove(3104); stored = 0; break;
            case 29255: Buff(3105, 15); Buff(4332, 15); Mark(3166, 10); break;
            case 41504: Buff(4328, 10); break;
            case 41505: Mark(4329, 10); break;
            case 41506: Shield(4330, 10, 5); Buff(4331, 10); break;
            case 41507: Remove(4331); break;
            case 29257: Remove(3107); Dot(3108, 120, 10); if (Has(2871)) Shield(3109, 12, 10); break;
            case 29258: Buff(3107, 10); break;
            case 29260: Shield(3110, 12, 10); break;
            case 29262: case 29263: Mark(3113, 7); break;
            case 29264: Buff(2871, 0); Buff(2872, 0); break;
            case 29266: case 29267: Field(300, 5, 14); Buff(3118, 15); break;
            case >= 39200 and <= 39203: Buff((ushort)(4105 + id - 39200), 0); break;
            case 39205: Remove(4105); Buff(4109, 8); break;
            case 39206: Remove(4106); Buff(4110, 8); Buff(4103, 0); break;
            case 39207: Remove(4107); Mark(4283, 10); break;
            case 39208: Remove(4108); Dot(3065, 160, 8); Buff(4104, 0); break;
            case 39210: Buff(4113, 5, 25); Buff(4324, 10); break;
            case 39211: Shield(4114, 20, 10); break;
            case 39212: Remove(4114); Shield(4115, 14, 10); break;
            case 39213: Buff(4102, 0); break;
            case 39214: Remove(4102); break;
            case 39215: Buff(4116, 10); Buff(4118, 15); break;
            case 39216: Remove(4118); Buff(4119, 10); break;
            case 43243: case 43291: Mark(4476, 10); break;
            case 43244: Buff(1191, 15); break;
            case 43246: Buff(1982, 10); break;
            case 43247: Cleanse(); Buff(4477, 4); Buff(3248, 4); break;
            case 43249: Buff(4478, 12); break;
            case 43250: Buff(4479, 15); break;
            case 43254: Mark(4480, 10); break;
            case 43256: Shield(4481, 20, 10); break;
            case 43257: Mark(4482, 10); break;
        }
        if (id is >= 29405 and <= 29408) Remove(3158);
        if (id is 29510 or 29506 or 29504 or 29508 or 29512 or 29514) Remove(1317);
    }
    internal void Clear()
    {
        if (cleared) return;
        cleared = true;
        edgeStage = 0;
        bellHeal = 0;
        world.EnemyDamageConfirmed -= Incoming;
        if (shieldOwner != null) shieldOwner.ShieldBroken -= Broken;
        plunge.Clear();
        Earth = null;
        foreach (var status in owned) if (status.IsActive) status.Despawn();
        owned.Clear();
        pulses.Clear();
    }
}
