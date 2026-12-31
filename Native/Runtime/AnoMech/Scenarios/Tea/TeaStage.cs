using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Tea.TeaConstants;

namespace AnoMech.Scenarios.Tea;

internal abstract class TeaStage
{
    private readonly float origin;
    private readonly AiManager? movement;
    private readonly List<SimEnemy> targets = [];
    private readonly List<(SimEnemy Actor, float Ready)> helpers = [];
    protected SimWorld World { get; }
    protected SimParty Party => World.Party;
    protected bool Numerical { get; }
    internal bool Complete { get; private set; }
    internal bool Failed { get; private set; }
    internal bool Routing => movement != null;
    internal float Time => World.Events.Elapsed - origin;
    internal virtual float? ReturnsIn => null;
    internal virtual float? SecondTargetIn => null;
    protected abstract float EnrageAt { get; }
    protected abstract uint HelperName { get; }

    protected TeaStage(SimWorld world, bool numerical, bool route)
    {
        World = world;
        origin = world.Events.Elapsed;
        Numerical = numerical;
        if (route) movement = new(world);
    }

    internal abstract void Start();
    internal virtual void Tick(float delta) { }
    internal virtual void Damaged(DamageApplied damage)
    {
        if (TeaCombatRoster.Defeated(World, damage) is { } enemy) Defeated(enemy);
    }
    internal virtual void Defeated(SimEnemy enemy) { }
    internal virtual void Resolved(ActionResolved action) { }
    internal virtual void StatusLost(StatusLost lost) { }
    internal virtual void End() { }
    internal virtual float Window(SimEnemy target) => MathF.Max(0, EnrageAt - Time);
    internal virtual float Downtime(SimEnemy target) => 0;
    internal virtual SimCharacter? Tank(SimEnemy enemy) => targets.Contains(enemy) ? Seat(0) : null;
    internal virtual uint? AssignedAbility(SimCharacter actor, SimEnemy target) => null;
    internal virtual void Ability(SimCharacter actor, SimEnemy target, uint action, uint global) { }
    internal virtual void AttackCommitted(SimCharacter actor, SimEnemy target, uint action) { }
    internal virtual void SupportReleased(SimCharacter actor, uint action) { }
    internal virtual IEnumerable<EncounterSupport90> Support(SimCharacter actor) => [];
    internal virtual SimEnemy? AssignedTarget(SimCharacter actor) => null;
    internal virtual bool RequiresStillness(SimCharacter actor) => false;
    internal virtual bool HoldOffense(SimCharacter actor) => false;
    internal virtual bool HoldAttack(SimCharacter actor, uint action) => false;
    internal float NextMove(SimCharacter member) => movement?.NextImmediateMoveIn(member) ?? float.MaxValue;
    protected virtual SimEnemy? Preferred(int seat) => null;
    protected virtual bool CanHit(SimCharacter member, SimEnemy target) => true;

    internal IReadOnlyList<SimEnemy> AttackTargets(SimCharacter source, bool area = false)
    {
        if (!Numerical || Complete || Failed || TeaCombatRoster.Member(World, source) is not ISimPartyMember member) return [];
        var actor = (SimCharacter)member;
        var available = new List<SimEnemy>(targets.Count);
        foreach (var target in targets)
            if (CombatAttackTarget.Available(target) && CanHit(actor, target)) available.Add(target);
        if (area || available.Count < 2 || !Party.IsBotDriven(actor)) return available;
        var preferred = Preferred((int)member.Role);
        if (preferred != null && available.Remove(preferred)) available.Insert(0, preferred);
        return available;
    }

    protected IEnumerable<EncounterSupport90> Triage(SimCharacter actor)
    {
        if (!Routing || !Numerical || !Party.IsBotDriven(actor) || actor.Proxy == null) yield break;
        var action = actor.Proxy.ClassJob switch { 24 => 140u, 28 => 189u, 33 => 3614u, 40 => 24296u, _ => 0u };
        if (action == 0) yield break;
        SimCharacter? victim = null;
        var lowest = .64f;
        for (var i = 0; i < 8; i++)
        {
            if (Seat(i) is not { MaxHealth: > 0 } member || member.Health >= member.MaxHealth * lowest ||
                Vector3.DistanceSquared(member.Position, actor.Position) > 900) continue;
            lowest = (float)member.Health / member.MaxHealth;
            victim = member;
        }
        if (victim != null) yield return new(action, Recipient: victim);
    }

