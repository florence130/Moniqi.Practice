using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.ActionCombat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using ActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;

namespace AnoMech.Scenarios.ActionLab;

internal enum LabState { Loading, Choosing, Ready, Fighting, Reward, Won, Lost, Failed, Closed }
internal enum LabAim { Assist, Facing, Cursor }

internal sealed partial class ActionLabScenario(string mode) : IScenario, ICombatEncounter100, ILocalActionSet
{
    internal const float Radius = 17.5f;
    private readonly List<SimEnemy> enemies = [];
    private readonly List<LabOpponent> opponents = [];
    private SimWorld world = null!;
    private SoloCombat100? combat;
    private EventScheduler.Scope? battle;
    private float startedAt, noteUntil, lastWalk, loadingSince;
    private Vector3 lastPosition, walkDirection;
    private string note = "";
    private bool placed, originalInvincibility;
    private (ActionButton Button, uint Action, long Expires)? hotbar;
    private long? castRevision;
    private uint periodicAction;
    private SimEnemy? periodicTarget;
    private PvpEffects effects = null!;
    public bool ProjectHotbar => Kit.Book != null && (State is LabState.Ready or LabState.Fighting ||
        Adventure != null && State is LabState.Choosing or LabState.Reward or LabState.Loading);
    public bool OwnsLocalCast => ProjectHotbar && world.Party.Player is { } player && OwnsCast(player);
    public LocalActionSlot Slot(int index)
    {
        if (!ProjectHotbar) return default;
        var slot = Kit.Slot(index, Now);
        return State is LabState.Ready or LabState.Fighting ? slot : slot with { Enabled = false, Highlight = false };
    }

    internal string Mode => mode;
    public string Name => mode switch { ActionLabDuty.Drill => "自由练招", ActionLabDuty.Duel => "单人对练", ActionLabDuty.Rogue => "肉鸽冒险", _ => "双敌夹击" };
    public IPhase Phase => ActionLabZone.Arena;
    public bool SupportsSolo => true;
    public IReadOnlyList<IScenarioAi> AiStrats => [];
    public bool CanComplete => State == LabState.Won;
    public bool PartyEngaged => State == LabState.Fighting;
    public IReadOnlyList<SimEnemy> DamageTargets => enemies;
    internal IReadOnlyList<LabOpponent> Opponents => opponents;
    internal ActionKit Kit { get; } = new();
    internal LabState State { get; private set; }
    internal float Now => world.Events.Elapsed;
    internal float Duration { get; private set; }
    private bool Live => combat is { Ready: true } &&
        ReferenceEquals(world.SimEvents.Listener, this) && world.Map.IsInInstance && world.Party.Player is { Dead: false, IsActive: true, Health: > 0 };
    internal bool Ready => State is LabState.Ready or LabState.Fighting && Live;
    public bool HoldCombatClock => State is LabState.Choosing or LabState.Reward && Live;
    internal bool StartReady => Ready || State == LabState.Choosing && Live;
    internal bool StartResolved => StartReady || State is LabState.Failed or LabState.Lost;
    internal LabAim Aim { get; set; }
    internal Vector3? Cursor { get; set; }
    internal ulong SelectedTarget { get; set; }
    internal (Vector3 From, Vector3 To, float At)? Step { get; private set; }
    internal string Note => Now < noteUntil || State == LabState.Failed ? note : "";
    internal long ActionDamage { get; private set; }
    internal long Healing { get; private set; }
    internal long Drained { get; private set; }
    internal ActionBook Book => Kit.Book!;
    internal int Attacks { get; private set; }
    internal int Landed { get; private set; }
    internal int Evades { get; private set; }
    internal int Avoided { get; private set; }
    internal int Caught { get; private set; }
    internal int Counters { get; private set; }
    internal bool UsedInvincibility { get; private set; }

    CombatParty100 ICombatEncounter100.CreateCombat(SimWorld owner, Func<bool> current) =>
        combat = new(owner, this, current, "actionlab.strikes");

