using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Combat;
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
    private readonly Dictionary<SimNetworkPuppet, (ushort Input, uint Action, string Key)> casts = new();
    private readonly Dictionary<SimNetworkPuppet, Queue<ushort>> finishedInputs = new();
    private readonly Dictionary<SimNetworkPuppet, (CombatActorToken Target, float Updated)> autoTargets = new();
    private long sequence;
    private float last;

    internal RoomPlayerCombat(Game game)
    {
        this.game = game;
        var run = game.LastRun;
        last = game.Events.Elapsed;
        transport = new(game.World, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread,
            () => game.Mode == SessionMode.Host && game.ActiveScenario is RoomDragonsongCombatRun &&
                ReferenceEquals(run, game.LastRun) && run is { Paused: false, Ended: false });
        transport.EncounterTargetEffectPolicy = target => DragonsongFight.Of(game.World)?.EncounterTargetEffects(target) ?? [];
        transport.DamageAdmissionPolicy = (source, target, action, category) => DragonsongFight.QuoteOutgoingDamage(game.World, source, target, category, action);
    }

    internal CombatJobModelBridge? Model(SimNetworkPuppet seat)
    {
        if (models.TryGetValue(seat, out var existing)) return existing;
        if (!transport.TryBind(seat, out var source) || CombatJobCatalog.Find(seat.ClassJob) is not { } job ||
            !NpcCombatPresets.TryGet(seat.ClassJob, out var preset) || preset == null) return null;
        CombatJobActionMetadata? Metadata(uint id) => data.Action(id) is { } row ? row with
        {
            Range = row.Range >= 0 ? row.Range : CombatAutoAttackProfiles.Find(seat.ClassJob)?.Range ?? 3,
            AttackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1
        } : null;
        var jobs = game.World.Party.AllMembers().Select(member => (uint)(member.Proxy?.ClassJob ?? 0)).ToArray();
        if (jobs.Any(id => CombatJobCatalog.Find(id) == null) || !jobs.Contains((uint)seat.ClassJob)) return null;
        preset = CombatConfiguredPartyAttributes.ComposeNpc(preset, jobs);
        var weapon = CombatAutoAttackProfiles.ConfiguredWeaponFrame(preset, jobs);
        var swings = game.World.Stream("room-auto." + seat.Role);
        var rolls = game.World.Stream("room-combat." + seat.Role);
        var attributes = new CombatHitAttributes(preset.CriticalHit, preset.DirectHit, preset.Profile.Determination, preset.SkillSpeed, preset.SpellSpeed);
        var settlement = new CombatHitSettlementContext(CombatHitSettlement.Level90, attributes, () => CombatHitRolls.Draw(rolls.NextDouble),
            HealingProfileId: CombatHealingSettlement.Level90, HealingRoll: () => CombatHealingRolls.Draw(rolls.NextDouble),
            PeriodicProfileId: CombatPeriodicSettlement.Level90, PeriodicDamageRoll: () => CombatHitRolls.Draw(rolls.NextDouble),
            PeriodicHealingRoll: () => CombatHealingRolls.Draw(rolls.NextDouble),
            AutoProfileId: CombatAutoSettlement.Level90, PresetAutoAttributes: weapon, AutoRoll: () => CombatHitRolls.Draw(swings.NextDouble));
        var native = job.Key == "DRG" ? data.WithDsrDragoonStatus90(job.Key, 90, CombatDsrDragoonNativeRules.Profile90) : data;
        var id = source!.InstanceId.ToString("N");
        var model = new CombatJobModelBridge(engine.Dispatch, transport, Metadata, result =>
        {
            if (result.State is "partial" or "failed") DiagnosticLog.Warn($"[RoomCombat] {seat.Role} {result.ActionId}: {result.Reason}");
        }, id, job.Key, source, preset.Profile, preset.Action.Formula,
            new { skillSpeed = preset.SkillSpeed, spellSpeed = preset.SpellSpeed, criticalHit = preset.CriticalHit,
                directHit = preset.DirectHit, determination = preset.Profile.Determination }, native, autoAttack: CombatAutoAttackProfiles.Find(seat.ClassJob), hitSettlement: settlement,
            autoApplicationProfile: CombatJobModelBridge.AutoApplication90, encounterTargetProfile: CombatEncounterTargetGrant.Profile90, encounterWorldOrigin: game.Events.Elapsed,
            sourceRevision: () => engine.SessionRevision(id), selectedDsrCaster: true);
        models.Add(seat, model);
        return model;
    }

    internal void Act(SimNetworkPuppet seat, ActedMessage action, SimCharacter? target)
    {
        if (!transport.Ready || action.Input == 0 || seat.Dead || Model(seat) is not { Faulted: false } model) return;
        if (!finishedInputs.TryGetValue(seat, out var finished)) finishedInputs.Add(seat, finished = new());
        if (finished.Contains(action.Input)) return;
        void Finish(ushort input)
        {
            if (finished.Count >= 64) finished.Dequeue();
            finished.Enqueue(input);
        }
        if (casts.TryGetValue(seat, out var cast))
        {
            if (action.Input == cast.Input && action.ActionId == cast.Action && action.Step != PlayerActionStep.CastStarted)
            {
                Finish(action.Input);
                casts.Remove(seat);
                if (action.Step == PlayerActionStep.Interrupted) model.CancelInput(cast.Key);
                else model.CompleteInput(cast.Key);
                return;
            }
            if (action.Step != PlayerActionStep.CastStarted || action.Input == cast.Input) return;
            Finish(cast.Input);
            model.CancelInput(cast.Key);
            casts.Remove(seat);
        }
        if (action.Step == PlayerActionStep.Interrupted || model.Actions(action.ActionId).FirstOrDefault(a => a.Ready && a.ActionId == action.ActionId) is not { } skill) return;
        var friendly = target is ISimPartyMember || target == null && data.Action(action.ActionId)?.CanTargetSelf == true;
        if (target == null && friendly) target = seat;
        if (target == null || !transport.TryBind(target, out var victim)) return;
        var party = new List<CombatActorToken>();
        foreach (var member in game.World.Party.AllMembers())
            if (transport.TryBind(member, out var token)) party.Add(token!);
        model.SetFriendlyParty(party);
        var key = (++sequence).ToString();
        var casting = action.Step == PlayerActionStep.CastStarted;
        IReadOnlyList<CombatActorToken> recipients = friendly && skill.AoeHeal ? party : [victim!];
        if (!friendly && target is SimEnemy enemy && data.Action(action.ActionId) is { CastType: 2, EffectRange: > 0 } area)
        {
            var additional = game.World.Children.OfType<SimEnemy>().Where(other => other != enemy && other.IsActive && other.Targetable &&
                !other.Dead && other.SpawnConfig.IsHostile && System.Numerics.Vector3.Distance(enemy.Position, other.Position) <= area.EffectRange + other.HitboxRadius);
            var hits = new List<CombatActorToken> { victim! };
            foreach (var other in additional.Take(15)) if (transport.TryBind(other, out var token)) hits.Add(token!);
            recipients = hits;
        }
        if (model.Press(skill.Key, key, recipients, friendly, true, party))
        {
            if (casting) casts[seat] = (action.Input, action.ActionId, key);
            else { Finish(action.Input); model.CompleteInput(key); }
        }
    }

    internal void SetAutoTarget(SimNetworkPuppet seat, uint id)
    {
        var enemy = PacketActor.IsSpawned(id) ? game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => e.EntityId == id &&
            e.IsActive && e.Targetable && !e.Dead && e.SpawnConfig.IsHostile) : null;
        if (enemy != null && transport.TryBind(enemy, out var token) && Model(seat) != null)
            autoTargets[seat] = (token!, game.Events.Elapsed);
        else autoTargets.Remove(seat);
    }

    internal void Tick()
    {
        var now = game.Events.Elapsed;
        var elapsed = now - last;
        if (elapsed < .1f || !transport.Ready) return;
        last = now;
        foreach (var (seat, model) in models)
        {
            if (model.Faulted) continue;
            var enabled = autoTargets.TryGetValue(seat, out var auto) && now - auto.Updated <= 3 &&
                !seat.Dead && !seat.ActionsLocked && !casts.ContainsKey(seat);
            model.SetAutoTarget(enabled ? auto.Target : null);
            try { model.Advance(Math.Min(elapsed, 30), enabled, remotePlayerAutoInput: true); }
            catch (Exception error) { DiagnosticLog.Warn($"[RoomCombat] {model.SourceActor.EntityId}: {error.Message}"); }
        }
    }

    public void Dispose()
    {
        foreach (var model in models.Values) model.Dispose();
        engine.Dispose();
    }
}
