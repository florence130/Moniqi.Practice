using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios;

namespace AnoMech.Core.SimObjects;

// Fixed-size 8-slot party indexed by PartyRole. Each slot holds either a
// SimPartyNpc (spawned doppel) or the SimPlayer (the player's own role) — both
// ISimPartyMember. Slots are stored/returned as SimCharacter so they thread
// straight into the character-typed engine APIs (world.Tether, AddStatus, ...);
// the party-slot facets (Role, Knockback) are reached by casting to
// ISimPartyMember.
//
// HUD mirroring is owned by SimWorld (not SimParty) — see SimWorld.partyHud —
// so the addon-lifecycle listener has the same lifespan as the plugin and the
// SimParty.Empty sentinel doesn't accidentally register one at static init.
public sealed partial class SimParty : ISimObject
{
    internal Combat.CombatAutoStop AutoStop { get; } = new();
    public static readonly SimParty Empty = new();

    private readonly SimCharacter?[] slots = new SimCharacter?[8];
    // The local character exists at the entrance before the player has a seat.
    private readonly ActorControl signControl = new(() => Natives.BattleCharas.LocalPlayer);
    private readonly Dictionary<Sign, (IBattleCharaProxy Target, ulong Id, object? Owner)> signs = new();

    public SimParty()
    {
        Find = new CharacterFind<SimCharacter>(ActiveMembers);
        LimitBreak = new LimitBreakGauge(() => Player?.ActorControl);
    }

    internal int DancePartnerSeat { get; set; } = -1;
    internal SimCharacter? ChosenDancePartner() => DancePartnerSeat == -2 ? Player :
        DancePartnerSeat is >= 0 and < 8 ? Get(DancePartnerSeat) : null;

    internal byte? ActionLevelCap { get; set; }
    internal bool AllowsActionLevel(uint actionId) => ActionLevelCap is not { } level ||
        Natives.Data.Action(actionId) is { } row && row.ClassJobLevel <= level;

    public CharacterFind<SimCharacter> Find { get; }

    public LimitBreakGauge LimitBreak { get; }

    private sealed record PendingLimitBreak(SimCharacter User, int Level, System.Numerics.Vector3 Origin,
        ActionActorSnapshot Source, long GaugeRevision, uint Job);
    private PendingLimitBreak? pendingLimitBreak;
    public bool IsUsingLimitBreak(SimCharacter member) => ReferenceEquals(pendingLimitBreak?.User, member);

    public bool UseLimitBreak(PartyRole role, Action? onResolved = null)
        => UseLimitBreak(role, onResolved, null);

    internal bool UseLimitBreak(PartyRole role, Action? onResolved, SimEnemy? ally)
        => StartLimitBreak(role, onResolved, ally, null);

    internal bool UsePartyTankLimitBreakThree(PartyRole role) =>
        role.IsTank() && LimitBreak.FilledBars == 3 && StartLimitBreak(role, null, null, null, partyTankThree: true);

    internal bool UseRangedLimitBreak(SimEnemy aim, Action? onResolved)
        => StartLimitBreak(SwapJobSeat(PartyRole.PhysRangedDps), onResolved, null, aim);

    internal bool UseMeleeLimitBreak(PartyRole role, SimEnemy aim)
        => SwapJobSeat(role) is (PartyRole.MeleeDpsA or PartyRole.MeleeDpsB) && LimitBreak.FilledBars == 3 && StartLimitBreak(role, null, null, aim);