    public bool CanApplyPartyDamage(SimWorld owner, SimCharacter source, SimEnemy target, uint actionId, DamageEventContext context)
        => State is LabState.Ready or LabState.Fighting && ReferenceEquals(world, owner) &&
           (Kit.Windup is { } swing && actionId == swing.Move.SheetId || actionId == periodicAction && ReferenceEquals(target, periodicTarget)) &&
           SoloCombat100.Admits(world, source, target, actionId, context, enemies);

    public void Run(SimWorld owner, int? selectedAi)
    {
        world = owner;
        originalInvincibility = Plugin.Game.GodMode;
        world.SetDamageContext(Name);

        if (world.Party.Player is not { Proxy: { } actor } player || CombatJobCatalog.Find(actor.ClassJob) is not { } job)
        { Finish(LabState.Failed, "当前职业没有可用的练习技能组。"); return; }
        if (Natives.PlayerInput is IPracticeHotbar { Available: false })
        { Finish(LabState.Failed, "橙月原生热键栏接口未就绪，已保留原技能栏。"); return; }
        try
        {
            if (mode == ActionLabDuty.Rogue) Adventure = new(world.Stream("actionlab.relics"), actor.ClassJob);
            Kit.Equip(new(player, Natives.Data, job, Adventure != null));
        }
        catch (Exception error) { Finish(LabState.Failed, $"职业技能数据不完整，无法开始练习。{error.Message}"); return; }
        effects = new(player, Kit, world);
        world.Numbers = new LabNumbers(world, effects);
        if (Adventure != null) { SpawnRound(); return; }
        battle = world.Events.CreateScope();
        battle.Run(() =>
        {
            if (mode == ActionLabDuty.Drill)
            {
                Spawn(LabOpponent.Dummy, 0, .5f, 50_000_000);
                Spawn(LabOpponent.Dummy, -4, -1, 50_000_000);
                Spawn(LabOpponent.Dummy, 0, -6, 50_000_000);
            }
            else
            {
                bool pair = mode == ActionLabDuty.Crossfire;
                Spawn(LabOpponent.Knight, pair ? -1.5f : 0, 0, pair ? 790_000u : 1_150_000u);
                if (pair) Spawn(LabOpponent.Stone, 2.5f, -7, 525_000);
            }
        });
    }

    public bool OfferAction(uint button)
    {
        if (!Ready || Plugin.Game.Paused || hotbar is { } pending && pending.Expires >= Environment.TickCount64 ||
            Book.Map(button, Now) is not { } slot || !Kit.Learned(slot) || !Book.Armed(button, Now) ||
            Kit.Cooldown(slot, Now) > ActionKit.BufferSeconds)
            return false;
        hotbar = (slot, button, Environment.TickCount64 + 250);
        return true;
    }

    internal bool Upgrade(ActionBoon boon)
    {
        if (Adventure != null || !Ready || Plugin.Game.Paused || !Book.Rules.Grant(boon)) return false;
        Say(boon switch
        {
            ActionBoon.Drain => $"吸血 {Book.Rules.DrainPercent}%",
            ActionBoon.Haste => $"急速 +{Book.Rules.HastePercent}%",
            ActionBoon.Surge => "终结技命中后，威力提高 50%",
            _ => "获得「" + Kit.Next(boon == ActionBoon.Comet ? ActionButton.Comet : ActionButton.Blade, Now).Name + "」"
        });
        return true;
    }

    private void Spawn(uint id, float x, float z, uint hp, float? first = null)
    {
        if (State != LabState.Loading) return;
        var enemy = world.SpawnEnemy(new(id, LabOpponent.NameId(id), 100, Targetable: true,
            Placement: new(new(x, 0, z), 0), MaxHealth: hp, InitialHealth: hp));
        if (enemy == null) { Finish(LabState.Failed, "无法生成练习目标，请重试。"); return; }
        enemies.Add(enemy);
        enemy.RetainDefeatedBodyUntilDespawn = true;
        if (id == LabOpponent.Dummy) { enemy.HealthFloor = 1; return; }
        enemy.WhenSpawned(() => enemy.SetTarget(world.Party.Player, follow: false));
        opponents.Add(new(enemy, id == LabOpponent.Stone, first ?? (id == LabOpponent.Stone ? 2.25f : .55f)));
    }

