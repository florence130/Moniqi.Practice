using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Multiplayer;

// One host-side job engine per pull. Each remote seat has its own resources, cooldowns and cast.
internal sealed class RoomPlayerCombat : IDisposable
{
    private readonly Game game;
    private readonly EmbeddedJobEngine engine = new();
    private readonly CombatJobNativeData data = CombatJobNativeData.LoadEmbedded();
    private readonly OwnedWorldCombatTransport transport;
    private readonly Dictionary<SimNetworkPuppet, CombatJobModelBridge> models = new();
    private readonly Dictionary<SimNetworkPuppet, (ushort Input, uint Action, string Key, DamageEventContext Context, float Expires)> casts = new();
    private readonly Dictionary<SimNetworkPuppet, Queue<ushort>> finishedInputs = new();
    private readonly Dictionary<SimNetworkPuppet, (CombatActorToken Target, float Updated)> autoTargets = new();
    private readonly Dictionary<SimNetworkPuppet, float> advancedAt = new();
    private long sequence;
    private float last;

    internal RoomPlayerCombat(Game game)
    {
        this.game = game;
        var run = game.LastRun;
        last = game.Events.Elapsed;
        transport = new(game.World, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread,
            () => game.Mode == SessionMode.Host && game.ActiveScenario is RoomDragonsongCombatRun &&
                ReferenceEquals(run, game.LastRun) && run is { Paused: false, Ended: false }) { JobSync = CombatJobSync.Level90Item605V1 };
        transport.EncounterTargetEffectPolicy = target => DragonsongFight.Of(game.World)?.EncounterTargetEffects(target) ?? [];
        transport.DamageAdmissionPolicy = (source, target, action, category) => DragonsongFight.QuoteOutgoingDamage(game.World, source, target, category, action);
        transport.ShieldBroken += ReceiveSageShieldBreak;
        transport.ResurrectionConfirmed += ReceiveResurrection;
        game.World.PrepareEnemyDamageAbsorption ??= transport.PrepareEncounterShieldAbsorption;
    }

    internal CombatJobModelBridge? Model(SimNetworkPuppet seat)
    {
        if (models.TryGetValue(seat, out var existing)) return existing;
        if (!transport.TryBind(seat, out var source) || CombatJobCatalog.Find(seat.ClassJob) is not { } job ||
            !NpcCombatPresets.TryGet(seat.ClassJob, out var preset) || preset == null) return null;
        CombatJobActionMetadata? Metadata(uint id) => data.Action(id) is { } row ? PlayerTargeting.WithWeaponRange(row, seat.ClassJob) : null;
        var jobs = game.World.Party.AllMembers().Select(member => (uint)(member.Proxy?.ClassJob ?? 0)).ToArray();
        if (jobs.Any(id => CombatJobCatalog.Find(id) == null) || !jobs.Contains((uint)seat.ClassJob)) return null;
        preset = CombatConfiguredPartyAttributes.ComposeNpc(preset, jobs);
        var synced = CombatSyncedJob.Preset90(preset, jobs, player: true);
        var swings = game.World.Stream("room-auto." + seat.Role);
        var rolls = game.World.Stream("room-combat." + seat.Role);
        var id = source!.InstanceId.ToString("N");
        var dispatch = Plugin.Multiplayer?.SeatDispatch(engine, seat, id) ?? engine.Dispatch;
        var model = synced.Create(dispatch, transport, Metadata, result =>
        {
            if (result.State is "partial" or "failed") DiagnosticLog.Warn($"[RoomCombat] {seat.Role} {result.ActionId}: {result.Reason}");
        }, id, source, data, false, channel => channel switch
        {
            "swings" => swings,
            "hits" or "heals" or "ticks" or "hot" => rolls,
            _ => game.World.Stream($"room-{channel}.{seat.Role}")
        }, () => engine.SessionRevision(id), CombatEncounterTargetGrant.Profile90, game.Events.Elapsed);
        models.Add(seat, model);
        advancedAt[seat] = game.Events.Elapsed;
        return model;
    }

    // Switching a room seat to AI changes its rotation only. A real button always uses this path.
    internal static ManualCombatInput? PrepareInput(Game game, OwnedWorldCombatTransport transport, CombatJobModelBridge model,
        SimCharacter seat, ActedMessage action, SimCharacter? target)
    {
        if (seat.ResurrectionActionLocked) return null;
        if (action.Step == PlayerActionStep.Interrupted || MultiplayerManager.SelectPeerButton(model, seat, action) is not { } skill ||
            model.NativeMetadata(skill.ActionId) is not { } row || !CombatCastMovement.HasRequiredBar(MultiplayerManager.PeerButton(action), skill.CastSeconds)) return null;
        if (seat.Proxy is not { } caster) return null;
        row = PlayerTargeting.WithWeaponRange(row, caster.ClassJob);
        if (PlayerTargeting.ResolveManual(seat, skill, row, target, action.Target == PacketActor.None, action.Ground) is not { } resolved ||
            !(Plugin.Multiplayer?.PeerButtonReady(seat, resolved.Actor, action, skill) ?? skill.Ready)) return null;
        return ManualCombatInput.Prepare(transport, model, seat, resolved, skill, row, action.ActionId,
            game.World.Party.AllMembers(), ClientCombatRuntime.ManualEnemies(game.World, seat));
    }

