using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using FFXIVClientStructs.FFXIV.Client.Game;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

internal sealed record EyeSoulReceipt(Guid Execution, uint Action, uint Source, uint Target,
    ushort Status, uint Sequence, string State, bool NativeValidated = false);

internal sealed class DragonsongEyeSouls
{
    internal const uint AlphinaudBase = 0x35C9, YsayleBase = 0x333E, HaurchefantBase = 0x333D;
    internal static Vector3 Stack => new(0, 0, 10);
    internal const float ReleaseAt = 3.03f;
    private readonly SimWorld world;
    private readonly DragonsongFight? fight;
    private readonly int generation;
    private readonly DamageEventContext context;
    private readonly float startsAt;
    private readonly List<SimTether> tethers = [];
    private readonly List<Permit> permits = [];
    private readonly List<EyeSoulReceipt> receipts = [];
    private readonly HashSet<uint> attempted = [];
    private readonly HashSet<uint> releases = [];
    private bool retired;
    private bool marked;
    private ActionActorSnapshot? markedPlayer;
    private sealed record Permit(ActionActorSnapshot Recipient, SimStatus Status, long Revision);

    internal SimEnemy? Alphinaud { get; private set; }
    internal SimEnemy? Ysayle { get; private set; }
    internal SimEnemy? Haurchefant { get; private set; }
    internal IReadOnlyList<EyeSoulReceipt> Receipts => receipts;
    internal float Elapsed => world.Events.Elapsed - startsAt;

    internal DragonsongEyeSouls(SimWorld world)
    {
        this.world = world;
        fight = DragonsongFight.Of(world);
        generation = fight?.PhaseGeneration ?? -1;
        context = world.DamageContext;
        startsAt = world.Events.Elapsed;
        if (fight != null) fight.EyeSouls = this;
    }

    private bool Current => !retired && world.Map.IsInInstance && world.DamageContext == context
        && (fight == null ? DragonsongFight.Of(world) == null : ReferenceEquals(DragonsongFight.Of(world), fight)
            && fight.Phase == "P4" && fight.PhaseGeneration == generation && ReferenceEquals(fight.EyeSouls, this));

    private bool Owned(ActionActorSnapshot actor) => actor.IsCurrent
        && (world.Party.AllMembers().Contains(actor.Actor) || world.Children.Contains(actor.Actor));
    private bool Ready(ActionActorSnapshot actor) => Owned(actor) && actor.Proxy.Health > 0
        && actor.Proxy.IsModelReady && Natives.BattleCharas.IsInCharacterManager(actor.EntityId);

    internal void Start(DragonsongChoreography.Stage stage)
    {
        if (!Current || Alphinaud != null || Ysayle != null || Haurchefant != null) return;
        Alphinaud = Spawn(AlphinaudBase, 4130, Stack, MathF.PI);
        Ysayle = Spawn(YsayleBase, 11313, new(3, 0, 2), 0);
        Haurchefant = Spawn(HaurchefantBase, BNpcNameId.Haurchefant, new(-3, 0, 2), 0);
        foreach (var actor in new[] { Alphinaud, Ysayle, Haurchefant }) stage.Reveal(actor);
        Mark();
        world.Events.Add(ReleaseAt, () =>
        {
            if (!Current) return;
            if (Alphinaud is { } alphi) Cast(26822, alphi);
            if (markedPlayer is { } player && Owned(player)) Cast(26821, player.Actor);
            foreach (var tether in tethers) tether.Despawn();
            tethers.Clear();
        });
    }

    private SimEnemy? Spawn(uint npc, uint name, Vector3 at, float facing)
        => world.SpawnEnemy(new(npc, NameId: name, Level: Level, IsHostile: false,
            EnemyList: EnemyListMode.Never, Visibility: SpawnVisibility.HiddenUntilShown,
            Placement: new(at, facing)));

    private void Mark()
    {
        if (!Current || marked) return;
        if (markedPlayer == null || !Owned(markedPlayer) || markedPlayer.Proxy.Health == 0)
        {
            var candidates = world.Party.ActiveMembers().Where(m => m.IsAlive())
                .Select(ActionActorSnapshot.Capture).OfType<ActionActorSnapshot>().Where(Ready).ToArray();
            markedPlayer = candidates.Length > 0 ? candidates[world.Stream("p4-soul-mark").Next(candidates.Length)] : null;
        }
        if (Alphinaud is not { } alphi || Ysayle is not { } ysayle || Haurchefant is not { } haur
            || markedPlayer is not { } player)
        {
            if (world.Events.Elapsed < startsAt + ReleaseAt - .05f) world.Events.Add(.05f, Mark);
            return;
        }
        var actors = new[] { alphi, ysayle, haur }.Select(ActionActorSnapshot.Capture).ToArray();
        if (actors.Any(a => a == null || !Ready(a)) || !Ready(player))
        {
            if (world.Events.Elapsed < startsAt + ReleaseAt - .05f) world.Events.Add(.05f, Mark);
            return;
        }
        marked = true;
        player.Actor.AttachLockonVfx(286);
        alphi.AttachLockonVfx(287);
        tethers.Add(world.Tether(haur, player.Actor, 0x0C));
        tethers.Add(world.Tether(ysayle, alphi, 0x0C));
    }