    public void Tick(float delta, float elapsed)
    {
        if (State is LabState.Won or LabState.Lost or LabState.Failed or LabState.Closed) return;
        if (world.Party.Player is not { IsActive: true, Dead: false, Health: > 0 } player)
        { Finish(LabState.Lost, "你倒下了。"); return; }
        if (State is LabState.Choosing or LabState.Reward)
        {
            if (!Live) Finish(LabState.Failed, "当前职业或战斗模型已变化，请返回旅馆。");
            return;
        }
        if (!placed)
        {
            // The instance finishes its entrance placement after Run.
            placed = true;
            lastPosition = new(0, 0, 4);
            player.SetPosition(new Placement(lastPosition, MathF.PI));
        }
        bool pending = false, live = false;
        foreach (var enemy in enemies)
        {
            if (enemy.PacketSpawnFailed || !enemy.IsActive && !enemy.Dead)
            { Finish(LabState.Failed, "练习目标未就绪，请重试。"); return; }
            pending |= enemy.PacketSpawnPending;
            live |= !enemy.Dead;
            if (mode == ActionLabDuty.Drill && !enemy.PacketSpawnPending && enemy.Health < enemy.MaxHealth / 2)
                enemy.ApplyHealing(enemy.MaxHealth - enemy.Health);
        }
        if (pending)
        {
            if (Now - loadingSince >= 12) Finish(LabState.Failed, "等待练习目标超时，请重试。");
            return;
        }
        if (State == LabState.Loading)
        {
            if (combat is { OwnsPlayerJobState: true, Ready: true })
            {
                if (Adventure == null) State = LabState.Ready;
                else if (Adventure.Opening == null) State = LabState.Choosing;
                else BeginRound();
            }
            else if (Now - loadingSince >= 5) Finish(LabState.Failed, "职业战斗模型未能就绪，请返回旅馆检查职业。");
            if (State != LabState.Ready) return;
        }
        if (combat is not { Ready: true })
        { Finish(LabState.Failed, "当前职业或战斗模型已变化，请返回旅馆。"); return; }
        if (PartyEngaged)
        {
            Duration = Now - startedAt;
            UsedInvincibility |= Plugin.Game.GodMode;
        }
        if (!live) { Victory(); return; }
        UpdatePosition(player);
        Kit.Advance(Now);
        effects.Tick(Now, enemies, Periodic);
        if (player.Dead || player.Health == 0) { Finish(LabState.Lost, "你倒下了。"); return; }
        if (mode != ActionLabDuty.Drill && enemies.TrueForAll(e => e.Dead)) { Victory(); return; }
        if (Book.Rotation.Airborne && Now >= Book.Rotation.Landing && Kit.Windup == null && Book.Map(29499, Now) is { } landing)
            Press(landing);
        if (player.ActionsLocked || player.Casting.IsBusy && !OwnsCast(player) || player.IsForcedMoving ||
            castRevision.HasValue && (!OwnsCast(player) || Natives.PlayerInput.PollCancelCast() || Natives.PlayerInput.IsJumping ||
                Kit.Windup is { Move.SheetId: not 29391 } locked && Natives.PlayerInput.MovementInputActive &&
                    locked.Impact - Now > Plugin.Config.CastInterruptThreshold ||
                Kit.Windup is { Target: > 0 } casting && !enemies.Exists(e => e.GameObjectId.Id == casting.Target && CombatAttackTarget.Available(e))))
            CancelAttack(player);
        if (Kit.Windup is { } swing && Now >= swing.Impact)
        {
            Release(swing, player);
            if (!Ready) return;
            if (mode != ActionLabDuty.Drill && enemies.TrueForAll(e => e.Dead))
            { Victory(); return; }
        }
        if (!player.IsForcedMoving && Kit.TakeQueued(Now) is { } buffered) Press(buffered);
        if (hotbar is { } input)
        {
            hotbar = null;
            if (Environment.TickCount64 <= input.Expires && Book.Display(input.Button, Now) == input.Action) Press(input.Button);
        }
        if (PartyEngaged && opponents.Count > 0) battle?.Run(TickOpponents);
    }

