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
    private readonly Dictionary<SimPartyNpc, (string Key, SimCharacter Target, DamageEventContext Context, float BarEnd, bool Resurrection, FruPartyProfile.Input Input)> casting = [];
    private readonly Func<SimCharacter, uint, EnemyDamageAbsorption?>? previousAbsorption;
    private readonly CombatPartyResourceRouter partyResources = new();
    private readonly List<CombatJobModelBridge> livingModels = new(8);
    private readonly Dictionary<ulong, CombatActorToken> partyEffectOwners = new(8);
    private readonly List<CombatPartyBuffObservation> partyEffectObservations = [];
    private readonly Dictionary<CombatJobModelBridge, float> lastModelUpdate = [];
    private readonly Dictionary<string, DamageEventContext> inputWindows = [];
    private readonly List<FruPartyProfile.Input> due = [];
    private readonly HashSet<PartyRole> usedSeats = [];
    private readonly List<FruPartyProfile.Input> openGcdInputs = [];
    private readonly Dictionary<uint, float> redMagePlayerRetryAfter = [];
    private float perfectioRetryAfter;
    private bool AssistedReaper(SimCharacter actor) => actor is SimPlayer { Proxy.ClassJob: 39 } &&
        ReferenceEquals(actor, world.Party.Player) && AutomaticPartyInput(actor);
    private bool DeferPerfectio(SimCharacter actor, float now) => now < perfectioRetryAfter && AssistedReaper(actor);
    private float nextAttempt;
    private float usurperEarlyEntryMs;
    private IReadOnlyList<FruPartyProfile.Input>? carriedInputs;
    private float nextOpenGcd;
    private readonly HashSet<FruPartyProfile.Input> retriedCasts = [];
    private (FruPartyProfile.Input Input, ActionActorSnapshot Source, ActionActorSnapshot Target)? pendingFeint;
    private readonly HashSet<string> reported = [];
    private EdenPhase? phase;
    private int cursor;
    private bool preparing;
    private bool triedDowntimeSoulsow;
    private FruPartyProfile.Input? deferredSoulsow;
    private float nextDancePartnerCheck;
    private bool preparedPandora;
    private bool sampledPandoraEntry;
    private bool healedOpeningTank;
    private bool queuedJunctionBarrier;
    private bool queuedCyclonicBlessing;
    private readonly HashSet<string> countdownCasts = [];
    private readonly HashSet<uint> releasedOpeners = [];
    internal Func<uint, SimPlayer, SimCharacter, float, bool>? RequestPlayerInput { get; set; }
    internal Func<uint, SimPlayer, Vector3, float, bool>? RequestPlayerField { get; set; }
    internal Action<CombatResolutionResult>? ObserveSettlement { get; set; }
    internal Action<FruPartyProfile.Input, CombatJobModelBridge?, bool>? ObserveRecordedInput { get; set; }
    internal int AcceptedPlayerRequests { get; private set; }
    // Keep the recorded second two-minute burst for Pandora.
    private static readonly FruPartyProfile.Input[] JointInputs = FruPartyProfile.Instance.Inputs(EdenPhase.Both)
        // Four/four Akh Morn puts two healers in separate stacks. Exchange the early Rapture
        // with the fourth-pulse Glare slot, retaining both actions and their original targets.
        .Select(input => input switch
        {
            { Seat: PartyRole.RegenHealer, Action: 16534, TimeMs: 68232 } => input with { TimeMs = 73219 },
            { Seat: PartyRole.RegenHealer, Action: 25859, TimeMs: 73219 } => input with { TimeMs = 68232 },
            // These consecutive raidwides each consume Galvanize. Shield on regroup,
            // then keep the original post-Afah Concitation for Crystallize Time.
            { Seat: PartyRole.ShieldHealer, Action: 25866, TimeMs: 76303 } => input with { Action = 37013, CastMs = 1464 },
            // The assigned Medica must finish before the first eight-person Morn Afah.
            { Seat: PartyRole.RegenHealer, Action: 37010, TimeMs: 79724 } => input with { TimeMs = 78350 },
            // Both light parties take four pulses before regrouping for Morn Afah. Each
            // real hit on WHM can trigger the assigned bell while both groups are in range.
            { Seat: PartyRole.RegenHealer, Action: 25862, TimeMs: 94609 } => input with { TimeMs = 68100 },
            { Seat: PartyRole.RegenHealer, Action: 28509, TimeMs: 110232 } => input with { TimeMs = 82400 },
            _ => input
        })
        // The healers' Ice doses return during the joint burst. Their P5 doses are
        // over 270s later. Use each owner's recorded item through the normal recast.
        .Concat(FruPartyProfile.Instance.Inputs(EdenPhase.Pandora).Where(r => r.MedicineItem != 0 &&
            r.Seat is PartyRole.ShieldHealer or PartyRole.RegenHealer).Select(r => r with { TimeMs = 30300 }))
        .OrderBy(r => r.TimeMs).ToArray();
    // Fresh P2 has no P1 recasts. Use the available two-minute buffs in its first
    // targetable window and again after Light Rampant. Their actual costs still apply.
    private static readonly FruPartyProfile.Input[] FreshUsurperInputs = FreshUsurperSchedule();
    private static bool IsTwoMinuteBurst(uint action) => action is
        16472 or 36932 or 7436 or 37012 or 24405 or 24385 or 7520 or 36957 or 36960 or 16011 or 25792;

    private static FruPartyProfile.Input[] FreshUsurperSchedule()
    {
        var recorded = FruPartyProfile.Instance.Inputs(EdenPhase.Usurper);
        // Starfall is granted by Devilment for 20s. It follows the source buff even
        // when its recorded weaponskill falls just beyond the raid-buff window.
        var devilment = recorded.Single(r => r.Seat == PartyRole.PhysRangedDps && r.Action == 16011);
        var burst = recorded.Where(r => r.TimeMs is >= 80000 and <= 100000 && IsTwoMinuteBurst(r.Action) ||
            r.Seat == devilment.Seat && r.Action == 25792 && r.TimeMs >= devilment.TimeMs && r.TimeMs - devilment.TimeMs < 20000).ToArray();
        // A fresh Reaper cannot inherit P1's shroud. Plentiful Harvest earns one Enshroud
        // in each targetable window. The second party burst starts as Usurper returns at 160.6s.
        var harvests = burst.Where(r => r.Action == 24385);
        // Open the fresh caster with swordplay. Reserve the DNC and RDM raid buffs
        // for the four crystals after thaw, where the actual recasts permit another use.
        var openingDoses = FruPartyProfile.Instance.Inputs(EdenPhase.Ice).Where(r => r.MedicineItem != 0 &&
            r.Seat is PartyRole.MainTank or PartyRole.OffTank or PartyRole.ShieldHealer or PartyRole.RegenHealer or PartyRole.CasterDps);
        var manafication = recorded.Single(r => r.Seat == PartyRole.CasterDps && r.Action == 7521 && r.TimeMs == 85425);
        return recorded.Except(burst).Where(r => r != manafication).Concat(openingDoses.Select(r => r with { TimeMs = 1800 }))
            .Concat(burst.Select(r => r with { TimeMs = r.TimeMs - 79500 }))
            .Concat(burst.Where(r => r.Seat is not (PartyRole.PhysRangedDps or PartyRole.CasterDps)).Select(r => r with { TimeMs = r.TimeMs + 79000 }))
            .Append(manafication with { TimeMs = 2500 })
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

    private bool FreshUsurperPractice => encounter is FruEncounterScenario { StartingPhase: EdenPhase.Usurper or EdenPhase.Ice };

    private IReadOnlyList<FruPartyProfile.Input> CombatInputs() => phase switch
    {
        EdenPhase.Both => JointInputs,
        EdenPhase.Pandora => PandoraInputs,
        EdenPhase.Usurper when FreshUsurperPractice => FreshUsurperInputs,
        EdenPhase.Ice when FreshUsurperPractice => FreshIceInputs,
        EdenPhase.Usurper when carriedInputs != null => carriedInputs,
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
    // WLXqHARMnBbC7zaT/1: Medicated expires at pull +29.638 on the bard (30 s dose).
    private static readonly FruPartyProfile.Input[] BardPreparation = [.. Preparation,
        new(14638, PartyRole.PhysRangedDps, 0, 0, 0, FruPartyProfile.Instance.Bard.MedicineItem)];
    private float entered, lastUpdate, nextOpeningSpell;
    private long sequence;
    private bool disposed;
    private SimPlayer? steeredPlayer;
    private (IBattleCharaProxy Actor, uint Entity, uint Original, uint Encounter)? playerHealth;

    internal FruPartyProfile.Stats? PlayerGear { get; }
    internal CombatNumericProfile? PlayerNumeric { get; }

    internal FruPartyCombat(SimWorld world, IFruPartyCombatEncounter encounter, Func<bool> current)
    {
        this.world = world;
        this.encounter = encounter;
        this.current = current;
        transport = new(world, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread, () => !disposed && current()) { EdenPartyBarriers = true, EdenSummoner = true, ObserveRegisteredSummonerPet = true, BarrierOrderProfile = CombatBarrierOrderProfile.Party100V1, ScholarPetProfile = OwnedWorldCombatTransport.EdenScholarPets100, QueenProfile = OwnedWorldCombatTransport.EdenQueen100 };
        transport.DamageAdmissionPolicy = (source, target, action, _) =>
            new(target is SimEnemy enemy && encounter.CanApplyPartyDamage(world, source, enemy, action, world.DamageContext)
                ? CombatDamageAdmissionState.Allowed : CombatDamageAdmissionState.Denied,
                "Eden source, target and phase receipt", FruPartyProfile.Version, world.DamageContext);
        world.EnemyDamageConfirmed += ReceiveEnemyDamage;
        previousAbsorption = world.PrepareEnemyDamageAbsorption;
        world.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
        lastUpdate = world.Events.Elapsed;
        EnterCombatPhase(lastUpdate);
        if (world.Party.Player is { Proxy: { Exists: true, Level: 100 } actor } player)
        {
            var profile = FruPartyProfile.Instance;
            PlayerGear = FruDragoonPlayer.Supports(actor.ClassJob, actor.Level) && encounter is FruEncounterScenario ? FruDragoonPlayer.Gear :
                profile.ManualStats(actor.ClassJob);
            if (PlayerGear != null)
            {
                steeredPlayer = player;
                player.PlanSteeredArrival = true;
            }
            PlayerNumeric = PlayerGear == null ? null : FruPartyProfile.Numeric(PlayerGear);
            if (actor.Health > 0 && actor.Health == actor.MaxHealth && PlayerGear?.Hp is { } hp && hp != actor.MaxHealth)
            {
                var original = actor.MaxHealth;
                if (actor.TrySetEdenPlayerMaxHealth(actor.EntityId, original, hp))
                    playerHealth = (actor, actor.EntityId, original, hp);
            }
        }
    }

    internal CombatJobActionMetadata? Metadata(SimCharacter npc, uint action)
    {
        if (data.Action(action) is not { } row) return null;
        var job = npc.Proxy?.ClassJob;
        var range = row.Range < 0 ? job is 23 or 31 or 38 ? CombatAutoAttackProfiles.Find(job.Value)!.Range : 3 : row.Range;
        var attackType = row.AttackType is >= 1 and <= 6 ? row.AttackType : (byte)1;
        return row.Range == range && row.AttackType == attackType ? row : row with { Range = range, AttackType = attackType };
    }

    internal CombatJobModelBridge? Model(SimCharacter npc)
    {
        if (models.TryGetValue(npc, out var previous)) return previous;
        if (npc is not ISimPartyMember member || npc.Proxy is not { Exists: true } proxy || !transport.TryBind(npc, out var source)) return null;
        var profile = FruPartyProfile.Instance;
        if (!profile.TryStats(proxy.ClassJob, out var stats))
        {
            var selected = npc is SimPlayer && proxy.Level == 100 ? profile.ManualStats(proxy.ClassJob) :
                UsesAlternateRotation(npc) ? profile.AlternateStats(proxy.ClassJob) : null;
            if (selected == null) return null;
            stats = selected;
        }
        var job = CombatJobCatalog.Find(proxy.ClassJob)!;
        var numeric = FruPartyProfile.Numeric(stats);
        var hits = world.Stream($"fru100.{member.Role}.hits");
        var heals = world.Stream($"fru100.{member.Role}.heals");
        var ticks = world.Stream($"fru100.{member.Role}.ticks");
        var hot = world.Stream($"fru100.{member.Role}.hot");
        var attributes = new CombatHitAttributes(stats.CriticalHit, stats.DirectHit, stats.Determination, stats.SkillSpeed, stats.SpellSpeed);
        var swings = world.Stream($"fru100.{member.Role}.swings");
        var barrageHits = job.Key == "BRD" ? world.Stream($"fru100.{member.Role}.barrage") : null;
        var petHits = job.Key switch { "DRK" => world.Stream($"fru100.{member.Role}.shadow"), "MCH" => world.Stream($"fru100.{member.Role}.queen"), "SMN" => world.Stream($"fru100.{member.Role}.summoner"), _ => null };
        var dreamHits = job.Key == "NIN" ? world.Stream($"fru100.{member.Role}.dream") : null;
        var weapon = npc is SimPartyNpc || proxy.Level == 100 ? FruPartyProfile.Weapon(stats) : null;
        var settlement = new CombatHitSettlementContext(CombatHitSettlement.Level100, attributes,
            () => CombatHitRolls.Draw(hits.NextDouble), Medicine: stats.MedicineItem == 0 ? null : new CombatMedicineProfile(numeric, attributes, stats.Job, stats.MedicineItem), HealingProfileId: CombatHealingSettlement.Level100,
            HealingRoll: () => CombatHealingRolls.Draw(heals.NextDouble), PeriodicProfileId: CombatPeriodicSettlement.Level100,
            PeriodicDamageRoll: () => CombatHitRolls.Draw(ticks.NextDouble), PeriodicHealingRoll: () => CombatHealingRolls.Draw(hot.NextDouble),
            AutoProfileId: weapon == null ? null : CombatAutoSettlement.Level100,
            AutoRoll: weapon == null ? null : () => CombatHitRolls.Draw(swings.NextDouble),
            PetProfileId: job.Key switch { "DRK" or "MCH" => CombatPetSettlement.Level100, "SMN" => CombatSmnPetSettlement.Level100, _ => null },
            PetRoll: petHits == null ? null : () => CombatHitRolls.Draw(petHits.NextDouble),
            SmnAutoApplicationProfileId: job.Key == "SMN" ? "cn-2026.10.06-smn-auto-application100-v1" : null,
            RecordedSummonerOwner: job.Key == "SMN" ? FruPartyProfile.SummonerOwner : null,
            RecordedShadowOwner: job.Key == "DRK" ? FruPartyProfile.DarkKnightShadowOwner : null,
            RecordedQueenOwner: job.Key == "MCH" ? FruPartyProfile.MachinistQueenOwner : null,
            RecordedEdenWeapon: weapon, BarrageProfileId: barrageHits == null ? null : CombatBarrageSettlement.Level100,
            BarrageRoll: barrageHits == null ? null : () => CombatHitRolls.Draw(barrageHits.NextDouble),
            DreamProfileId: dreamHits == null ? null : CombatDreamSettlement.Level100,
            DreamRoll: dreamHits == null ? null : () => CombatHitRolls.Draw(dreamHits.NextDouble));
        var sessionId = $"fru-{source!.InstanceId:N}";
        var model = new CombatJobModelBridge(engine.Dispatch, transport, id => Metadata(npc, id), result =>
        {
            if (result.State == "applied" && result.FormulaRevision == CombatHealingSettlement.Revision &&
                job.Role == "healer" && result.NativeEmitterEntityId == npc.EntityId && result.SourceEntityId == npc.EntityId &&
                result.HealthBefore > 0 && result.HealthAfter > result.HealthBefore &&
                world.Party.ActiveMembers().FirstOrDefault(target => target.EntityId == result.TargetEntityId) is { PracticeProtected: false } healed &&
                result.HealthBefore * 10UL <= healed.MaxHealth && Natives.Data.Action(result.ActionId) is { } healAction)
                world.Party.LimitBreak.CreditEdenActiveGain(singleTargetHeal: healAction.CastType == CastType.SingleTarget);
            if (phase == EdenPhase.Ice && result.State == "applied" && result.HealthAfter > result.HealthBefore &&
                world.Party.Player is { } playerTarget && result.TargetEntityId == playerTarget.EntityId)
                DiagnosticLog.Info($"[FruParty] Ice {playerTarget.Role} action={result.ActionId} source={result.SourceEntityId:X8} HP={result.HealthBefore}->{result.HealthAfter}");
            ObserveSettlement?.Invoke(result);
            if (result.State is "partial" or "rejected") Report(npc, result.ActionId, result.Reason);
        }, sessionId, job.Key, source, numeric,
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
            roleResistanceProfile: CombatRoleResistance.Profile100,
            sourceRevision: () => engine.SessionRevision(sessionId),
            edenSheltronProfile: job.Key == "PLD" ? CombatJobModelBridge.EdenSheltron : null,
            bardProfile: job.Key == "BRD" ? CombatBardSongPolicy.Level100 : null,
            dsrLeyLinesProfile: job.Key == "BLM" ? CombatDsrLeyLinesRules.Profile100 : null,
            jobRotationProfile: CombatJobActionPolicy.Level100Rotation(job.Key));
        if (job.Key == "DRK") model.EdenFieldEnemies = () => encounter.DamageTargets
            .Select(enemy => transport.TryBind(enemy, out var token) ? token : null).OfType<CombatActorToken>();
        model.InputContextCurrent = key => inputWindows.TryGetValue(key, out var context) && context == world.DamageContext;
        model.SetFriendlyParty(world.Party.AllMembers().Select(member => transport.TryBind(member, out var token) ? token : null)
            .OfType<CombatActorToken>().ToArray());
        model.ActionConfirmed += EnqueuePartyAction;
        models.Add(npc, model);
        if (sampledPandoraEntry && phase == EdenPhase.Pandora) RecordPandoraEntry(npc, model);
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
            if (model.Faulted || !model.HasIncomingReaction(hit.Target)) continue;
            AdvanceModel(actor, model, (float)hit.WorldTime);
            if (!model.Faulted) model.ObserveConfirmedDamage(hit, model.Snapshot.GetProperty("time").GetDouble());
        }
    }

    private void AdvanceModel(SimCharacter actor, CombatJobModelBridge model, float now)
    {
        float elapsed = now - lastModelUpdate.GetValueOrDefault(model, lastUpdate);
        if (elapsed <= 0) return;
        lastModelUpdate[model] = now;
        if (actor is SimPlayer manual && !AutomaticPartyInput(manual) && OwnsAutomaticSwings(manual) &&
            Natives.PlayerInput.IsAutoAttacking && Natives.PlayerInput.AutoAttackTargetId is not 0 and var autoId &&
            encounter.DamageTargets.FirstOrDefault(e => e.GameObjectId.Id == autoId && CombatAttackTarget.Available(e) &&
                encounter.CanApplyPartyDamage(world, manual, e, 7, world.DamageContext)) is { } autoEnemy &&
            transport.TryBind(autoEnemy, out var autoToken) && autoToken != null)
            model.SetAutoTarget(autoToken);
        var swing = actor is SimPartyNpc { AiEnabled: true } ||
            actor is SimPlayer player && OwnsAutomaticSwings(player) &&
            (AutomaticPartyInput(player) || Natives.PlayerInput.IsAutoAttacking) &&
            !player.Casting.IsBusy && player.Proxy?.IsCasting == false;
        model.Advance(Math.Min(30, elapsed), swing && !actor.ActionsLocked);
        if (!model.Faulted && actor is SimPlayer { Dead: false, Proxy: { Exists: true } manaProxy } manaPlayer &&
            ReferenceEquals(world.Party.Player, manaPlayer) && !OwnsKitWeapon(manaPlayer))
        {
            var mana = checked((uint)model.Resource("MANA"));
            if (manaProxy.Mana < mana) manaPlayer.RestoreMana(mana - manaProxy.Mana);
            else if (manaProxy.Mana > mana) manaPlayer.TrySpendMana(manaProxy.Mana - mana);
        }
    }

    internal bool OwnsAutomaticSwings(SimPlayer player) => !disposed && current() && !OwnsKitWeapon(player) &&
        player.Proxy is { Level: 100 } proxy &&
        (FruRecordedParty.Matches(player.Role, proxy.ClassJob) || UsesAlternateRotation(player) || PlayerGear?.Job == proxy.ClassJob) &&
        Model(player) is { Faulted: false };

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
            if (member.Proxy is not { Exists: true } proxy || (!FruRecordedParty.Matches(seat, proxy.ClassJob) && !UsesAlternateRotation(member) &&
                !(member is SimPlayer && proxy.Level == 100 && PlayerGear?.Job == proxy.ClassJob)) ||
                !member.IsAlive() || member.Health >= member.MaxHealth) continue;
            var amount = (uint)Math.Min((ulong)ticks * (member.MaxHealth / 100), member.MaxHealth - member.Health);
            if (amount > 0) member.ApplyHealing(amount);
        }
    }

    private void RecordPandoraEntry(SimCharacter actor, CombatJobModelBridge model)
    {
        var state = model.Snapshot;
        var resources = state.GetProperty("resources").EnumerateArray().ToDictionary(
            row => row.GetProperty("key").GetString()!, row => row.GetProperty("value").GetDecimal());
        var cooldowns = state.GetProperty("cooldowns").EnumerateArray().Where(row =>
                row.GetProperty("stacks").GetInt32() < row.GetProperty("maxStacks").GetInt32() || row.GetProperty("key").ValueEquals("cd_TINCTURE"))
            .ToDictionary(row => row.GetProperty("key").GetString()!, row => new { stacks = row.GetProperty("stacks"), next = row.GetProperty("nextStack") });
        var sample = new { seat = ((ISimPartyMember)actor).Role.ToString(), job = state.GetProperty("job"),
            worldTime = world.Events.Elapsed, phaseTime = world.Events.Elapsed - entered, modelTime = state.GetProperty("time"), resources, cooldowns };
        DiagnosticLog.Info($"[FruPandoraEntry] {System.Text.Json.JsonSerializer.Serialize(sample)}");
    }

    private void EnterCombatPhase(float now)
    {
        preparing = encounter.PartyPreparation;
        phase = encounter.CombatPhase;
        entered = now;
        partyBurstWindows = preparing ? [] : FruPartyProfile.Instance.PartyBurstWindows(phase.Value, CombatInputs(),
            seat => world.Party.Get(seat)?.Proxy?.ClassJob ?? (world.Party.Get(seat) as SimPartyNpc)?.ClassJob);
        RefreshPlayerBurstPlan();
    }

    internal void Tick()
    {
        if (disposed || !current()) return;
        float now = world.Events.Elapsed;
        if (phase != encounter.CombatPhase || preparing != encounter.PartyPreparation)
        {
            bool engaging = preparing && encounter.CombatPhase == phase && !encounter.PartyPreparation;
            foreach (var (npc, cast) in casting.ToArray())
                if (!engaging || !countdownCasts.Contains(cast.Key)) Cancel(npc);
            foreach (var cast in pendingPlayer.Values.ToArray())
                if (!engaging || !countdownCasts.Contains(cast.Key)) InterruptPlayer(cast.Action);
            foreach (var model in models.Values) model.SetAutoTarget(null);
            if (phase == EdenPhase.Fatebreaker && !preparing && encounter.CombatPhase == EdenPhase.Usurper)
                usurperEarlyEntryMs = Math.Max(0, FruPartyProfile.Instance.RecordedPhaseInterval(EdenPhase.Fatebreaker, EdenPhase.Usurper) - (now - entered) * 1000);
            carriedInputs = phase == EdenPhase.Fatebreaker && !preparing && encounter.CombatPhase == EdenPhase.Usurper
                ? PlanCarriedBurstInputs(now) : null;
            EnterCombatPhase(now);
            cursor = 0;
            due.Clear();
            pendingFeint = null;
            retriedCasts.Clear();
            triedDowntimeSoulsow = false;
            deferredSoulsow = null;
        }
        if (phase is EdenPhase.Clear or EdenPhase.Wipe or EdenPhase.StagePracticeComplete) return;
        if (phase == EdenPhase.Pandora && !preparing && !sampledPandoraEntry && encounter.DamageTargets.Any(CombatAttackTarget.Available))
        {
            sampledPandoraEntry = true;
            foreach (var (actor, model) in models)
                if (!model.Faulted) RecordPandoraEntry(actor, model);
        }
        if (now - medicineUpdated >= CombatAutomaticInput.ModelBatchSeconds) AdvanceDragoonMedicine(now);
        RecoverPartyHealth(now);
        // Advance the party on the same elapsed-time cadence as Dragonsong. Pending inputs
        // can wake their own source between batches without serializing seven idle jobs.
        if (now - lastUpdate >= CombatAutomaticInput.ModelBatchSeconds - 1e-6)
        {
            foreach (var (npc, model) in models)
            {
                if (model.Faulted) continue;
                if (npc is SimPartyNpc bot && casting.TryGetValue(bot, out var pending))
                {
                    if (!bot.AiEnabled || !bot.IsAlive() || bot.ActionsLocked || pending.Context != world.DamageContext ||
                        pending.Target.IsAlive() == pending.Resurrection || now > pending.BarEnd + 1.5f) Cancel(bot);
                    else if (!CombatCastMovement.CanWalkDuringCast(bot) && bot.MoveDestination != null && bot.CastMovePauseRemaining <= 0 && now < pending.BarEnd - Plugin.Config.CastInterruptThreshold &&
                        !bot.TryPauseNavigationForCast(now, pending.BarEnd - now))
                    {
                        world.Party.CancelAction(bot, CastCancelReason.Interrupted);
                        InterruptMovingNpc(bot, model, pending.Key);
                    }
                }
                AdvanceModel(npc, model, now);
                if (model.Faulted) Report(npc, 0, model.Failure ?? "Job model stopped.");
            }
            UpdatePassage(now);
            SynchronizePartyEffects(now);
            livingModels.Clear();
            foreach (var (actor, model) in models)
                if (actor.IsAlive() && !model.Faulted) livingModels.Add(model);
            partyResources.Deliver(now, livingModels, transport, (_, action) => data.Action(action));
            lastUpdate = now;
        }
        TickScholarFairy(now);
        if (preparing && encounter is FruEncounterScenario { CountdownRemaining: > 0 and <= 6 } && now >= nextOpeningSpell)
        {
            nextOpeningSpell = now + CombatAutomaticInput.PendingInputRetry;
            foreach (var (seat, actor) in world.Party.FilledSlots())
                if (phase != EdenPhase.Fatebreaker || UsesAlternateRotation(actor)) TryOpeningSpell(now, seat, actor);
        }
        var inputs = preparing && phase == EdenPhase.Oracle ? FruPartyProfile.Instance.OraclePreparation
            : preparing && phase != EdenPhase.Fatebreaker ? Array.Empty<FruPartyProfile.Input>()
            : preparing && world.Party.Get(PartyRole.PhysRangedDps) is { Proxy: { ClassJob: 23, Level: 100 } } ? BardPreparation
            : preparing ? Preparation : CombatInputs();
        var elapsedMs = (now - entered) * 1000;
        if ((!preparing || phase != EdenPhase.Fatebreaker) &&
            (now >= nextDancePartnerCheck || !preparing && !preparedPandora && phase == EdenPhase.Pandora) &&
            world.Party.Get(PartyRole.PhysRangedDps) is { Proxy.ClassJob: 38 } dancer && AutomaticPartyInput(dancer) && Model(dancer) is { Faulted: false } dance)
        {
            if (now >= nextDancePartnerCheck)
            {
                nextDancePartnerCheck = now + 1;
                if (dance.CanSelectDancePartner && !due.Any(input => input.Action == 16006))
                    due.Add(new((int)elapsedMs, PartyRole.PhysRangedDps, 16006, -(int)PartyRole.MeleeDpsA - 1, 0));
            }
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
            world.Party.Get(PartyRole.MeleeDpsB) is { Proxy.ClassJob: 39 } reaper && AutomaticPartyInput(reaper) && Model(reaper) is { Faulted: false } scythe &&
            scythe.Resource("SOULSOW") == 0)
        {
            triedDowntimeSoulsow = true;
            due.Add(new((int)elapsedMs, PartyRole.MeleeDpsB, 24387, -6, 0));
        }
        if (phase == EdenPhase.Both && encounter is FruEncounterScenario { JointVictoryBeforeStun: true } &&
            now >= nextOpenGcd && world.Party.Get(PartyRole.RegenHealer) is { Proxy.ClassJob: 24 } whiteMage && AutomaticPartyInput(whiteMage))
        {
            nextOpenGcd = now + .25f;
            if (Model(whiteMage) is { Faulted: false } lilies && lilies.Resource("BLOOD_LILY") < 3 && lilies.Actions(16534).Any(a => a.Ready))
            {
                var rapture = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, 16534, 0, 0);
                if (TryInput(rapture, now)) ObserveRecordedInput?.Invoke(rapture, lilies, true);
            }
        }
        // The Utopian parties regroup between Thunder and the image's Cyclonic follow-up.
        // Let the fairy cover the returning party while the Scholar repositions to cast.
        if (!preparing && phase == EdenPhase.Fatebreaker && elapsedMs is >= 52800 and < 58300 && !queuedCyclonicBlessing &&
            world.Party.Get(PartyRole.ShieldHealer) is { Proxy.ClassJob: 28 } returningScholar && AutomaticPartyInput(returningScholar) &&
            world.Party.ActiveMembers().Count(member => member.Health + (ulong)member.ConfirmedShieldHp < member.MaxHealth * .8) >= 2)
        {
            due.Add(new((int)elapsedMs, PartyRole.ShieldHealer, 16543, 0, 0));
            queuedCyclonicBlessing = true;
        }
        // Junction follows the actual Veil kill. Even a full-health caster
        // can need the party barrier before the transition hit.
        if (!queuedJunctionBarrier && encounter is FruEncounterScenario { PreparingJunction: true })
        {
            due.Add(new((int)elapsedMs, PartyRole.CasterDps, 25857, -((int)PartyRole.CasterDps + 1), 0));
            queuedJunctionBarrier = true;
        }
        // Target assignments in multi-enemy windows and precasts remain encounter-owned.
        var openTargets = encounter.DamageTargets;
        var ordinaryTarget = !preparing && openTargets.Count == 1 && CombatAttackTarget.Available(openTargets[0]) ? openTargets[0] : null;
        while (cursor < inputs.Count && inputs[cursor].TimeMs <= elapsedMs)
        {
            var input = inputs[cursor++];
            if (world.Party.Get(input.Seat) is { } alternate && UsesAlternateRotation(alternate) &&
                !AcceptsAlternateRecording(input, alternate.Proxy!.ClassJob)) continue;
            if (input.Action == 7390) due.RemoveAll(previous => previous.Action == input.Action && previous.Seat == input.Seat);
            if (input.Action == 24387 && triedDowntimeSoulsow) continue;
            if (input.Action == 24387 && phase == EdenPhase.Both && encounter.DamageTargets.Count > 0)
            {
                deferredSoulsow = input;
                continue;
            }
            if (ordinaryTarget != null && world.Party.Get(input.Seat) is { } owner && models.TryGetValue(owner, out var ownerModel) &&
                ownerModel.JobRotationProfile == CombatRedMageActionPolicy.Level100 && IsOrdinarySlot(input, ownerModel, ordinaryTarget)) continue;
            due.Add(input);
        }
        foreach (var (seat, clock) in alternateInputs)
        {
            int dose = due.FindIndex(input => input.Seat == seat && input.MedicineItem != 0 && elapsedMs - input.TimeMs <= 7500);
            if (dose >= 0 && world.Party.Get(seat) is { } owner && UsesAlternateRotation(owner) && TryInput(due[dose], now))
            {
                var actual = due[dose] with { MedicineItem = EquippedMedicine(owner) };
                due.RemoveAt(dose);
                ObserveRecordedInput?.Invoke(actual, models.GetValueOrDefault(owner), true);
            }
            // A ready LB owns the assigned seat until it starts or its scheduled retry expires.
            if (world.Party.LimitBreak.FilledBars == 3 && due.Any(input => input.Seat == seat && input.Action is 4241 or 4243)) continue;
            TickAlternateRotation(now, seat, clock);
        }
        if (deferredSoulsow is { } sow && encounter.DamageTargets.Count == 0)
        {
            deferredSoulsow = null;
            due.Add(sow with { TimeMs = (int)elapsedMs });
        }
        if (now < nextAttempt) return;
        // Once the recorded player has stopped attacking, a living original can still be
        // casting its HP check. Use the job's normal single-target GCD in a free slot.
        var finalTarget = phase == EdenPhase.Ice ? openTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil && e.Casting.ActionId == 40259) :
            phase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Pandora
            ? openTargets.FirstOrDefault(enemy => enemy.Casting.ActionId is 40128 or 40224 or 40300 or 40327)
            : phase == EdenPhase.Both ? openTargets.Where(enemy => enemy.Casting.ActionId is 40245 or 40305)
                .OrderByDescending(enemy => enemy.Health).FirstOrDefault() : null;
        if (phase == EdenPhase.Pandora && finalTarget == null && encounter is FruEncounterScenario { TimeUntilPandoraRelease: > 0 })
            finalTarget = openTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Pandora);
        bool checkOpenGcd = now >= nextOpenGcd && !preparing && finalTarget == null &&
            (phase is EdenPhase.Fatebreaker or EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Pandora && openTargets.Count == 1 || phase == EdenPhase.Both && openTargets.Count > 0 || phase == EdenPhase.Ice &&
                openTargets.Any(e => e.BNpcBaseId is (uint)EdenActor.Light or (uint)EdenActor.Veil));
        if (due.Count == 0 && finalTarget == null && !checkOpenGcd && ordinaryTarget == null) return;
        nextAttempt = now + (due.Count > 0 ? CombatAutomaticInput.PendingInputRetry : CombatAutomaticInput.DecisionInterval);
        // Recorded casts can start before the first hostile frame. Allow one GCD for a
        // conflicting cast or animation to release. Never carry requests across phases.
        var used = usedSeats;
        used.Clear();
        // The first Akh Morn is followed by a physical swing before the planned Assize.
        // Heal the actual low tank in that weave. The first recorded Tetragrammaton is at +101s.
        if (phase == EdenPhase.Pandora && !healedOpeningTank && elapsedMs is >= 35000 and < 41500 &&
            world.Party.Get(PartyRole.RegenHealer) is { Proxy.ClassJob: 24 } healer && AutomaticPartyInput(healer) &&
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
        if (encounter is FruEncounterScenario { ActiveRays: { } ice } &&
            world.Party.Get(PartyRole.RegenHealer) is { } rayHealer && AutomaticPartyInput(rayHealer) &&
            models.TryGetValue(rayHealer, out var rayModel) && !rayModel.Faulted && rayModel.SourceCanAct)
        {
            foreach (var (seat, member) in world.Party.FilledSlots().Where(s => s.member.IsAlive())
                .OrderBy(s => (ulong)s.member.Health + s.member.ConfirmedShieldHp))
            {
                uint button = CombatWhiteMageActionPolicy.RescueButton(rayModel, member.Health, member.MaxHealth,
                    member.ConfirmedShieldHp, ice.PendingRayDamage(member));
                if (button == 0) continue;
                var heal = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, button, -((int)seat + 1), 0);
                if (!TryInput(heal, now)) continue;
                used.Add(heal.Seat);
                ObserveRecordedInput?.Invoke(heal, rayModel, true);
                break;
            }
        }
        // A non-tank that took an unexpected swing may not survive the next unavoidable hit.
        // Spend a spare Tetragrammaton weave with the actual range, GCD and party HP.
        if (!preparing && !used.Contains(PartyRole.RegenHealer) &&
            world.Party.Get(PartyRole.RegenHealer) is { Proxy.ClassJob: 24 } medic && AutomaticPartyInput(medic) &&
            models.TryGetValue(medic, out var healing) && !healing.Faulted && healing.SourceCanAct &&
            CombatDragonsongP1Offense.GcdRemaining(healing) >= .75 &&
            world.Party.FilledSlots().Where(slot => !slot.role.IsTank() && slot.member.IsAlive() &&
                (slot.member.Health + (ulong)slot.member.ConfirmedShieldHp) * 3 < slot.member.MaxHealth * 2UL &&
                Vector3.Distance(medic.Position, slot.member.Position) <= 30 + medic.HitboxRadius + slot.member.HitboxRadius)
                .OrderBy(slot => (slot.member.Health + (double)slot.member.ConfirmedShieldHp) / slot.member.MaxHealth)
                .FirstOrDefault().member is { } patient &&
            !due.Any(i => i.Seat == PartyRole.RegenHealer) &&
            !inputs.Skip(cursor).TakeWhile(i => i.TimeMs < elapsedMs + 60000).Any(i => i.Seat == PartyRole.RegenHealer && i.Action == 3570) &&
            healing.Actions(3570).Any(a => a.Ready))
        {
            var heal = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, 3570, -((int)((ISimPartyMember)patient).Role + 1), 0);
            if (TryInput(heal, now)) { used.Add(heal.Seat); ObserveRecordedInput?.Invoke(heal, healing, true); }
        }
        for (var i = 0; i < due.Count;)
        {
            var input = due[i];
            if (world.Party.Get(input.Seat) is { } memberWithInput && models.TryGetValue(memberWithInput, out var inputModel) && inputModel.Faulted)
            {
                due.RemoveAt(i);
                ObserveRecordedInput?.Invoke(input, inputModel, false);
                continue;
            }
            if (CombatNavigationActions.IsDirectionalDash(input.Action) && world.Party.Get(input.Seat) is { } runner &&
                RouteDashFacing(runner, input.Action) == null)
            {
                due.RemoveAt(i);
                continue;
            }
            // The clear supplies the timing of ordinary attack slots. Resolve those buttons from the
            // current combo and earned spenders when the recorded actor and this actor diverge.
            if (phase == EdenPhase.Fatebreaker && input.Target == (int)EdenActor.Fatebreaker &&
                input.Action is 9 or 15 or 3539 or 16460 or 36918 or 36919 or 24373 or 24374 or 24375 or 36972 &&
                !used.Contains(input.Seat) && world.Party.Get(input.Seat) is { } attacker && AutomaticPartyInput(attacker) &&
                models.TryGetValue(attacker, out var rotation) && !rotation.Faulted && rotation.EdenEnrageQueryProfile != null && rotation.SourceCanAct &&
                openTargets is { Count: 1 } && transport.TryBind(openTargets[0], out var attackOriginal) && attackOriginal != null)
            {
                var choice = PickFinalAttack(attacker, rotation, attackOriginal, openTargets[0], candidate =>
                    candidate.Kind == "ability" || candidate.RecastSeconds > 3 ||
                    candidate.Key is "CONFITEOR" or "BLADE_OF_FAITH" or "BLADE_OF_TRUTH" or "BLADE_OF_VALOR" or "GORING_BLADE" ||
                    candidate.Key == "SHADOW_OF_DEATH" && rotation.HostileEffectRemaining("DEATHS_DESIGN", attackOriginal) > candidate.RecastSeconds);
                if (choice != null) input = input with { Action = choice.ActionId };
            }
            // Several last P1 actions in the clear are area fillers during the final cast.
            // The same actor can select its single-target attack while Fatebreaker is alone.
            if (phase == EdenPhase.Fatebreaker && openTargets is [var single] && input.Target == (int)single.BNpcBaseId &&
                IsAreaFiller(input) && !used.Contains(input.Seat) &&
                world.Party.Get(input.Seat) is { } actor && models.TryGetValue(actor, out var model) && !model.Faulted &&
                model.SourceCanAct && transport.TryBind(single, out var attackTarget) && attackTarget != null)
            {
                bool weave = input.Action == 16468;
                var replacement = PickFinalAttack(actor, model, attackTarget, single, candidate =>
                    (candidate.Kind == "ability") != weave);
                if (replacement != null) input = input with { Action = replacement.ActionId, Target = (int)single.BNpcBaseId };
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
            if (phase is EdenPhase.Usurper or EdenPhase.Both or EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsB && input.Action is 24398 or 24385 or 24394 or 24393)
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
            // The previous kill determines how much real recast carries into the next burst.
            // Stop retrying when this target window ends, even for self-targeted buffs.
            if (phase == EdenPhase.Usurper && !FreshUsurperPractice && input.TimeMs is >= 80000 and <= 100000 &&
                IsTwoMinuteBurst(input.Action) && openTargets.Any(CombatAttackTarget.Available))
                maxDelayMs = 15000;
            if (phase == EdenPhase.Pandora && encounter is FruEncounterScenario { StartingPhase: not EdenPhase.Pandora } &&
                IsTwoMinuteBurst(input.Action)) maxDelayMs = 32000;
            // Fresh Pandora needs Dokumori's forty Ninki before its first Bunshin. Keep
            // later Bunshins long enough for the actual ninety-second recast to return.
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.MeleeDpsA && input.Action is 16493 or 36960)
                maxDelayMs = 14000;
            if (phase is EdenPhase.Usurper or EdenPhase.Pandora && CombatNinja90Rotation.BurstRetryMs(input.Action) is > 0 and var retryMs &&
                openTargets.Any(target => target.BNpcBaseId == input.Target && CombatAttackTarget.Available(target)) &&
                world.Party.Get(input.Seat) is { } ninja && models.TryGetValue(ninja, out var nin) && nin.JobRotationProfile == CombatNinja90Rotation.Level100)
                maxDelayMs = Math.Max(maxDelayMs, retryMs);
            // A short drift can put the recorded Fleche just before its own recast.
            // Keep the request for the next weave so an entire 25s use is not lost.
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.CasterDps && input.Action == 7517) maxDelayMs = 6500;
            if (input.Action is 7560 or 7549 or 7535 && world.Party.Get(input.Seat) is { } mitigator && UsesAlternateRotation(mitigator))
                maxDelayMs = Math.Max(maxDelayMs, 6500);
            if (input.Action == 7521 && world.Party.Get(input.Seat) is { } caster &&
                models.TryGetValue(caster, out var redMage) && redMage.JobRotationProfile == CombatRedMageActionPolicy.Level100)
                maxDelayMs = CombatRedMageActionPolicy.ManaficationReservationMs;
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.ShieldHealer && input.Action == 188) maxDelayMs = 4500;
            if (phase == EdenPhase.Ice && FreshUsurperPractice && input.Action == 3571) maxDelayMs = 6500;
            if (phase == EdenPhase.Pandora && input.Seat == PartyRole.OffTank && input.Action is 16459 or 36922) maxDelayMs = 6000;
            if (phase == EdenPhase.Pandora && input.Action == 16532 && input.TimeMs < 1000) maxDelayMs = 6500;
            if (input.Action == 16535 && world.Party.Get(input.Seat) is { } healerWithLily &&
                models.TryGetValue(healerWithLily, out var lilyModel) && lilyModel.JobRotationProfile == CombatWhiteMageActionPolicy.Level100 &&
                openTargets.Any(e => e.BNpcBaseId == input.Target && CombatAttackTarget.Available(e)))
            {
                if (lilyModel.Resource("BLOOD_LILY") >= 2) maxDelayMs = 6000;
                if (elapsedMs - input.TimeMs <= maxDelayMs && !used.Contains(input.Seat) && CombatWhiteMageActionPolicy.CanBloomForMisery(lilyModel))
                {
                    var rapture = input with { Action = 16534, Target = 0 };
                    if (TryInput(rapture, now))
                    {
                        used.Add(input.Seat);
                        ObserveRecordedInput?.Invoke(rapture, lilyModel, true);
                        // Keep the original hostile request for the GCD after the heal.
                        i++;
                        continue;
                    }
                }
            }
            // A planned Delirium during downtime remains available until the melee return.
            // Leaving the current phase clears the queue, including unused reservations.
            if (input.Action == 7390 && world.Party.Get(input.Seat) is { } darkKnight &&
                models.TryGetValue(darkKnight, out var drk) && drk.JobRotationProfile == CombatDarkKnightActionPolicy.Level100)
            {
                bool inMelee = CombatAttackTarget.FirstReachable(darkKnight, openTargets, 3) != null;
                var nextMeleeIn = double.PositiveInfinity;
                if (!inMelee)
                {
                    for (int next = cursor; next < inputs.Count && inputs[next].TimeMs <= elapsedMs + CombatDarkKnightActionPolicy.DeliriumDurationMs; next++)
                    {
                        var request = inputs[next];
                        if (request.Seat != input.Seat || request.Target <= 0 || request.Action is not (36928 or 36929 or 36930 or 7392)) continue;
                        nextMeleeIn = (request.TimeMs - elapsedMs) / 1000d;
                        break;
                    }
                }
                if (!CombatDarkKnightActionPolicy.CanStartDelirium(drk, inMelee, nextMeleeIn)) { i++; continue; }
                maxDelayMs = Math.Max(maxDelayMs, 60000);
            }
            // A faster P1 shortens the time since the previous dance, Assize and Bunshin.
            // Keep their opening chains eligible for the missing time while the original is reachable.
            if (phase == EdenPhase.Usurper && usurperEarlyEntryMs > 0 && input.TimeMs < 32000 &&
                input.Action is 15997 or >= 15999 and <= 16002 or 16192 or 3571 or 16534 or 16535 or 16493 or 25774 or 36958 or 3566 &&
                openTargets.Any(CombatAttackTarget.Available))
                maxDelayMs += (int)Math.Ceiling(usurperEarlyEntryMs);
            bool expired = elapsedMs - input.TimeMs > maxDelayMs;
            // A late ordinary attack must yield its GCD to a scheduled heal, dance, mudra or limit break.
            if (!expired && phase == EdenPhase.Pandora && elapsedMs - input.TimeMs > 500 && IsPandoraFiller(input) &&
                inputs.Skip(cursor).TakeWhile(next => next.TimeMs < elapsedMs + 650).Any(next => next.Seat == input.Seat &&
                    !IsPandoraFiller(next) && (next.Action is 4241 or 4243 || IsNinjutsuInput(next.Action) ||
                        Natives.Data.Action(next.Action)?.ActionCategory is 2 or 3))) expired = true;
            if (!expired && ordinaryTarget != null && input.Target == ordinaryTarget.BNpcBaseId &&
                world.Party.Get(input.Seat) is { } weaver && models.TryGetValue(weaver, out var weaveModel) &&
                CombatJobActionPolicy.IsOrdinaryWeave(weaveModel.JobRotationProfile, input.Action))
            {
                var left = CombatJobActionPolicy.GcdRemaining(weaveModel) - (now - lastModelUpdate.GetValueOrDefault(weaveModel, lastUpdate));
                double? available = weaver is SimPlayer ? ReadPlayerGcdRemaining?.Invoke(37004) : left;
                if (available.HasValue && !CombatJobActionPolicy.WeaveFits(available.Value, .7)) { i++; continue; }
            }
            if (pendingFeint is { } pending && pending.Input == input)
            {
                bool confirmed = pending.Source.IsCurrent && pending.Target.IsCurrent &&
                    pending.Target.Actor.FindStatus(1195, pending.Source.Actor.GameObjectId) is { IsActive: true };
                if (!confirmed && !expired) { i++; continue; }
                ObserveRecordedInput?.Invoke(input, null, confirmed);
                if (!confirmed) DiagnosticLog.Warn($"[EdenPlayerStatus] phase={phase} action=7549 source={pending.Source.GameObjectId:X} target={pending.Target.GameObjectId:X} plannedMs={input.TimeMs} grant unconfirmed");
                pendingFeint = null;
                due.RemoveAt(i);
                continue;
            }
            if (!expired && (used.Contains(input.Seat) || !TryInput(input, now))) { i++; continue; }
            if (pendingFeint?.Input == input) { used.Add(input.Seat); i++; continue; }
            if (!expired) used.Add(input.Seat);
            due.RemoveAt(i);
            if (ObserveRecordedInput != null && world.Party.Get(input.Seat) is { } member)
            {
                var applied = input.MedicineItem != 0 && UsesAlternateRotation(member)
                    ? input with { MedicineItem = EquippedMedicine(member) } : input;
                ObserveRecordedInput(applied, models.GetValueOrDefault(member), !expired);
            }
        }
        if (ordinaryTarget != null) FillOrdinaryAttacks(ordinaryTarget, inputs, used, elapsedMs, now);
        // The final Pandora burst still fits a third Presence if the first two use their
        // actual recasts. Recorded healing and mitigations had priority above.
        if (phase == EdenPhase.Pandora && (checkOpenGcd || finalTarget != null) && !used.Contains(PartyRole.RegenHealer) &&
            world.Party.Get(PartyRole.RegenHealer) is { Proxy.ClassJob: 24 } mage && AutomaticPartyInput(mage) && models.TryGetValue(mage, out var spells) &&
            !spells.Faulted && spells.Resource("SACRED_SIGHT") == 0 && spells.Actions(136).Any(a => a.Ready && a.ActionId == 136))
        {
            var presence = new FruPartyProfile.Input((int)elapsedMs, PartyRole.RegenHealer, 136, -3, 0);
            if (TryInput(presence, now)) { used.Add(presence.Seat); ObserveRecordedInput?.Invoke(presence, spells, true); }
        }
        if ((checkOpenGcd || finalTarget != null) &&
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
                    !models.TryGetValue(actor, out var model) || model.Faulted) continue;
                var upcoming = UpcomingInputs(inputs, seat, elapsedMs, 6000);
                // A queued combo GCD leaves its weave free. Support and burst assignments still own their slots.
                bool lastSoul = CombatReaperActionPolicy.CanSpendLastSoul(model, (encounter as FruEncounterScenario)?.TimeUntilPandoraRelease);
                bool LeavesSoulWeave(FruPartyProfile.Input input) => input.Action is 24373 or 24374 or 24375 || lastSoul &&
                    input.Target == finalTarget.BNpcBaseId && input.MedicineItem == 0 && input.Action is not (4241 or 4243) &&
                    Natives.Data.Action(input.Action)?.ActionCategory is 2 or 3;
                if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && (model.Resource("SOUL") == 100 || lastSoul) &&
                    AutomaticPartyInput(actor) && CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(model), .7) &&
                    due.All(input => input.Seat != seat || LeavesSoulWeave(input)) &&
                    upcoming.All(input => input.TimeMs >= elapsedMs + 850 || LeavesSoulWeave(input)) &&
                    TrySpendOverflow(seat, actor, model, openTargets, upcoming, elapsedMs, now)) continue;
                if (PendingInputReservesSlot(seat, model)) continue;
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
                var action = PickFinalAttack(actor, model, original, finalTarget, candidate =>
                    ordinaryTarget != null && CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile) != 0 && candidate.Kind != "ability" || upcoming.Any(r =>
                {
                    if (ordinaryTarget != null && IsOrdinarySlot(r, model, ordinaryTarget)) return false;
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

    private bool HealerAttackFunded(PartyRole seat, CombatJobModelBridge model, CombatJobModelAction attack, float now)
    {
        var mana = model.Resource("MANA");
        if (mana >= 4500) return true;
        // Budget the next natural MP tick conservatively without crediting an unconfirmed recovery.
        var horizon = (now - entered + 3) * 1000;
        var assigned = due.Concat(CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs <= horizon));
        var reserve = assigned.Where(r => r.Seat == seat && r.Target <= 0 && r.Action != 0)
            .Sum(r => (decimal)(model.Actions(r.Action).FirstOrDefault()?.ManaCost ?? 0));
        return mana >= attack.ManaCost + reserve;
    }

    private bool IsOrdinarySlot(FruPartyProfile.Input input, CombatJobModelBridge model, SimEnemy enemy) =>
        // The recording primes Dualcast during a transition. While Absolute Zero is still
        // targetable, a full-health red mage can spend this GCD on its earned finisher.
        phase == EdenPhase.Usurper && enemy.Casting.ActionId == 40224 &&
        input is { Seat: PartyRole.CasterDps, Action: 7514 } && input.Target == -((int)input.Seat + 1) &&
        model.JobRotationProfile == CombatRedMageActionPolicy.Level100 && model.Resource("MANA_STACKS") == 3 &&
        world.Party.Get(input.Seat) is { } caster && caster.Health == caster.MaxHealth ||
        input.MedicineItem == 0 && input.Target == enemy.BNpcBaseId &&
        CombatJobActionPolicy.IsOrdinaryAttack(model.JobRotationProfile, input.Action) &&
        // This P1 Glare carries a health-dependent party heal assignment.
        !(phase == EdenPhase.Fatebreaker && input is { Action: 25859, TimeMs: 119226 });

    private void FillOrdinaryAttacks(SimEnemy enemy, IReadOnlyList<FruPartyProfile.Input> inputs, HashSet<PartyRole> used,
        float elapsedMs, float now)
    {
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            if (used.Contains(seat) || !AutomaticPartyInput(actor) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                !models.TryGetValue(actor, out var model) || model.Faulted) continue;
            var button = CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile);
            if (button == 0) continue;
            var remaining = CombatJobActionPolicy.GcdRemaining(model);
            var elapsed = now - lastModelUpdate.GetValueOrDefault(model, lastUpdate);
            if (remaining > elapsed)
            {
                nextAttempt = Math.Min(nextAttempt, now + (float)(remaining - elapsed));
                continue;
            }
            AdvanceModel(actor, model, now);
            if (model.Faulted || !model.SourceCanAct || CombatJobActionPolicy.GcdRemaining(model) > 0 ||
                PendingInputReservesSlot(seat, model, enemy)) continue;
            var action = model.JobRotationProfile switch
            {
                CombatRedMageActionPolicy.Level100 => RedMageAttack(actor, enemy, model, button, now),
                CombatPaladinActionPolicy.Level100 => CombatPaladinActionPolicy.SelectWeaponskill(model, button, null,
                    id => Metadata(actor, id) is { } row && CombatAttackTarget.InRange(actor, enemy, row.EffectiveRange)),
                _ => model.Actions(CombatJobActionPolicy.CurrentComboButton(model, CombatWhiteMageActionPolicy.AttackButton(model, button))).FirstOrDefault(a => a.Ready)
            };
            if (action == null) continue;
            bool conflict = false;
            foreach (var assignment in UpcomingInputs(inputs, seat, elapsedMs, 6000))
            {
                if (IsOrdinarySlot(assignment, model, enemy) || MayUseAbsoluteZeroAttack(assignment, out _) ||
                    CombatJobActionPolicy.IsOrdinaryWeave(model.JobRotationProfile, assignment.Action)) continue;
                bool needsGcd = assignment.Action is 4241 or 4243 || Natives.Data.Action(assignment.Action)?.ActionCategory is 2 or 3;
                if (model.JobRotationProfile is CombatWhiteMageActionPolicy.Level100 or CombatScholarActionPolicy.Level100
                    ? FitsBeforeHealerAssignment(action, assignment, elapsedMs, needsGcd)
                    : CombatJobActionPolicy.FitsBeforeAssignment(action, (assignment.TimeMs - elapsedMs) / 1000d, needsGcd)) continue;
                conflict = true;
                break;
            }
            if (conflict) continue;
            var input = new FruPartyProfile.Input((int)elapsedMs, seat, action.ActionId, (int)enemy.BNpcBaseId, 0);
            if (!TryInput(input, now)) continue;
            used.Add(seat);
            ObserveRecordedInput?.Invoke(input, model, true);
        }
    }

    // A seat finishes choosing its action before the next seat reuses the lookahead list.
    private List<FruPartyProfile.Input> UpcomingInputs(IReadOnlyList<FruPartyProfile.Input> inputs, PartyRole seat, float elapsedMs, int windowMs)
    {
        openGcdInputs.Clear();
        for (int i = cursor; i < inputs.Count; ++i)
        {
            var input = inputs[i];
            if (input.TimeMs >= elapsedMs + windowMs) break;
            if (input.Seat == seat) openGcdInputs.Add(input);
        }
        return openGcdInputs;
    }

    private void FillOpenGcd(IReadOnlyList<SimEnemy> enemies, IReadOnlyList<FruPartyProfile.Input> inputs, HashSet<PartyRole> used, float elapsedMs, float now)
    {
        foreach (var (seat, actor) in world.Party.FilledSlots())
        {
            if (!AutomaticPartyInput(actor) || used.Contains(seat) || !actor.IsAlive() || actor.ActionsLocked || actor.Casting.IsBusy ||
                !models.TryGetValue(actor, out var model) || model.Faulted || !model.SourceCanAct || PendingInputReservesSlot(seat, model)) continue;
            var upcoming = UpcomingInputs(inputs, seat, elapsedMs, 4500);
            float firstInput = upcoming.Count == 0 ? float.PositiveInfinity : upcoming[0].TimeMs;
            if ((phase == EdenPhase.Usurper && elapsedMs >= 160000 || phase == EdenPhase.Ice && FreshUsurperPractice && elapsedMs >= 33000) &&
                seat == PartyRole.OffTank && firstInput >= elapsedMs + 750)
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
            if ((actor.Proxy?.ClassJob is 19 or 30 or 32 or 35 || phase is EdenPhase.Both or EdenPhase.Pandora || phase == EdenPhase.Oracle && seat == PartyRole.MeleeDpsB) &&
                firstInput >= elapsedMs + (phase == EdenPhase.Pandora && seat == PartyRole.MeleeDpsA ? 700 : 850) &&
                (CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile) == 0 ||
                    CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(model), .7)) &&
                TrySpendOverflow(seat, actor, model, enemies, upcoming, elapsedMs, now)) continue;
            if (enemies.Count == 1 && CombatJobActionPolicy.OrdinaryAttackButton(model.JobRotationProfile) != 0 ||
                firstInput < elapsedMs + 750 || CombatJobActionPolicy.GcdRemaining(model) > 0) continue;
            float firstReserved = float.PositiveInfinity;
            float nextReservedGcd = float.PositiveInfinity;
            foreach (var input in upcoming)
            {
                if (phase == EdenPhase.Pandora && IsPandoraFiller(input)) continue;
                firstReserved = Math.Min(firstReserved, input.TimeMs);
                if (input.Action is 4241 or 4243 || Natives.Data.Action(input.Action)?.ActionCategory is 2 or 3)
                {
                    nextReservedGcd = input.TimeMs;
                    break;
                }
            }
            ReadOnlySpan<uint> choices = actor.Proxy?.ClassJob switch
            {
                32 => phase == EdenPhase.Ice ? [3632, 3623, 3617, 3624] : [3632, 3623, 3617],
                19 when model.Resource("DIVINE_MIGHT") > 0 => [36919, 36918, 16460, 7384, 3539, 15, 9],
                19 => [36919, 36918, 16460, 3539, 15, 9],
                39 when model.Resource("ENSHROUDED") == 0 => phase == EdenPhase.Pandora && (HasPartyBuff(actor, 2599, PartyRole.MeleeDpsB) || elapsedMs >= 248000)
                    ? [36973, 24385, 24375, 24374, 24373] : [36973, 24375, 24374, 24373],
                30 when model.Resource("MUDRA") == 0 && model.Resource("TEN_CHI_JIN") == 0 => phase == EdenPhase.Ice ? [25778, 2255, 2242, 2240, 2247] : [2255, 2242, 2240],
                35 => [37004],
                38 when model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0 => [15992, 15991, 15990, 15989],
                24 => [25859],
                28 => [25865],
                _ => []
            };
            var enemy = phase == EdenPhase.Ice ? FruIceSequence.LightForSeat(seat, enemies) ??
                enemies.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil) : phase == EdenPhase.Both
                ? enemies.OrderByDescending(e => e.Health).First() : enemies[0];
            if (enemy == null) continue;
            if (phase == EdenPhase.Both && actor.Proxy?.ClassJob == 35 && model.JobRotationProfile == CombatRedMageActionPolicy.Level100)
            {
                var rdmTarget = (CombatRedMageActionPolicy.RequiresMeleeTarget(model)
                    ? CombatAttackTarget.FirstReachable(actor, enemies, 3f, enemy)
                    : CombatAttackTarget.FirstReachable(actor, enemies, 25f, enemy)) ?? enemy;
                bool reservingManafication = model.Resource("RDM_MELEE_COUNTER") == 0 &&
                    (due.Any(r => r.Seat == seat && r.Action == 7521) ||
                     UpcomingInputs(inputs, seat, elapsedMs, CombatRedMageActionPolicy.ManaficationReservationMs).Any(r => r.Action == 7521));
                if (RedMageAttack(actor, rdmTarget, model, 37004, now) is { } rdmSkill &&
                    !(reservingManafication && rdmSkill.ActionId is 7527 or 45960) &&
                    nextReservedGcd >= elapsedMs + 1000 * rdmSkill.RecastSeconds &&
                    firstReserved >= elapsedMs + 1000 * (Math.Max(.65f, rdmSkill.CastSeconds) + .10f))
                {
                    var fill = new FruPartyProfile.Input((int)elapsedMs, seat, rdmSkill.ActionId, (int)rdmTarget.BNpcBaseId, 0);
                    if (TryInput(fill, now)) ObserveRecordedInput?.Invoke(fill, model, true);
                }
                continue;
            }
            foreach (var id in choices)
            {
                if (id == 36973 && DeferPerfectio(actor, now)) continue;
                if (Metadata(actor, id) is not { CanTargetHostile: true } row) continue;
                var reachable = phase == EdenPhase.Both ? CombatAttackTarget.FirstReachable(actor, enemies, row.EffectiveRange, enemy) : enemy;
                if (reachable == null || !CombatAttackTarget.InRange(actor, reachable, row.EffectiveRange)) continue;
                var skill = model.Actions(id).FirstOrDefault(a => a.Ready && (!a.HasCombo || a.ComboReady));
                if (skill == null || nextReservedGcd < elapsedMs + 1000 * skill.RecastSeconds ||
                    firstReserved < elapsedMs + 1000 * (Math.Max(.65f, skill.CastSeconds) + .10f)) continue;
                var fill = new FruPartyProfile.Input((int)elapsedMs, seat, id, (int)reachable.BNpcBaseId, 0);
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
            world.Party.Get(seat) is not { Proxy.ClassJob: 39 } reaper || !AutomaticPartyInput(reaper) || !reaper.IsAlive() || reaper.ActionsLocked ||
            reaper.Casting.IsBusy || !models.TryGetValue(reaper, out var model) || model.Faulted) return false;
        var enemy = enemies.Where(CombatAttackTarget.Available).MinBy(e => Vector3.DistanceSquared(e.Position, reaper.Position));
        if (enemy == null) return false;
        var upcoming = inputs.Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 22000).Where(r => r.Seat == seat).ToArray();
        // Inside an active Enshroud, the 1.5s weaponskills have their own rhythm.
        // Recorded filler and unavailable spenders already had first refusal this frame.
        // Preserve the actual raid buff, medicine, defensive and movement weaves.
        bool finishing = phase == EdenPhase.Pandora || phase == EdenPhase.Fatebreaker && enemy.Casting.ActionId == 40128;
        bool activeEnshroud = model.Resource("ENSHROUDED") > 0;
        bool Reserved(FruPartyProfile.Input r) => !finishing && !activeEnshroud || r.MedicineItem != 0 ||
            r.Action is 4241 or 4243 or 24401 or 24402 or 24403 or 24405 or 24404 or 7549 or 7541 or 7546 or 7548 or 3 ||
            r.Action == 24385 && !activeEnshroud && model.Resource("IMMORTAL_SACRIFICE") > 0 && model.Resource("BLOODSOWN_CIRCLE") == 0;
        if (due.Any(r => r.Seat == seat && Reserved(r)) || upcoming.Any(r => r.TimeMs < elapsedMs + 750 && Reserved(r))) return false;
        uint action;
        if (activeEnshroud)
        {
            action = CombatReaperActionPolicy.ActiveShroudAction(model);
            if (action == 0 || Metadata(reaper, action) is not { } row || !CombatAttackTarget.InRange(reaper, enemy, row.EffectiveRange)) return false;
        }
        else
        {
            if (!CombatAttackTarget.InRange(reaper, enemy, 3)) return false;
            var shroud = model.Resource("SHROUD");
            bool idealHost = model.Resource("IDEAL_HOST") > 0;
            // A ready Harvest funds the next Enshroud independently. Use the paid cycle
            // first while both can still fit, and spend Ideal Host before it is overwritten.
            bool latePandoraHarvestReady = phase == EdenPhase.Pandora && !idealHost &&
                model.Resource("IMMORTAL_SACRIFICE") > 0 && model.Resource("BLOODSOWN_CIRCLE") == 0 &&
                (elapsedMs >= 253000 || encounter is FruEncounterScenario { TimeUntilPandoraRelease: <= 20 });
            bool consecutiveCycles = finishing && !latePandoraHarvestReady && (idealHost || shroud >= 50 && upcoming.Any(r => r.Action == 24385));
            float reserveUntil = finishing ? elapsedMs + 16000 : float.PositiveInfinity;
            bool returnedJoint = phase == EdenPhase.Both && elapsedMs >= 148600;
            if (shroud < 50 && !idealHost || model.Resource("PERFECTIO_PARATA") > 0 || latePandoraHarvestReady ||
                model.Resource("EXECUTIONER") > 0 || model.Resource("SOUL_REAVER") > 0 ||
                !consecutiveCycles && inputs.Skip(cursor).TakeWhile(r => r.TimeMs < reserveUntil).Any(r => r.Seat == seat && r.Action is 24394 or 24385) ||
                !finishing && !returnedJoint && !upcoming.Any(r => r.TimeMs >= elapsedMs + 8000 && r.TimeMs <= elapsedMs + 12000 && r.Target == enemy.BNpcBaseId)) return false;
            action = 24394;
        }
        var input = new FruPartyProfile.Input((int)elapsedMs, seat, action, action == 24394 ? -((int)seat + 1) : (int)enemy.BNpcBaseId, 0);
        if (!TryInput(input, now)) return false;
        ObserveRecordedInput?.Invoke(input, model, true);
        return true;
    }

    private static bool IsPandoraFiller(FruPartyProfile.Input input) => input.Target == (int)EdenActor.Pandora &&
        input.Action is 2240 or 2242 or 2255 or 3563 or 24373 or 24374 or 24375 or 15989 or 15990;

    private bool PendingInputReservesSlot(PartyRole seat, CombatJobModelBridge model, SimEnemy? ordinaryTarget = null) => due.Any(input =>
        input.Seat == seat && !(ordinaryTarget != null && model.JobRotationProfile is CombatWhiteMageActionPolicy.Level100 or CombatScholarActionPolicy.Level100 &&
            (MayUseAbsoluteZeroAttack(input, out _) || input.MedicineItem == 0 && input.Action is not (4241 or 4243) &&
                !model.Actions(input.Action).Any(a => a.Ready))) && !(ordinaryTarget != null && (CombatJobActionPolicy.IsOrdinaryWeave(model.JobRotationProfile, input.Action) ||
            input.Target == ordinaryTarget.BNpcBaseId && IsOrdinarySlot(input, model, ordinaryTarget))) && (input.Action switch
        {
            7521 => !CombatRedMageActionPolicy.ManaficationBreaksCombo(model) && model.Actions(7521).Any(a => a.Ready),
            16007 => model.Resource("FEATHER_GAUGE") > 0,
            16009 => model.Resource("THREEFOLD_FAN_DANCE") > 0,
            36985 => model.Resource("DANCE_OF_THE_DAWN_READY") > 0 && model.Resource("ESPRIT_GAUGE") >= 50,
            16535 => model.Resource("BLOOD_LILY") == 3,
            7402 or 36960 => model.Resource("NINKI") >= 50,
            24394 => model.Resource("ENSHROUDED") == 0 && model.Resource("PERFECTIO_PARATA") == 0 &&
                (model.Resource("SHROUD") >= 50 || model.Resource("IDEAL_HOST") > 0),
            _ => true
        }));

    private bool HasPartyBuff(SimCharacter recipient, ushort status, PartyRole source) =>
        world.Party.Get(source) is { } member && recipient.FindStatus(status, member.GameObjectId) != null;

    private bool TrySpendOverflow(PartyRole seat, SimCharacter actor, CombatJobModelBridge model, IReadOnlyList<SimEnemy> enemies,
        List<FruPartyProfile.Input> upcoming, float elapsedMs, float now)
    {
        uint[] options;
        if (actor.Proxy?.ClassJob == 38 && model.Resource("STANDARD_STEP") == 0 && model.Resource("TECHNICAL_STEP") == 0)
        {
            if (model.Resource("THREEFOLD_FAN_DANCE") > 0) options = [16009];
            else if (model.Resource("FEATHER_GAUGE") >= (phase == EdenPhase.Pandora && (HasPartyBuff(actor, 1822, PartyRole.PhysRangedDps) || elapsedMs >= 250000) ? 1 : 3)) options = [16007];
            else return false;
        }
        else if (actor.Proxy?.ClassJob == 30 && model.Resource("MUDRA") == 0 &&
            model.Resource("TEN_CHI_JIN") == 0 && model.Resource("NINKI") >= (CombatPartyBuffCoordinator.HasPhysicalRangedBurst(actor, world.Party.Get(PartyRole.PhysRangedDps)) ? 50 : 85) &&
            (model.Resource("NINKI") == 100 || !CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < elapsedMs + 10000).Any(r => r.Seat == seat && r.Action == 16493)))
            options = [36960, 7402];
        else if (actor.Proxy?.ClassJob == 32 &&
            (model.Resource("DARK_ARTS") > 0 || model.Resource("MANA") >= 8500) &&
            !upcoming.Any(r => r.Action is 16470 or 7393))
            options = [16470];
        else if (actor.Proxy?.ClassJob == 19 &&
            !upcoming.Any(r => r.Action is 25747 or 23))
            options = [25747, 23, 16461];
        else if (actor.Proxy?.ClassJob == 35 &&
            !upcoming.Any(r => r.Action is 7517 or 7519 or 37005 or 37007 || r.Action is 7518 or 7521 && r.TimeMs < elapsedMs + 700))
            options = model.JobRotationProfile == CombatRedMageActionPolicy.Level100 ? CombatRedMageActionPolicy.OffensiveWeaves(model) : [7517, 7519];
        else if (actor.Proxy?.ClassJob == 39 && model.Resource("SOUL") >= 50 && model.Resource("ENSHROUDED") == 0 &&
            model.Resource("EXECUTIONER") == 0 && model.Resource("SOUL_REAVER") == 0 &&
            !upcoming.Any(r => r.Action is 24393 or 24394 || r.Action is 24390 or 24391 && r.TimeMs < elapsedMs + 2500))
            options = [24393, 24390, 24391, 24389];
        else return false;
        foreach (var id in options)
        {
            if (!model.Actions(id).Any(skill => skill.Ready) || Metadata(actor, id) is not { } row) continue;
            if (id == 16461 && (upcoming.Any(r => r.Action == id) ||
                !model.Snapshot.GetProperty("cooldowns").EnumerateArray().Any(cd =>
                    cd.GetProperty("key").ValueEquals("cd_INTERVENE") &&
                    cd.GetProperty("stacks").GetInt32() == cd.GetProperty("maxStacks").GetInt32()))) continue;
            var target = phase == EdenPhase.Ice ? FruIceSequence.LightForSeat(seat, enemies) ??
                enemies.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Veil) :
                enemies.Where(e => CombatAttackTarget.Available(e) && CombatAttackTarget.InRange(actor, e, row.EffectiveRange)).MaxBy(e => e.Health);
            if (target != null && phase == EdenPhase.Ice && (!CombatAttackTarget.Available(target) || !CombatAttackTarget.InRange(actor, target, row.EffectiveRange))) continue;
            if (target == null) continue;
            if (id == 16461 && Vector3.Distance(actor.Position, target.Position) > 3 + actor.HitboxRadius + target.HitboxRadius) continue;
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
            Metadata(actor, candidate.ActionId) is not { CanTargetHostile: true } row || row.EffectiveRange < gap || hold(candidate),
            actionQueryProfile: model.EdenEnrageQueryProfile, gcdAware: true);
    }

    private CombatPartyBuffCoordinator? partyBuffs;
    private HashSet<uint> buffStatuses = [];
    private HashSet<uint> enemyStatuses = [];
    private readonly Dictionary<CombatJobModelBridge, long> buffRevisions = [];

    private readonly Dictionary<(uint Status, int Stacks), (CombatHitFactor Factor, decimal Crit, decimal Direct)> dragoonBuffs = [];

    internal CombatHitInput SnapshotDragoonPartyEffects(CombatHitInput hit, SimPlayer player, SimEnemy enemy)
    {
        if (player.Proxy is not { ClassJob: 22, Level: 100 } || !ReferenceEquals(player, world.Party.Player) ||
            !encounter.DamageTargets.Contains(enemy) || models.Count == 0) return hit;
        if (dragoonMedicine is { Faulted: false } dose)
        {
            AdvanceDragoonMedicine(world.Events.Elapsed);
            hit = hit with { TinctureRequiresAttributeProfile = !dose.Faulted && dose.Resource("TINCTURE") > 0 };
        }
        // Cards resolve for the recipient's role. A tank or melee session has the same card table as DRG.
        var resolver = models.FirstOrDefault(pair => pair.Key is ISimPartyMember member &&
            (member.Role.IsTank() || member.Role is PartyRole.MeleeDpsA or PartyRole.MeleeDpsB)).Value;
        if (resolver == null) return hit;
        var factors = hit.Factors.ToList();
        var crit = hit.CriticalRateBonus;
        var direct = hit.DirectRateBonus;
        var applied = new HashSet<uint>();
        foreach (var recipient in new SimCharacter[] { player, enemy })
        foreach (var status in recipient.ActiveStatuses)
        {
            uint id = status.StatusId;
            if (!status.IsActive || status.RemainingTime <= 0 || !buffStatuses.Contains(id) ||
                enemyStatuses.Contains(id) != ReferenceEquals(recipient, enemy) ||
                id == 786 || !partyEffectOwners.ContainsKey(status.SourceObject.Id) || !applied.Add(id)) continue;
            int stacks = status.Stacks;
            if (!dragoonBuffs.TryGetValue((id, stacks), out var buff))
            {
                var info = resolver.ResolveBuff(id, stacks).GetProperty("info");
                buff = (new(info.GetProperty("name").GetString()!, info.GetProperty("damageFactor").GetDecimal()),
                    info.GetProperty("critBonus").GetDecimal(), info.GetProperty("dhBonus").GetDecimal());
                dragoonBuffs.Add((id, stacks), buff);
            }
            if (buff.Factor.Factor != 1) factors.Add(buff.Factor);
            crit += buff.Crit;
            direct += buff.Direct;
        }
        return hit with { Factors = factors, CriticalRateBonus = crit, DirectRateBonus = direct };
    }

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
        partyEffectOwners.Clear();
        foreach (var (actor, model) in models)
        {
            partyEffectOwners[actor.GameObjectId.Id] = model.SourceActor;
            if (model.Faulted || !actor.IsAlive()) continue;
            var grants = model.ConfirmedGrants().Where(g => buffStatuses.Contains(g.StatusId) ||
                g.Scope == "party" && g.StatusId is 1826 or 1934 or 1951 or 1894 or 2707 or 2711 or 2712).ToArray();
            transport.SynchronizePartyEffects(model.SourceActor, grants, id => Metadata(actor, id));
        }
        if (world.Party.Player is { Proxy: { ClassJob: 22, Level: 100 } } dragoon && transport.TryBind(dragoon, out var token) && token != null)
            partyEffectOwners[dragoon.GameObjectId.Id] = token;
        partyEffectObservations.Clear();
        foreach (var actor in world.Party.ActiveMembers().Concat<SimCharacter>(encounter.DamageTargets))
        {
            if (!actor.IsAlive() || !transport.TryBind(actor, out var target) || target == null) continue;
            foreach (var status in actor.ActiveStatuses)
            {
                if (!status.IsActive || !buffStatuses.Contains(status.StatusId) || enemyStatuses.Contains(status.StatusId) != (actor is SimEnemy) ||
                    status.RemainingTime <= 0 || !partyEffectOwners.TryGetValue(status.SourceObject.Id, out var source)) continue;
                partyEffectObservations.Add(new(source, target, status.StatusId, status.Stacks, status.RemainingTime, status.Revision, actor is SimEnemy));
            }
        }
        partyBuffs.Observe(now, partyEffectObservations);
        foreach (var (actor, model) in models)
        {
            if (model.Faulted || !actor.IsAlive() || buffRevisions.TryGetValue(model, out var previous) && previous == partyBuffs.Revision) continue;
            model.SetPartyEffects(partyBuffs.ForRecipient(model.SourceActor, model.Snapshot.GetProperty("time").GetDouble()));
            buffRevisions[model] = partyBuffs.Revision;
        }
    }

    private static bool IsNinjutsuInput(uint action) => action is 2259 or 2261 or 2263 or >= 18805 and <= 18807 or
        >= 2265 and <= 2271 or 16491 or 16492 or 7403 or >= 18873 and <= 18881;

    internal static bool AcceptsAlternateRecording(FruPartyProfile.Input input, uint job)
    {
        if (input.MedicineItem != 0)
            return input.Action == 0 && FruPartyProfile.Instance.TryStats(FruRecordedParty.JobFor(input.Seat), out var recorded) &&
                input.MedicineItem == recorded.MedicineItem;
        return input.Seat switch
        {
            PartyRole.PhysRangedDps when job is 23 or 31 => input.Action == 16012,
            PartyRole.CasterDps when job is 25 or 27 or 42 => input.Action == 7560,
            PartyRole.MeleeDpsA or PartyRole.MeleeDpsB when job is 20 or 22 or 34 or 41 => input.Action == 7549 ||
                input.Seat == PartyRole.MeleeDpsA && input.Action == 4243,
            PartyRole.MainTank or PartyRole.OffTank when job is 21 or 37 => input.Action is 7533 or 7535 or 7531 ||
                input.Seat == PartyRole.MainTank && input.Action == 4241,
            _ => false
        };
    }

    private static uint EquippedMedicine(SimCharacter actor) => actor.Proxy!.ClassJob == 22 ? FruDragoonPlayer.Gear.MedicineItem :
        FruPartyProfile.Instance.ManualStats(actor.Proxy.ClassJob)!.MedicineItem;

    private bool TryInput(FruPartyProfile.Input input, float now)
    {
        var member = world.Party.Get(input.Seat);
        if (input.Action == 16006 && member is SimPartyNpc && world.Party.DancePartnerSeat != -1)
        {
            if (world.Party.ChosenDancePartner() is not ISimPartyMember partner || partner.Role == input.Seat) return false;
            input = input with { Target = -(int)partner.Role - 1 };
        }
        if (member == null || !member.IsAlive() || member.ActionsLocked || member.Casting.IsBusy || world.Party.IsUsingLimitBreak(member) ||
            member is SimPartyNpc bot && (!bot.AiEnabled || casting.ContainsKey(bot)) ||
            member is SimPlayer && (!DebugBotControl.Enabled || RequestPlayerInput == null)) return false;
        if (input.Action == 7549 && member is SimPlayer drg && DragoonAiActive && OwnsKitWeapon(drg))
        {
            var enemy = encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == input.Target && CombatAttackTarget.Available(e));
            if (pendingFeint.HasValue || enemy == null || enemy.ActiveStatusSnapshot.Any(s => s.StatusId == 1195) || MedicineLocksDragoon ||
                ActionActorSnapshot.Capture(drg) is not { } sourceLife || ActionActorSnapshot.Capture(enemy) is not { } targetLife ||
                RequestPlayerInput!(7549, drg, enemy, 0) != true) return false;
            pendingFeint = (input, sourceLife, targetLife);
            AcceptedPlayerRequests++;
            return true;
        }
        if (input.Action is 4241 or 4243)
        {
            bool tank = input.Action == 4241;
            var limitBreak = AnoMech.Core.UserActions.LimitBreakHandler.ActionId(member.Proxy?.ClassJob ?? 0, 3);
            if (world.Party.LimitBreak.FilledBars != 3 || (tank ? !input.Seat.IsTank() || limitBreak is not (199 or 4240 or 4241 or 17105) :
                !AnoMech.Core.UserActions.LimitBreakHandler.IsMeleeThree(limitBreak))) return false;
            if (tank && member is SimPartyNpc) return world.Party.UsePartyTankLimitBreakThree(input.Seat);
            var original = encounter.DamageTargets.SingleOrDefault(e => e.BNpcBaseId == input.Target);
            if (!tank && (original == null || !encounter.CanApplyPartyDamage(world, member, original, limitBreak, world.DamageContext)))
                return false;
            if (member is SimPlayer caster)
            {
                if (Natives.Data.Action(limitBreak) is not { } lb ||
                    RequestPlayerInput?.Invoke(limitBreak, caster, tank ? caster : original!, lb.CastSeconds) != true) return false;
                caster.TryPauseNavigationForCast(now, lb.CastSeconds);
                AcceptedPlayerRequests++;
                return true;
            }
            return world.Party.UseMeleeLimitBreak(input.Seat, original!);
        }
        if (!FruRecordedParty.Matches(input.Seat, member.Proxy?.ClassJob))
        {
            if (!UsesAlternateRotation(member) || !AcceptsAlternateRecording(input, member.Proxy!.ClassJob)) return false;
            if (input.MedicineItem == 0 && input.Action is 7560 or 7549 or 7535 &&
                Model(member) is { Faulted: false } altMitigationModel)
            {
                AdvanceModel(member, altMitigationModel, now);
                if (!altMitigationModel.Faulted && altMitigationModel.Resource("ACTIVE_DEMI") > 0 &&
                    !CombatJobActionPolicy.WeaveFits(CombatJobActionPolicy.GcdRemaining(altMitigationModel), .75)) return false;
            }
            if (input.MedicineItem != 0)
                input = input with { MedicineItem = EquippedMedicine(member) };
            else if (input.Seat == PartyRole.PhysRangedDps)
                input = input with { Action = member.Proxy!.ClassJob == 23 ? 7405u : 16889u, Target = -((int)input.Seat + 1) };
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
        // Use the input's world time for short recasts and resource costs. AdvanceModel
        // reserves elapsed time before callbacks, so retries and incoming hits share one clock.
        AdvanceModel(npc, model, now);
        if (model.Faulted || !npc.IsAlive() || npc.ActionsLocked) return false;
        // A queued weave between the first sign and the ninjutsu turns the sequence into Rabbit Medium.
        if (model.JobRotationProfile == CombatNinja90Rotation.Level100 && !IsNinjutsuInput(input.Action) &&
            model.Resource("MUDRA") > 0) return false;
        if (model.JobRotationProfile == CombatScholarActionPolicy.Level100 && input.Action is 167 or 188)
        {
            int flow = (int)model.Resource("AETHERFLOW");
            if (flow == 0 && model.Actions(166).Any(skill => skill.Ready))
            {
                var refill = new FruPartyProfile.Input((int)((now - entered) * 1000), input.Seat, 166, -((int)input.Seat + 1), 0);
                if (TryInput(refill, now)) ObserveRecordedInput?.Invoke(refill, model, true);
                return false;
            }
            if (input.Action == 167 && flow > 0)
            {
                var refillIn = model.SecondsToNextCharge("cd_AETHERFLOW");
                var until = (now - entered + refillIn) * 1000;
                int assigned = due.Concat(CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < until))
                    .Count(r => r.Seat == input.Seat && r.TimeMs < until && r.Action is 188 or 189 or 3583 or 7434);
                if (CombatScholarActionPolicy.ReserveHealingStacks(flow, assigned)) return false;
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
        if (MayUseAbsoluteZeroAttack(input, out var usurper))
        {
            uint attack = model.Actions(16535).Any(skill => skill.Ready) ? 16535u : 25859u;
            input = input with { Action = attack, Target = (int)usurper!.BNpcBaseId };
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
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.RegenHealer && input.Action == 16535 &&
            input.Target == (int)EdenActor.Pandora && model.Resource("BLOOD_LILY") < 3)
            input = input with { Action = 25859 };
        // Paradise Lost deals its damage at the helper's release. Spend a ripe Blood
        // Lily on the original, or bloom the last lily while two GCDs still fit.
        if (phase == EdenPhase.Pandora && input.Seat == PartyRole.RegenHealer && input.Action == 25859 &&
            encounter.DamageTargets.FirstOrDefault() is { } pandora &&
            (pandora.Casting.ActionId == 40327 || model.Resource("BLOOD_LILY") == 3 &&
                (now - entered > 250 || CombatPartyBuffCoordinator.HasPhysicalRangedBurst(npc, world.Party.Get(PartyRole.PhysRangedDps)) && HasPartyBuff(npc, 2599, PartyRole.MeleeDpsB) ||
                 CombatInputs().Skip(cursor).TakeWhile(r => r.TimeMs < (now - entered + 3) * 1000)
                     .Any(r => r.Seat == PartyRole.RegenHealer && r.Action is 16531 or 16534))))
        {
            if (model.Actions(16535).Any(skill => skill.Ready)) input = input with { Action = 16535 };
            else if (model.Resource("BLOOD_LILY") == 2 && model.Actions(16534).Any(skill => skill.Ready))
                input = input with { Action = 16534, Target = 0 };
        }
        if (input.Target > 0 && input.Action is 25859 or 37009)
            input = input with { Action = CombatWhiteMageActionPolicy.AttackButton(model, input.Action) };
        if (input.Target > 0 && input.Action is 25859 or 16532 or 25865 or 16540 or 17870 &&
            (assignedLight ?? encounter.DamageTargets.Where(e => e.BNpcBaseId == input.Target && CombatAttackTarget.Available(e))
                .MinBy(e => Vector3.DistanceSquared(npc.Position, e.Position))) is { } spellTarget &&
            transport.TryBind(spellTarget, out var spellToken) && spellToken != null)
        {
            double? lifetime = encounter is FruEncounterScenario { TimeUntilPandoraRelease: { } release } ? release :
                spellTarget.EstimatedTargetableSeconds(world.DamageContext, now);
            if (encounter.TargetableFor(spellTarget) is { } untilHidden)
                lifetime = Math.Min(untilHidden, lifetime ?? double.PositiveInfinity);
            bool fillerFits = npc.MoveDestination == null;
            if (input.Action == 17870)
                fillerFits = !npc.IsForcedMoving && model.Actions(25865).FirstOrDefault(a => a.ActionId == 25865 && a.Ready) is { } broil &&
                    CastFitsMovement(broil.CastSeconds) && !retriedCasts.Contains(input);
            input = input with { Action = CombatJobActionPolicy.HealerDamageSpell(model, input.Action, spellToken, lifetime, fillerFits) };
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
        SimEnemy? ReaperTarget() => assignedLight ?? encounter.DamageTargets
            .Where(enemy => CombatAttackTarget.Available(enemy) && (input.Target <= 0 || enemy.BNpcBaseId == input.Target))
            .MinBy(enemy => Vector3.DistanceSquared(npc.Position, enemy.Position));

        // Manafication resets both counters. Weave it between complete combos or after
        // the third sword strike, when the earned three mana stacks survive the buff.
        if (npc.Proxy?.ClassJob == 35 && input.Action == 7521 &&
            CombatRedMageActionPolicy.ManaficationBreaksCombo(model)) return false;
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 &&
            CombatReaperActionPolicy.HoldsGenerator(input.Action, model.Resource("ENSHROUDED") > 0, model.Resource("PERFECTIO_PARATA") > 0))
        {
            if (model.Resource("ENSHROUDED") == 0 && ReaperTarget() is { } targetForFinisher)
            {
                // Keep Enshroud on hold without letting a refused finisher reserve the GCD.
                uint button = DeferPerfectio(npc, now) ? CombatJobActionPolicy.CurrentComboButton(model, 24373) : 36973u;
                var finisher = new FruPartyProfile.Input((int)((now - entered) * 1000), input.Seat, button, (int)targetForFinisher.BNpcBaseId, 0);
                if (TryInput(finisher, now)) ObserveRecordedInput?.Invoke(finisher, model, true);
            }
            return false;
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
        // Keep the recorded Soul Slice on the return and carry gauge through a fast kill.
        if (phase == EdenPhase.Both && now - entered >= 148.6f && input.Seat == PartyRole.MeleeDpsB && input.Action == 24394 &&
            encounter is not FruEncounterScenario { NeedsJointEnrageBurst: true } &&
            (encounter.DamageTargets.Sum(target => (long)target.Health) < 2_500_000 ||
             encounter.DamageTargets.All(target => target.Casting.ActionId is not (40245 or 40305)) &&
             CombatInputs().Skip(cursor).Any(next => next.Seat == input.Seat && next.Action == 24380))) return false;
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 39 &&
            (input.Action == 24394 && (phase != EdenPhase.Pandora || model.Resource("IDEAL_HOST") == 0 && model.Resource("SHROUD") < 50) &&
             due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24385) ||
             input.Action is 24395 or 24396 && model.Resource("ENSHROUDED") == 0 &&
             (phase == EdenPhase.Usurper || model.Resource("SHROUD") >= 50 || model.Resource("IDEAL_HOST") > 0) &&
             due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24394))) return false;
        if (model.JobRotationProfile == CombatNinja90Rotation.Level100 && input.Action is 7402 or 36960 && model.Resource("NINKI") < 100)
        {
            if (due.Any(other => other.Seat == input.Seat && other.Action == 16493)) return false;
            var elapsedMs = (now - entered) * 1000;
            var plan = CombatInputs();
            bool earnsFive = false;
            for (int next = cursor; next < plan.Count && plan[next].TimeMs <= elapsedMs + 6000; next++)
            {
                var button = plan[next];
                if (button.Seat != input.Seat) continue;
                if (button.Action == 16493)
                {
                    bool inReach = earnsFive && CombatAttackTarget.FirstReachable(npc, encounter.DamageTargets, 3) is { } enemy &&
                        (encounter.TargetableFor(enemy) ?? double.PositiveInfinity) > (button.TimeMs - elapsedMs) / 1000d;
                    if (!CombatNinja90Rotation.CanPayForBunshinAfterSpender(model.Resource("NINKI"), inReach)) return false;
                    break;
                }
                if (button.Action == 2240) earnsFive = true;
            }
        }
        if (npc.Proxy?.ClassJob == 30 &&
            due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && IsNinjutsuInput(prior.Action))) return false;
        // Retail records later mudras as 18805-7. The original job model accepts
        // Ten/Chi/Jin on the same buttons and validates the resulting sequence.
        uint? playerMudra = null;
        if (npc.Proxy?.ClassJob == 30 && input.Action is >= 18805 and <= 18807)
        {
            if (model.Resource("TEN_CHI_JIN") != 0 || (model.Resource("MUDRA") == 0 && model.Resource("KASSATSU") == 0)) return false;
            if (npc is SimPlayer) playerMudra = input.Action;
            input = input with { Action = MudraButton(input.Action) };
        }
        if (npc.Proxy?.ClassJob == 38 &&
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
        // A different Fall of Faith roll or a ticking Burnished Glory can leave a light
        // party below the next stack's damage. Spend an available healing GCD in range.
        if (phase == EdenPhase.Fatebreaker && input is { Seat: PartyRole.ShieldHealer, Action: 25865 } &&
            encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Fatebreaker) is { } bleedCaster &&
            (bleedCaster.Casting.ActionId == 40170 && world.Party.Get(PartyRole.CasterDps) is { } casterAtRisk &&
                casterAtRisk.IsAlive() && casterAtRisk.ConfirmedShieldHp == 0 && Vector3.DistanceSquared(npc.Position, casterAtRisk.Position) <= 20 * 20 ||
             world.Party.ActiveMembers().Count(member => member.FindStatus(2951, bleedCaster.GameObjectId) != null &&
                ((ulong)member.Health + member.ConfirmedShieldHp) * 2 < member.MaxHealth &&
                Vector3.DistanceSquared(npc.Position, member.Position) <= 20 * 20) >= 2) &&
            model.Actions(37013).Any(skill => skill.Ready))
        {
            input = input with { Action = 37013, Target = 0 };
        }
        if (phase == EdenPhase.Fatebreaker && input is { Seat: PartyRole.RegenHealer, Action: 25859 })
        {
            bool fallBaits = world.Party.ActiveMembers().Any(m => m.HasStatus(1051) || m.HasStatus(2304));
            var caster = encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.Fatebreaker);
            if (world.Party.ActiveMembers().Count(m => m.Health * 4UL < m.MaxHealth * 3UL &&
                (fallBaits || input.TimeMs == 119226 || caster != null && m.FindStatus(2951, caster.GameObjectId) != null) &&
                Vector3.DistanceSquared(npc.Position, m.Position) <= 20 * 20) >= 2)
            {
                uint heal = model.Actions(16534).Any(skill => skill.Ready) ? 16534u : 37010u;
                if (model.Actions(heal).Any(skill => skill.Ready)) input = input with { Action = heal, Target = 0 };
            }
        }
        if (model.JobRotationProfile == CombatRedMageActionPolicy.Level100 && input.Target > 0 && CombatRedMageActionPolicy.IsAttackGcd(input.Action) &&
            (assignedLight ?? encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } attackTarget)
        {
            var chosen = RedMageAttack(npc, attackTarget, model, input.Action, now);
            if (chosen == null) return false;
            input = input with { Action = chosen.ActionId };
        }
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora &&
            npc.Proxy?.ClassJob == 38 && input.Target > 0 && input.Action is 15989 or 15990 && model.Resource("ESPRIT_GAUGE") >= 80 &&
            model.Actions(16005).Any(skill => skill.Ready)) input = input with { Action = 16005 };
        if (phase is EdenPhase.Usurper or EdenPhase.Oracle or EdenPhase.Both or EdenPhase.Pandora && npc.Proxy?.ClassJob == 38 && input.Target > 0 &&
            input.Action is 15989 or 15990 or 15991 or 15992 or 16005 && model.Resource("ESPRIT_GAUGE") >=
            (model.Resource("DANCE_OF_THE_DAWN_READY") > 0 || phase == EdenPhase.Pandora && HasPartyBuff(npc, 1822, PartyRole.PhysRangedDps) ? 50 : 85))
        {
            uint dance = model.Resource("DANCE_OF_THE_DAWN_READY") > 0 ? 36985u : 16005u;
            if (model.Actions(dance).Any(skill => skill.Ready)) input = input with { Action = dance };
        }
        if (input.Target > 0 && CombatNinja90Rotation.EarnedRaiju(model, input.Action) is { } raiju)
            input = input with { Action = raiju.ActionId };
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && input.Target > 0 &&
            CombatReaperActionPolicy.EarnedWeaponskill(model, input.Action) is { } earnedReaping)
            input = input with { Action = earnedReaping.ActionId };
        if (phase == EdenPhase.Pandora && model.JobRotationProfile == CombatReaperActionPolicy.Level100 &&
            input.Target == (int)EdenActor.Pandora && input.Action is 24373 or 24374 or 24375 or 24380 or 24395 or 24396 &&
            model.Resource("ENSHROUDED") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0 &&
            model.Resource("PERFECTIO_PARATA") == 0 && model.Resource("IMMORTAL_SACRIFICE") > 0 &&
            model.Resource("BLOODSOWN_CIRCLE") == 0 && (HasPartyBuff(npc, 2599, PartyRole.MeleeDpsB) || now - entered >= 248f) &&
            model.Actions(24385).Any(a => a.Ready))
            input = input with { Action = 24385 };
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && input.Target > 0 &&
            input.Action is 24373 or 24374 or 24375 or 24380 && model.Resource("ENSHROUDED") == 0 && model.Resource("SOUL_REAVER") == 0 && model.Resource("EXECUTIONER") == 0)
        {
            if (!DeferPerfectio(npc, now) && model.Resource("PERFECTIO_PARATA") > 0 && model.Actions(36973).Any(a => a.Ready)) input = input with { Action = 36973 };
            else if (model.Resource("SOUL") <= 50 && model.Actions(24380).Any(a => a.Ready)) input = input with { Action = 24380 };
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
        if (input.Target > 0) input = input with { Action = CombatJobActionPolicy.CurrentComboButton(model, input.Action) };
        if (phase == EdenPhase.Pandora && input.Target == (int)EdenActor.Pandora)
        {
            if (input.Action is 3617 or 3623 or 3632 && model.Resource("DELIRIUM") == 0 &&
                model.Resource("BLOOD_GAUGE") >= (encounter is FruEncounterScenario { TimeUntilPandoraRelease: > 0 } ? 50 : 80) &&
                model.Actions(7392).Any(skill => skill.Ready)) input = input with { Action = 7392 };
        }
        if (input.Action is 15995 or 15996 && CombatJobActionPolicy.RecoverDancerAreaProc(model, input.Action) is { } filler &&
            Metadata(npc, filler.ActionId) is { } attackRow &&
            CombatAttackTarget.FirstReachable(npc, encounter.DamageTargets, attackRow.EffectiveRange,
                encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } reachable &&
            encounter.CanApplyPartyDamage(world, npc, reachable, filler.ActionId, world.DamageContext))
            input = input with { Action = filler.ActionId, Target = (int)reachable.BNpcBaseId };
        if (input.Target > 0 && model.JobRotationProfile == CombatJobActionPolicy.DancerCombo100 &&
            CombatJobActionPolicy.DancerAreaButton(input.Action, model.Resource("WINDMILL_COMBO") > 0) is var area && area != 0 &&
            Metadata(npc, area) is { CanTargetSelf: true, EffectRange: > 0 } areaRow &&
            encounter.DamageTargets.Count(enemy => encounter.CanApplyPartyDamage(world, npc, enemy, area, world.DamageContext) &&
                Vector3.Distance(npc.Position, enemy.Position) <= areaRow.EffectRange + enemy.HitboxRadius) >= 2 &&
            model.Actions(area).Any(skill => skill.ActionId == area && skill.Ready))
            input = input with { Action = area, Target = 0 };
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
        if (input.Target > 0 && model.JobRotationProfile == CombatDarkKnightActionPolicy.Level100 &&
            CombatDarkKnightActionPolicy.DeliriumWeaponskill(model, input.Action) is { } delirium)
        {
            action = delirium;
            input = input with { Action = delirium.ActionId };
        }
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && input.Target > 0 &&
            CombatReaperActionPolicy.ResolveAttack(model, input.Action, action) is { } reaper)
        {
            action = reaper;
            input = input with { Action = reaper.ActionId };
        }
        if (input.Target > 0 && now - entered >= input.TimeMs / 1000f + .45f &&
            (assignedLight ?? encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == input.Target)) is { } originalEnemy &&
            ReplacementWeaponskill(npc, originalEnemy, model, input.Action, action, now) is { } replacement)
        {
            action = replacement;
            input = input with { Action = replacement.ActionId };
        }
        if (model.JobRotationProfile == CombatPaladinActionPolicy.Level100 && input.Target > 0 &&
            (assignedLight ?? encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == input.Target)) is { } swordTarget &&
            CombatPaladinActionPolicy.SelectWeaponskill(model, input.Action, action, id =>
                Metadata(npc, id) is { } weapon && CombatAttackTarget.InRange(npc, swordTarget, weapon.EffectiveRange)) is { } sword)
        {
            action = sword;
            input = input with { Action = sword.ActionId };
        }
        if (action == null) return false;
        // Recorded attacks and ResolveAttack can both select Perfectio independently.
        // Re-enter normal target, range, mark and native checks with the earned strike or combo.
        if (input.Action == 36973 && DeferPerfectio(npc, now))
        {
            if (input.Target <= 0 || model.Resource("ENSHROUDED") > 0) return false;
            uint fallback = CombatReaperActionPolicy.EarnedStrike(model);
            if (fallback == 0) fallback = CombatJobActionPolicy.CurrentComboButton(model, 24373);
            if (model.Actions(fallback).FirstOrDefault(a => a.ActionId == fallback && a.Ready && (!a.HasCombo || a.ComboReady)) is not { } ready) return false;
            action = ready;
            input = input with { Action = fallback };
        }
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
        bool CastFitsMovement(float seconds) => seconds <= 0 || CanCastWhileSteering(npc) || npc.CastFitsBeforeDeparture(now, seconds) &&
            (!npc.NeedsCastTravel || CanPauseForCast(npc, now, seconds));
        if (input.Target > 0 && input.Action is 25859 or 25865 && action.CastSeconds > 0 &&
            (!CastFitsMovement(action.CastSeconds) || npc.MoveDestination != null && retriedCasts.Contains(input)))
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
        if (Metadata(npc, input.Action) is not { } row || !CastFitsMovement(action.CastSeconds)) return false;
        // Retried recorded attacks and fresh fillers spend the same GCD. Protect the
        // assigned support spell at submission, after all button substitutions.
        if (!preparing && input.Target > 0 && action.Kind == "spell" &&
            model.JobRotationProfile is CombatScholarActionPolicy.Level100 or CombatWhiteMageActionPolicy.Level100 &&
            (!HealerAttackFunded(input.Seat, model, action, now) || HealerAssignmentNeedsGcd(input.Seat, model, action, now))) return false;
        // When the earlier Death's Design GCD is delayed, Gluttony must wait for it.
        // Reversing these two recorded inputs cancels both real Executioner stacks.
        if (input.Action == 24393 && npc is SimPartyNpc && npc.Proxy?.ClassJob == 39 &&
            due.Any(prior => prior.Seat == input.Seat && prior.TimeMs < input.TimeMs && prior.Action == 24378)) return false;
        // The recorded cast has no actor target for these fields. Choose a real location from the
        // current formation; the job engine checks range, resources and each recipient on every tick.
        var groundRule = row.CastType == 7 && input.Target == 0
            ? CombatGroundEffectRules.Embedded.Placement(model.Snapshot.GetProperty("job").GetString()!, input.Action, 100) : null;
        Vector3? ground = groundRule == null ? null : FieldCentre(npc, groundRule);
        // The report can name the enemy hit by a caster-centred defensive pulse.
        // The actual input is self-targeted; its delayed area query still checks each enemy in range.
        bool selfPulse = input.Action == 7535 && row.CanTargetSelf && !row.CanTargetHostile ||
            npc is SimPlayer && input.Target > 0 && row.IsSelfCenteredCircle && !row.CanTargetHostile && !row.CanTargetParty && !row.CanTargetAlly;
        var target = ground.HasValue || selfPulse ? npc : input.Target < 0 ? world.Party.Get(-input.Target - 1) : input.Target == 0 && row.CanTargetSelf ? npc :
            assignedLight ?? encounter.DamageTargets.Where(e => e.BNpcBaseId == input.Target).OrderBy(e => Vector3.DistanceSquared(npc.Position, e.Position)).FirstOrDefault();
        if (target == null && encounter.CountdownTarget is { } opening && input.Target == opening.BNpcBaseId &&
            encounter.CanPrecast(npc, opening, input.Action, action.CastSeconds)) target = opening;
        // The helper resolves the eight-player hit using the original Usurper's outgoing debuffs.
        if (input.Action == 7560 && target is SimEnemy { BNpcBaseId: (uint)EdenActor.JointOracle } &&
            encounter.DamageTargets.FirstOrDefault(enemy => enemy.BNpcBaseId == (uint)EdenActor.JointUsurper &&
                enemy.Casting.ActionId == 40249 && CombatAttackTarget.Available(enemy) &&
                CombatAttackTarget.InRange(npc, enemy, row.EffectiveRange)) is { } afahSource)
            target = afahSource;
        if (phase == EdenPhase.Both && input.Action is 7432 or 3570 && npc.Proxy?.ClassJob == 24 &&
            encounter.DamageTargets.FirstOrDefault(enemy => enemy.Casting.ActionId is 40249 or 40304) is { } castingBoss)
        {
            var barEnd = now + castingBoss.Casting.Total * (1 - castingBoss.Casting.Progress);
            var vulnerable = world.Party.ActiveMembers().Where(member => member.IsAlive() &&
                (input.Action == 7432 ? !member.HasStatus(1218) : member.Health < member.MaxHealth) &&
                Vector3.Distance(npc.Position, member.Position) <= row.EffectiveRange + npc.HitboxRadius + member.HitboxRadius)
                .MinBy(member => ExpectedStackHealth(member, barEnd));
            if (vulnerable != null) target = vulnerable;
        }
        // Morn Afah compares live HP. Keep DoTs on their assigned original.
        // Only the automatic player or NPC input can choose another original for a direct attack.
        if (phase == EdenPhase.Both && input.Target is (int)EdenActor.JointUsurper or (int)EdenActor.JointOracle &&
            action.DamagePotency > 0 && !action.OverTime.EnumerateArray().Any() && row.CanTargetHostile)
        {
            var bosses = encounter.DamageTargets;
            var preferred = target as SimEnemy;
            if (bosses.Count == 2 && Math.Abs((long)bosses[0].Health - bosses[1].Health) > bosses[0].MaxHealth / 100)
                preferred = bosses[0].Health > bosses[1].Health ? bosses[0] : bosses[1];
            target = AimJointAttack(npc, bosses, preferred, row);
        }
        if (target == null || target.IsAlive() == action.Resurrection || (target != npc && Vector3.Distance(npc.Position, target.Position) >
            row.EffectiveRange + npc.HitboxRadius + target.HitboxRadius) || !transport.TryBind(target, out var token)) return false;
        if (model.JobRotationProfile == CombatReaperActionPolicy.Level100 && target is SimEnemy chosenEnemy &&
            action.Kind == "weaponskill" && input.Target > 0 && token != null &&
            CombatReaperActionPolicy.MarkWeaponskill(model, action.ActionId, token,
                encounter is FruEncounterScenario { TimeUntilPandoraRelease: { } lethal } ? lethal :
                chosenEnemy.EstimatedTargetableSeconds(world.DamageContext, now)) is { } mark &&
            Metadata(npc, mark.ActionId) is { } markRow && CombatAttackTarget.InRange(npc, chosenEnemy, markRow.EffectiveRange))
        {
            input = input with { Action = mark.ActionId };
            action = mark;
            row = markRow;
        }
        // Adloquium's cast can have ended before its shield arrives. Recheck on the next
        // input window so Deployment consumes its cooldown only with a real donor shield.
        if (input.Action == 3585 && !transport.HasConfirmedShield(model.SourceActor, token!, 297, 0)) return false;
        if (npc is SimPlayer player)
        {
            if (CombatNavigationActions.IsDirectionalDash(input.Action))
            {
                if (RouteDashFacing(player, input.Action) is not { } direction) return false;
                player.TurnTo(direction);
            }
            bool requested = ground is { } point
                ? RequestPlayerField?.Invoke(input.Action, player, world.Coordinates.ToGlobal(point), action.CastSeconds) == true
                : RequestPlayerInput?.Invoke(playerMudra ?? input.Action, player, target, action.CastSeconds) == true;
            if (!requested)
            {
                // Cover the next recorded GCD even when requests are three seconds apart.
                if (input.Action == 36973 && AssistedReaper(player)) perfectioRetryAfter = now + 3.25f;
                if (player.Proxy?.ClassJob == 35 && CombatRedMageActionPolicy.IsAttackGcd(input.Action)) redMagePlayerRetryAfter[input.Action] = now + 1.5f;
                return false;
            }
            if (action.CastSeconds > 0 && player.NeedsCastTravel && !CanCastWhileSteering(player)) player.TryPauseNavigationForCast(now, action.CastSeconds);
            AcceptedPlayerRequests++;
            return true;
        }
        return npc is SimPartyNpc actor && SubmitNpc(actor, target, model, row, action, input, ground, now);
    }

    internal bool MayUseAbsoluteZeroAttack(FruPartyProfile.Input input, out SimEnemy? boss)
    {
        boss = null;
        if (phase != EdenPhase.Usurper || input is not { Seat: PartyRole.RegenHealer, Target: 0, Action: 16534 or 37010 }) return false;
        boss = encounter.DamageTargets.FirstOrDefault(e => e.BNpcBaseId == (uint)EdenActor.Usurper &&
            e.Casting.ActionId == 40224 && CombatAttackTarget.Available(e) && !FruEncounterRules.MeetsAbsoluteZeroCheck(e.Health));
        return boss != null && world.Party.ActiveMembers().Count(m => m.Health == m.MaxHealth) == 8;
    }

    internal static bool FitsBeforeHealerAssignment(CombatJobModelAction attack, FruPartyProfile.Input next, float elapsedMs, bool needsGcd)
    {
        // Source timestamps can fall on either side of our decision frame. The assigned spell still goes first when both are due.
        var until = (next.TimeMs - elapsedMs) / 1000d;
        return CombatJobActionPolicy.FitsBeforeAssignment(attack, until + (needsGcd ? CombatAutomaticInput.DecisionInterval : 0), needsGcd);
    }

    private bool HealerAssignmentNeedsGcd(PartyRole seat, CombatJobModelBridge model, CombatJobModelAction attack, float now)
    {
        bool Support(FruPartyProfile.Input next) => next.Seat == seat && next.Target <= 0 && next.MedicineItem == 0 &&
            Natives.Data.Action(next.Action)?.ActionCategory == 2 && !MayUseAbsoluteZeroAttack(next, out _);
        if (due.Any(next => Support(next) && model.Actions(next.Action).Any(a => a.Ready))) return true;
        var elapsedMs = (now - entered) * 1000;
        var inputs = CombatInputs();
        for (var i = cursor; i < inputs.Count; i++)
        {
            var next = inputs[i];
            if (FitsBeforeHealerAssignment(attack, next, elapsedMs, true)) break;
            if (Support(next)) return true;
        }
        return false;
    }

    private float? RouteDashFacing(SimCharacter actor, uint action) => RouteDashFacing(world, actor, action);

    internal static float? RouteDashFacing(SimWorld world, SimCharacter actor, uint action) =>
        FruPositioning.MechanicOwnsMovement(actor) || world.Party.IsUsingLimitBreak(actor) ||
        actor.Proxy is not { Exists: true } proxy || actor.ClientPosition is not { } actual ? null :
            CombatNavigationActions.DashFacing(action, actor.Position, actor.MoveDestination, world.Obstacles, world.IsOutsideArena, actual, proxy.Rotation);

    private bool SubmitNpc(SimPartyNpc actor, SimCharacter target, CombatJobModelBridge model, CombatJobActionMetadata row,
        CombatJobModelAction action, FruPartyProfile.Input input, Vector3? ground, float now)
    {
        var context = world.DamageContext;
        if (target is SimEnemy hostile && !encounter.CanApplyPartyDamage(world, actor, hostile, input.Action, context) &&
            !encounter.CanPrecast(actor, hostile, input.Action, action.CastSeconds)) return false;
        if (!CombatCastMovement.CanWalkDuringCast(actor) && !actor.ReadyForStationaryCast(now, action.CastSeconds)) return false;
        var key = $"fru:{++sequence}";
        try
        {
            float? dashFacing = null;
            if (CombatNavigationActions.IsDirectionalDash(action.ActionId))
            {
                dashFacing = RouteDashFacing(actor, action.ActionId);
                if (dashFacing == null) return false;
            }
            if (!Press(actor, target, model, row, action, key, ground: ground.HasValue ? world.Coordinates.ToGlobal(ground.Value) : null)) return false;
            if (dashFacing is { } facing) actor.TurnTo(facing);
            casting[actor] = (key, target, context, now + action.CastSeconds, action.Resurrection, input);
            var provokeSource = input.Action == 7533 ? ActionActorSnapshot.Capture(actor) : null;
            var provokeTarget = input.Action == 7533 ? ActionActorSnapshot.Capture(target) : null;
            var sheet = Natives.Data.Action(action.ActionId);
            world.Party.Act(actor, new EnemyAction(action.ActionId)
            {
                Cast = new() { CastSecondsOverride = action.CastSeconds == 0 && sheet?.CastSeconds == 0 ? null : action.CastSeconds, FaceTarget = false },
                AllowCasterWalk = true,
                CompleteSourceCastAtBarEnd = action.CastSeconds > 0 && sheet is { IsPlayerAction: true, ActionCategory: 2 or 3, CastSeconds: > 0 },
                OnCastMoved = () =>
                {
                    InterruptMovingNpc(actor, model, key);
                },
                CanRelease = () => casting.TryGetValue(actor, out var active) && active.Key == key && current() && actor.IsAlive() &&
                    actor.AiEnabled && !actor.ActionsLocked && target.IsAlive() != action.Resurrection && world.DamageContext == context &&
                    (target is not SimEnemy enemy || encounter.CanApplyPartyDamage(world, actor, enemy, action.ActionId, context)),
                PrepareExternalResponse = ctx => ctx.RegisterExternalResponse(() =>
                {
                    casting.Remove(actor);
                    if (!Release(actor, target, model, key, input.Action)) return EnemyActionResponseDisposition.Uncertain;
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
            if (action.CastSeconds > 0 && actor.Casting.ActionExecutionId is { } castId)
            {
                // A rejected or interrupted source release can leave the CN client showing
                // the finished bar. Retire only this NPC's original execution and bar.
                uint barAction = action.ActionId;
                world.Events.AddUnowned(action.CastSeconds + 1.6f, () =>
                {
                    if (disposed || !current() || actor.Casting.ActionExecutionId != castId ||
                        actor.Proxy is not { Exists: true, IsCasting: true } native || native.CastActionId != barAction) return;
                    if (casting.TryGetValue(actor, out var pending) && pending.Key == key) Cancel(actor);
                    actor.Casting.Cancel(CastCancelReason.Silent);
                });
            }
            return true;
        }
        catch (InvalidOperationException error) { Cancel(actor); Report(actor, input.Action, error.Message); return false; }
    }

    private CombatJobModelAction? ReplacementWeaponskill(SimCharacter npc, SimEnemy enemy, CombatJobModelBridge model,
        uint planned, CombatJobModelAction? available, float now)
    {
        if (!CombatAttackTarget.Available(enemy) || planned == 24380 && phase is not (EdenPhase.Both or EdenPhase.Pandora) &&
            !(phase == EdenPhase.Ice && FreshUsurperPractice)) return null;
        return CombatJobActionPolicy.RecoverAttackGcd(model, planned, available,
            id => Metadata(npc, id) is { CanTargetHostile: true } row && CombatAttackTarget.InRange(npc, enemy, row.EffectiveRange),
            cast => cast <= 0 || npc.MoveDestination == null || CanPauseForCast(npc, now, cast));
    }

    private bool CanPauseForCast(SimCharacter member, float now, float castSeconds)
        => (member is SimPartyNpc || member is SimPlayer && DebugBotControl.Enabled && world.Party.IsBotDriven(member)) &&
            member.CastMoveBudget(now) >= MathF.Max(0, castSeconds - Plugin.Config.CastInterruptThreshold);

    // A different kill time can carry three earned stacks into the next boss, or leave the
    // caster short of both colours for the recorded sword combo. Only replace attack GCDs.
    private CombatJobModelAction? RedMageAttack(SimCharacter caster, SimEnemy boss, CombatJobModelBridge model,
        uint planned, float now)
    {
        var range = Vector3.Distance(caster.Position, boss.Position) - caster.HitboxRadius - boss.HitboxRadius;
        var leavingMelee = planned != 7527 && (caster.MoveDestination is { } dest &&
            Vector3.Distance(dest, boss.Position) - caster.HitboxRadius - boss.HitboxRadius > 2.92f ||
            caster.PlannedDepartureAt is { } dep && dep - now < 4.4f);
        var strandedBeyondMelee = range > 5.5f && (caster.MoveDestination is not { } moveDest ||
            Vector3.Distance(moveDest, boss.Position) - caster.HitboxRadius - boss.HitboxRadius > 3.5f);
        var lifetime = CombatAttackTarget.LongestObservedLifetime(encounter.DamageTargets, world.DamageContext, now);
        foreach (var id in CombatRedMageActionPolicy.AttackButtons(model, planned, encounter.TargetableFor(boss), lifetime, strandedBeyondMelee).Distinct())
        {
            if (caster is SimPlayer && redMagePlayerRetryAfter.GetValueOrDefault(id) > now) continue;
            if (Metadata(caster, id) is not { } row || row.EffectiveRange < range) continue;
            if (id == 7527 && planned != 7527 && (leavingMelee || range > row.EffectiveRange - (caster.NeedsCastTravel ? .25f : .08f))) continue;
            var action = model.Actions(id).FirstOrDefault(skill => skill.Ready);
            if (action == null || id is 25855 or 25856 && action.CastSeconds > 0) continue;
            if (!CanCastWhileSteering(caster) && action.CastSeconds > 0 && caster.NeedsCastTravel && !CanPauseForCast(caster, now, action.CastSeconds)) continue;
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
        if (action is 7535 or 7549 or 7560 && !(action == 7549 && model.JobRotationProfile == CombatJobActionPolicy.Monk100) && model.TryGetConfirmedStatusSequence(key, out _))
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
            !transport.DeployDivineVeil100(model.SourceActor, veil.EffectRange, Guid.NewGuid()))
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

    private void InterruptMovingNpc(SimPartyNpc npc, CombatJobModelBridge model, string key)
    {
        if (!casting.TryGetValue(npc, out var pending) || pending.Key != key) return;
        bool retry = !UsesAlternateRotation(npc) && !model.HasConfirmedPlannedInput(key) &&
            (pending.Input.Action == 24387 && encounter.DamageTargets.Count == 0 || retriedCasts.Add(pending.Input));
        Cancel(npc);
        npc.CastMovePauseRemaining = 0;
        if (!retry) return;
        int next = due.FindIndex(input => input.TimeMs > pending.Input.TimeMs);
        due.Insert(next < 0 ? due.Count : next, pending.Input);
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
        Natives.UserActions.RestoreSummonerBuddy();
        if (steeredPlayer != null) steeredPlayer.PlanSteeredArrival = false;
        foreach (var model in models.Values)
        {
            model.ActionConfirmed -= EnqueuePartyAction;
            model.Dispose();
        }
        if (world.PrepareEnemyDamageAbsorption == transport.PrepareEncounterShieldAbsorption)
            world.PrepareEnemyDamageAbsorption = previousAbsorption;
        transport.ClearExactShields();
        // Ground fields and shield readbacks still use the encounter maximum during teardown.
        if (playerHealth is { } saved && saved.Actor.Exists && saved.Actor.EntityId == saved.Entity &&
            world.Party.Player?.Proxy == saved.Actor && saved.Actor.MaxHealth == saved.Encounter)
            saved.Actor.TrySetEdenPlayerMaxHealth(saved.Entity, saved.Encounter, saved.Original);
        world.EnemyDamageConfirmed -= ReceiveEnemyDamage;
        dragoonMedicine?.Dispose();
        engine.Dispose();
        disposed = true;
    }
}