    internal bool Act(SimNetworkPuppet seat, ActedMessage action, SimCharacter? target)
    {
        if (!transport.Ready || action.Input == 0 || !seat.IsAlive() || seat.ActionsLocked || Model(seat) is not { Faulted: false } model) return false;
        if (!finishedInputs.TryGetValue(seat, out var finished)) finishedInputs.Add(seat, finished = new());
        if (finished.Contains(action.Input)) return false;
        AdvanceSeat(seat, model, game.Events.Elapsed, force: true);
        if (model.Faulted || finished.Contains(action.Input)) return false;
        if (casts.TryGetValue(seat, out var cast))
        {
            if (action.Input == cast.Input && action.ActionId == cast.Action && action.Step != PlayerActionStep.CastStarted)
            {
                Finish(seat, action.Input);
                casts.Remove(seat);
                if (action.Step == PlayerActionStep.Interrupted)
                {
                    model.CancelInput(cast.Key);
                    return true; // Stop the cast bar that the party already saw.
                }
                return model.CompleteInput(cast.Key);
            }
            if (action.Step != PlayerActionStep.CastStarted || action.Input == cast.Input) return false;
            Finish(seat, cast.Input);
            model.CancelInput(cast.Key);
            casts.Remove(seat);
        }
        if (PrepareInput(game, transport, model, seat, action, target) is not { } input) return false;
        var key = (++sequence).ToString();
        var casting = action.Step == PlayerActionStep.CastStarted;
        if (!input.Press(model, key)) return false;
        Plugin.Multiplayer?.ObservePeerRelease(model, key, action, input.Skill.ActionId);
        if (casting)
        {
            casts[seat] = (action.Input, action.ActionId, key, game.World.DamageContext, game.Events.Elapsed + input.Skill.CastSeconds + 2f);
            return true;
        }
        Finish(seat, action.Input);
        return model.CompleteInput(key);
    }

    private void Finish(SimNetworkPuppet seat, ushort input)
    {
        var finished = finishedInputs[seat];
        if (finished.Count >= 64) finished.Dequeue();
        finished.Enqueue(input);
    }

    internal void SetAutoTarget(SimNetworkPuppet seat, uint id)
    {
        var enemy = !seat.ResurrectionActionLocked && PacketActor.IsSpawned(id) ? game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == id &&
            e.IsActive && e.Targetable && !e.Dead && e.SpawnConfig.IsHostile) : null;
        if (autoTargets.TryGetValue(seat, out var old) && old.Target.EntityId == id && enemy != null &&
            transport.TryRead(old.Target, out var current, out _) && current is { Alive: true, Targetable: true })
        {
            autoTargets[seat] = (old.Target, game.Events.Elapsed);
            return;
        }
        if ((enemy != null || autoTargets.ContainsKey(seat)) && models.TryGetValue(seat, out var existing) && !existing.Faulted)
            AdvanceSeat(seat, existing, game.Events.Elapsed, force: true);
        if (enemy != null && transport.TryBind(enemy, out var token) && Model(seat) != null)
            autoTargets[seat] = (token!, game.Events.Elapsed);
        else autoTargets.Remove(seat);
    }

    internal void Tick()
    {
        var now = game.Events.Elapsed;
        var elapsed = now - last;
        if (!transport.Ready) return;
        var batch = elapsed >= CombatAutomaticInput.ModelBatchSeconds - 1e-6;
        if (batch) last = now;
        foreach (var (seat, model) in models)
            if (!model.Faulted && (batch || model.EventDue(now - advancedAt[seat])))
                AdvanceSeat(seat, model, now, force: false);
    }

    private void AdvanceSeat(SimNetworkPuppet seat, CombatJobModelBridge model, float now, bool force)
    {
        if (casts.TryGetValue(seat, out var pending) && (seat.Dead || seat.ResurrectionActionLocked ||
            pending.Context != game.World.DamageContext || now >= pending.Expires))
        {
            casts.Remove(seat);
            Finish(seat, pending.Input);
            model.CancelInput(pending.Key);
        }
        var elapsed = now - advancedAt[seat];
        if (elapsed <= 0) return;
        if (seat.ResurrectionActionLocked) autoTargets.Remove(seat);
        var swinging = autoTargets.TryGetValue(seat, out var auto) && now - auto.Updated <= 3;
        var casting = casts.ContainsKey(seat);
        if (!force && !casting && !seat.Dead && !seat.ActionsLocked &&
            model.CanCoalesceRemoteFrame(elapsed, swinging ? auto.Target : null)) return;
        advancedAt[seat] = now;
        var enabled = swinging && !seat.Dead && !seat.ActionsLocked && !casting;
        model.SetAutoTarget(enabled ? auto.Target : null);
        try
        {
            model.Advance(Math.Min(elapsed, 30), enabled, remotePlayerAutoInput: true);
        }
        catch (Exception error) { DiagnosticLog.Warn($"[RoomCombat] {model.SourceActor.EntityId}: {error.Message}"); }
    }

    private void ReceiveResurrection(CombatConfirmedResurrection receipt) =>
        models.Values.SingleOrDefault(model => model.SourceActor == receipt.Target)?.ObserveResurrection(receipt);

    private void ReceiveSageShieldBreak(CombatConfirmedShieldBreak receipt) =>
        CombatJobModelBridge.RouteSageShieldBreak(models, receipt,
            (seat, reason) => DiagnosticLog.Warn($"[RoomCombat] {seat.Role} shield feedback: {reason}"));

    public void Dispose()
    {
        transport.ShieldBroken -= ReceiveSageShieldBreak;
        transport.ResurrectionConfirmed -= ReceiveResurrection;
        if (game.World.PrepareEnemyDamageAbsorption == transport.PrepareEncounterShieldAbsorption)
            game.World.PrepareEnemyDamageAbsorption = null;
        transport.ClearExactShields();
        foreach (var model in models.Values) model.Dispose();
        engine.Dispose();
    }
}