    private void TickOpponents()
    {
        foreach (var opponent in opponents) opponent.Tick(this, world.Party.Player!);
    }

    private void UpdatePosition(SimPlayer player)
    {
        var at = player.Position;
        var horizontal = new Vector3(at.X, 0, at.Z);
        if (!player.IsForcedMoving && !Natives.PlayerInput.IsJumping &&
            (horizontal.LengthSquared() > Radius * Radius || MathF.Abs(at.Y) > 2))
        {
            if (horizontal.LengthSquared() > Radius * Radius) horizontal = Vector3.Normalize(horizontal) * (Radius - .25f);
            player.SetPosition(horizontal);
            lastPosition = horizontal;
            walkDirection = default;
            return;
        }
        var delta = at - lastPosition;
        delta.Y = 0;
        if (!player.IsForcedMoving && Natives.PlayerInput.MovementInputActive && delta.LengthSquared() is > .000001f and < 1.5f)
        {
            walkDirection = Vector3.Normalize(delta);
            lastWalk = Now;
        }
        lastPosition = at;
    }

    internal Placement AimAt(SimPlayer player, ActionMove move)
    {
        var pose = player.Placement();
        if (Aim == LabAim.Cursor && Cursor is { } point && float.IsFinite(point.X) && float.IsFinite(point.Z))
            return pose.Face(point);
        if (Aim != LabAim.Assist || move.SelfCentered) return pose;
        ulong selected = SelectedTarget;
        SimEnemy? best = null;
        float score = float.MaxValue;
        foreach (var enemy in enemies)
        {
            if (!CombatAttackTarget.Available(enemy)) continue;
            float dist = MathF.Sqrt(pose.DistanceSq(enemy));
            if (dist < .01f || dist > move.Reach + enemy.HitboxRadius) continue;
            float angle = MathF.Abs(MathF.IEEERemainder(pose.Face(enemy.Position).Rotation - pose.Rotation, MathF.Tau));
            if (selected != 0 && selected == enemy.GameObjectId.Id) return pose.Face(enemy.Position);
            if (angle > MathF.PI / 5) continue;
            float value = angle + .012f * dist;
            if (value < score) { best = enemy; score = value; }
        }
        return best == null ? pose : pose.Face(best.Position);
    }

    internal ActionArea Preview(SimPlayer player, ActionButton slot)
    {
        var move = Kit.Next(slot, Now);
        return Kit.Windup?.Area(player.Position) ?? move.Aim(AimAt(player, move));
    }

    internal Vector3? StepLanding(SimPlayer player)
    {
        var from = player.Position;
        var direction = Now - lastWalk <= .12f && walkDirection != default ? walkDirection :
            player.Placement().MoveForward(-1).Position - from;
        float dot = from.X * direction.X + from.Z * direction.Z;
        float remaining = Radius * Radius - from.X * from.X - from.Z * from.Z;
        if (remaining < 0) return null;
        float reach = MathF.Min(ActionKit.StepDistance, MathF.Sqrt(dot * dot + remaining) - dot - .05f);
        if (reach < .5f) return null;
        var end = from + direction * reach;
        return OwnedWorldCombatTransport.ClearReturnPath(from, end, ActionKit.StepDistance + .001f, world.Obstacles,
            world.IsOutsideArena) ? end : null;
    }