    private bool StartLimitBreak(PartyRole role, Action? onResolved, SimEnemy? ally, SimEnemy? aim, bool partyTankThree = false)
    {
        if (LimitBreak.BotUsageDisabled || pendingLimitBreak != null || world == null || Get(role) is not SimPartyNpc bot ||
            (aim == null ? !role.IsTank() : SwapJobSeat(role) is not (PartyRole.PhysRangedDps or PartyRole.MeleeDpsA or PartyRole.MeleeDpsB)) || !bot.AiEnabled || !bot.IsAlive() ||
            bot.ActionsLocked || bot.Casting.IsBusy) return false;
        var level = LimitBreak.FilledBars;
        var actionId = LimitBreakHandler.ActionId(bot.ClassJob, level);
        var ranged = LimitBreakHandler.RangedDamage(actionId);
        var melee = LimitBreakHandler.IsMeleeThree(actionId);
        if (level == 0 || actionId == 0 || (aim == null ? !JobActions.Knows(actionId) : !melee && ranged.Damage == 0) || Natives.Data.Action(actionId) is not { ActionCategory: 9 } row ||
            !float.IsFinite(row.CastSeconds) || row.CastSeconds < 0) return false;
        if (ActionActorSnapshot.Capture(bot) is not { } source || source.Proxy.ClassJob != bot.ClassJob) return false;
        var alliedRecipient = ally == null ? null : ActionActorSnapshot.Capture(ally);
        if (ally != null && (level != 3 || alliedRecipient == null || ally.SpawnConfig.IsHostile
            || !world.Children.Contains(ally) || Vector3.Distance(ally.Position, bot.Position) > row.EffectRange + ally.HitboxRadius)) return false;
        var aimed = aim == null ? null : ActionActorSnapshot.Capture(aim);
        bool InRange() => aim != null && aimed?.IsCurrent == true && world.Children.Contains(aim) && aim.Targetable && aim.SpawnConfig.IsHostile
            && Vector3.Distance(bot.Position, aim.Position) <= (melee ? LimitBreakHandler.MeleeThreeRange : row.EffectRange) + bot.HitboxRadius + aim.HitboxRadius;
        if (aim != null && !InRange()) return false;
        bot.StopMoving();
        if (aim != null) bot.Face(aim.Position);
        var pending = new PendingLimitBreak(bot, level, bot.Position, source, LimitBreak.CastRevision, bot.ClassJob);
        pendingLimitBreak = pending;
        LimitBreakHandler.StartCast(this, bot, actionId);
        bool CanRelease()
        {
            if (ReferenceEquals(pendingLimitBreak, pending) && ValidLimitBreak(pending) && (aim == null || InRange())) return true;
            if (ReferenceEquals(pendingLimitBreak, pending)) pendingLimitBreak = null;
            return false;
        }
        var action = new EnemyAction(actionId)
        {
            PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
                CanRelease() ? EnemyActionResponseDisposition.Fallback : EnemyActionResponseDisposition.Owned),
            OnNativeRelease = release =>
            {
                if (!ReferenceEquals(pendingLimitBreak, pending) || !ValidLimitBreak(pending)) return;
                pendingLimitBreak = null;
                LimitBreakHandler.Resolve(this, bot, actionId);
                if (!partyTankThree && alliedRecipient == null && aim == null) JobActions.ApplyEffects(bot, actionId, (ulong)bot.GameObjectId, Random.Shared);
                onResolved?.Invoke();
            }
        };
        if (alliedRecipient != null || partyTankThree)
        {
            ushort status = actionId switch { 199 => 196, 4240 => 863, 4241 => 864, 17105 => 1931, _ => 0 };
            action = action with
            {
                PrepareExternalResponse = null,
                CanRelease = CanRelease,
                AlliedStatusRecipient = alliedRecipient,
                CaptureActorState = true,
                Cast = new() { AnimationLock = 3.86f },
                Area = new() { AdjustTargets = (_, _) => AllMembers()
                    .Concat(alliedRecipient is { IsCurrent: true } ? [alliedRecipient.Actor] : [])
                    .Where(member => member.IsAlive() && Vector3.Distance(member.Position, bot.Position)
                        <= row.EffectRange + member.HitboxRadius).ToArray() },
                Effects = [EnemyActionEffects.ApplyImpactStatus(status, 8f)],
                // UNVERIFIED: Last Bastion currently shares the WAR/DRK application delay.
                Timing = new() { DamageDelay = (row.CastSeconds > 0 ? CastSpec.ActionEffectOffset : 0f)
                    + (actionId == 17105 ? 1.16f : 1.33f) }
            };
        }
        if (aim != null)
            action = DamageLimitBreakAction(world, bot, aim, action, CastSpec.ActionEffectOffset) with { CanRelease = CanRelease };
        Act(bot, action, (SimCharacter?)aim ?? bot);
        return true;
    }

    private static EnemyAction DamageLimitBreakAction(SimWorld world, SimCharacter user, SimEnemy aim, EnemyAction action, float releaseOffset)
    {
        if (LimitBreakHandler.IsMeleeThree(action.ActionId))
            return action with
            {
                PrepareExternalResponse = null,
                CaptureActorState = true,
                Cast = new() { AnimationLock = 3.7f },
                Area = new() { AdjustTargets = (_, _) => [aim] },
                Effects = [new DamageLimitBreakHit(world.Numbers?.MeleeLimitBreakDamage(user, aim, action.ActionId) ?? LimitBreakHandler.MeleeThreeDamage)],
                Timing = new() { DamageDelay = releaseOffset + 2.23f },
            };
        var spec = LimitBreakHandler.RangedDamage(action.ActionId);
        return action with
        {
            PrepareExternalResponse = null,
            CaptureActorState = true,
            Cast = new() { AnimationLock = spec.Lock },
            Area = new() { AdjustTargets = (ctx, _) => world.Children.OfType<SimEnemy>()
                .Where(e => e.IsAlive() && e.Targetable && e.SpawnConfig.IsHostile &&
                    new AoeQuery(action.ActionId, ctx.Origin, casterHitboxRadius: user.HitboxRadius).SignedDistance(e.Position) <= e.HitboxRadius)
                .Cast<SimCharacter>().ToArray() },
            Effects = [new DamageLimitBreakHit(spec.Damage)],
            Timing = new() { DamageDelay = releaseOffset + spec.Delay },
        };
    }

    internal void ReleasePlayerDamageLimitBreak(SimPlayer player, uint actionId, ulong targetId, ushort sequence)
    {
        var melee = LimitBreakHandler.IsMeleeThree(actionId);
        if (world == null || sequence == 0 || !ReferenceEquals(Player, player) || !LimitBreakHandler.CanUse(this, player, actionId) ||
            (!melee && LimitBreakHandler.RangedDamage(actionId).Damage == 0) || Natives.Data.Action(actionId) is not { } row ||
            world.Children.OfType<SimEnemy>().FirstOrDefault(e => e.GameObjectId.Id == targetId && e.IsAlive() &&
                e.Targetable && e.SpawnConfig.IsHostile) is not { } aim ||
            Vector3.Distance(player.Position, aim.Position) > (melee ? LimitBreakHandler.MeleeThreeRange : row.EffectRange) + player.HitboxRadius + aim.HitboxRadius) return;
        var action = new EnemyAction(actionId)
        {
            PlayerSourceSequence = sequence,
            OnNativeRelease = _ => LimitBreakHandler.Resolve(this, player, actionId),
        };
        if (!actionHandlers.TryGetValue(player, out var handler))
            actionHandlers[player] = handler = new EnemyActionHandler(player, player.Casting, world);
        handler.TryResolveAndReleaseNow(DamageLimitBreakAction(world, player, aim, action, 0), aim, 0);
    }

    private sealed class DamageLimitBreakHit(Func<SimEnemy, uint> quote) : IEnemyActionEffect
    {
        internal DamageLimitBreakHit(uint damage) : this(_ => damage) { }

        public void Apply(EnemyActionContext ctx, IReadOnlyList<SimCharacter> hits)
        {
            foreach (var enemy in hits.OfType<SimEnemy>())
            {
                var damage = quote(enemy);
                if (damage == 0) { ctx.MarkHit(enemy); continue; }
                ctx.ShowDamage(enemy, damage, DamageKind.Unique);
                ctx.TakeHealth(enemy, damage, DamageKind.Unique, requireOriginalRelease: true);
            }
        }
    }

    private bool ValidLimitBreak(PendingLimitBreak pending) =>
        pending.Source.IsCurrent && LimitBreak.CastRevision == pending.GaugeRevision &&
        pending.Source.Proxy.ClassJob == pending.Job &&
        pending.User is ISimPartyMember seat && ReferenceEquals(Get(seat.Role), pending.User) &&
        (pending.User is SimPartyNpc npc ? npc.AiEnabled && npc.ClassJob == pending.Job : IsBotDriven(pending.User)) &&
        pending.User.IsAlive() &&
        !pending.User.ActionsLocked && LimitBreak.FilledBars == pending.Level &&
        System.Numerics.Vector3.DistanceSquared(pending.User.Position, pending.Origin) <= .01f;

    private void CancelLimitBreak()
    {
        if (pendingLimitBreak is not { } pending) return;
        pendingLimitBreak = null;
        CancelAction(pending.User, CastCancelReason.Interrupted);
    }

    public SimCharacter? Get(int roleId)
        => roleId >= 0 && roleId < slots.Length ? slots[roleId] : null;

    public SimCharacter? Get(PartyRole role) => Get((int)role);

    internal bool ContainsActor(SimCharacter actor)
    {
        foreach (var slot in slots)
            if (ReferenceEquals(slot, actor)) return true;
        return false;
    }

    // The role of the slot currently holding the SimPlayer — set by SetSlot
    // when it receives one. Falls back to MainTank if no SimPlayer has been
    // placed (no scenario hits this today).
    public PartyRole PlayerRole { get; private set; } = PartyRole.MainTank;

    // A cross-seat DPS keeps its job duties while the displaced bot follows its new mechanic route.
    // Swapping the same two seats maps in both directions.
    internal PartyRole SwapJobSeat(PartyRole role)
    {
        if (seated[(int)PlayerRole] is not PlayerSlot { JobSeat: { } home }) return role;
        return role == home ? PlayerRole : role == PlayerRole ? home : role;
    }

    internal SimCharacter? GetByJobSeat(PartyRole role) => Get(SwapJobSeat(role));

    public SimPlayer? Player => Get(PlayerRole) as SimPlayer;

    private void SetSlot(PartyRole role, ISimPartyMember slot)
    {
        slot.Role = role;
        slots[(int)role] = (SimCharacter)slot;
        if (slot is SimPlayer) PlayerRole = role;
    }

    // What each seat was last spawned from, so Apply respawns only the seats that changed.
    private readonly PartySlot?[] seated = new PartySlot?[8];
    private readonly int[] seatedModels = new int[8];
    private readonly byte?[] seatedLevelCaps = new byte?[8];
    private readonly ushort?[] savedVoices = new ushort?[8];
    private readonly Placement[] entryPlacements = new Placement[8];
    internal bool MutedBot(SimCharacter? speaker)
        => Plugin.Config?.MuteAiVoices == true && speaker is ISimPartyMember member &&
            Get(member.Role) == speaker && PartyCreator.IsBot(seated[(int)member.Role]);
    private SimPlayer? player;

    // A kept bot goes back to its spawn-ring spot; puppets stay where their owners stand.
    internal void Apply(IReadOnlyList<PartySlot?> roster, SimWorld world, bool adopting = false, Vector3? roomEntrance = null)
    {
        this.world = world;
        var ring = world.Stream("party-spawn");
        for (int i = 0; i < slots.Length; i++)
        {
            var role = (PartyRole)i;
            var slot = roster[i];
            var placement = PartyCreator.RingPlacement(role, slot, ring);
            // Draw the same ring samples for the AI, but show a remote player at
            // the actual entrance even before their first pose reaches this client.
            var enteringPlayer = roomEntrance.HasValue && slot is (BotSlot or PuppetSlot) && !PartyCreator.IsBot(slot);
            if (enteringPlayer && roomEntrance is { } spawn)
                placement = new(spawn, MathF.Atan2(-spawn.X, -spawn.Z));
            entryPlacements[i] = placement;
            var model = adopting && Equals(slot, seated[i]) && slots[i] is { IsActive: true }
                ? seatedModels[i] : PartyCreator.IsBot(slot) ? Plugin.Config?.AiModel ?? 0 : 0;
            if (Equals(slot, seated[i]) && model == seatedModels[i] &&
                (slot is PlayerSlot || seatedLevelCaps[i] == ActionLevelCap) && slots[i] is { IsActive: true } kept)
            {
                // A LAN player can opt into AI without changing actors. Adopting
                // that actor must preserve the position reported during staging.
                if (enteringPlayer || slot is BotSlot bot && !(adopting && bot.PreserveAppearance && kept is SimNpc { GuardRoomSlot: true }))
                    kept.SetPosition(placement);
                continue;
            }
            // The player only changes seats.
            if (slots[i] is { } leaving) actionHandlers.Remove(leaving);
            if (slots[i] is SimPlayer leavingPlayer) leavingPlayer.ClearAiFacing();
            else slots[i]?.Despawn();
            slots[i] = null;
            seated[i] = slot;
            seatedModels[i] = model;
            seatedLevelCaps[i] = ActionLevelCap;
            savedVoices[i] = null;
            if (slot is PlayerSlot)
            {
                player ??= new SimPlayer(world.Coordinates, world.Obstacles);
                player.Teaching = world.Teaching;
                SetSlot(role, player);
            }
            else if (slot is not null && PartyCreator.Spawn(slot, world, role, placement) is { } member)
            {
                SetSlot(role, member);
            }
        }
        foreach (var member in slots)
            if (member is not null) member.SimEvents = world.SimEvents;
    }

    private SimWorld? world;
    private readonly Dictionary<SimCharacter, EnemyActionHandler> actionHandlers = new();

    // A member using an action as an enemy does: its ActionEffect, area hits, damage and deaths.
    public void Act(SimCharacter member, EnemyAction action, CastTarget target = default)
    {
        if (!AllowsActionLevel(action.ActionId)) return;
        if (pendingLimitBreak is { } lb && ReferenceEquals(lb.User, member) &&
            action.ActionId != LimitBreakHandler.ActionId(lb.Job, lb.Level)) CancelLimitBreak();
        if (!AllMembers().Any(m => ReferenceEquals(m, member))) throw new InvalidOperationException("Only a currently seated party member can act.");
        if (!actionHandlers.TryGetValue(member, out var handler))
        {
            var w = world ?? throw new InvalidOperationException("SimParty.Act before the party was seated.");
            actionHandlers[member] = handler = new EnemyActionHandler(member, member.Casting, w);
        }
        handler.Start(action, target, 0);
    }

    // Navigation and the source job use the same bar deadline, even before the client draws it.
    internal float CastRemainingForNavigation(SimCharacter member) =>
        actionHandlers.TryGetValue(member, out var handler) && handler.OwnedCastRemaining > 0
            ? handler.OwnedCastRemaining : member.Casting.IsCasting ? member.Casting.Total * (1 - member.Casting.Progress) : 0f;

    public void CancelAction(SimCharacter member, CastCancelReason reason)
    {
        if (IsUsingLimitBreak(member)) pendingLimitBreak = null;
        if (AllMembers().Any(m => ReferenceEquals(m, member)) && actionHandlers.TryGetValue(member, out var handler)) handler.CancelCast(reason);
    }

    internal void ForEachActive(Action<SimCharacter> action)
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] is { } m && m.IsAlive()) action(m);
    }

    // Kills every alive member with the given cause. Raidwide wipe primitive
    // used by mechanics whose failure is unsurvivable.
    public void WipeAllPlayers(uint actionId, string? explanation = null)
        => ForEachActive(m => { if (m.IsAlive()) m.Die(actionId, explanation); });

    // The seats people play: this client's own, and the other players' puppets.
    internal IEnumerable<SimCharacter> Players() => AllMembers().Where(m => m is SimPlayer or SimNetworkPuppet);

    // Slots nothing real presses buttons for: a bot, the local player under DebugBotControl (which
    // drives movement only), or a remote seat a bot plays on its own client.
    public bool IsBotDriven(SimCharacter member)
        => member is SimNetworkPuppet puppet ? puppet.BotDriven :
            member is SimPartyNpc bot ? Plugin.Multiplayer?.IsManualRoomSeat(bot) != true :
            !ReferenceEquals(member, Player) || DebugBotControl.Enabled;

    internal IEnumerable<SimCharacter> ActiveMembers()
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] is { } m && m.IsAlive()) yield return m;
    }

    // All filled slots with their role index, alive or dead. Used by PartyFinder
    // proximity queries (which follow the same no-alive-filter contract the old
    // FindClosest* methods had).
    internal IEnumerable<(PartyRole role, SimCharacter member)> FilledSlots()
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] is { } m) yield return ((PartyRole)i, m);
    }

    // Every filled slot, alive or dead. Used by the party HUD so dead members
    // keep their slot (HP=0 is the visible "dead" state) instead of being
    // silently dropped — and so other members don't shift up the list when
    // someone dies. Mechanic resolvers should keep using ActiveMembers.
    internal IEnumerable<SimCharacter> AllMembers()
    {
        for (int i = 0; i < slots.Length; i++)
            if (slots[i] is { } m) yield return m;
    }

    public bool IsAlive
    {
        get
        {
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] is { } m && m.IsAlive()) return true;
            return false;
        }
    }

    // The party persists for the whole scenario and is torn down only by Reset /
    // Despawn — a wipe (every member dead) must NOT reap it, so this is not wired
    // to IsAlive.
    public bool IsActive => true;

    // Each confused member's current chase target, null while held.
    private readonly Dictionary<SimCharacter, SimCharacter?> confusedChases = new();

    // The server walks a confused player after their nearest live ally, retargeting as that
    // changes, for as long as its last ActorControl 0x52 said Confused. Whenever an ally stands in
    // the swing and nothing locks it, the confused player swings at them.
    private void TickConfusedChases()
    {
        foreach (var member in AllMembers())
        {
            if (!member.IsAlive() || !member.ActorControl.Confused)
            {
                if (confusedChases.Remove(member)) member.ForceFollow(null);
                continue;
            }
            if (!member.ConfusedChaseHeld && !member.Casting.IsBusy && Find.Closest(member.Position, member) is { } nearest)
                SwingIfInReach(member, nearest);
            var target = member.ConfusedChaseHeld ? null : Find.Closest(member.Position, member);
            if (confusedChases.TryGetValue(member, out var current) && ReferenceEquals(current, target)) continue;
            confusedChases[member] = target;
            member.ForceFollow(target);
        }
    }

    // The swing aimed at `nearest`, as it would resolve; the chase stands still for its lock.
    private void SwingIfInReach(SimCharacter member, SimCharacter nearest)
    {
        var attack = CommonActions.ConfusedAttack;
        var aim = member.Placement().Face(nearest.Position);
        var query = new AoeQuery(attack.ActionId, aim, attack.Cast.Rotation, attack.Area.Size, attack.Area.CastTypeOverride, member.HitboxRadius);
        if (!query.Run(Find).Any(h => h != member)) return;
        Act(member, attack, nearest);
        member.HoldConfusedChase(attack.Cast.AnimationLock);
    }

    public void Tick(float deltaSeconds)
    {
        if (pendingLimitBreak is { } pending && (!ValidLimitBreak(pending) ||
            !pending.User.Casting.IsBusy && (!actionHandlers.TryGetValue(pending.User, out var handler) || !handler.AwaitingRelease)))
            CancelLimitBreak();
        TickConfusedChases();
        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] is null) continue;
            if (RecoverableSeat(i) && slots[i] is SimNpc { LostRoomActor: true }) continue;
            slots[i]!.Tick(deltaSeconds);
            var mute = Plugin.Config?.MuteAiVoices == true;
            if ((mute || savedVoices[i].HasValue) && PartyCreator.IsBot(seated[i]) &&
                slots[i]!.Proxy is { Exists: true, Slot: >= 0 } proxy)
                Natives.BattleCharas.UpdateDoppelVoice(proxy.Slot, proxy.EntityId, mute, ref savedVoices[i]);
            if (actionHandlers.TryGetValue(slots[i]!, out var active)) active.CheckCastMovement();
            // Reap a slot only if its member is fully gone (handle released).
            // A KO'd doppel keeps IsActive == true, so this is a safety net,
            // not the normal-path death behaviour.
            if (!slots[i]!.IsActive && !RecoverableSeat(i))
            {
                slots[i]!.Despawn();
                slots[i] = null;
            }
        }
        foreach (var (sign, marked) in signs)
            if (!marked.Target.Exists || marked.Target.GameObjectId.Id != marked.Id)
                ClearMark(sign);
        Natives.PartyHud.Refresh(this);
    }

    // The whole party, the local player included, is in combat for the whole run.
    internal void SetInCombat(bool inCombat)
    {
        foreach (var member in AllMembers()) member.ActorControl.SetInCombat(inCombat);
    }

    // Automatic assignments set a sign. Only a player's second press toggles it off.
    internal bool ToggleMark(Sign sign, IBattleCharaProxy target, uint? placedBy = null)
        => SetMark(sign, target, toggle: true, placedBy);

    public void Mark(Sign sign, SimCharacter target)
    {
        if (Player != null && target.Proxy is { } proxy) SetMark(sign, proxy, toggle: false);
    }

    internal bool TryMarkUnassigned(Sign sign, SimCharacter member, object owner)
    {
        if (Player == null || !member.IsAlive() || member.Proxy is not { } target ||
            signs.ContainsKey(sign) || signs.Values.Any(mark => mark.Id == target.GameObjectId.Id)) return false;
        return SetMark(sign, target, false, owner: owner);
    }

    internal void ClearOwnedMarks(object owner)
    {
        foreach (var (sign, mark) in signs)
            if (ReferenceEquals(mark.Owner, owner)) ClearMark(sign);
    }


    internal bool HasMark(Sign sign, SimCharacter member) =>
        signs.TryGetValue(sign, out var mark) && mark.Id == member.GameObjectId.Id &&
        ReferenceEquals(mark.Target, member.Proxy);

    private bool SetMark(Sign sign, IBattleCharaProxy target, bool toggle, uint? placedBy = null, object? owner = null)
    {
        if (!Enum.IsDefined(sign) || !Natives.BattleCharas.LocalPlayer.Exists || !target.Exists ||
            target.EntityId is 0 or 0xE0000000) return false;
        var id = target.GameObjectId;
        if (toggle && signs.TryGetValue(sign, out var current) && current.Id == id.Id)
        {
            ClearMark(sign, placedBy);
            return true;
        }
        foreach (var (other, marked) in signs)
            if (other != sign && marked.Id == id.Id) ClearMark(other, placedBy);
        signControl.Mark(sign, id, placedBy);
        signs[sign] = (target, id.Id, owner);
        return true;
    }

    public void ClearMark(Sign sign) => ClearMark(sign, null);

    private void ClearMark(Sign sign, uint? placedBy)
    {
        if (!Enum.IsDefined(sign)) return;
        if (signs.Remove(sign) || Player != null) signControl.ClearMark(sign, placedBy);
    }

    public void ClearMarks()
    {
        if (Player != null || signs.Count != 0) signControl.ClearMarks();
        signs.Clear();
    }

    internal void ClearPreparedMarks()
    {
        foreach (var sign in signs.Keys) ClearMark(sign);
    }

    // Between runs of one zone stay: the members stay spawned, what the run left on them goes.
    internal void EndRun()
    {
        CancelLimitBreak();
        ClearMarks();
        SetInCombat(false);
        LimitBreak.Restore();
        // A cast still on its bar when the run ends never resolves: its resolve and release were on
        // the old run's scheduler. Left alone the handler stays AwaitingRelease and the native bar stays
        // up, so the member reads Casting.IsBusy for the whole next run (both healers in a P2 restart,
        // game run 2026-11-13 23:13, cast and healed nothing). The handlers also hold cadence times on
        // the old clock.
        foreach (var handler in actionHandlers.Values) handler.CancelCast(CastCancelReason.Silent);
        actionHandlers.Clear();
        AutoStop.Clear();
        seatPull = Guid.Empty;
        Array.Clear(seatRecovery);
        foreach (var member in AllMembers()) member.ClearRunState();
        confusedChases.Clear();
    }

    public void Despawn()
    {
        CancelLimitBreak();
        ClearMarks();
        SetInCombat(false);
        LimitBreak.Restore();
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i]?.Despawn();
            slots[i] = null;
            seated[i] = null;
            savedVoices[i] = null;
        }
        player = null;
        confusedChases.Clear();
        actionHandlers.Clear();
        Natives.PartyHud.Clear();
    }

    public SimCharacter? GetRandom(Rng rng)
    {
        return Get(rng.Next(8));
    }
}