    protected void AutoAttacks(SimEnemy enemy, TeaSkill skill, float start, float end, float interval = 3.1f) =>
        AutoAttacks(enemy, TeaHits.Hit(skill), start, end, interval);

    protected void AutoAttacks(SimEnemy enemy, EnemyAction attack, float start, float end, float interval = 3.1f)
    {
        void Swing()
        {
            if (!enemy.IsActive || Time >= end) return;
            if (enemy.Targetable && !enemy.AnimationLock && Tank(enemy) is { } tank)
                enemy.Cast(attack, tank);
            At(Time + interval, Swing);
        }
        At(start, Swing);
    }

    protected void Ground(TeaSkill skill, Vector2 point, float occupied = 2, Severity? severity = null) =>
        Helper(point, occupied)?.Cast(TeaHits.Hit(skill, severity ?? Severity.Lethal), TeaArena.Xz(point));

    protected void FaceCone(TeaSkill skill, Vector2 origin, Vector2 toward, float degrees, float occupied = 2,
        Severity? severity = null) => Helper(origin, occupied, TeaArena.Heading(origin, toward))?.Cast(TeaHits.Cone(skill, degrees, severity));

    protected static float Ratio(SimEnemy actor) => actor.MaxHealth > 0 ? (float)actor.Health / actor.MaxHealth : 1;

    protected void Finish() => Complete = !Failed;
    protected void Fail(string reason)
    {
        if (Complete || Failed) return;
        Failed = true;
        World.Fail(reason, true);
    }

    protected void At(float second, Action callback) => World.Events.Add(second - Time, () =>
    {
        if (!Complete && !Failed) callback();
    });

    protected void Move(float second, Func<int, Vector2?> position, bool sprint = false)
    {
        movement?.Move(MathF.Max(0, second - Time),
            () => AiMove.Create(Enumerable.Range(0, 8).Select(position).ToArray()).NaturalOrder(),
            jitter: 0, sprint: sprint, precise: true);
    }

    protected SimCharacter? Seat(int index) => Party.Get(index) is { } member && member.IsAlive() ? member : null;
    protected IEnumerable<SimCharacter> Alive => Party.AllMembers().Where(member => member.IsAlive());
    protected SimEnemy? Spawn(uint id, uint name, Vector2 at, bool target = false, bool list = false, float rotation = 0,
        uint? maximum = null, uint? initial = null)
    {
        var enemy = SpawnActor(new EnemySpawnConfig(id, name, Level, Targetable: target,
            EnemyList: target || list ? EnemyListMode.Always : EnemyListMode.Never,
            Placement: new Placement(TeaArena.Xz(at), rotation), MaxHealth: maximum, InitialHealth: initial));
        if (enemy == null) Fail("绝亚场景对象未能入场，请重新开始。");
        else if (target || list) targets.Add(enemy);
        return enemy;
    }

    private SimEnemy? SpawnActor(EnemySpawnConfig config)
    {
        var actor = World.SpawnEnemy(config);
        // A spawn packet reserves an ID before the client can supply a damage snapshot.
        if (actor != null) actor.DeferCastsUntilSpawned = true;
        return actor;
    }

    // Reuse only after the previous release and its impact, including delayed effects.
    protected SimEnemy? Helper(Vector2 at, float occupied = 2f, float rotation = 0)
    {
        var placement = new Placement(TeaArena.Xz(at), rotation);
        for (var i = 0; i < helpers.Count; i++)
        {
            var (actor, ready) = helpers[i];
            if (ready > Time || !actor.IsActive || actor.AnimationLock) continue;
            actor.SetPosition(placement);
            helpers[i] = (actor, Time + occupied);
            return actor;
        }
        var helper = SpawnActor(new EnemySpawnConfig(BNpcBaseId.Helper, HelperName, Level,
            EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.InvisibleHelper, Placement: placement));
        if (helper == null) Fail("绝亚机制判定对象未能生成，请重新开始。");
        else helpers.Add((helper, Time + occupied));
        return helper;
    }

    protected void Strike(TeaSkill skill, SimCharacter target, string reason) =>
        Helper(TeaArena.Flat(target))?.Cast(TeaHits.SingleFailure(skill, reason), target);

    protected void ClearStatuses(params ushort[] statuses)
    {
        foreach (var actor in Party.AllMembers())
            foreach (var status in statuses)
                if (actor.HasStatus(status)) actor.RemoveStatus(status);
    }
}
