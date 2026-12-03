using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Fru.Encounter;

// The recording supplies attempted NPC inputs. The job engine owns their shared cooldowns,
// resources, cast times and potency. A different mechanic roll can deny an input or its hit.
internal sealed partial class FruPartyCombat : IDisposable
{
    private readonly SimWorld world;
    private readonly IFruPartyCombatEncounter encounter;
    private readonly Func<bool> current;
    private readonly EmbeddedJobEngine engine = new();
    private readonly CombatJobNativeData data = CombatJobNativeData.LoadEmbedded().WithEdenRecordedParty100();
    private readonly OwnedWorldCombatTransport transport;
    private readonly Dictionary<SimCharacter, CombatJobModelBridge> models = [];
    private readonly Dictionary<SimPartyNpc, (string Key, SimCharacter Target, DamageEventContext Context, float BarEnd, bool Resurrection, Vector3 Origin, FruPartyProfile.Input Input)> casting = [];
    private readonly Func<SimCharacter, uint, EnemyDamageAbsorption?>? previousAbsorption;
    private readonly CombatPartyResourceRouter partyResources = new();
    private readonly Dictionary<CombatJobModelBridge, float> lastModelUpdate = [];
    private readonly Dictionary<string, DamageEventContext> inputWindows = [];
    private readonly List<FruPartyProfile.Input> due = [];
    private float nextAttempt;
    private float nextOpenGcd;
    private readonly HashSet<FruPartyProfile.Input> retriedCasts = [];
    private readonly HashSet<string> reported = [];
    private EdenPhase? phase;
    private int cursor;
    private bool preparing;
    private bool triedDowntimeSoulsow;
    private FruPartyProfile.Input? deferredSoulsow;
    private bool preparedDancePartner;
    private bool preparedPandora;
    private bool healedOpeningTank;
    private bool queuedJunctionBarrier;
    private readonly HashSet<string> countdownCasts = [];
    private readonly HashSet<uint> releasedOpeners = [];
    internal Func<uint, SimPlayer, SimCharacter, float, bool>? RequestPlayerInput { get; set; }
    internal Action<CombatResolutionResult>? ObserveSettlement { get; set; }
    internal Action<FruPartyProfile.Input, CombatJobModelBridge?, bool>? ObserveRecordedInput { get; set; }
    internal int AcceptedPlayerRequests { get; private set; }
    // Keep the recorded second two-minute burst for Pandora.
    private static readonly FruPartyProfile.Input[] JointInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Both)
        // The healers' Ice doses return during the joint burst. Their P5 doses are
        // over 270s later. Use each owner's recorded item through the normal recast.
        .Concat(FruPartyProfile.Instance.Inputs(EdenPhase.Pandora).Where(r => r.MedicineItem != 0 &&
            r.Seat is PartyRole.ShieldHealer or PartyRole.RegenHealer).Select(r => r with { TimeMs = 30300 }))
        .OrderBy(r => r.TimeMs).ToArray();
    // Fresh P2 has no P1 recasts. Use the available two-minute buffs in its first
    // targetable window and again after Light Rampant. Their actual costs still apply.
    private static readonly FruPartyProfile.Input[] FreshUsurperInputs = FreshUsurperSchedule();
    private static FruPartyProfile.Input[] FreshUsurperSchedule()
    {
        var recorded = FruPartyProfile.Instance.Inputs(EdenPhase.Usurper);
        var burst = recorded.Where(r => r.TimeMs is >= 80000 and <= 100000 && r.Action is
            16472 or 36932 or 7436 or 37012 or 24405 or 24385 or 7520 or 36957 or 36960 or 16011 or 25792).ToArray();
        // A fresh Reaper cannot inherit P1's shroud. Plentiful Harvest earns one Enshroud
        // in each targetable window. The second party burst starts as Usurper returns at 160.6s.
        var harvests = burst.Where(r => r.Action == 24385);
        // Save the party-wide buffs for four separate ice targets. The opening
        // doses are the same owners' real items and share their Ice recasts.
        var openingDoses = FruPartyProfile.Instance.Inputs(EdenPhase.Ice).Where(r => r.MedicineItem != 0 &&
            r.Seat is PartyRole.MainTank or PartyRole.OffTank or PartyRole.ShieldHealer or PartyRole.RegenHealer or PartyRole.CasterDps);
        return recorded.Except(burst).Concat(openingDoses.Select(r => r with { TimeMs = 1800 }))
            .Concat(burst.Select(r => r with { TimeMs = r.TimeMs - 79500 }))
            .Concat(burst.Where(r => r.Seat is not (PartyRole.PhysRangedDps or PartyRole.CasterDps))
                .Select(r => r with { TimeMs = r.TimeMs + 79000 }))
            .Concat(harvests.Select(r => r with { TimeMs = r.TimeMs - 78500, Action = 24394, Target = -6 }))
            .Concat(harvests.Select(r => r with { TimeMs = r.TimeMs + 80000, Action = 24394, Target = -6 }))
            .OrderBy(r => r.TimeMs).ToArray();
    }

    // Fresh P2 spends Aetherflow on the lights. Dissipation is available again at thaw,
    // and the last ray has already selected its targets before the final drain below.
    private static readonly FruPartyProfile.Input[] FreshIceInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Ice)
        .Select(r => r.Action switch
        {
            3571 => r with { TimeMs = r.TimeMs < 30000 ? 20400 : 60700 },
            3587 => r with { TimeMs = 38200 },
            _ => r
        })
        .Concat(new[] { 40200, 43100, 46300 }.Select(ms => new FruPartyProfile.Input(ms, PartyRole.ShieldHealer, 167, (int)EdenActor.Light, 0)))
        .OrderBy(r => r.TimeMs).ToArray();

    // 33218 is the effect of the four-step finish, emitted after the real 16196 input.
    private static readonly FruPartyProfile.Input[] PandoraInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Pandora)
        .Where(r => r.Action != 33218).ToArray();

    private bool FreshUsurperPractice => encounter is FruEncounterScenario { StartingPhase: EdenPhase.Usurper };

    private IReadOnlyList<FruPartyProfile.Input> CombatInputs() => phase switch
    {
        EdenPhase.Both => JointInputs,
        EdenPhase.Pandora => PandoraInputs,
        EdenPhase.Usurper when FreshUsurperPractice => FreshUsurperInputs,
        EdenPhase.Ice when FreshUsurperPractice => FreshIceInputs,
        _ => FruPartyProfile.Instance.Inputs(encounter.CombatPhase)
    };

    private static readonly FruPartyProfile.Input[] Preparation = [
        new(0, PartyRole.ShieldHealer, 17215, -4, 0),
        new(1000, PartyRole.PhysRangedDps, 16006, -5, 0),
        // On the reference pull Benison expires 2.723 seconds into combat, before the first hit on PLD.
        new(2700, PartyRole.RegenHealer, 7432, -2, 0),
        new(3000, PartyRole.PhysRangedDps, 15997, -7, 0),
        new(3200, PartyRole.ShieldHealer, 16542, -4, 0),
        new(4700, PartyRole.PhysRangedDps, 15999, -7, 0),
        new(5000, PartyRole.ShieldHealer, 185, -2, 0),
        new(6000, PartyRole.PhysRangedDps, 16000, -7, 0),
        new(8500, PartyRole.ShieldHealer, 3585, -2, 0),
        // The first recorded attack for each job is a prepared finisher at pull +0.537.
        new(10500, PartyRole.CasterDps, 25856, (int)EdenActor.Fatebreaker, 0),
        new(11100, PartyRole.MeleeDpsA, 2259, -5, 0),
        new(11700, PartyRole.MeleeDpsA, 18806, -5, 0),
        new(12300, PartyRole.MeleeDpsA, 18807, -5, 0),
        new(13500, PartyRole.ShieldHealer, 25865, (int)EdenActor.Fatebreaker, 0),
        new(13500, PartyRole.RegenHealer, 25859, (int)EdenActor.Fatebreaker, 0)];
    private float entered, lastUpdate;
    private long sequence;
    private bool disposed;

    internal FruPartyCombat(SimWorld world, IFruPartyCombatEncounter encounter, Func<bool> current)
    {
        this.world = world;
        this.encounter = encounter;
        this.current = current;
        transport = new(world, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread, () => !disposed && current()) { EdenPartyBarriers = true, ScholarPetProfile = OwnedWorldCombatTransport.EdenScholarPets100 };
        transport.DamageAdmissionPolicy = (source, target, action, _) =>
            new(target is SimEnemy enemy && encounter.CanApplyPartyDamage(world, source, enemy, action, world.DamageContext)
                ? CombatDamageAdmissionState.Allowed : CombatDamageAdmissionState.Denied,
                "Eden source, target and phase receipt", FruPartyProfile.Version, world.DamageContext);
        world.EnemyDamageConfirmed += ReceiveEnemyDamage;
        previousAbsorption = world.PrepareEnemyDamageAbsorption;
        world.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
        preparing = encounter.PartyPreparation;
        phase = encounter.CombatPhase;
        entered = lastUpdate = world.Events.Elapsed;
    }

    private CombatJobActionMetadata? Metadata(SimCharacter npc, uint action)
    {
        if (data.Action(action) is not { } row) return null;
        var range = row.Range < 0 ? npc.Proxy?.ClassJob == 38 ? CombatAutoAttackProfiles.Find(38)!.Range : 3 : row.Range;
        return row with { Range = range, AttackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1 };
    }

    private CombatJobModelBridge? Model(SimCharacter npc)
    {
        if (models.TryGetValue(npc, out var previous)) return previous;
        if (npc is not ISimPartyMember member || npc.Proxy is not { Exists: true } proxy || !FruPartyProfile.Instance.TryStats(proxy.ClassJob, out var stats) || !transport.TryBind(npc, out var source)) return null;
        var job = CombatJobCatalog.Find(proxy.ClassJob)!;
        var numeric = FruPartyProfile.Numeric(stats);
        var hits = world.Stream($"fru100.{member.Role}.hits");
        var heals = world.Stream($"fru100.{member.Role}.heals");
        var ticks = world.Stream($"fru100.{member.Role}.ticks");
        var hot = world.Stream($"fru100.{member.Role}.hot");
        var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
        var swings = world.Stream($"fru100.{member.Role}.swings");
        var dreamHits = job.Key == "NIN" ? world.Stream($"fru100.{member.Role}.dream") : null;
        var weapon = npc is SimPartyNpc ? FruPartyProfile.Weapon(stats) : null;
        var settlement = new CombatHitSettlementContext(CombatHitSettlement.Level100, attributes,
            () => CombatHitRolls.Draw(hits.NextDouble), Medicine: new CombatMedicineProfile(numeric, attributes, stats.Job, stats.MedicineItem), HealingProfileId: CombatHealingSettlement.Level100,
            HealingRoll: () => CombatHealingRolls.Draw(heals.NextDouble), PeriodicProfileId: CombatPeriodicSettlement.Level100,
            PeriodicDamageRoll: () => CombatHitRolls.Draw(ticks.NextDouble), PeriodicHealingRoll: () => CombatHealingRolls.Draw(hot.NextDouble),
            AutoProfileId: weapon == null ? null : CombatAutoSettlement.Level100,
            AutoRoll: weapon == null ? null : () => CombatHitRolls.Draw(swings.NextDouble),
            RecordedEdenWeapon: weapon, DreamProfileId: dreamHits == null ? null : CombatDreamSettlement.Level100,
            DreamRoll: dreamHits == null ? null : () => CombatHitRolls.Draw(dreamHits.NextDouble));
        var model = new CombatJobModelBridge(engine.Dispatch, transport, id => Metadata(npc, id), result =>
        {
            if (result.State == "applied" && result.FormulaRevision == CombatHealingSettlement.Revision &&
                job.Role == "healer" && result.NativeEmitterEntityId == npc.EntityId && result.SourceEntityId == npc.EntityId &&
                result.HealthBefore > 0 && result.HealthAfter > result.HealthBefore &&
                world.Party.ActiveMembers().FirstOrDefault(target => target.EntityId == result.TargetEntityId) is { PracticeProtected: false } healed &&
                result.HealthBefore * 10UL <= healed.MaxHealth && Natives.Data.Action(result.ActionId) is { } healAction)
                world.Party.LimitBreak.CreditEdenActiveGain(singleTargetHeal: healAction.CastType == CastType.SingleTarget);
            ObserveSettlement?.Invoke(result);
            if (result.State is "partial" or "rejected") Report(npc, result.ActionId, result.Reason);
        }, $"fru-{source!.InstanceId:N}", job.Key, source, numeric,
            job.Role is "healer" or "caster" ? DirectFormula.CasterDamage : DirectFormula.PhysicalDamage,
            new { skillSpeed = stats.SkillSpeed, spellSpeed = stats.SpellSpeed, determination = stats.Determination,
                criticalHit = stats.CriticalHit, directHit = stats.DirectHit, piety = stats.Piety }, nativeData: data, localPlayer: npc is SimPlayer, autoAttack: weapon, hitSettlement: settlement,
            autoApplicationProfile: weapon == null ? null : CombatJobModelBridge.AutoApplication100,
            encounterPartyDefenseProfile: job.Key switch
            {
                "SCH" or "RDM" => CombatEncounterPartyDefense.EdenProfile100,
                "DRK" => CombatEncounterPartyDefense.EdenDarkKnight100,
                _ => null
            },
            edenSheltronProfile: job.Key == "PLD" ? CombatJobModelBridge.EdenSheltron : null);
        if (job.Key == "DRK") model.EdenFieldEnemies = () => encounter.DamageTargets
            .Select(enemy => transport.TryBind(enemy, out var token) ? token : null).OfType<CombatActorToken>();
        model.InputContextCurrent = key => inputWindows.TryGetValue(key, out var context) && context == world.DamageContext;
        model.SetFriendlyParty(world.Party.AllMembers().Select(member => transport.TryBind(member, out var token) ? token : null)
            .OfType<CombatActorToken>().ToArray());
        model.ActionConfirmed += EnqueuePartyAction;
        models.Add(npc, model);
        return model;
    }

    private void ReceiveEnemyDamage(IReadOnlyList<EnemyDamageConfirmation> batch)
    {
        if (disposed || !current() || batch.Count == 0) return;
        List<CombatConfirmedIncomingDamage> receipts = [];
        transport.IncomingDamageConfirmed += receipts.Add;
        try
        {
            foreach (var hit in batch)
            {
                int previous = receipts.Count;
                transport.ConfirmEncounterDamage(hit);
                if (receipts.Count > previous && hit.Target.Actor is ISimPartyMember && !hit.Protected &&
                    hit.HealthAfter > 0 && hit.BeforePartyDefense >= hit.HealthBefore && hit.NominalHealthDamage < hit.HealthBefore)
                    world.Party.LimitBreak.CreditEdenActiveGain();
            }
        }
        finally { transport.IncomingDamageConfirmed -= receipts.Add; }
        // Freeze all eight health readbacks before a triggered heal can change the next one.
        foreach (var hit in receipts)
        foreach (var (actor, model) in models)
        {
            if (model.Faulted || !model.HasConditionalRecipient(hit.Target)) continue;
            AdvanceModel(actor, model, (float)hit.WorldTime);
            if (!model.Faulted) model.ObserveConditionalIncomingDamage(hit, model.Snapshot.GetProperty("time").GetDouble());
        }
    }

    private void AdvanceModel(SimCharacter actor, CombatJobModelBridge model, float now)
    {
        float elapsed = now - lastModelUpdate.GetValueOrDefault(model, lastUpdate);
        if (elapsed <= 0) return;
        lastModelUpdate[model] = now;
        model.Advance(Math.Min(30, elapsed), actor is SimPartyNpc { AiEnabled: true } && !actor.ActionsLocked);
    }

    private void EnqueuePartyAction(CombatJobConfirmedAction action) => partyResources.Enqueue(action, world.Events.Elapsed);

    private void Report(SimCharacter npc, uint action, string reason)
    {
        var member = (ISimPartyMember)npc;
        if (reported.Add($"{phase}/{member.Role}/{action}/{reason}")) DiagnosticLog.Warn($"[FruParty] {phase} {member.Role} action {action}: {reason}");
    }

    // First observed 1302 heal per seat in 6MaK1w4hXbt3cZvQ/6 modulo its three-second interval.
    // These offsets model this party's independent clocks across the continuous encounter.
    private static readonly float[] NaturalRecoveryOffsets = [.089f, 2.917f, 2.719f, 2.411f, 2.541f, 2.822f, 2.276f, .403f];
    private float? recoveryOrigin;
    private readonly int[] nextRecovery = new int[8];

    private void RecoverPartyHealth(float now)
    {
        if (preparing || phase is null or EdenPhase.Clear or EdenPhase.Wipe or EdenPhase.StagePracticeComplete) return;
        recoveryOrigin ??= now;
        foreach (var (seat, member) in world.Party.FilledSlots())
        {
            var index = (int)seat;
            var elapsed = now - recoveryOrigin.Value - NaturalRecoveryOffsets[index];
            if (elapsed < 0) continue;
            int due = (int)(elapsed / 3) + 1;
            int ticks = due - nextRecovery[index];
            if (ticks <= 0) continue;
            nextRecovery[index] = due;
            if (member.Proxy is not { Exists: true } proxy || !FruRecordedParty.Matches(seat, proxy.ClassJob) ||
                !member.IsAlive() || member.Health >= member.MaxHealth) continue;
            var amount = (uint)Math.Min((ulong)ticks * (member.MaxHealth / 100), member.MaxHealth - member.Health);
            if (amount > 0) member.ApplyHealing(amount);
        }
    }

    internal void Tick()
    {
        if (disposed || !current()) return;
        float now = world.Events.Elapsed;
        if (phase != encounter.CombatPhase || preparing != encounter.PartyPreparation)
        {
            bool engaging = preparing && phase == EdenPhase.Fatebreaker && encounter.CombatPhase == phase && !encounter.PartyPreparation;
            foreach (var (npc, cast) in casting.ToArray())
                if (!engaging || !countdownCasts.Contains(cast.Key)) Cancel(npc);
            foreach (var cast in pendingPlayer.Values.ToArray())
                if (!engaging || !countdownCasts.Contains(cast.Key)) InterruptPlayer(cast.Action);
            foreach (var model in models.Values) model.SetAutoTarget(null);
            preparing = encounter.PartyPreparation;
            phase = encounter.CombatPhase;
            entered = now;
            cursor = 0;
            due.Clear();
            retriedCasts.Clear();
            triedDowntimeSoulsow = false;
            deferredSoulsow = null;
        }
        RecoverPartyHealth(now);
        // Short mudra and Enshroud recasts need the model and input queue on the same clock.
        float inputInterval = phase == EdenPhase.Pandora ? 1f / 30 : .10f;
        if (now - lastUpdate >= inputInterval)
        {
            foreach (var (npc, model) in models)
            {
                if (model.Faulted) continue;
                if (npc is SimPartyNpc bot && casting.TryGetValue(bot, out var pending))
                {
                    if (!bot.AiEnabled || !bot.IsAlive() || bot.ActionsLocked || pending.Context != world.DamageContext ||
                        pending.Target.IsAlive() == pending.Resurrection || now > pending.BarEnd + 1.5f) Cancel(bot);
                    else if (bot.MoveDestination != null && bot.CastMovePauseRemaining <= 0 && now < pending.BarEnd - .5f &&
                        (Vector3.DistanceSquared(pending.Origin, bot.Position) > .05f * .05f || !bot.TryPauseNavigationForCast(now, pending.BarEnd - now)))
                    {
                        bool downtimeSoulsow = pending.Input.Action == 24387 && encounter.DamageTargets.Count == 0;
                        bool retry = !model.HasConfirmedPlannedInput(pending.Key) &&
                            (downtimeSoulsow || retriedCasts.Add(pending.Input));
                        Cancel(bot);
                        if (retry)
                        {
                            world.Party.CancelAction(bot, CastCancelReason.Interrupted);
                            int next = due.FindIndex(input => input.TimeMs > pending.Input.TimeMs);
                            due.Insert(next < 0 ? due.Count : next, pending.Input);
                        }
                    }
                }
                AdvanceModel(npc, model, now);
                if (model.Faulted) Report(npc, 0, model.Failure ?? "Job model stopped.");
            }
            UpdatePassage(now);
            SynchronizePartyEffects(now);
            var living = models.Where(pair => pair.Key.IsAlive() && !pair.Value.Faulted).Select(pair => pair.Value).ToArray();
            partyResources.Deliver(now, living, transport, (_, action) => data.Action(action));
            lastUpdate = now;
        }
        TickScholarFairy(now);
        var inputs = preparing && phase == EdenPhase.Oracle ? FruPartyProfile.Instance.OraclePreparation
            : preparing ? Preparation : CombatInputs();
        var elapsedMs = (now - entered) * 1000;
        if (phase != EdenPhase.Fatebreaker && (!preparedDancePartner || !preparedPandora && phase == EdenPhase.Pandora) &&
            world.Party.Get(PartyRole.PhysRangedDps) is SimPartyNpc { AiEnabled: true } dancer && Model(dancer) is { Faulted: false } dance)
        {
            if (!preparedDancePartner && dance.DancePartner == null) due.Add(new(0, PartyRole.PhysRangedDps, 16006, -5, 0));
            preparedDancePartner = true;
            // In the primary clear the first Technical Step is 43 ms before Pandora's phase boundary.
            // An independent entry, or a different P4 kill time, can arrive without that preparation.
            if (!preparedPandora && !preparing && phase == EdenPhase.Pandora)
            {
                preparedPandora = true;
                if (dance.Resource("TECHNICAL_STEP") == 0) due.Add(new(0, PartyRole.PhysRangedDps, 15998, -7, 0));
            }
        }
        if (!preparing && !triedDowntimeSoulsow && (phase == EdenPhase.Usurper && encounter.DamageTargets.Count == 0 &&
            inputs.Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 30000).Any(r => r.Action == 24387) ||
            phase == EdenPhase.Oracle && encounter is FruEncounterScenario joint && joint.PreparingEntry(EdenPhase.Both)) &&
            world.Party.Get(PartyRole.MeleeDpsB) is SimPartyNpc { AiEnabled: true } reaper && Model(reaper) is { Faulted: false } scythe &&
            scythe.Resource("SOULSOW") == 0)
        {
            triedDowntimeSoulsow = true;
            due.Add(new((int)elapsedMs, PartyRole.MeleeDpsB, 24387, -6, 0));
        }
        if (phase == EdenPhase.Both && encounter is FruEncounterScenario { JointVictoryBeforeStun: true } &&
            now >= nextOpenGcd && world.Party.Get(PartyRole.RegenHealer) is SimPartyNpc { AiEnabled: true } whiteMage)
        {
            nextOpenGcd = now + .25f;
            if (Model(whiteMage) is { Faulted: false } lilies && lilies.Resource("BLOOD_LILY") < 3 && lilies.Actions(16534).Any(a => a.Ready))
            {
                var rapture = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, 16534, 0, 0);
                if (TryInput(rapture, now)) ObserveRecordedInput?.Invoke(rapture, lilies, true);
            }
        }
        // Junction follows the actual Veil kill. A full-health fresh RDM on seed 1077
        // otherwise loses 149,346 HP after its 24,037 shield is absorbed.
        if (FreshUsurperPractice && !queuedJunctionBarrier && encounter is FruEncounterScenario { PreparingJunction: true })
        {
            due.Add(new((int)elapsedMs, PartyRole.CasterDps, 25857, -((int)PartyRole.CasterDps + 1), 0));
            queuedJunctionBarrier = true;
        }
        while (cursor < inputs.Count && inputs[cursor].TimeMs <= elapsedMs)
        {
            var input = inputs[cursor++];
            if (input.Action == 24387 && triedDowntimeSoulsow) continue;
            if (input.Action == 24387 && phase == EdenPhase.Both && encounter.DamageTargets.Count > 0)
            {
                deferredSoulsow = input;
                continue;
            }
            due.Add(input);
        }
        if (deferredSoulsow is { } sow && encounter.DamageTargets.Count == 0)
        {
            deferredSoulsow = null;
            due.Add(sow with { TimeMs = (int)elapsedMs });
        }
        if (now < nextAttempt) return;
        // Once the recorded player has stopped attacking, a living original can still be
        // casting its HP check. Use the job's normal single-target GCD in a free slot.
        var finalTarget = phase == EdenPhase.Ice ? encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil && e.Casting.ActionId == 40259) :
            phase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Pandora
            ? encounter.DamageTargets.FirstOrDefault(enemy => enemy.Casting.ActionId is 40128 or 40224 or 40300 or 40327)
            : phase == EdenPhase.Both ? encounter.DamageTargets.Where(enemy => enemy.Casting.ActionId is 40245 or 40305)
                .OrderByDescending(enemy => enemy.Health).FirstOrDefault() : null;
        var openTargets = encounter.DamageTargets;
        if (phase == EdenPhase.Pandora && finalTarget == null && encounter is FruEncounterScenario { TimeUntilPandoraRelease: > 0 })
            finalTarget = openTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Pandora);
        bool checkOpenGcd = now >= nextOpenGcd && !preparing && finalTarget == null &&
            (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Pandora && openTargets.Count == 1 || phase == EdenPhase.Both && openTargets.Count > 0 || phase == EdenPhase.Ice &&
                openTargets.Any(e => e.BNpcBaseId is (uint)EdenActor.Light or (uint)EdenActor.Veil));
        if (due.Count == 0 && finalTarget == null && !checkOpenGcd) return;
        nextAttempt = now + inputInterval;
        // Recorded casts can start before the first hostile frame. Allow one GCD for a
        // conflicting cast or animation to release. Never carry requests across phases.
        var used = new HashSet<PartyRole>();
        // The first Akh Morn is followed by a physical swing before the planned Assize.
        // Heal the actual low tank in that weave. The first recorded Tetragrammaton is at +101s.
        if (phase == EdenPhase.Pandora && !healedOpeningTank && elapsedMs is >= 35000 and < 41500 &&
            world.Party.Get(PartyRole.RegenHealer) is SimPartyNpc { AiEnabled: true } healer &&
            models.TryGetValue(healer, out var white) && !white.Faulted && white.Actions(3570).Any(a => a.Ready))
        {
            foreach (var seat in new[] { PartyRole.MainTank, PartyRole.OffTank })
            {
                if (world.Party.Get(seat) is not { } tank || !tank.IsAlive() ||
                    ((ulong)tank.Health + tank.ConfirmedShieldHp) * 4 >= tank.MaxHealth) continue;
                var heal = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, 3570, -((int)seat + 1), 0);
                if (!TryInput(heal, now)) continue;
                ObserveRecordedInput?.Invoke(heal, white, true);
                healedOpeningTank = true;
                used.Add(heal.Seat);
                break;
            }
        }
        for (var i = 0; i < due.Count;)
        {
            var input = due[i];
            // Several last P1 actions in the clear are area fillers during the final cast.
            // The same actor can select its single-target attack while Fatebreaker is alone.
            if (finalTarget?.Casting.ActionId == 40128 && IsAreaFiller(input) && !used.Contains(input.Seat) &&
                world.Party.Get(input.Seat) is { } actor && models.TryGetValue(actor, out var model) && !model.Faulted &&
                transport.TryBind(finalTarget, out var attackTarget) && attackTarget != null)
            {
                bool weave = input.Action == 16468;
                var replacement = PickFinalAttack(actor, model, attackTarget, finalTarget, candidate =>
                    (candidate.Kind == "ability") != weave);
                if (replacement != null) input = input with { Action = replacement.ActionId, Target = (int)finalTarget.BNpcBaseId };
            }
            if (!preparing && phase == EdenPhase.Fatebreaker && input.TimeMs <= 448 && releasedOpeners.Contains(input.Action))
            {
                due.RemoveAt(i);
                continue;
            }
            // A recorded potion weave can fall inside a fresh-entry hardcast. Keep it through
            // that cast and the next GCD, while leaving other available actions free to run.
            var maxDelayMs = input.MedicineItem == 0 ? 2500 : 7500;
            // Frost locks the party for 16 seconds. The recorded early doses can be taken after thaw.
            if (phase == EdenPhase.Ice && input.TimeMs < 3000 && (input.MedicineItem != 0 || FreshUsurperPractice && input.Action == 16534)) maxDelayMs = 20000;
            // Ice doses can move to thaw. Preserve the following P4 dose through its real recast.
            if (phase == EdenPhase.Both && input.MedicineItem != 0) maxDelayMs = 23000;
            // A delayed burst GCD can push the first sign past the ordinary retry window.
            // Keep the signs and their finisher in order; each still requires its own recast.
            if (input.Seat == PartyRole.MeleeDpsA && IsNinjutsuInput(input.Action)) maxDelayMs = 4500;
            // TCJ can be delayed by a previous mudra. Give its actual earned finishers one more
            // GCD to weave; both still require their original resource, target and cooldown.
            if (phase == EdenPhase.Usurper && input.Seat == PartyRole.MeleeDpsA && input.Action is 16489 or 36961) maxDelayMs = 5500;
            if (phase == EdenPhase.Usurper && input.Seat == PartyRole.MeleeDpsA && input.Action == 36960) maxDelayMs = 12000;
            // P2 opens with carried burst resources. A previous GCD can occupy the recorded weave
            // for more than the ordinary retry window, so preserve these high-value buttons long
            // enough for the shared job model to release them after that lock clears.
            if (phase == EdenPhase.Usurper && input.Seat == PartyRole.MeleeDpsB && input.Action is 36969 or 24399 or 24390) maxDelayMs = 5500;
            if (phase == EdenPhase.Usurper && input.Seat == PartyRole.CasterDps && input.Action is 25858 or 25856) maxDelayMs = 5500;
            if (phase == EdenPhase.Usurper && input.Seat == PartyRole.PhysRangedDps && input.Action is 15990 or 16007 or 16009) maxDelayMs = 5500;
            // The cleared pull sows in untargetable windows in P1, P2, Ice and P4. A different
            // route can interrupt its five-second cast. Retire the retry when attacks resume.
            if (phase is EdenPhase.Usurper or EdenPhase.Both or EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsB && input.Action is 24398 or 24385 or 24394)
                maxDelayMs = 5500;
            if (phase is EdenPhase.Oracle or EdenPhase.Both && input.Seat == PartyRole.MeleeDpsB && input.Action == 24394)
                maxDelayMs = 15000;
            if (phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora)
            {
                // A delayed dance still has fifteen seconds to finish its own steps. Similarly,
                // Plentiful Harvest may have to wait for the preceding Communio to release.
                if (input.Seat == PartyRole.PhysRangedDps && input.Action is >= 15999 and <= 16002 or 16192 or 16196 ||
                    input.Seat == PartyRole.MainTank && input.Action == 36932) maxDelayMs = 5500;
                if (input.Seat == PartyRole.MeleeDpsB && input.Action == 24385) maxDelayMs = 13000;
            }
            if (input.Action == 24387 && encounter.DamageTargets.Count == 0) maxDelayMs = int.MaxValue;
            if (phase == EdenPhase.Pandora && encounter is FruEncounterScenario { StartingPhase: not EdenPhase.Pandora } &&
                input.Action is 16472 or 36932 or 7436 or 37012 or 24405 or 24385 or 7520 or 36957 or 36960 or 16011 or 25792)
                maxDelayMs = 32000;
            // Fresh Pandora needs Dokumori's forty Ninki before its first Bunshin. Keep
            // later Bunshins long enough for the actual ninety-second recast to return.
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsA && input.Action is 16493 or 25774 or 36960)
                maxDelayMs = 14000;
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsA && input.Action == 3566) maxDelayMs = 8500;
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.ShieldHealer && input.Action == 188) maxDelayMs = 4500;
            if (phase == EdenPhase.Ice && FreshUsurperPractice && input.Action == 3571) maxDelayMs = 6500;
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.OffTank && input.Action is 16459 or 36922) maxDelayMs = 6000;
            if (phase == EdenPhase.Pandora && input.Action == 16532 && input.TimeMs < 1000) maxDelayMs = 6500;
            if (phase == EdenPhase.Pandora && input.Action == 16535 && world.Party.Get(input.Seat) is { } healerWithLily &&
                models.TryGetValue(healerWithLily, out var lilyModel) && lilyModel.Resource("BLOOD_LILY") == 3) maxDelayMs = 6000;
            bool expired = elapsedMs - input.TimeMs > maxDelayMs;
            // A late ordinary attack must yield its GCD to a scheduled heal, dance, mudra or limit break.
            if (!expired && phase == EdenPhase.Pandora && elapsedMs - input.TimeMs > 500 && IsPandoraFiller(input) &&
                inputs.Skip(cursor).TakeWhile(next => next.TimeMs < elapsedMs + 650).Any(next => next.Seat == input.Seat &&
                    !IsPandoraFiller(next) && (next.Action is 4241 or 4243 || IsNinjutsuInput(next.Action) ||
                        Natives.Data.Action(next.Action)?.ActionCategory is 2 or 3))) expired = true;
            if (!expired && (used.Contains(input.Seat) || !TryInput(input, now))) { i++; continue; }
            if (!expired) used.Add(input.Seat);
            due.RemoveAt(i);
            if (ObserveRecordedInput != null && world.Party.Get(input.Seat) is { } member)
                ObserveRecordedInput(input, models.GetValueOrDefault(member), !expired);
        }
        // The final Pandora burst still fits a third Presence if the first two use their
        // actual recasts. Recorded healing and mitigations had priority above.
        if (phase == EdenPhase.Pandora && (checkOpenGcd || finalTarget != null) && !used.Contains(PartyRole.RegenHealer) &&
            world.Party.Get(PartyRole.RegenHealer) is SimPartyNpc { AiEnabled: true } mage && models.TryGetValue(mage, out var spells) &&
            !spells.Faulted && spells.Resource("SACRED_SIGHT") == 0 && spells.Actions(136).Any(a => a.Ready && a.ActionId == 136))
        {
            var presence = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, 136, -3, 0);
            if (TryInput(presence, now)) { used.Add(presence.Seat); ObserveRecordedInput?.Invoke(presence, spells, true); }
        }
        if ((checkOpenGcd || finalTarget != null) && phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora &&
            TrySpendShroud(openTargets, inputs, used, elapsedMs, now)) used.Add(PartyRole.MeleeDpsB);
        if (checkOpenGcd)
        {
            nextOpenGcd = now + (phase == EdenPhase.Pandora ? .10f : .24f);
            FillOpenGcd(openTargets, inputs, used, elapsedMs, now);
        }
        if (finalTarget != null && transport.TryBind(finalTarget, out var original) && original != null)
        {
            foreach (var (seat, actor) in world.Party.FilledSlots())
            {
                if (used.Contains(seat) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                    !models.TryGetValue(actor, out var model) || model.Faulted || PendingInputReservesSlot(seat, model)) continue;
                var upcoming = inputs.Skip(cursor).TakeWhile(r => r.TimeMs - elapsedMs < 6000).Where(r => r.Seat == seat).ToArray();
                if (phase == EdenPhase.Ice && FreshUsurperPractice && seat is PartyRole.RegenHealer or PartyRole.OffTank &&
                    upcoming.All(r => r.TimeMs >= elapsedMs + 700))
                {
                    uint weave = seat == PartyRole.RegenHealer ? 3571u : 16461u;
                    if (model.Actions(weave).Any(a => a.Ready))
                    {
                        var extra = new FruPartyProfile.Input((int)elapsedMs, seat, weave, (int)finalTarget.BNpcBaseId, 0);
                        if (TryInput(extra, now)) { ObserveRecordedInput?.Invoke(extra, model, true); continue; }
                    }
                }
                if (phase == EdenPhase.Ice && FreshUsurperPractice && seat == PartyRole.OffTank && model.Actions(36922).Any(skill => skill.Ready) &&
                    upcoming.All(r => r.TimeMs >= elapsedMs + 700))
                {
                    var honor = new FruPartyProfile.Input((int)elapsedMs, seat, 36922, (int)finalTarget.BNpcBaseId, 0);
                    if (TryInput(honor, now)) { ObserveRecordedInput?.Invoke(honor, model, true); continue; }
                }
                var action = PickFinalAttack(actor, model, original, finalTarget, candidate => upcoming.Any(r =>
                {
                    bool nextGcd = r.MedicineItem == 0 && Natives.Data.Action(r.Action)?.ActionCategory is 2 or 3;
                    float lockSeconds = candidate.Kind == "ability" ? .7f : nextGcd ? candidate.RecastSeconds : MathF.Max(.7f, candidate.CastSeconds);
                    return elapsedMs + 1000 * lockSeconds > r.TimeMs;
                }));
                if (action == null) continue;
                var fill = new FruPartyProfile.Input((int)elapsedMs, seat, action.ActionId, (int)finalTarget.BNpcBaseId, 0);
                if (TryInput(fill, now)) ObserveRecordedInput?.Invoke(fill, model, true);
            }
        }
    }

    private void FillOpenGcd(IReadOnlyList<SimEnemy> enemies, IReadOnlyList<FruPartyProfile.Input> inputs, HashSet<PartyRole> used, float elapsedMs, float now)
    {
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            bool automatic = actor is SimPartyNpc { AiEnabled: true } || phase is EdenPhase.Ice or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && actor is SimPlayer &&
                DebugBotControl.Enabled && RequestPlayerInput != null && world.Party.IsBotDriven(actor);
            if (phase == EdenPhase.Oracle && actor.Proxy?.ClassJob == 19) continue;
            if (!automatic || used.Contains(seat) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                !models.TryGetValue(actor, out var model) || model.Faulted || PendingInputReservesSlot(seat, model)) continue;
            var upcoming = inputs.Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 4500).Where(r => r.Seat == seat).ToArray();
            if ((phase == EdenPhase.Usurper && elapsedMs >= 160000 || phase == EdenPhase.Ice && FreshUsurperPractice && elapsedMs >= 33000) &&
                seat == PartyRole.OffTank && upcoming.All(r => r.TimeMs >= elapsedMs + 750))
            {
                var button = new uint[] { 20, 36922, 36921 }.FirstOrDefault(id => model.Actions(id).Any(s => s.Ready));
                if (button != 0)
                {
                    var burstTarget = phase == EdenPhase.Ice ? FruIceSequence.LightForSeat(seat, enemies) ??
                        enemies.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil) : enemies[0];
                    if (burstTarget == null) continue;
                    var extra = new FruPartyProfile.Input((int)elapsedMs, seat, button, button == 20 ? -((int)seat + 1) : (int)burstTarget.BNpcBaseId, 0);
                    if (TryInput(extra, now)) { ObserveRecordedInput?.Invoke(extra, model, true); continue; }
                }
            }
            if ((phase is EdenPhase.Both or EdenPhase.Pandora || phase == EdenPhase.Oracle && seat == PartyRole.MeleeDpsB) &&
                upcoming.All(r => r.TimeMs >= elapsedMs + (phase == EdenPhase.Pandora && seat == PartyRole.MeleeDpsA ? 700 : 850)) &&
                TrySpendOverflow(seat, actor, model, enemies, upcoming, elapsedMs, now)) continue;
            var reserved = phase == EdenPhase.Pandora ? upcoming.Where(r => !IsPandoraFiller(r)).ToArray() : upcoming;
            if (upcoming.Any(r => r.TimeMs < elapsedMs + 750) || reserved.Any(r => r.TimeMs < elapsedMs + 2500 &&
                (r.Action is 4241 or 4243 || Natives.Data.Action(r.Action)?.ActionCategory is 2 or 3))) continue;
            uint[] choices = actor.Proxy?.ClassJob switch
            {
                32 => phase == EdenPhase.Ice ? [3632, 3623, 3617, 3624] : [3632, 3623, 3617],
                19 => phase == EdenPhase.Ice ? [36919, 36918, 16460, 3539, 15, 9, 7384] : [3539, 15, 9],
                39 when model.Resource("ENSHROUDED") == 0 && model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 => [24375, 24374, 24373],
                30 when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 => phase == EdenPhase.Ice ? [25778, 2255, 2242, 2240, 2247] : [2255, 2242, 2240],
                35 => [37004],
                38 when model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0 => [15992, 15991, 15990, 15989],
                24 when model.Resource("MANA") >= 4500 => [25859],
                28 when model.Resource("MANA") >= 4500 => [25865],
                _ => []
            };
            var enemy = phase == EdenPhase.Ice ? FruIceSequence.LightForSeat(seat, enemies) ??
                enemies.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil) : phase == EdenPhase.Both
                ? enemies.OrderByDescending(e => e.Health).First() : enemies[0];
            if (enemy == null) continue;
            var range = Vector3.Distance(actor.Position, enemy.Position) - actor.HitboxRadius - enemy.HitboxRadius;
            foreach (var id in choices)
            {
                if (Metadata(actor, id) is not { CanTargetHostile: true } row || row.EffectiveRange < range) continue;
                var skill = model.Actions(id).FirstOrDefault(a => a.Ready && (!a.HasCombo || a.ComboReady));
                if (skill == null || reserved.Any(r => r.TimeMs < elapsedMs + 1000 * (Math.Max(.65f, skill.CastSeconds) + .10f))) continue;
                var fill = new FruPartyProfile.Input((int)elapsedMs, seat, id, (int)enemy.BNpcBaseId, 0);
                if (TryInput(fill, now)) ObserveRecordedInput?.Invoke(fill, model, true);
                break;
            }
        }
    }

    private bool TrySpendShroud(IReadOnlyList<SimEnemy> enemies, IReadOnlyList<FruPartyProfile.Input> inputs,
        HashSet<PartyRole> used, float elapsedMs, float now)
    {
        const PartyRole seat = PartyRole.MeleeDpsB;
        if (used.Contains(seat) ||
            world.Party.Get(seat) is not SimPartyNpc { AiEnabled: true } reaper || !reaper.IsAlive() || reaper.ActionsLocked ||
            reaper.Casting.IsBusy || !models.TryGetValue(reaper, out var model) || model.Faulted) return false;
        var enemy = enemies.OrderBy(e => Vector3.DistanceSquared(e.Position, reaper.Position)).FirstOrDefault();
        if (enemy == null || Vector3.Distance(reaper.Position, enemy.Position) > enemy.HitboxRadius + reaper.HitboxRadius + 3) return false;
        var upcoming = inputs.Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 22000).Where(r => r.Seat == seat).ToArray();
        // Inside an active Pandora Enshroud, the 1.5s weaponskills have their own rhythm.
        // Recorded filler and unavailable spenders already had first refusal this frame.
        // Preserve the actual raid buff, medicine, defensive and movement weaves.
        bool activePandora = phase == EdenPhase.Pandora && model.Resource("ENSHROUDED") > 0;
        bool Reserved(FruPartyProfile.Input r) => phase != EdenPhase.Pandora || r.MedicineItem != 0 ||
            r.Action is 24405 or 24404 or 7549 or 7541 or 7546 or 7548 or 3 ||
            r.Action == 24385 && !activePandora && model.Resource("IMMORTAL_SACRIFICE") > 0 && model.Resource("BLOODSOWN_CIRCLE") == 0;
        if (due.Any(r => r.Seat == seat && Reserved(r)) || upcoming.Any(r => r.TimeMs < elapsedMs + 750 && Reserved(r))) return false;
        uint action;
        if (model.Resource("ENSHROUDED") > 0)
        {
            if (model.Resource("OBLATIO") > 0) action = 36969;
            else if (model.Resource("VOID_SHROUD") >= 2) action = 24399;
            else
            {
                var last = model.Resource("LEMURE_SHROUD") == 1;
                if (!activePandora && upcoming.Any(r => r.TimeMs < elapsedMs + (last ? 2500 : 1500) &&
                    Natives.Data.Action(r.Action)?.ActionCategory is 2 or 3)) return false;
                action = last ? 24398u : model.Resource("ENHANCED_CROSS_REAPING") > 0 ? 24396u : 24395u;
            }
        }
        else
        {
            var shroud = model.Resource("SHROUD");
            bool idealHost = model.Resource("IDEAL_HOST") > 0;
            // A ready Harvest funds the next Enshroud independently. Use the paid cycle
            // first while both can still fit, and spend Ideal Host before it is overwritten.
            bool consecutiveCycles = phase == EdenPhase.Pandora && (idealHost || shroud >= 50 && upcoming.Any(r => r.Action == 24385));
            float reserveUntil = phase == EdenPhase.Pandora ? elapsedMs + 16000 : float.PositiveInfinity;
            bool returnedJoint = phase == EdenPhase.Both && elapsedMs >= 148600;
            if (shroud < 50 && !idealHost || model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0 ||
                !consecutiveCycles && inputs.Skip(cursor).TakeWhile(r => r.TimeMs < reserveUntil).Any(r => r.Seat == seat && r.Action is 24394 or 24385) ||
                phase != EdenPhase.Pandora && !returnedJoint && !upcoming.Any(r => r.TimeMs >= elapsedMs + 8000 && r.TimeMs <= elapsedMs + 12000 && r.Target == enemy.BNpcBaseId)) return false;
            action = 24394;
        }
        var input = new FruPartyProfile.Input((int)elapsedMs, seat, action, action == 24394 ? -((int)seat + 1) : (int)enemy.BNpcBaseId, 0);
        if (!TryInput(input, now)) return false;
        ObserveRecordedInput?.Invoke(input, model, true);
        return true;
    }

    private static bool IsPandoraFiller(FruPartyProfile.Input input) => input.Target == (int)EdenActor.Pandora &&
        input.Action is 2240 or 2242 or 2255 or 3563 or 24373 or 24374 or 24375 or 15989 or 15990;

    private bool PendingInputReservesSlot(PartyRole seat, CombatJobModelBridge model) => due.Any(input =>
        input.Seat == seat && (phase != EdenPhase.Pandora || input.Action switch
        {
            16007 => model.Resource("FEATHER_GAUGE") > 0,
            16009 => model.Resource("THREEFOLD_FAN_DANCE") > 0,
            36985 => model.Resource("DANCE_OF_THE_DAWN_READY") > 0 && model.Resource("ESPRIT_GAUGE") >= 50,
            16535 => model.Resource("BLOOD_LILY") == 3,
            7402 or 36960 => model.Resource("NINKI") >= 50,
            24394 => model.Resource("SHROUD") >= 50 || model.Resource("IDEAL_HOST") > 0,
            _ => true
        }));

    private bool HasPartyBuff(SimCharacter recipient, ushort status, PartyRole source) =>
        world.Party.Get(source) is { } member && recipient.FindStatus(status, member.GameObjectId) != null;

    private bool TrySpendOverflow(PartyRole seat, SimCharacter actor, CombatJobModelBridge model, IReadOnlyList<SimEnemy> enemies,
        FruPartyProfile.Input[] upcoming, float elapsedMs, float now)
    {
        uint[] options;
        if (actor.Proxy?.ClassJob == 38 && model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0)
        {
            if (model.Resource("THREEFOLD_FAN_DANCE") > 0) options = [16009];
            else if (model.Resource("FEATHER_GAUGE") >= (phase == EdenPhase.Pandora && (HasPartyBuff(actor, 1822, PartyRole.PhysRangedDps) || elapsedMs >= 250000) ? 1 : 3)) options = [16007];
            else return false;
        }
        else if (phase == EdenPhase.Pandora && actor.Proxy?.ClassJob == 30 && model.Resource("MUDRA") == 0 &&
            model.Resource("TEN_CHI_JIN") == 0 && model.Resource("NINKI") >= (HasPartyBuff(actor, 1822, PartyRole.PhysRangedDps) ? 50 : 85) &&
            (model.Resource("NINKI") == 100 || !CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 10000).Any(r => r.Seat == seat && r.Action == 16493)))
            options = [36960, 7402];
        else if (phase == EdenPhase.Pandora && actor.Proxy?.ClassJob == 32 &&
            (model.Resource("DARK_ARTS") > 0 || model.Resource("MANA") >= 8500) &&
            !upcoming.Any(r => r.Action is 16470 or 7393))
            options = [16470];
        else if (actor.Proxy?.ClassJob == 39 && model.Resource("SOUL") >= 50 && model.Resource("ENSHROUDED") == 0 &&
            model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 &&
            !upcoming.Any(r => r.Action is 24393 or 24394 || r.Action is 24390 or 24391 && r.TimeMs < elapsedMs + 2500))
            options = [24393, 24390, 24391, 24389];
        else return false;
        foreach (var id in options)
        {
            if (!model.Actions(id).Any(skill => skill.Ready) || Metadata(actor, id) is not { } row) continue;
            var target = enemies.Where(e => Vector3.Distance(actor.Position, e.Position) <= row.EffectiveRange + actor.HitboxRadius + e.HitboxRadius)
                .OrderByDescending(e => e.Health).FirstOrDefault();
            if (target == null) continue;
            var weave = new FruPartyProfile.Input((int)elapsedMs, seat, id, (int)target.BNpcBaseId, 0);
            if (!TryInput(weave, now)) continue;
            ObserveRecordedInput?.Invoke(weave, model, true);
            return true;
        }
        return false;
    }

    private static bool IsAreaFiller(FruPartyProfile.Input input) => input.Action is 3621 or 16468 or 24381 or 16524 or 16525;

    private CombatJobModelAction? PickFinalAttack(SimCharacter actor, CombatJobModelBridge model,
        CombatActorToken original, SimEnemy enemy, Func<CombatJobModelAction, bool> hold)
    {
        var job = CombatJobCatalog.Find(actor.Proxy!.ClassJob)!.Key;
        var gap = Vector3.Distance(actor.Position, enemy.Position) - actor.HitboxRadius - enemy.HitboxRadius;
        return CombatJobActionPolicy.Select(job, model, original, id => Metadata(actor, id), held: candidate =>
            candidate.DamagePotency <= 0 || candidate.Kind == "ability" && candidate.RecastSeconds > 35 &&
                encounter is not FruEncounterScenario { TimeUntilPandoraRelease: > 0 } ||
            Metadata(actor, candidate.ActionId) is not { CanTargetHostile: true } row || row.EffectiveRange < gap || hold(candidate), gcdAware: true);
    }

    private CombatPartyBuffCoordinator? partyBuffs;
    private HashSet<uint> buffStatuses = [];
    private HashSet<uint> enemyStatuses = [];
    private readonly Dictionary<CombatJobModelBridge, long> buffRevisions = [];

    private void SynchronizePartyEffects(float now)
    {
        if (models.Count == 0) return;
        if (partyBuffs == null)
        {
            var first = models.Values.First();
            var catalog = first.PartyBuffCatalog();
            buffStatuses = catalog.GetProperty("buffs").EnumerateArray().Select(r => r.GetProperty("statusId").GetUInt32()).ToHashSet();
            enemyStatuses = catalog.GetProperty("bossStatusIds").EnumerateArray().Select(r => r.GetUInt32()).ToHashSet();
            partyBuffs = new(first.SourceActor.WorldId, first.SourceActor.Generation, buffStatuses, enemyStatuses);
        }
        var owners = new Dictionary<ulong, CombatActorToken>();
        foreach (var (actor, model) in models)
        {
            owners[actor.GameObjectId.Id] = model.SourceActor;
            if (model.Faulted || !actor.IsAlive()) continue;
            var grants = model.ConfirmedGrants().Where(g => buffStatuses.Contains(g.StatusId) ||
                g.Scope == "party" && g.StatusId is 1826 or 1894 or 2707 or 2711 or 2712).ToArray();
            transport.SynchronizePartyEffects(model.SourceActor, grants, id => Metadata(actor, id));
        }
        var observations = new List<CombatPartyBuffObservation>();
        foreach (var actor in world.Party.ActiveMembers().Concat<SimCharacter>(encounter.DamageTargets))
        {
            if (!actor.IsAlive() || !transport.TryBind(actor, out var target) || target == null) continue;
            foreach (var status in actor.ActiveStatuses)
            {
                if (!status.IsActive || !buffStatuses.Contains(status.StatusId) || enemyStatuses.Contains(status.StatusId) != (actor is SimEnemy) ||
                    status.RemainingTime <= 0 || !owners.TryGetValue(status.SourceObject.Id, out var source)) continue;
                observations.Add(new(source, target, status.StatusId, status.Stacks, status.RemainingTime, status.Revision, actor is SimEnemy));
            }
        }
        partyBuffs.Observe(now, observations);
        foreach (var (actor, model) in models)
        {
            if (model.Faulted || !actor.IsAlive() || buffRevisions.TryGetValue(model, out var previous) && previous == partyBuffs.Revision) continue;
            model.SetPartyEffects(partyBuffs.ForRecipient(model.SourceActor, model.Snapshot.GetProperty("time").GetDouble()));
            buffRevisions[model] = partyBuffs.Revision;
        }
    }

    private static bool IsNinjutsuInput(uint action) => action is 2259 or 2261 or 2263 or >= 18805 and <= 18807 or
        >= 2265 and <= 2271 or 16491 or 16492 or 7403 or >= 18873 and <= 18881;

    private bool TryInput(FruPartyProfile.Input input, float now)
    {
        var member = world.Party.Get(input.Seat);
        if (member == null || !member.IsAlive() || member.ActionsLocked || member.Casting.IsBusy || world.Party.IsUsingLimitBreak(member) ||
            member is SimPartyNpc bot && (!bot.AiEnabled || casting.ContainsKey(bot)) ||
            member is SimPlayer && (!DebugBotControl.Enabled || RequestPlayerInput == null || !FruRecordedParty.Matches(input.Seat, member.Proxy?.ClassJob))) return false;
        if (input.Action is 4241 or 4243)
        {
            if (member is not SimPartyNpc || world.Party.LimitBreak.FilledBars != 3 ||
                AnoMech.Core.UserActions.LimitBreakHandler.ActionId(member.Proxy?.ClassJob ?? 0, 3) != input.Action) return false;
            if (input.Action == 4241) return world.Party.UsePartyTankLimitBreakThree(input.Seat);
            var original = encounter.DamageTargets.SingleOrDefault(e => e.BNpcBaseId == input.Target);
            return original != null && encounter.CanApplyPartyDamage(world, member, original, input.Action, world.DamageContext) &&
                world.Party.UseMeleeLimitBreak(input.Seat, original);
        }
        if (phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && input.Action is 125 or 173 or 7523 &&
            world.Party.ActiveMembers().Count() == 8 && encounter.DamageTargets.OrderByDescending(e => e.Health).FirstOrDefault() is { } enemyForRaise)
            input = input with { Action = input.Action switch { 125 => 25859u, 173 => 25865u, _ => 37004u }, Target = (int)enemyForRaise.BNpcBaseId };
        if (phase == EdenPhase.Both && input.Target is (int)EdenActor.JointOracle or (int)EdenActor.JointUsurper &&
            encounter.DamageTargets is { Count: 1 } survivors && survivors[0].BNpcBaseId != input.Target &&
            Metadata(member, input.Action) is { CanTargetHostile: true } && Model(member) is { Faulted: false } attacker &&
            attacker.Actions(input.Action).Any(skill => skill.DamagePotency > 0))
            input = input with { Target = (int)survivors[0].BNpcBaseId };
        SimEnemy? assignedLight = null;
        if (phase == EdenPhase.Ice && input.Target is (int)EdenActor.Light or (int)EdenActor.Veil)
        {
            var targets = encounter.DamageTargets;
            if (input.Target == (int)EdenActor.Light || targets.All(t => t.BNpcBaseId != (uint)EdenActor.Veil))
            {
                assignedLight = FruIceSequence.LightForSeat(input.Seat, targets);
                if (assignedLight != null && input.Seat is PartyRole.RegenHealer or PartyRole.ShieldHealer or PartyRole.PhysRangedDps &&
                    Metadata(member, input.Action) is { CanTargetHostile: true, EffectiveRange: >= 15 } reach)
                    assignedLight = targets.Where(light => light.BNpcBaseId == (uint)EdenActor.Light &&
                        Vector3.Distance(member.Position, light.Position) <= reach.EffectiveRange + member.HitboxRadius + light.HitboxRadius)
                        .OrderByDescending(light => light.Health).ThenBy(light => Vector3.DistanceSquared(member.Position, light.Position)).FirstOrDefault() ?? assignedLight;
                if (assignedLight != null) input = input with { Target = (int)EdenActor.Light };
                else if (targets.Any(enemy => enemy.BNpcBaseId == (uint)EdenActor.Veil)) input = input with { Target = (int)EdenActor.Veil };
            }
        }
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.ShieldHealer && input.Action == 25865 &&
            (now - entered) * 1000 - input.TimeMs > 1000 &&
            PandoraInputs.Skip(cursor).TakeWhile(r => r.TimeMs < (now - entered + 2.5f) * 1000).Concat(due)
                .Any(r => r.Seat == input.Seat && r.Action == 37013 && r.TimeMs > input.TimeMs)) return false;
        var npc = member;
        if (Model(npc) is not { Faulted: false } model) return false;
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.ShieldHealer && input.Action is 167 or 188)
        {
            int flow = (int)model.Resource("AETHERFLOW");
            if (flow == 0 && model.Actions(166).Any(skill => skill.Ready))
            {
                var refill = new FruPartyProfile.Input((int)((now - entered) * 1000), input.Seat, 166, -((int)input.Seat + 1), 0);
                if (TryInput(refill, now)) ObserveRecordedInput?.Invoke(refill, model, true);
                return false;
            }
            if (flow == 1 && input.Action == 167)
            {
                var nextSoil = due.Concat(PandoraInputs.Skip(cursor)).FirstOrDefault(r => r.Seat == input.Seat && r.Action == 188);
                if (nextSoil != null && model.Snapshot.GetProperty("cooldowns").EnumerateArray().Any(cd =>
                    cd.GetProperty("key").GetString() == "cd_AETHERFLOW" && cd.GetProperty("stacks").GetInt32() == 0 &&
                    cd.GetProperty("nextStack").GetDouble() > nextSoil.TimeMs / 1000f - (now - entered))) return false;
            }
        }
        // Whorl cancels outstanding Reaver / Executioner stacks. Both originals are
        // in the same pack after the final Morn Afah, so use the earned cleave first.
        if (phase == EdenPhase.Both && now - entered >= 148.6f && input is { Seat: PartyRole.MeleeDpsB, Action: 24379 } &&
            encounter.DamageTargets.MaxBy(e => e.Health) is { } jointTarget)
        {
            uint followup = model.Resource("EXECUTIONER") > 0 ? 36972u : 24384u;
            if ((model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0) && model.Actions(followup).Any(a => a.Ready))
                input = input with { Action = followup, Target = (int)jointTarget.BNpcBaseId };
        }
        // After the last Morn Afah, the originals only cast their lethal enrages.
        // Both healers can use the remaining GCDs on the living, higher-HP boss.
        if (phase == EdenPhase.Both && input.Seat is PartyRole.RegenHealer or PartyRole.ShieldHealer &&
            input.Action is 37010 or 16534 or 16531 or 185 or 37013 or 37016 &&
            encounter.DamageTargets.Where(e => e.Casting.ActionId is 40245 or 40305).MaxBy(e => e.Health) is { } enraging)
        {
            uint attack = input.Seat == PartyRole.ShieldHealer ? 25865u : model.Actions(16535).Any(skill => skill.Ready) ? 16535u : 25859u;
            input = input with { Action = attack, Target = (int)enraging.BNpcBaseId };
        }
        // The timing of a recorded refresh can drift with movement. Check this healer's
        // DoT on the original before spending another GCD reapplying it.
        if (phase == EdenPhase.Pandora && input.Target == (int)EdenActor.Pandora && input.Action is 25859 or 16532 or 25865 &&
            encounter.DamageTargets.FirstOrDefault() is { } dotBoss && transport.TryBind(dotBoss, out var dotTarget) && dotTarget != null)
        {
            uint dotId = input.Seat == PartyRole.ShieldHealer ? 16540u : 16532u;
            if (model.Actions(dotId).FirstOrDefault(a => a.Ready) is { } dot && dot.OverTime.GetArrayLength() > 0)
            {
                var dotKey = dot.OverTime[0].GetProperty("effect").GetString()!;
                var remaining = model.HostileEffectRemaining(dotKey, dotTarget);
                if (input.Action == 16532 && remaining > 6 && npc.MoveDestination == null)
                    input = input with { Action = 25859 };
                else if (input.Action != dotId && remaining <= 1 && now - entered < 257 &&
                    !due.Any(r => r.Seat == input.Seat && r.Action == dotId) &&
                    !CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < (now - entered + 3) * 1000).Any(r => r.Seat == input.Seat && r.Action == dotId))
                    input = input with { Action = dotId };
            }
        }
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.RegenHealer && input.Action == 16535 &&
            input.Target == (int)EdenActor.Pandora && model.Resource("BLOOD_LILY") < 3)
            input = input with { Action = 25859 };
        // Paradise Lost deals its damage at the helper's release. Spend a ripe Blood
        // Lily on the original, or bloom the last lily while two GCDs still fit.
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.RegenHealer && input.Action == 25859 &&
            encounter.DamageTargets.FirstOrDefault() is { } pandora &&
            (pandora.Casting.ActionId == 40327 || model.Resource("BLOOD_LILY") == 3 &&
                (now - entered > 250 || HasPartyBuff(npc, 1822, PartyRole.PhysRangedDps) && HasPartyBuff(npc, 2599, PartyRole.MeleeDpsB) ||
                 CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < (now - entered + 3) * 1000)
                     .Any(r => r.Seat == PartyRole.RegenHealer && r.Action is 16531 or 16534))))
        {
            if (model.Actions(16535).Any(skill => skill.Ready)) input = input with { Action = 16535 };
            else if (model.Resource("BLOOD_LILY") == 2 && model.Actions(16534).Any(skill => skill.Ready))
                input = input with { Action = 16534, Target = 0 };
        }
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.RegenHealer && input.Target == (int)EdenActor.Pandora)
        {
            if (input.Action == 25859 && model.Resource("SACRED_SIGHT") > 0 && model.Actions(37009).Any(a => a.Ready))
                input = input with { Action = 37009 };
            else if (input.Action == 37009 && model.Resource("SACRED_SIGHT") == 0)
                input = input with { Action = 25859 };
        }
        if (phase == EdenPhase.Pandora && input is { Seat: PartyRole.PhysRangedDps, Target: (int)EdenActor.Pandora } &&
            input.Action is 15989 or 15990 or 15991 or 15992 or 16005)
        {
            // Flourish can arrive before Standard Step's shared recast. Spend the granted
            // Finishing Move in a later filler slot, after any outstanding Last Dance.
            if (model.Resource("LAST_DANCE_READY") > 0 && model.Actions(36983).Any(a => a.Ready))
                input = input with { Action = 36983 };
            else if (model.Resource("FINISHING_MOVE_READY") > 0 && model.Actions(36984).Any(a => a.Ready))
                input = input with { Action = 36984 };
        }
        if (input.MedicineItem != 0)
        {
            if (!model.TryUseEdenMedicine(input.MedicineItem)) return false;
            DiagnosticLog.Info($"[FruMedicine] {input.Seat} item={input.MedicineItem} phase={phase} time={now - entered:F3}");
            return true;
        }
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsB && input.Action is 24394 or 24385)
        {
            if (model.Resource("ENSHROUDED") > 0) return false;
            // Re-entering Enshroud clears Perfectio Parata even if the paid cycle is already available.
            if (input.Action == 24394 && model.Resource("PERFECTIO_PARATA") > 0)
            {
                var finisher = new FruPartyProfile.Input((int)((now - entered) * 1000), input.Seat, 36973, (int)EdenActor.Pandora, 0);
                if (TryInput(finisher, now)) ObserveRecordedInput?.Invoke(finisher, model, true);
                return false;
            }
        }
        // At the final bar a paid Enshroud can leave no time to consume Harvest's
        // Perfectio Occulta. Bloom Harvest on a free GCD before this last cycle.
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsB &&
            encounter is FruEncounterScenario { TimeUntilPandoraRelease: > 0 and < 22 } &&
            model.Resource("ENSHROUDED") == 0 && model.Resource("PERFECTIO_OCCULTA") == 0 &&
            model.Resource("PERFECTIO_PARATA") == 0 && model.Resource("IMMORTAL_SACRIFICE") > 0)
        {
            if (input.Action == 24394 && model.Resource("BLOODSOWN_CIRCLE") == 0) return false;
            if (input.Action is 24373 or 24374 or 24375 or 24378 or 24380 or 24382 or 24383 &&
                model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Actions(24385).Any(a => a.Ready))
                input = input with { Action = 24385 };
        }
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsB && model.Resource("ENSHROUDED") == 0 &&
            (model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0) &&
            input.Action is 24385 or 24394 or 36973 or 24389 or 24390 or 24391 or 24393)
        {
            // A delayed Harvest or another soul spender can erase Gluttony's two GCDs.
            // Keep the recorded request queued while the actual weaponskill takes its GCD.
            bool gallows = model.Resource("ENHANCED_GALLOWS") > 0;
            uint strike = model.Resource("EXECUTIONER") > 0 ? (gallows ? 36971u : 36970u) : (gallows ? 24383u : 24382u);
            var earned = new FruPartyProfile.Input((int)((now - entered) * 1000), input.Seat, strike, (int)EdenActor.Pandora, 0);
            if (TryInput(earned, now)) ObserveRecordedInput?.Invoke(earned, model, true);
            return false;
        }
        // The recorded return still contains Soul Slice and its follow-ups. Enshroud would replace
        // those GCDs and spend the gauge carried into Pandora. Reassess once the joint enrage starts.
        if (phase == EdenPhase.Both && now - entered >= 148.6f && input.Seat == PartyRole.MeleeDpsB && input.Action == 24394 &&
            (encounter.DamageTargets.Sum(target => (long)target.Health) < 2_500_000 ||
             encounter.DamageTargets.All(target => target.Casting.ActionId is not (40245 or 40305)) &&
             CombatInputs().Skip(cursor).Any(next => next.Seat == input.Seat && next.Action == 24380))) return false;
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 39 &&
            (input.Action == 24394 && (phase != EdenPhase.Pandora || model.Resource("IDEAL_HOST") == 0 && model.Resource("SHROUD") < 50) &&
             due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24385) ||
             input.Action is 24395 or 24396 && model.Resource("ENSHROUDED") == 0 &&
             (phase == EdenPhase.Usurper || model.Resource("SHROUD") >= 50 || model.Resource("IDEAL_HOST") > 0) &&
             due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24394))) return false;
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora &&
            npc.Proxy?.ClassJob == 30 && input.Action is 7402 or 36960 && model.Resource("NINKI") < 100 &&
            (due.Any(other => other.Seat == input.Seat && other.Action == 16493) ||
             CombatInputs().Skip(cursor).TakeWhile(other => other.TimeMs <= input.TimeMs + 6000)
                 .Any(other => other.Seat == input.Seat && other.Action == 16493))) return false;
        if (npc is SimPartyNpc && npc.Proxy?.ClassJob == 30 &&
            due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && IsNinjutsuInput(prior.Action))) return false;
        // Retail records later mudras as 18805-7. The original job model accepts
        // Ten/Chi/Jin on the same buttons and validates the resulting sequence.
        if (npc is SimPartyNpc && npc.Proxy?.ClassJob == 30 && input.Action is >= 18805 and <= 18807)
        {
            if (model.Resource("TEN_CHI_JIN") != 0 || (model.Resource("MUDRA") == 0 && model.Resource("KASSATSU") == 0)) return false;
            uint button = input.Action switch { 18805 => 2259u, 18806 => 2261u, _ => 2263u };
            input = input with { Action = button };
        }
        if (npc is SimPartyNpc && npc.Proxy?.ClassJob == 38 &&
            (input.Action is >= 15999 and <= 16002 or 16192 or 16196))
        {
            // Each report button is one step of that pull's permutation. This job
            // engine highlights its own ordered steps; earn every step on its GCD.
            bool standard = model.Resource("STANDARD_STEP") > 0;
            bool technical = model.Resource("TECHNICAL_STEP") > 0;
            if (!standard && !technical) return false;
            uint steps = (uint)model.Resource(standard ? "STANDARD_DANCE" : "TECHNICAL_DANCE");
            if (input.Action is 16192 or 16196)
            {
                if (input.Action == 16192 ? !standard || steps != 2 : !technical || steps != 4) return false;
            }
            else
            {
                if (steps >= (standard ? 2u : 4u)) return false;
                input = input with { Action = 15999u + steps };
            }
        }
        // The recorded group was topped here. A different Fall of Faith roll can
        // leave one light party low before the next raidwide and its first bleed tick.
        if (phase == EdenPhase.Fatebreaker && input is { Seat: PartyRole.RegenHealer, Action: 25859, TimeMs: 119226 } &&
            npc is SimPartyNpc && world.Party.ActiveMembers().Count(m => m.Health * 4UL < m.MaxHealth * 3UL &&
                Vector3.DistanceSquared(npc.Position, m.Position) <= 20 * 20) >= 2 &&
            model.Actions(37010).Any(skill => skill.Ready))
            input = input with { Action = 37010, Target = 0 };
        if (phase is EdenPhase.Usurper or EdenPhase.Ice or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora &&
            npc.Proxy?.ClassJob == 35 && input.Target > 0 && IsRedMageAttackGcd(input.Action) &&
            (assignedLight ?? encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } attackTarget)
        {
            var chosen = RedMageAttack(npc, attackTarget, model, input.Action, now);
            if (chosen == null) return false;
            input = input with { Action = chosen.ActionId };
        }
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora &&
            npc.Proxy?.ClassJob == 38 && input.Target > 0 && input.Action is 15989 or 15990 && model.Resource("ESPRIT_GAUGE") >= 80 &&
            model.Actions(16005).Any(skill => skill.Ready)) input = input with { Action = 16005 };
        if (phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 38 && input.Target > 0 &&
            input.Action is 15989 or 15990 or 15991 or 15992 or 16005 && model.Resource("ESPRIT_GAUGE") >= (phase == EdenPhase.Pandora && HasPartyBuff(npc, 1822, PartyRole.PhysRangedDps) ? 50 : 85))
        {
            uint dance = model.Resource("DANCE_OF_THE_DAWN_READY") > 0 ? 36985u : 16005u;
            if (model.Actions(dance).Any(skill => skill.Ready)) input = input with { Action = dance };
        }
        if (phase is EdenPhase.Oracle or EdenPhase.Pandora && npc.Proxy?.ClassJob == 38 && input.Target > 0 && input.Action is 15989 or 15990)
        {
            uint proc = input.Action == 15989 ? 15991u : 15992u;
            if (model.Actions(proc).Any(skill => skill.Ready)) input = input with { Action = proc };
        }
        if ((phase is EdenPhase.Oracle or EdenPhase.Pandora || phase == EdenPhase.Ice && FreshUsurperPractice) && npc.Proxy?.ClassJob == 30 && input.Target > 0 && input.Action is 2240 or 2242 or 2255 &&
            model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 && model.Actions(25778).Any(skill => skill.Ready))
            input = input with { Action = 25778 };
        if ((phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora || phase == EdenPhase.Ice && FreshUsurperPractice) && npc.Proxy?.ClassJob == 39 && input.Target > 0 && model.Resource("ENSHROUDED") == 0 &&
            input.Action is 24373 or 24374 or 24375 or 24380 or 24382 or 24383 or 24395 or 24396 or 24398 or 36970 or 36971)
        {
            bool gallows = model.Resource("ENHANCED_GALLOWS") > 0;
            uint earned = model.Resource("EXECUTIONER") > 0 ? (gallows ? 36971u : 36970u) :
                model.Resource("SOUL_REAVER") > 0 ? (gallows ? 24383u : 24382u) : 0u;
            if (earned != 0 && model.Actions(earned).Any(skill => skill.Ready)) input = input with { Action = earned };
        }
        // Refresh the original target before a generic combo slot is converted to Soul Slice.
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsB && input.Target == (int)EdenActor.Pandora &&
            input.Action is 24373 or 24374 or 24375 or 24380 or 24395 or 24396 &&
            model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 &&
            encounter is not FruEncounterScenario { TimeUntilPandoraRelease: >= 0 and < 9 } &&
            encounter.DamageTargets.FirstOrDefault() is { } pandoraTarget && transport.TryBind(pandoraTarget, out var markTarget) && markTarget != null &&
            model.HostileEffectRemaining("DEATHS_DESIGN", markTarget) < (model.Resource("ENSHROUDED") > 0 ? 2.5 : 6) && model.Actions(24378).Any(a => a.Ready))
            input = input with { Action = 24378 };
        if ((phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora || phase == EdenPhase.Ice && FreshUsurperPractice) && npc.Proxy?.ClassJob == 39 && input.Target > 0 &&
            input.Action is 24373 or 24374 or 24375 && model.Resource("ENSHROUDED") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0)
        {
            if (model.Resource("PERFECTIO_PARATA") > 0 && model.Actions(36973).Any(a => a.Ready)) input = input with { Action = 36973 };
            else if (model.Resource("SOUL") <= 50 && model.Actions(24380).Any(a => a.Ready)) input = input with { Action = 24380 };
        }
        if (phase == EdenPhase.Pandora && npc.Proxy?.ClassJob == 39 && input.Target == (int)EdenActor.Pandora)
        {
            // Never overwrite two fresh Executioner stacks with a Death's Design refresh
            // that can wait until after both weaponskills. Keep a genuinely expiring mark.
            if (input.Action == 24378 && (model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0) &&
                encounter.DamageTargets.FirstOrDefault() is { } boss && transport.TryBind(boss, out var marked) && marked != null &&
                model.HostileEffectRemaining("DEATHS_DESIGN", marked) > 6)
            {
                bool gallows = model.Resource("ENHANCED_GALLOWS") > 0;
                uint followup = model.Resource("EXECUTIONER") > 0 ? (gallows ? 36971u : 36970u) : (gallows ? 24383u : 24382u);
                if (model.Actions(followup).Any(action => action.Ready)) input = input with { Action = followup };
            }
            if (input.Action is 24390 or 24391 or 24389 && model.Resource("EXECUTIONER") == 0 &&
                model.Resource("SOUL_REAVER") == 0 && model.Actions(24393).Any(action => action.Ready))
                input = input with { Action = 24393 };
        }
        // A simulated partner can generate less Esprit than the recorded Dancer. Use
        // Technical Finish's earned Tillana to fund the next spender on this GCD.
        if (phase == EdenPhase.Pandora && encounter is FruEncounterScenario { StartingPhase: not EdenPhase.Pandora } &&
            input is { Seat: PartyRole.PhysRangedDps, Target: (int)EdenActor.Pandora, Action: 36985 or 16005 } &&
            model.Resource("ESPRIT_GAUGE") < 50 && model.Actions(25790).Any(a => a.Ready))
            input = input with { Action = 25790 };
        // Tillana gives 50 Esprit. Spend the current gauge first, then use its
        // still-active grant in the next filler slot once that 50 will fit.
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.PhysRangedDps && input.Target == (int)EdenActor.Pandora &&
            input.Action is 25790 or 15989 or 15990 or 15991 or 15992 or 16005 &&
            (model.Resource("FLOURISHING_FINISH") > 0 || model.Resource("ESPRIT_GAUGE") >= 80))
        {
            uint dance = model.Resource("ESPRIT_GAUGE") <= 50 ? 25790u :
                model.Resource("DANCE_OF_THE_DAWN_READY") > 0 ? 36985u : 16005u;
            if (model.Actions(dance).Any(a => a.Ready)) input = input with { Action = dance };
        }
        if (phase == EdenPhase.Pandora && input.Target == (int)EdenActor.Pandora)
        {
            input = input with { Action = PandoraComboButton(input.Action, model) };
            if (input.Seat == PartyRole.PhysRangedDps && input.Action is 15989 or 15990 &&
                encounter is FruEncounterScenario { StartingPhase: EdenPhase.Pandora })
            {
                // A fresh dance partner has no inherited gauge. Choose the earned proc
                // after recorded replacements have resolved to an actual combo button.
                if (model.Actions(15992).Any(skill => skill.Ready)) input = input with { Action = 15992 };
                else if (model.Actions(15991).Any(skill => skill.Ready)) input = input with { Action = 15991 };
            }
            if (input.Action is 3617 or 3623 or 3632 && model.Resource("DELIRIUM") == 0 &&
                model.Resource("BLOOD_GAUGE") >= (encounter is FruEncounterScenario { TimeUntilPandoraRelease: > 0 } ? 50 : 80) &&
                model.Actions(7392).Any(skill => skill.Ready)) input = input with { Action = 7392 };
        }
        var choices = model.Actions(input.Action);
        var action = choices.FirstOrDefault(a => a.Ready);
        if (action == null && input.Target > 0 && choices.Any(a => a.Availability.GetProperty("status").GetProperty("unavailableReasons")
            .EnumerateArray().Any(reason => reason.GetString() == "skill requirements not satisfied")))
        {
            // A different proc roll can remove a recorded GCD. Substitute an available
            // proc or combo on the same original target while leaving all planned weaves intact.
            uint[] alternatives = (npc.Proxy?.ClassJob, input.Action) switch
            {
                (35, 7510 or 7511 or 37006) => model.Resource("WHITE_MANA") < model.Resource("BLACK_MANA")
                    ? [7511, 7510, 37004] : [7510, 7511, 37004],
                (38, 16005 or 15991 or 15992 or 36983 or 36984) => [15992, 15991, 15990, 15989],
                _ => []
            };
            foreach (var candidate in alternatives)
            {
                if (candidate == input.Action) continue;
                action = model.Actions(candidate).FirstOrDefault(a => a.Ready && (!a.HasCombo || a.ComboReady));
                if (action != null) { input = input with { Action = candidate }; break; }
            }
        }
        if (phase is EdenPhase.Usurper or EdenPhase.Ice or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 39 && input.Target > 0 &&
            ReaperAttack(model, input.Action, action) is { } reaper)
        {
            action = reaper;
            input = input with { Action = reaper.ActionId };
        }
        if ((phase is EdenPhase.Usurper or EdenPhase.Ice || phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 39) &&
            input.Target > 0 && now - entered >= input.TimeMs / 1000f + .45f &&
            (assignedLight ?? encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } originalEnemy &&
            ReplacementWeaponskill(npc, originalEnemy, model, input.Action, action, now) is { } replacement)
        {
            action = replacement;
            input = input with { Action = replacement.ActionId };
        }
        bool resumePaladinCombo = phase == EdenPhase.Usurper && input.TimeMs >= 160000 && input.Target == (int)EdenActor.Usurper ||
            phase == EdenPhase.Oracle && input.TimeMs <= 16000 && input.Target == (int)EdenActor.Oracle ||
            phase == EdenPhase.Both && input.TimeMs <= 20000 && input.Target is (int)EdenActor.JointUsurper or (int)EdenActor.JointOracle ||
            phase == EdenPhase.Pandora && input.TimeMs is >= 86000 and <= 94000 && input.Target == (int)EdenActor.Pandora;
        bool pandoraSword = phase == EdenPhase.Pandora && npc.Proxy?.ClassJob == 19 && input.Target == (int)EdenActor.Pandora &&
            input.Action is 9 or 15 or 3539 or 7384 or 16460 or 36918 or 36919 or 16459 or 25748 or 25749 or 25750;
        bool bladeSlot = phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && input.Target > 0 &&
            npc.Proxy?.ClassJob == 19 && input.Action is 9 or 15 or 3539 or 25748 or 25749 or 25750;
        bool lateUsurperSword = phase == EdenPhase.Usurper && input.TimeMs >= 160000 && input.Target == (int)EdenActor.Usurper &&
            npc.Proxy?.ClassJob == 19 && input.Action is 9 or 15 or 3539 or 16460 or 36918 or 36919 or 7384;
        bool iceSword = phase == EdenPhase.Ice && FreshUsurperPractice && input.Target is (int)EdenActor.Light or (int)EdenActor.Veil &&
            npc.Proxy?.ClassJob == 19 && input.Action is 9 or 15 or 3539 or 7384 or 16460 or 36918 or 36919 or 25748 or 25749 or 25750;
        if ((lateUsurperSword || iceSword || pandoraSword && model.Resource("CONFITEOR_READY") > 0) && model.Actions(16459).FirstOrDefault(s => s.Ready) is { } confiteor)
        {
            action = confiteor;
            input = input with { Action = confiteor.ActionId };
        }
        else if ((bladeSlot || lateUsurperSword || iceSword || pandoraSword) && model.Resource("PLD_CONFITEOR_COMBO_TRACKER") is >= 1 and <= 3 and var step)
        {
            // The basic physical combo breaks an active Confiteor chain. Spend its next
            // spell in this GCD and resume the physical combo in the displaced blade slot.
            uint nextBlade = (uint)(25747 + step);
            action = model.Actions(nextBlade).FirstOrDefault(skill => skill.Ready);
            input = input with { Action = nextBlade };
        }
        else if (pandoraSword && input.Action is 9 or 15 or 3539 && model.Resource("PLD_COMBO_TRACKER") == 2)
        {
            // Royal Authority refreshes these grants. Finish the existing chain before renewing it.
            uint button = model.Resource("SEPULCHRE_READY") > 0 ? 36919u : model.Resource("SUPPLICATION_READY") > 0 ? 36918u :
                model.Resource("ATONEMENT_READY") > 0 ? 16460u : model.Resource("DIVINE_MIGHT") > 0 ? 7384u : 3539u;
            if (model.Actions(button).FirstOrDefault(skill => skill.Ready) is { } earned)
            {
                input = input with { Action = button };
                action = earned;
            }
        }
        else if (iceSword && model.Actions(3538).FirstOrDefault(skill => skill.Ready) is { } goring)
        {
            action = goring;
            input = input with { Action = goring.ActionId };
        }
        else if (npc.Proxy?.ClassJob == 19 &&
            (iceSword || resumePaladinCombo && input.Action is 9 or 15 or 3539 or 16460 or 36918 or 36919 ||
             bladeSlot && input.Action is 25748 or 25749 or 25750 || phase == EdenPhase.Ice && action == null &&
             input.Action is 16459 or 25748 or 25749 or 25750 or 16460 or 36918 or 36919) &&
            (assignedLight ?? encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == input.Target)) is { } returnedBoss)
        {
            var gap = Vector3.Distance(npc.Position, returnedBoss.Position) - npc.HitboxRadius - returnedBoss.HitboxRadius;
            uint[] buttons = phase == EdenPhase.Ice ? [36919, 36918, 16460, 3539, 15, 9, 7384] : [36919, 36918, 16460, 3539, 15, 9];
            foreach (var id in buttons)
            {
                if (Metadata(npc, id) is not { } weapon || weapon.EffectiveRange < gap) continue;
                if (model.Actions(id).FirstOrDefault(skill => skill.Ready && (!skill.HasCombo || skill.ComboReady)) is not { } next) continue;
                input = input with { Action = id }; action = next; break;
            }
        }
        if (action == null) return false;
        // The original finishes its cast before the lethal helper. A moving or hardcasting
        // Scholar can still land Ruin II while the final Broil would arrive after release.
        if (phase == EdenPhase.Pandora && input.Action == 25865 && action.CastSeconds > 0 &&
            encounter is FruEncounterScenario { TimeUntilPandoraRelease: { } remainingTime } &&
            remainingTime > .7f && remainingTime < action.CastSeconds + .45f &&
            model.Actions(17870).FirstOrDefault(a => a.Ready) is { } lastRuin)
        {
            action = lastRuin;
            input = input with { Action = lastRuin.ActionId };
        }
        if ((phase == EdenPhase.Pandora || phase == EdenPhase.Ice && FreshUsurperPractice) && input.Action is 25859 or 25865 && action.CastSeconds > 0 && npc.MoveDestination != null &&
            (retriedCasts.Contains(input) || !CanPauseForCast(npc, now, action.CastSeconds)))
        {
            var elapsed = (int)((now - entered) * 1000);
            if (model.Actions(7561).Any(skill => skill.Ready) && !due.Any(r => r.Seat == input.Seat && r.Action == 7561) &&
                !CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < elapsed + 40000).Any(r => r.Seat == input.Seat && r.Action == 7561))
            {
                var swift = new FruPartyProfile.Input(elapsed, input.Seat, 7561, -((int)input.Seat + 1), 0);
                if (TryInput(swift, now)) { ObserveRecordedInput?.Invoke(swift, model, true); return false; }
            }
            if (input.Action == 25865 && model.Actions(17870).FirstOrDefault(skill => skill.Ready) is { } ruin)
            {
                input = input with { Action = ruin.ActionId };
                action = ruin;
            }
        }
        if (Metadata(npc, input.Action) is not { } row || action.CastSeconds > 0 && npc.MoveDestination != null &&
            !CanPauseForCast(npc, now, action.CastSeconds)) return false;
        // When the earlier Death's Design GCD is delayed, Gluttony must wait for it.
        // Reversing these two recorded inputs cancels both real Executioner stacks.
        if (input.Action == 24393 && npc is SimPartyNpc && npc.Proxy?.ClassJob == 39 &&
            due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24378)) return false;
        // The recorded cast has no actor target for these fields. Choose a real location from the
        // current formation; the job engine checks range, resources and each recipient on every tick.
        var groundRule = row.CastType == 7 && input.Target == 0 && npc is SimPartyNpc
            ? CombatGroundEffectRules.Embedded.Placement(model.Snapshot.GetProperty("job").GetString()!, input.Action, 100) : null;
        Vector3? ground = groundRule == null ? null : FieldCentre(npc, groundRule);
        // The report can name the enemy hit by a caster-centred defensive pulse.
        // The actual input is self-targeted; its delayed area query still checks each enemy in range.
        bool selfPulse = input.Action == 7535 && row.CanTargetSelf && !row.CanTargetHostile;
        var target = ground.HasValue || selfPulse ? npc : input.Target < 0 ? world.Party.Get(-input.Target - 1) : input.Target == 0 && row.CanTargetSelf ? npc :
            assignedLight ?? encounter.DamageTargets.Where(e => e.BNpcBaseId == input.Target).OrderBy(e => Vector3.DistanceSquared(npc.Position, e.Position)).FirstOrDefault();
        if (target == null && encounter.CountdownTarget is { } opening && input.Target == opening.BNpcBaseId &&
            encounter.CanPrecast(npc, opening, input.Action, action.CastSeconds)) target = opening;
        // Morn Afah compares live HP. The reference target still owns utility actions and DoTs.
        // Only the automatic player or NPC input can choose another original for a direct attack.
        if (phase == EdenPhase.Both && input.Target is (int)EdenActor.JointUsurper or (int)EdenActor.JointOracle &&
            action.DamagePotency > 0 && !action.OverTime.EnumerateArray().Any() && row.CanTargetHostile)
        {
            var bosses = encounter.DamageTargets;
            if (bosses.Count == 2 && Math.Abs((long)bosses[0].Health - bosses[1].Health) > bosses[0].MaxHealth / 100)
            {
                var higher = bosses[0].Health > bosses[1].Health ? bosses[0] : bosses[1];
                if (Vector3.Distance(npc.Position, higher.Position) <= row.EffectiveRange + npc.HitboxRadius + higher.HitboxRadius)
                    target = higher;
            }
        }
        if (target == null || target.IsAlive() == action.Resurrection || (target != npc && Vector3.Distance(npc.Position, target.Position) >
            row.EffectiveRange + npc.HitboxRadius + target.HitboxRadius) || !transport.TryBind(target, out var token)) return false;
        // Adloquium's cast can have ended before its shield arrives. Recheck on the next
        // input window so Deployment consumes its cooldown only with a real donor shield.
        if (input.Action == 3585 && !transport.HasConfirmedShield(model.SourceActor, token!, 297, 0)) return false;
        if (npc is SimPlayer player)
        {
            if (RequestPlayerInput?.Invoke(input.Action, player, target, action.CastSeconds) != true) return false;
            if (action.CastSeconds > 0 && player.MoveDestination != null) player.TryPauseNavigationForCast(now, action.CastSeconds);
            AcceptedPlayerRequests++;
            return true;
        }
        if (npc is not SimPartyNpc actor) return false;
        var context = world.DamageContext;
        if (target is SimEnemy hostile && !encounter.CanApplyPartyDamage(world, npc, hostile, input.Action, context) &&
            !encounter.CanPrecast(npc, hostile, input.Action, action.CastSeconds)) return false;
        var key = $"fru:{++sequence}";
        try
        {
            if (!Press(npc, target, model, row, action, key, ground: ground.HasValue ? world.Coordinates.ToGlobal(ground.Value) : null)) return false;
            if (action.CastSeconds > 0 && actor.MoveDestination != null) actor.TryPauseNavigationForCast(now, action.CastSeconds);
            casting[actor] = (key, target, context, now + action.CastSeconds, action.Resurrection, actor.Position, input);
            var provokeSource = input.Action == 7533 ? ActionActorSnapshot.Capture(actor) : null;
            var provokeTarget = input.Action == 7533 ? ActionActorSnapshot.Capture(target) : null;
            var sheet = Natives.Data.Action(action.ActionId);
            world.Party.Act(npc, new EnemyAction(action.ActionId)
            {
                Cast = new() { CastSecondsOverride = action.CastSeconds == 0 && sheet?.CastSeconds == 0 ? null : action.CastSeconds, FaceTarget = false },
                CompleteSourceCastAtBarEnd = action.CastSeconds > 0 && sheet is { IsPlayerAction: true, ActionCategory: 2 or 3, CastSeconds: > 0 },
                CanRelease = () => casting.TryGetValue(actor, out var active) && active.Key == key && current() && npc.IsAlive() &&
                    actor.AiEnabled && !npc.ActionsLocked && target.IsAlive() != action.Resurrection && world.DamageContext == context &&
                    (target is not SimEnemy enemy || encounter.CanApplyPartyDamage(world, npc, enemy, action.ActionId, context)),
                PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
                {
                    casting.Remove(actor);
                    if (!Release(npc, target, model, key, input.Action)) return EnemyActionResponseDisposition.Uncertain;
                    if (input.Action == 7533 && actor.Casting.ActionExecutionId is { } execution &&
                        model.TryGetConfirmedStatusSequence(key, out var global))
                    {
                        if (encounter is FruEncounterScenario scenario)
                            scenario.OnNpcProvokeReleased(provokeSource, provokeTarget, context, execution, global);
                        world.SimEvents.Raise(new ActionReleased(ctx.Action, actor, execution, global, world.Events.Elapsed));
                    }
                    return EnemyActionResponseDisposition.Owned;
                })
            }, ground.HasValue ? (CastTarget)ground.Value : target);
            return true;
        }
        catch (InvalidOperationException error) { Cancel(actor); Report(npc, input.Action, error.Message); return false; }
    }

    private static uint PandoraComboButton(uint button, CombatJobModelBridge model) => button switch
    {
        2240 or 2242 or 2255 or 3563 when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 =>
            model.Resource("NIN_COMBO_TRACKER") switch
            {
                1 => 2242, 2 => model.Resource("KAZEMATOI") > 0 ? 2255u : 3563u, _ => 2240
            },
        24373 or 24374 or 24375 => model.Resource("RPR_COMBO") switch { 1 => 24374, 2 => 24375, _ => 24373 },
        15989 or 15990 => model.Resource("CASCADE_COMBO") > 0 ? 15990u : 15989u,
        3617 or 3623 or 3632 => model.Resource("DRK_COMBO_TRACKER") switch { 1 => 3623, 2 => 3632, _ => 3617 },
        _ => button
    };

    private static CombatJobModelAction? ReaperAttack(CombatJobModelBridge model, uint planned, CombatJobModelAction? available)
    {
        bool burstGcd = planned is 24395 or 24396 or 24398 or 24385 or 36973;
        bool burstWeave = planned is 24399 or 36969 or 24390 or 24391 or 24393;
        var lemure = model.Resource("ENSHROUDED") > 0 ? model.Resource("LEMURE_SHROUD") : 0;
        if (lemure > 0 && planned is 24380 or 36970 or 36971 or 24382 or 24383 or 24373 or 24374 or 24375)
            burstGcd = true;
        if (!burstGcd && !burstWeave || planned == 24385 || planned == 24398 && lemure == 1) return null;
        IEnumerable<uint> Choices()
        {
            if (lemure > 0 && burstGcd)
            {
                if (lemure == 1) yield return 24398;
                else yield return model.Resource("ENHANCED_CROSS_REAPING") > 0 ? 24396u : 24395u;
                yield break;
            }
            if (available != null) { yield return planned; yield break; }
            if (burstWeave)
            {
                if (lemure > 0) { yield return 36969; yield return 24399; }
                else if (model.Resource("SOUL") >= 50 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0)
                { yield return 24393; yield return 24390; yield return 24391; yield return 24389; }
                yield break;
            }
            yield return 36973;
            yield return 24385;
            yield return 36970;
            yield return 36971;
            yield return 24382;
            yield return 24383;
            if (model.Resource("SOUL") <= 50) yield return 24380;
            yield return 24375;
            yield return 24374;
            yield return 24373;
        }
        foreach (uint id in Choices())
            if (model.Actions(id).FirstOrDefault(skill => skill.Ready && (!skill.HasCombo || skill.ComboReady)) is { } skill) return skill;
        return null;
    }

    private CombatJobModelAction? ReplacementWeaponskill(SimCharacter npc, SimEnemy enemy, CombatJobModelBridge model,
        uint planned, CombatJobModelAction? available, float now)
    {
        uint[] options = planned switch
        {
            3617 or 3623 or 3632 or 7392 or 36928 or 36929 or 36930 => [36930, 36929, 36928, 7392, 3632, 3623, 3617, 3624],
            2240 or 2242 or 2255 or 25774 or 25778 when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 => [25778, 25774, 2255, 2242, 2240, 2247],
            24380 when phase is EdenPhase.Both or EdenPhase.Pandora || phase == EdenPhase.Ice && FreshUsurperPractice =>
                [36970, 36971, 24382, 24383, 24380, 24375, 24374, 24373, 24388, 24386],
            24373 or 24374 or 24375 or 24382 or 24383 or 24388 or 36970 or 36971 => [36970, 36971, 24382, 24383, 24380, 24375, 24374, 24373, 24388, 24386],
            _ => []
        };
        if (options.Length == 0) return null;
        float gap = Vector3.Distance(npc.Position, enemy.Position) - npc.HitboxRadius - enemy.HitboxRadius;
        if (available != null && (!available.HasCombo || available.ComboReady) && Metadata(npc, planned)?.EffectiveRange >= gap) return null;
        foreach (var id in options)
        {
            if (Metadata(npc, id) is not { CanTargetHostile: true } row || row.EffectiveRange < gap) continue;
            var skill = model.Actions(id).FirstOrDefault(s => s.Ready && (!s.HasCombo || s.ComboReady));
            if (skill == null || (skill.CastSeconds > 0 && npc.MoveDestination != null &&
                npc.CastMoveBudget(now) < MathF.Max(0, skill.CastSeconds - .5f) + .1f)) continue;
            return skill;
        }
        return null;
    }

    private bool CanPauseForCast(SimCharacter member, float now, float castSeconds)
        => (member is SimPartyNpc || member is SimPlayer && DebugBotControl.Enabled && world.Party.IsBotDriven(member)) &&
            member.CastMoveBudget(now) >= MathF.Max(0, castSeconds - .5f) + .1f;

    private static bool IsRedMageAttackGcd(uint action) => action is 7510 or 7511 or >= 7525 and <= 7529 or
        16530 or 25855 or 25856 or 25858 or 37004 or 37006 or >= 45960 and <= 45962;

    // A different kill time can carry three earned stacks into the next boss, or leave the
    // caster short of both colours for the recorded sword combo. Only replace attack GCDs.
    private CombatJobModelAction? RedMageAttack(SimCharacter caster, SimEnemy boss, CombatJobModelBridge model,
        uint planned, float now)
    {
        var white = model.Resource("WHITE_MANA");
        var black = model.Resource("BLACK_MANA");
        var finisher = model.Resource("RDM_FINISHER_COUNTER");
        var sword = model.Resource("RDM_MELEE_COUNTER");
        var swordplay = model.Resource("MAGICKED_SWORDPLAY");
        var range = Vector3.Distance(caster.Position, boss.Position) - caster.HitboxRadius - boss.HitboxRadius;
        IEnumerable<uint> Choices()
        {
            if (finisher == 1) yield return 16530;
            if (finisher == 2) yield return 25858;
            if (model.Resource("MANA_STACKS") == 3) yield return white < black ? 7526u : 7525u;
            uint first = model.Resource("MANAFICATION") > 0 ? 45960u : 7527u;
            if (sword == 1) yield return first + 1;
            if (sword == 2) yield return first + 2;
            if (sword == 0 && CombatJobActionPolicy.CanFundRedMageCombo(white, black, swordplay) &&
                (phase is EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora ||
                 planned is >= 7525 and <= 7529 or >= 45960 and <= 45962 || swordplay > 0 || Math.Min(white, black) >= 80))
                yield return first;
            if (phase == EdenPhase.Pandora)
            {
                if (model.Resource("DUALCAST") > 0 || model.Resource("SWIFTCAST") > 0 || model.Resource("ACCELERATION") > 0)
                    yield return white < black ? 25856u : 25855u;
                if (model.Resource("GRAND_IMPACT_READY") > 0) yield return 37006;
                yield return white < black ? 7511u : 7510u;
                yield return white < black ? 7510u : 7511u;
            }
            if (phase == EdenPhase.Both && (model.Resource("DUALCAST") > 0 || model.Resource("ACCELERATION") > 0))
                yield return white < black ? 25856u : 25855u;
            if (planned is 7510 or 7511 or 25855 or 25856 or 37004 or 37006) yield return planned;
            yield return white < black ? 25856u : 25855u;
            yield return 37006;
            yield return white < black ? 7511u : 7510u;
            yield return white < black ? 7510u : 7511u;
            yield return 37004;
        }
        foreach (var id in Choices().Distinct())
        {
            if (Metadata(caster, id) is not { } row || row.EffectiveRange < range) continue;
            var action = model.Actions(id).FirstOrDefault(skill => skill.Ready);
            if (action == null || id is 25855 or 25856 && action.CastSeconds > 0) continue;
            if (action.CastSeconds > 0 && caster.MoveDestination != null && !CanPauseForCast(caster, now, action.CastSeconds)) continue;
            return action;
        }
        return null;
    }

    private Vector3 FieldCentre(SimCharacter source, CombatGroundEffectRule rule)
    {
        var living = world.Party.AllMembers().Where(m => m.IsAlive()).ToArray();
        var average = living.Aggregate(Vector3.Zero, (sum, member) => sum + member.Position) / living.Length;
        return living.Select(m => m.Position).Prepend(average)
            .Where(point => Vector3.Distance(source.Position, point) <= rule.PlacementRange)
            .OrderByDescending(point => living.Count(m => Vector3.Distance(point, m.Position) <= rule.HealingRadius + m.HitboxRadius))
            .ThenBy(point => Vector3.DistanceSquared(point, average)).First();
    }

    private bool Release(SimCharacter source, SimCharacter target, CombatJobModelBridge model, string key, uint action)
    {
        bool opener = countdownCasts.Remove(key);
        if (!model.CompleteInput(key)) return false;
        if (opener) releasedOpeners.Add(action);
        if (action is 7535 or 7549 or 7560 && model.TryGetConfirmedStatusSequence(key, out _))
        {
            var (status, delay) = action switch { 7535 => ((ushort)1193, .62f), 7549 => ((ushort)1195, .537f), _ => ((ushort)1203, .621f) };
            var eligible = (action == 7535 ? encounter.DamageTargets.Where(b => Vector3.Distance(source.Position, b.Position) <=
                source.HitboxRadius + b.HitboxRadius + 5) : encounter.DamageTargets.Where(b => ReferenceEquals(b, target)))
                .Where(b => encounter.CanApplyPartyDamage(world, source, b, action, world.DamageContext)).ToArray();
            var context = world.DamageContext;
            world.Events.AddUnowned(delay, () =>
            {
                if (disposed || !current() || world.DamageContext != context) return;
                foreach (var enemy in eligible)
                    if (enemy.IsAlive() && encounter.DamageTargets.Contains(enemy)) enemy.AddStatus(status, 15, sourceObject: source.GameObjectId);
            });
        }
        if (action == 7385 && model.TryGetConfirmedStatusSequence(key, out _) && Metadata(source, action) is { } passageRow)
            BeginPassage(source, passageRow.EffectRange);
        if (action is 36920 or 7432 && model.TryGetConfirmedStatusSequence(key, out _) &&
            source.Proxy != null && FruPartyProfile.Instance.TryStats(source.Proxy.ClassJob, out var stats) && transport.TryBind(target, out var shielded))
        {
            var calculated = CombatSourceHealingCalculator.Calculate(action == 36920 ? 1000 : 500, FruPartyProfile.Numeric(stats));
            if (!calculated.Supported || !transport.RegisterEdenPotencyShield(model.SourceActor, shielded!, action, calculated.Baseline))
                Report(source, action, "Potency shield failed its original recipient readback.");
        }
        if (action == 37011 && model.HasConfirmedPlannedInput(key) && Metadata(source, action) is { } caress &&
            !ApplyDivineCaress(source, model, caress.EffectRange))
            Report(source, action, "Divine Caress could not confirm its original party shields.");
        if (action == 3540 && model.TryGetConfirmedStatusSequence(key, out _) && Metadata(source, action) is { } veil &&
            !transport.DeployEdenVeil(model.SourceActor, veil.EffectRange, Guid.NewGuid()))
            Report(source, action, "Divine Veil failed its party shield readback.");
        if (action == 3585 && model.HasConfirmedPlannedInput(key) && transport.TryBind(target, out var donor) &&
            Metadata(source, action) is { } row && !transport.DeployEdenGalvanize(model.SourceActor, donor!, row.EffectRange))
            Report(source, action, "Deployment could not confirm Galvanize and its recipients.");
        return true;
    }

    private void Withdraw(CombatJobModelBridge model, string key)
    {
        countdownCasts.Remove(key);
        inputWindows.Remove(key);
        if (!model.Faulted) model.CancelInput(key);
    }

    private void Cancel(SimPartyNpc npc)
    {
        if (casting.Remove(npc, out var pending)) Withdraw(models[npc], pending.Key);
    }
    public void Dispose()
    {
        if (disposed) return;
        foreach (var npc in casting.Keys.ToArray()) Cancel(npc);
        CancelPlayerCast();
        foreach (var model in models.Values)
        {
            model.ActionConfirmed -= EnqueuePartyAction;
            model.Dispose();
        }
        if (world.PrepareEnemyDamageAbsorption == transport.PrepareEncounterShieldAbsorption)
            world.PrepareEnemyDamageAbsorption = previousAbsorption;
        transport.ClearExactShields();
        world.EnemyDamageConfirmed -= ReceiveEnemyDamage;
        engine.Dispose();
        disposed = true;
    }
}