    internal bool Cast(uint actionId, SimCharacter target)
    {
        var source = actionId switch { 26821 => Haurchefant, 26822 => Ysayle, _ => null };
        if (!Current || source == null || ActionActorSnapshot.Capture(source) is not { } caster || !Ready(caster)
            || ActionActorSnapshot.Capture(target) is not { } receiver || !Ready(receiver)
            || !attempted.Add(actionId)) return false;
        source.Cast(Action(actionId), target);
        return true;
    }

    internal EnemyAction Action(uint actionId) => new(actionId)
    {
        PrepareExternalResponse = ctx => Prepare(ctx),
    };

    private void Prepare(EnemyActionContext ctx)
    {
        var source = ctx.Action.ActionId switch { 26821 => Haurchefant, 26822 => Ysayle, _ => null };
        var status = ctx.Action.ActionId == 26821 ? (ushort)2748 : (ushort)2749;
        var caster = source == ctx.Caster ? ActionActorSnapshot.Capture(ctx.Caster) : null;
        var center = ctx.Target == null ? null : ActionActorSnapshot.Capture(ctx.Target);
        var revision = ctx.Caster.Casting.Revision;
        var execution = ctx.Caster.Casting.ActionExecutionId;
        var recipients = ctx.Hits.Where(m => world.Party.AllMembers().Contains(m))
            .Concat(ctx.NpcHits.Where(m => ReferenceEquals(m, Alphinaud)))
            .Distinct().Select(ActionActorSnapshot.Capture).OfType<ActionActorSnapshot>().Where(Ready).ToArray();
        ctx.RegisterExternalResponse(() =>
        {
            if (!Current || caster == null || center == null || !Ready(caster) || !Ready(center)
                || execution is not { } id || id == Guid.Empty || ctx.Caster.Casting.Revision != revision
                || ctx.Caster.Casting.ActionExecutionId != id || !releases.Add(ctx.Action.ActionId))
                return EnemyActionResponseDisposition.Owned;
            var live = recipients.Where(Ready).ToArray();
            var targets = live.Select(r => new ActionEffectTarget(r.Actor.GameObjectId,
                [ActionEffectEntry.StatusGain(status), ActionEffectEntry.ActionMarker(ctx.Action.ActionId)])).ToArray();
            var sequence = ctx.Caster.Casting.NativeActionEffect(ctx.Action.ActionId, ctx.Action.Cast.AnimationLock,
                (ushort)ctx.Action.ActionId, 0, ActionType.Action, 0, position: ctx.Origin.Position,
                animationTargetId: center.Actor.GameObjectId, targets: targets);
            if (sequence == 0)
            {
                foreach (var receiver in live)
                    receipts.Add(new(id, ctx.Action.ActionId, caster.EntityId, receiver.EntityId, status, 0, "no-release"));
                return EnemyActionResponseDisposition.Owned;
            }
            world.SimEvents.Raise(new ActionReleased(ctx.Action, ctx.Caster, id, sequence, world.Events.Elapsed));
            for (var index = 0; index < live.Length; index++)
            {
                var receiver = live[index];
                if (!Current || !Ready(receiver) || !Owned(caster)) continue;
                var grant = receiver.Actor.AddStatus(status, 90f, 1, false, default, false, false,
                    (ctx.Action, ctx.Caster))?.ShownAsFrom(ctx.Caster);
                receiver.Actor.FlushPendingStatuses();
                receiver.Proxy.ReceiveEffectResult(sequence, (byte)index, receiver.Proxy.Health);
                var confirmed = grant is { IsActive: true, Slot: >= 0 }
                    && NativeConfirmed(receiver, grant, caster.Proxy.GameObjectId.ObjectId);
                if (confirmed) permits.Add(new(receiver, grant!, grant!.Revision));
                else { grant?.Despawn(); receiver.Actor.FlushPendingStatuses(); }
                receipts.Add(new(id, ctx.Action.ActionId, caster.EntityId, receiver.EntityId, status,
                    sequence, confirmed ? "confirmed" : "unconfirmed-status"));
            }
            return EnemyActionResponseDisposition.Owned;
        });
    }