    internal ActionResponse Press(ActionButton button)
    {
        if (!Ready || Plugin.Game.Paused || world.Party.Player is not { } player ||
            player.ActionsLocked || !Book.Armed(Book.Display(button, Now), Now) ||
            player.ActorControl.Confused || player.IsForcedMoving || Natives.PlayerInput.IsJumping)
            return ActionResponse.Blocked;
        if (player.Casting.IsBusy && !OwnsCast(player)) return ActionResponse.Blocked;
        switch (button)
        {
            case ActionButton.Step:
                if (player.MovementLocked || StepLanding(player) is not { } to)
                { Say("该方向无法闪步。"); return ActionResponse.Blocked; }
                var step = Kit.Dodge(Now, player.Position);
                if (step != ActionResponse.Started) return step;
                StopCast(player);
                Step = (player.Position, to, Now);
                if (!Instant(player, ActionLoadout.Sprint)) return ActionResponse.Blocked;
                player.MoveBySkill(new(to, player.Rotation), 7492);
                return step;
            default:
                if (!Kit.Learned(button)) return ActionResponse.Blocked;
                var move = Kit.Next(button, Now);
                var aim = AimAt(player, move);
                if (player.MovementLocked && Travels(move.SheetId) && move.SheetId != 29494) return ActionResponse.Blocked;
                var point = move.SheetId == 29095 ? effects.Earth : move.Ground ? GroundPoint(player, move, aim) : (Vector3?)null;
                var primary = move.Single || move.Splash > 0 && !move.Ground || move.SheetId == ActionLoadout.Kick
                    ? Primary(move.Aim(aim), player, move.SheetId == ActionLoadout.Kick) : null;
                if ((move.Windup > 0 && move.Single || move.SheetId == ActionLoadout.Kick) && primary == null) return ActionResponse.Blocked;
                var response = Kit.Attack(Now, button, aim.Rotation, point, primary?.GameObjectId.Id ?? 0);
                if (response == ActionResponse.Started && Aim != LabAim.Facing && !move.SelfCentered && !Natives.PlayerInput.MovementInputActive &&
                    MathF.Abs(MathF.IEEERemainder(player.Rotation - aim.Rotation, MathF.Tau)) > .01f)
                    player.SetRotation(aim.Rotation);
                if (response == ActionResponse.Started && move.Windup > 0)
                {
                    player.Casting.NativeCast(move.SheetId, ActionType.Action, 0, move.Windup, false, aim.Rotation, point,
                        primary?.GameObjectId ?? (move.SelfCentered ? player.GameObjectId : null));
                    castRevision = player.Casting.Revision;
                }
                return response;
        }
    }

    private bool OwnsCast(SimPlayer player) => castRevision == player.Casting.Revision &&
        (player.Proxy is not { IsCasting: true } proxy || proxy.CastActionId == player.Casting.ActionId);

    private void StopCast(SimPlayer player)
    {
        if (OwnsCast(player) && player.Casting.IsCasting) player.Casting.Cancel(CastCancelReason.Silent);
        castRevision = null;
    }

    private void CancelAttack(SimPlayer player)
    {
        StopCast(player);
        Kit.CancelAttack();
    }

    private void Count(SoloCombat100.Result result)
    {
        ActionDamage += result.Damage;
        Healing += result.Healing;
        Drained += result.Drained;
        if (result.Damage > 0) Engage();
    }

    private bool Instant(SimPlayer player, uint id)
    {
        var result = combat!.Release(id, [], effects.Recovery(id), selfCentered: true);
        if (result.Sequence == 0) { FailReceipt(id); return false; }
        Count(result);
        effects.Apply(id, [], combat, Now);
        Say(Book.Name(id));
        return true;
    }

    private void FailReceipt(uint id) => Finish(LabState.Failed, $"技能 {Book.Name(id)} 没有收到客户端动作回执，本轮已停止。");

    private void Periodic(uint id, SimEnemy? target, int potency, uint heal)
    {
        if (!Ready || combat == null) return;
        periodicAction = id;
        periodicTarget = target;
        try { Count(combat.Release(id, target == null ? [] : [(target, potency)], heal, periodic: true, healingBonus: effects.HealingBonus)); }
        finally { periodicAction = 0; periodicTarget = null; }
    }