    private static bool NativeConfirmed(ActionActorSnapshot receiver, SimStatus status, uint source)
        => receiver.Proxy is ICombatStatusReadback readback && readback.ReadCombatStatuses() is { } statuses
            && statuses.Any(s => s.StatusId == status.StatusId && s.Param == status.Stacks
                && s.SourceEntityId == source && s.RemainingTime > 0 && s.RemainingTime <= 90.1f);

    private static ushort RequiredSoul(SimEnemy eye) => eye.BNpcBaseId == BNpcBaseId.LeftEye ? (ushort)2749 : (ushort)2748;

    internal bool PartySoulExhausted(SimEnemy eye)
    {
        if (!Current || !DragonsongPhaseActors.Owns(world, eye) || !eye.IsAlive()) return false;
        var required = RequiredSoul(eye);
        if (!releases.Contains(required == 2749 ? 26822u : 26821u)) return false;
        var confirmed = false;
        foreach (var permit in permits)
        {
            if (permit.Status.StatusId != required || permit.Recipient.Actor is not ISimPartyMember) continue;
            // An unavailable native readback is never proof that the party lost its grant.
            if (permit.Status.IsActive || permit.Status.Revision != permit.Revision + 1 ||
                permit.Status.LastLossReason is not (StatusLossReason.Expired or StatusLossReason.Died)) return false;
            confirmed = true;
        }
        return confirmed && !world.Party.AllMembers().Any(m => m.HasStatus(required));
    }

    internal CombatDamageAdmissionDecision Quote(SimCharacter source, SimEnemy eye, CombatDamageCategory category)
    {
        var policy = $"DSR.P4.Soul:{context.RunEpoch:N}:{context.Generation}:{eye.EntityId}";
        if (!Current) return new(CombatDamageAdmissionState.Unresolved, "The original eye soul scene has retired.", policy);
        var required = RequiredSoul(eye);
        var permit = permits.FirstOrDefault(p => ReferenceEquals(p.Recipient.Actor, source) && p.Status.StatusId == required
            && Owned(p.Recipient) && p.Status.IsActive && p.Status.Revision == p.Revision
            && p.Status.Stacks > 0 && p.Status.RemainingTime > 0
            && source.ActiveStatuses.Any(s => ReferenceEquals(s, p.Status)));
        if (permit == null)
            return category is CombatDamageCategory.Pet or CombatDamageCategory.PeriodicTick
                ? new(CombatDamageAdmissionState.Unresolved, "The original owner soul is unavailable; post-loss pet/tick behavior needs separate evidence.", policy)
                : new(CombatDamageAdmissionState.Denied, $"The original attacking life lacks a confirmed soul{required} grant.", policy);
        if (!NativeConfirmed(permit.Recipient, permit.Status, permit.Status.ShownSource?.ObjectId ?? 0))
            return new(CombatDamageAdmissionState.Unresolved, "The soul grant is absent from native status readback.", policy, permit.Status, permit.Revision);
        if (category is CombatDamageCategory.Pet or CombatDamageCategory.PeriodicTick)
            return new(CombatDamageAdmissionState.Allowed, "Confirmed original live-owner soul; shared combat owns the original periodic application or pet emitter.",
                policy, permit.Status, permit.Revision);
        return new(CombatDamageAdmissionState.Allowed, $"The original attacking life holds confirmed soul{required}.",
            policy, permit.Status, permit.Revision);
    }

    internal static CombatDamageAdmissionDecision Quote(SimWorld world, SimCharacter source, SimCharacter target,
        CombatDamageCategory category)
    {
        if (DragonsongFight.Of(world) is not { Phase: "P4" } fight || target is not SimEnemy eye
            || eye.BNpcBaseId is not (BNpcBaseId.LeftEye or BNpcBaseId.RightEye)) return CombatDamageAdmissionDecision.Allowed;
        if (!DragonsongPhaseActors.Owns(world, eye) || fight.EyeSouls is not { } scene)
            return new(CombatDamageAdmissionState.Unresolved, "The current eye and soul scene lack original phase ownership.",
                $"DSR.P4.Soul:{world.DamageContext.RunEpoch:N}:{world.DamageContext.Generation}");
        return scene.Quote(source, eye, category);
    }

    internal void Retire()
    {
        if (retired) return;
        retired = true;
        if (fight != null && ReferenceEquals(fight.EyeSouls, this)) fight.EyeSouls = null;
        foreach (var permit in permits.Where(p => p.Recipient.IsCurrent))
        { permit.Status.Despawn(); permit.Recipient.Actor.FlushPendingStatuses(); }
        permits.Clear();
        foreach (var tether in tethers) tether.Despawn();
        tethers.Clear();
        foreach (var actor in new[] { Alphinaud, Ysayle, Haurchefant }) actor?.Despawn();
    }
}