    private void Release(ActionSwing swing, SimPlayer player)
    {
        if (!Ready || combat == null) { CancelAttack(player); return; }
        var move = swing.Move;
        var victims = SelectTargets(swing, player);
        var primary = victims.Count > 0 ? victims[0] : null;
        if (!Book.Armed(move.SheetId, Now) || (move.Windup > 0 && move.Single || move.SheetId is 29091 or 29395) && primary == null)
        { CancelAttack(player); Say("目标不在技能范围内。"); return; }
        if (!TryLanding(swing, player, primary, out var landing))
        { CancelAttack(player); Say("没有可达的落点或目标。"); return; }
        var hits = new List<(SimEnemy, int)>(victims.Count);
        foreach (var target in victims) hits.Add((target, effects.Potency(move, target, Now, target == primary)));
        var result = combat.Release(move.SheetId, hits, effects.Recovery(move.SheetId),
            move.SheetId == 29097 ? 0 : Book.Rules.DrainPercent + effects.Drain(move.SheetId), move.SelfCentered, swing.Point,
            cost: effects.Cost(move.SheetId), strikes: move.SheetId == 41464 ? Kit.Charges(41464, Now) : 1,
            healingBonus: effects.HealingBonus, animationLock: move.Recovery - move.Windup);
        if (result.Sequence == 0) { FailReceipt(move.SheetId); return; }
        StopCast(player);
        Count(result);
        bool hit = result.Hits > 0;
        if (move.Potency > 0) Attacks++;
        if (hit)
        {
            Landed++;
            if (move.Riposte) Counters++;
        }
        if (hit || move.Potency == 0 || move.SelfCentered || move.SheetId == 29097)
        {
            effects.Apply(move.SheetId, victims, combat, Now, swing.Point);
            Displace(move.SheetId, player, victims);
        }
        if (landing.HasValue)
        {
            Step = (player.Position, landing.Value, Now);
            player.MoveBySkill(new(landing.Value, swing.Heading), move.SheetId);
        }
        Kit.Complete(swing, Now, hit);
        Say(move.Potency == 0 ? move.Name : !hit ? $"{move.Name} · 落空" : $"{move.Name} · 命中 {result.Hits} 个目标");
    }

    private void Engage()
    {
        if (State != LabState.Ready) return;
        State = LabState.Fighting;
        startedAt = Now;
        UsedInvincibility |= Plugin.Game.GodMode;
    }

    public void OnActionResolved(ActionResolved e)
    {
        if (PartyEngaged) foreach (var opponent in opponents) opponent.Resolve(e);
    }

    public void OnActionReleased(ActionReleased e)
    {
        if (!PartyEngaged || world.Party.Player is not { Dead: false }) return;
        foreach (var opponent in opponents)
        {
            switch (opponent.Release(e))
            {
                case ActionDefense.Outside: Avoided++; Say("走位避开"); break;
                case ActionDefense.Hit:
                    Caught++;
                    Say("被击中"); break;
                case ActionDefense.Evaded: Evades++; Kit.RewardDefense(Now); Say("精准闪避 · 职业技反击"); break;
            }
        }
    }

    private void Say(string text) { note = text; noteUntil = Now + 1.25f; }

    private void Finish(LabState result, string message)
    {
        hotbar = null;
        State = result;
        (Natives.PlayerInput as IPracticeHotbar)?.Release(this);
        if (world.Party.Player is { } player) StopCast(player);
        Kit.Book?.Rules.Clear();
        effects?.Clear();
        if (combat is { Ready: true }) combat.ClearBarriers();
        Say(message);
        Kit.CancelAttack();
        battle?.Dispose();
        battle = null;
        foreach (var opponent in opponents) opponent.Stop();
        if (result == LabState.Won) world.SimEvents.Meter.Finish();
        if (result == LabState.Failed) world.Fail(message, true);
    }

    public void OnRunEnd(SimWorld owner)
    {
        if (Plugin.Game.GodMode != originalInvincibility) Plugin.Game.GodMode = originalInvincibility;
        Finish(LabState.Closed, "");
        foreach (var enemy in enemies)
            if (enemy.IsActive) enemy.RetirePacketSafely();
        enemies.Clear();
        opponents.Clear();
        Adventure = null;
        Step = null;
        combat = null;
        owner.Numbers = null;
    }
}


