#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Dsr;
using FFXIVClientStructs.FFXIV.Client.Game;
using Moniqi.Control.Protocol;
using RuntimeGame = AnoMech.Core.Game.Game;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime : IPlayerActionResponseResolver, IDsrNpcCombatResolver, IDisposable
{
    private readonly RuntimeGame game;
    private readonly CombatActionCatalog catalog;
    private readonly CombatActionCatalog npcCatalog;
    private readonly HealerManaRules healerManaRules;
    private readonly Queue<CombatResolutionResult> results = new();
    private CombatProfileObservation? profile;
    private CombatMnk100Context? mnk100Capture;
    private Dictionary<uint, int> globals = new();
    private ScenarioSession? owner;
    private OwnedWorldCombatTransport? transport;
    private CombatPlayerResponseResolver? resolver;
    private CombatAdloquiumService? adloquium;
    private readonly Dictionary<ushort,(ulong Target,IPreparedPlayerActionResponse Response)> adloquiumResponses=new();
    private readonly Queue<object> adloquiumResults=new();
    private CombatResolutionService? settlement;
    private CombatPeriodicResolutionService? periodic;
    private NpcManaRecoveryController? manaRecovery;
    private readonly Dictionary<SimPartyNpc, NpcOrdinaryPlan> activeNpcPlans = new();
    private readonly Dictionary<ushort, PlayerActionResponseDisposition> periodicPlayerOwnership = new();
    private double periodicPhase;
    private readonly Dictionary<SimPartyNpc, NpcOrdinaryState> npcStates = new();
    private readonly HashSet<string> reportedGaps = new();
    private double previousManaTime;
    private readonly HashSet<SimPartyNpc> pendingVitals = new();
    private PlayerManaSettlement? playerMana;
    private readonly Dictionary<ushort, (uint ActionId, ulong TargetId, PlayerManaQuote Quote)> playerManaQuotes = new();
    private readonly Queue<object> playerManaResults = new();
    private bool healingProbeReserved;
    private object? healingValidation;
    private object? allJobsValidation;
    private string reason = "Capture a current profile before entering practice.";
    public IReadOnlyList<CombatResolutionResult> Results => results.ToArray();
    private bool PracticeOverrideActive => PracticeJobOverride.Current?.Active == true;
    private PracticeJobProfile? ConfirmedPracticeProfile => PracticeOverrideActive ? PracticeJobOverride.Current?.ConfirmedProfile : null;
    public bool ProfileReady => PracticeOverrideActive ? ConfirmedPracticeProfile != null||PracticeJobOverride.Current?.ConfirmedMnk100!=null : profile?.Profiles.CurrentCoverage == true;
    public object Snapshot => new { Reason = reason, Profile = PracticeOverrideActive ? null : profile, Mnk100Capture=mnk100Capture, PracticeProfile = ConfirmedPracticeProfile, LastResults = Results, ManaRecovery = manaRecovery?.Results,
        NativePeriodicStatuses = CaptureNativePeriodicStatuses(), HealingValidation = healingValidation,
        ExactShields = transport?.CaptureExactShields(), IncomingFeedback = IncomingFeedbackSnapshot, ResurrectionFeedback = ResurrectionFeedbackSnapshot,
        EncounterIncoming = EncounterIncomingSnapshot, BossMod = BossModSnapshot,
        PartyAiStartup = PartyAiStartupSnapshot, DirectHitSettlement = DirectHitSettlementSnapshot, Attributes = AttributeSnapshot,
        PlayerInputSettlement = (Natives.UserActions as UserActions)?.InputSettlement,
        PlayerManaSettlement = playerManaResults.ToArray(), Adloquium = adloquiumResults.ToArray(), AllJobsEngine = allJobsValidation, JobModels = JobModelSnapshot,
        PlayerInputProbe=CapturePlayerInputProbeDiagnostics() };

    public object ValidateAllJobEngines()
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || game.Zone != null || ZoneControl.Current?.IsContained == true)
            throw new InvalidOperationException("All-job engine validation requires the idle Framework thread outside a local world.");
        using var engine = new EmbeddedJobEngine();
        var catalog = engine.Dispatch(new { op = "catalog" });
        var jobs = catalog.GetProperty("jobs").EnumerateArray().ToArray();
        if (jobs.Length != 21 || jobs.Any(j=>j.GetProperty("job").GetString()=="BLU")) throw new InvalidOperationException("The standard-job catalog does not match the configured scope.");
        var outcomes = new List<object>();
        var post90Gates = 0;
        var bellReactionChecked = false;
        var feyUnionHealingChecked = false;
        foreach (var entry in jobs)
        {
            var job = entry.GetProperty("job").GetString()!;
            var initial = engine.Dispatch(new { op = "create", id = job, job });
            var actions = engine.Dispatch(new { op = "actions", id = job }).GetProperty("actions").EnumerateArray().ToArray();
            var post90 = actions.Where(a => a.GetProperty("unlockLevel").GetInt32() > 90).ToArray();
            if (post90.Length == 0 || post90.Any(a => !a.GetProperty("availability").GetProperty("status")
                    .GetProperty("unavailableReasons").EnumerateArray().Any(r => r.GetString() == "skill not unlocked at provided level")))
                throw new InvalidOperationException("Post90 source skills bypassed the level90 gate: " + job);
            post90Gates += post90.Length;
            var probeAction = entry.GetProperty("probeAction").GetString();
            var selected = actions.Single(a => a.GetProperty("key").GetString() == probeAction &&
                a.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0);
            var action = selected.GetProperty("key").GetString();
            var accepted = engine.Dispatch(new { op = "press", id = job, action, sequence = "native-core-check-1" });
            if (!accepted.GetProperty("accepted").GetBoolean()) throw new InvalidOperationException("A ready source action was refused: " + job);
            var stepped = engine.Dispatch(new { op = "advance", id = job, seconds = 5 });
            if (stepped.GetProperty("time").GetDouble() != 5 || !stepped.GetProperty("events").EnumerateArray().Any(e =>
                    e.GetProperty("kind").GetString() == "damage" && e.GetProperty("args")[0].GetProperty("base").GetDouble() > 0))
                throw new InvalidOperationException("The source job event clock failed: " + job);
            if(job=="WHM")
            {
                Press("LITURGY_OF_THE_BELL","bell");
                var beforeHit=engine.Dispatch(new {op="advance",id=job,seconds=1});
                var hit=engine.Dispatch(new {op="confirmedDamage",id=job,sequence="model-hit",healthDamage=1,time=beforeHit.GetProperty("time").GetDouble(),@protected=false});
                bellReactionChecked=hit.GetProperty("triggered").GetBoolean() && hit.GetProperty("state").GetProperty("events").EnumerateArray().Any(e=>
                    e.GetProperty("kind").GetString()=="healing"&&e.GetProperty("args")[0].GetProperty("skill").GetString()=="LITURGY_TRIGGER");
                if(!bellReactionChecked)throw new InvalidOperationException("Bell model reaction did not emit healing.");
            }
            if(job=="SCH")
            {
                Press("AETHERFLOW","flow");engine.Dispatch(new {op="advance",id=job,seconds=1});
                Press("ENERGY_DRAIN","drain");engine.Dispatch(new {op="advance",id=job,seconds=1});
                Press("AETHERPACT","union");
                var healing=engine.Dispatch(new {op="advance",id=job,seconds=6});
                feyUnionHealingChecked=healing.GetProperty("events").EnumerateArray().Any(e=>e.GetProperty("kind").GetString()=="hot"&&
                    e.GetProperty("args")[0].GetProperty("skill").GetString()=="AETHERPACT"&&e.GetProperty("args")[0].GetProperty("expectedPotency").GetDouble()>0);
                if(!feyUnionHealingChecked)throw new InvalidOperationException("Fey Union model gauge tick did not heal.");
            }
            outcomes.Add(new { Job = job, Actions = actions.Length, Resources = initial.GetProperty("resources").GetArrayLength(),
                Action = action, Events = stepped.GetProperty("events").GetArrayLength(), Post90SkillGates = post90.Length });
            engine.Dispatch(new { op = "dispose", id = job });
            void Press(string skill,string sequence)
            {if(!engine.Dispatch(new {op="press",id=job,action=skill,sequence}).GetProperty("accepted").GetBoolean())throw new InvalidOperationException("Model mechanism fixture action refused: "+skill);}
        }
        return allJobsValidation = new { Source = "XIV in the Shell pinned executable job models in embedded in-process .NET JavaScript interpreter",
            SourceCommit = catalog.GetProperty("sourceCommit").GetString(), SourcePatch = catalog.GetProperty("sourcePatch").GetString(),
            JobCount = jobs.Length, Jobs = outcomes, Post90SkillGatesChecked = post90Gates,
            RuleProfile = catalog.GetProperty("ruleProfile").GetProperty("id").GetString(), HealerBarrierRules = CombatHealerBarrierRules.LoadEmbedded().Count,
            BellReactionModelChecked = bellReactionChecked, FeyUnionModelHealingChecked = feyUnionHealingChecked,
            ReactionInputs = "Synthetic model events only; no live incoming-damage ownership was transferred",
            AllPassed = true, ExternalWorkerProcess = false, NativeActorWrites = false,
            Scope = "All source job modules execute in the game process; source-level simulation validation. Native actor/effect ownership migration and current-CN calibration remain separate." };
    }

    public bool CanValidateNpcHealing => !healingProbeReserved && transport?.Ready == true && !game.GodMode &&
        game.Mode == SessionMode.Local && ReferenceEquals(owner, game.LastRun) && owner is { Ended: false, Paused: false } &&
        game.ActiveScenario is DsrScenario { CurrentPhaseId: "P1Knights", Encounter.Time: < 20 };
    public bool CanValidateNpcDefense => CanValidateNpcHealing;

    public object ValidateNpcDefenseReference()
    {
        if (!CanValidateNpcDefense || !EnsureOwner()) throw new InvalidOperationException("The fixed defense fixture requires early unprotected owned P1.");
        var target = game.World.Party.AllMembers().OfType<SimPartyNpc>().FirstOrDefault(bot => bot.ClassJob == 21);
        var source = game.World.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.IsActive && !enemy.Dead && enemy.Targetable && enemy.SpawnConfig.IsHostile);
        if (target == null || source == null || !transport!.TryBind(source, out var from) || !transport.TryBind(target, out var to) ||
            !transport.TryRead(to!, out var fresh, out _) || fresh == null ||
            !NpcDefensiveProfiles.TryGet(21, 90, out var profile, out _) || profile == null ||
            !CombatHealingProbeDefinition.TryBuild(25300, to!, fresh, 21, profile, IncomingDamageType.Magical,
                DsrCombatModifiers.ProbeIncomingContextKnown(source.ActiveStatuses.Select(s => s.StatusId), target.ActiveStatuses.Select(s => s.StatusId)), out var input, out _, out _) ||
            !CombatShieldDefinitions.TryGet(7388, 21, 90, out var shield) || shield == null ||
            !CombatShieldDefinitions.TryComputeBaseline(shield, fresh.MaxHealth, [], true, 0, out var shieldHp, out _) ||
            !CombatMitigationDefinitions.TryGet(7531, 21, 90, out var mitigation, out _) || mitigation == null)
            throw new InvalidOperationException("Fresh full-health WAR, reviewed shield/mitigation and neutral context are required; source statuses=" +
                string.Join(',', source?.ActiveStatuses.Select(s => s.StatusId) ?? []) + "; target statuses=" +
                string.Join(',', target?.ActiveStatuses.Select(s => s.StatusId) ?? []));
        healingProbeReserved = true;
        var label = CombatHealingProbeDefinition.Source + "; reviewed Shake shield component and Rampart status fixture, not complete action execution or original DSR damage";
        if (!transport.RegisterExactShield(to!, to!, (ushort)shield.StatusId, shieldHp, shield.DurationSeconds, label, out var rejection))
            throw new InvalidOperationException("Exact shield registration failed without retry: " + rejection);
        var initial = transport.CaptureExactShields();
        if (target.AddStatus((ushort)mitigation.StatusId, mitigation.DurationSeconds, 1, true, target.GameObjectId) == null)
            throw new InvalidOperationException("The sourced mitigation component was not installed.");
        target.RefreshExactShieldDisplay(transport);
        if (!CombatMitigationDefinitions.TryBuildStages([], [(ushort)mitigation.StatusId], out var stages, out rejection))
            throw new InvalidOperationException(rejection);
        var first = Pulse(10000, shieldHp);
        var partial = transport.CaptureExactShields();
        var second = Pulse(100000, first.Targets.Single().Result.ShieldRemaining);
        var depleted = transport.CaptureExactShields();
        healingValidation = new { Source = label, OriginalDsrDamageCalibrated = false, ComponentOnly = true, Target = to,
            InitialShieldHp = shieldHp, Initial = initial, First = first, Partial = partial, Second = second, Depleted = depleted,
            NativeStatuses = CaptureNativePeriodicStatuses(), Time = game.World.Events.Elapsed };
        return healingValidation;

        CombatIncomingBatchResult Pulse(uint basis, uint expectedShield)
        {
            var configured = input! with { Base = input!.Base! with { AmountBeforeTargetDefense = basis, Source = label },
                OrderedStages = input.OrderedStages!.SelectMany(stage => stage.Kind == IncomingDamageStageKind.Mitigation ? stages : new[] { stage }).ToArray(),
                ShieldAmount = expectedShield, ShieldSource = label + "; exact owned absolute-HP shield ledger" };
            var prediction = IncomingDamageCalculator.Calculate(configured);
            if (!prediction.Supported || prediction.HealthDamage >= target.Health) throw new InvalidOperationException("Defense fixture must remain nonlethal.");
            var id = Guid.NewGuid(); var delivery = new CombatDeliverySpec(25300, 0, 0, 0, 5, label + "; damage cue only, native absorption flags unestablished");
            var request = new CombatResolutionRequest(id, from!, to!, 25300, null, new Dictionary<uint, int>(), CombatResolutionFormula.IncomingDamage,
                null, delivery, new(false, 100, label), ExclusiveResponseOwnership: true, IncomingDamage: configured);
            var plan = settlement!.PrepareIncomingBatch(new(id, from!, 25300, delivery, new[] { request }), out var outcome);
            if (plan != null) outcome = settlement.ApplyIncomingBatch(plan);
            foreach (var result in outcome.Targets) Retain(result.Result);
            if (outcome.State != "applied") throw new InvalidOperationException("Defense fixture stopped without replay: " + outcome.Reason);
            return outcome;
        }
    }

    public object ValidateNpcHealingReference()
    {
        if (!CanValidateNpcHealing || !EnsureOwner()) throw new InvalidOperationException("The one-shot synthetic healing fixture requires an active, unprotected local P1 within its first20 seconds.");
        var target = game.World.Party.AllMembers().OfType<SimPartyNpc>().FirstOrDefault(bot => bot.ClassJob == 21);
        var source = game.World.Children.OfType<SimEnemy>().FirstOrDefault(enemy => enemy.IsActive && !enemy.Dead && enemy.Targetable && enemy.SpawnConfig.IsHostile);
        if (target == null || source == null || !transport!.TryBind(source, out var from) || !transport.TryBind(target, out var to) ||
            !transport.TryRead(to!, out var fresh, out _) || fresh == null ||
            !NpcDefensiveProfiles.TryGet(target.ClassJob, 90, out var defensive, out _) || defensive == null ||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(CombatHealingProbeDefinition.PresentationActionId, out _) ||
            !CombatHealingProbeDefinition.TryBuild(CombatHealingProbeDefinition.PresentationActionId, to!, fresh, target.ClassJob, defensive,
                IncomingDamageType.Magical, DsrCombatModifiers.ProbeIncomingContextKnown(source.ActiveStatuses.Select(s => s.StatusId),
                    target.ActiveStatuses.Select(s => s.StatusId)), out var input, out var predicted, out _))
            throw new InvalidOperationException("The synthetic fixture requires a fresh owned hostile NPC, full-health WAR, reviewed benchmark profile and neutral context.");
        var id = Guid.NewGuid();
        var delivery = new CombatDeliverySpec((ushort)CombatHealingProbeDefinition.PresentationActionId, 0, 0, 0, 5,
            CombatHealingProbeDefinition.Source + "; action25300 is a presentation cue only, not a calibrated attack definition.");
        var request = new CombatResolutionRequest(id, from!, to!, CombatHealingProbeDefinition.PresentationActionId, null,
            new Dictionary<uint, int>(), CombatResolutionFormula.IncomingDamage, null, delivery,
            new(false, 100, CombatHealingProbeDefinition.Source + "; explicitly bounded fixture selection within100m, not original mechanic geometry."),
            ExclusiveResponseOwnership: true, IncomingDamage: input);
        var batch = settlement!.PrepareIncomingBatch(new(id, from!, request.ActionId, delivery, new[] { request }), out var result);
        if (batch == null) throw new InvalidOperationException("Synthetic fixture was rejected before emission: " + result.Reason);
        healingProbeReserved = true;
        result = settlement.ApplyIncomingBatch(batch);
        foreach (var outcome in result.Targets) Retain(outcome.Result);
        healingValidation = new { Source = CombatHealingProbeDefinition.Source, OriginalDsrDamageCalibrated = false,
            ExecutionId = id, Target = to, TargetJob = target.ClassJob, HealthBefore = fresh.Health, Input = input, Predicted = predicted,
            NativeResult = result, Time = game.World.Events.Elapsed };
        if (result.State != "applied") throw new InvalidOperationException("Synthetic fixture did not confirm full application; it remains reserved and will not replay: " + result.Reason);
        return healingValidation;
    }

    private object[] CaptureNativePeriodicStatuses()
    {
        if (transport?.Ready != true) return [];
        var observations = new List<object>();
        var knownStatuses=new uint[]{158,1204,1871,1895,1191,1193,1457,297,1918,2607,2608,2609,2748,2749,2056,2604,2605,769,2611,2622,3003,3365,2833,2940,2941}
            .Concat(CombatPartyMitigationRules.Embedded.Rules.Select(rule=>(uint)rule.StatusId))
            .Concat(CombatPercentBarrierRules.Embedded.Rules.Select(rule=>(uint)rule.Status))
            .Concat(CombatLayeredBarrierRules.Embedded.Rules.SelectMany(rule=>new uint[]{rule.Status,rule.CounterStatus}))
            .Concat(CombatConditionalHealingRules.Embedded.Rules.SelectMany(rule=>new uint[]{rule.StatusId}.Concat(rule.Companions?.Select(c=>(uint)c.StatusId)??[]))).ToHashSet();
        if(liveJobEngine!=null)
            foreach(var rule in liveJobEngine.Dispatch(new{op="hitRecoveryCatalog"}).GetProperty("Rules").EnumerateArray())
                knownStatuses.Add(rule.GetProperty("StatusId").GetUInt32());
        foreach(var model in liveJobModels.Values.Concat(playerModel==null?[]:new[]{playerModel}))
        foreach(var rule in model.HealingPayloadRules)
        {
            if(rule.Hot is{} hot)knownStatuses.Add(hot.StatusId);
            foreach(var companion in rule.Companions)
            {
                knownStatuses.Add(companion.StatusId);
                knownStatuses.UnionWith(companion.ConflictingStatuses.Select(id=>(uint)id));
            }
        }
        foreach (var actor in game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).Take(64))
        {
            if (!transport.TryBind(actor, out var token) || actor.Proxy is not ICombatStatusReadback reader) continue;
            var statuses = reader.ReadCombatStatuses();
            observations.Add(new { token!.EntityId, token.GameObjectId, actor.Proxy.ClassJob,
                actor.MaxHealth,
                Supported = statuses != null,
                ShieldPercent = (actor.Proxy as ICombatShieldReadback)?.ReadCombatShieldPercent(),
                Statuses = statuses?.Where(status => knownStatuses.Contains(status.StatusId)).ToArray(),
                OtherStatuses = statuses?.Where(status => !knownStatuses.Contains(status.StatusId)).ToArray() });
        }
        return observations.ToArray();
    }

    public CombatSnapshot Capture()
    {
        var practiceActive = PracticeOverrideActive;
        var practice = ConfirmedPracticeProfile;
        var mnk100=PracticeJobOverride.Current?.ConfirmedMnk100;
        var actual=PracticeJobOverride.Current?.ConfirmedActualDsr;
        var preview = !practiceActive && actual == null && mnk100 == null ? attributeCapture?.Dsr90 : null;
        var numeric = actual?.Attributes.Numeric??mnk100?.Profile??preview?.Numeric??PlayerNumericProfile(practiceActive, practice, profile?.Profiles.ProjectedCoverage == true ? profile.Profiles.Projected605 : profile?.Profiles.Current);
        string Actor(uint entityId) => entityId == game.Player?.EntityId ? "玩家" :
            game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).FirstOrDefault(a => a.EntityId == entityId) switch
            { SimPartyNpc bot => bot.DisplayName, SimEnemy enemy => enemy.DisplayName, _ => entityId.ToString("X8") };
        return new CombatSnapshot
        {
            jobBridgeScope="21职业源内核共用执行链；机制覆盖与实机验证范围分别记录",
            jobModels=CaptureJobModels(),
            state = numeric == null ? "unavailable" : "reference",
            profileScope = actual!=null?$"实际装备同步90级／装等605；{(actual.ConfiguredPartyJobs==null?"进入前的小队加成":"模拟队伍加成 "+actual.Attributes.PartyBonusPercent+"%")}，无食物药水；实机校准待完成":mnk100!=null?"武僧100当前装备与实际属性；伤害治疗数值待实机核对":practiceActive ? practice == null ? "练习职业未完成原生确认；数值不可用" : "本地90级i605练习基准；非账号装备，未校准完整职业" : preview!=null?"进入前实际装备的90／605预览；尚未启用，不代表当前游戏属性": numeric == null ? "等待进入前属性" : profile!.Profiles.ProjectedCoverage ? "i605 装备同步参考属性" : "当前装备参考属性；未完成副本同步",
            reason = practiceActive ? PracticeJobOverride.Current?.Reason ?? "Practice profile unavailable." : preview!=null?attributeCaptureReason:reason, mainStat = numeric?.MainStat ?? 0, weaponDamage = numeric?.WeaponDamage ?? 0,
            level=numeric?.Level??0,criticalHit=actual?.Attributes.HitAttributes.CriticalHit??mnk100?.Stats.CriticalHit??preview?.HitAttributes.CriticalHit??0,
            directHit=actual?.Attributes.HitAttributes.DirectHit??mnk100?.Stats.DirectHit??preview?.HitAttributes.DirectHit??0,
            determination=numeric?.Determination??0,tenacity=numeric?.Tenacity??0,
            skillSpeed=actual?.Attributes.HitAttributes.SkillSpeed??mnk100?.Stats.SkillSpeed??preview?.HitAttributes.SkillSpeed??0,
            spellSpeed=actual?.Attributes.HitAttributes.SpellSpeed??mnk100?.Stats.SpellSpeed??preview?.HitAttributes.SpellSpeed??0,
            numericProfile=playerModel?.NumericProfileId??"",healingProfile=playerModel?.HealingProfileId??"",
            settledDirectHits=playerModel?.SettledDirectHits??0,settledDirectHeals=playerModel?.SettledDirectHeals??0,
            periodicProfile=playerModel?.PeriodicProfileId??"",settledPeriodicDamage=playerModel?.SettledPeriodicDamage??0,settledPeriodicHealing=playerModel?.SettledPeriodicHealing??0,
            autoProfile=playerModel?.AutoProfileId??"",settledAutoHits=playerModel?.SettledAutoHits??0,
            petProfile=playerModel?.PetProfileId??"",settledPetHits=playerModel?.SettledPetHits??0,
            attributeCapture=attributeCaptureReason,
            events = results.Select(result => new CombatEventSnapshot
            {
                executionId = result.ExecutionId.ToString("D"), actionId = result.ActionId, action = Natives.Data.ActionName(result.ActionId),
                source = Actor(result.SourceEntityId), target = Actor(result.TargetEntityId), state = result.State,
                nominalAmount = result.NominalAmount, appliedDelta = result.AppliedDelta,
                healthBefore = result.HealthBefore, healthAfter = result.HealthAfter,
                shieldAbsorbed = result.ShieldAbsorbed, shieldRemaining = result.ShieldRemaining,
                calibration = result.Calibration, reason = result.Reason,
                formulaRevision=result.FormulaRevision,sourceEntityId=result.SourceEntityId,targetEntityId=result.TargetEntityId,
                hasNumericEvidence=result.CalculationSteps?.ContainsKey("variance")==true,
                critical=result.CalculationSteps?.GetValueOrDefault("critical")==1,direct=result.CalculationSteps?.GetValueOrDefault("direct")==1,
                sourceTime=(double)(result.CalculationSteps?.GetValueOrDefault("sourceTime")??0),
                snapshotTime=(double)(result.CalculationSteps?.GetValueOrDefault("snapshotTime")??0),
                applicationTime=(double)(result.CalculationSteps?.GetValueOrDefault("applicationTime")??0),
                calculation=result.CalculationSteps?.Select(p=>new CombatCalculationStep{name=p.Key,value=(double)p.Value}).ToArray()??[],
            }).ToArray(),
        };
    }

    public ClientCombatRuntime(RuntimeGame game)
    {
        this.game = game;
        using var source = typeof(ClientCombatRuntime).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json")
            ?? throw new InvalidOperationException("The embedded combat catalog is unavailable.");
        using var reader = new StreamReader(source);
        var json = reader.ReadToEnd();
        catalog = CombatActionCatalog.FromJson(json);
        using var manaSource = typeof(ClientCombatRuntime).Assembly.GetManifestResourceStream("Moniqi.Combat.HealerMana.json")
            ?? throw new InvalidOperationException("The embedded healer MP rules are unavailable.");
        using var manaReader = new StreamReader(manaSource);
        healerManaRules = new(manaReader.ReadToEnd());
        var definitions = System.Text.Json.JsonSerializer.Deserialize<CombatActionSpec[]>(json)!.ToDictionary(spec => spec.ActionId);
        foreach (var job in new uint[] { 19, 20, 21, 22, 23, 24, 25, 27, 28 })
            if (NpcCombatPresets.TryGet(job, out var preset) && preset != null)
            {
                var state = new NpcOrdinaryState();
                var plan = state.Prepare(preset);
                if (NpcOrdinaryState.TryGetFallbackSpec(plan, out var definition, out _) && definition != null) definitions[definition.ActionId] = definition;
            }
        npcCatalog = new(definitions.Values);
        if (Natives.UserActions is UserActions actions) actions.DirectResponseResolver = this;
        game.RunStarting += ConfigureDragonsongPreparation;
        game.RunStarted += OnRunStarted;
        game.InstanceExited += ClearNextRunNpcAi;
        game.InstanceExited += ClearDirectHitSettlement;
        game.InstanceExited += RestoreDragonsongCombatSetting;
        game.InstanceExited += ClearPlayerAi;
    }

    // A Dragonsong run with the duty's numbers on (Configuration.DragonsongRealDamage): the bots fight
    // through DragonsongPartyCombat. Plan: Sources/DSR-SIM-PLAN.md.
    private bool DragonsongFight => game.Zone == AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance && Plugin.Config.DragonsongRealDamage &&
        game.Mode == SessionMode.Local && game.ActiveScenario != null;
    private AnoMech.Scenarios.Dragonsong.DragonsongPartyCombat? dragonsongCombat;

    private void OnRunStarted(RunScenarioParams parameters, bool local)
    {
        if (!local || parameters.Scenario is not DsrScenario&&!ActualDsrRun&&!DragonsongFight&&!BossModTrainingRun) return;
        try { EnsureOwner(); }
        catch (Exception error) { DiagnosticLog.Warn("[Combat] Run initialization failed: " + error); }
    }

    public void CaptureBeforeEntry()
    {
        profile = null; mnk100Capture=null; globals.Clear(); results.Clear();
        attributeCapture=null;attributeCaptureReason="No current attribute capture.";
        if (game.Zone != null || ZoneControl.Current?.IsContained == true)
        { reason = "A profile can only be captured before entering a local world."; return; }
        CaptureAttributeProfile();
        if(Plugin.ObjectTable.LocalPlayer is{Level:100} local&&local.ClassJob.RowId==20)
        {
            if(new CombatMnk100Reader().TryRead(out mnk100Capture,out reason))
                reason="MNK100 current attributes/weapon captured; select current-equipment MNK100 in the ready local world.";
            return;
        }
        if (!new CombatProfileReader().TryRead(out profile, out reason) || profile == null) return;
        var reader = new CombatStatsReader();
        if (!reader.TryReadGlobalNumber(68, out var job, out reason) || !reader.TryReadGlobalNumber(72, out var level, out reason))
        { profile = null; return; }
        globals = new() { [68] = checked((int)job), [72] = checked((int)level) };
        if (job != profile.ClassJobId || level != 90)
        { profile = null; reason = "Observed tooltip globals do not match the captured healer job/level."; return; }
        reason = profile.Profiles.CurrentCoverage ? "Ordinary reference formulas available; full-duty numeric calibration is pending." : string.Join("; ", profile.Profiles.Unsupported);
    }

    public IPreparedPlayerActionResponse? Prepare(PlayerAction action)
    {
        if (game.EdenParty is { } eden && eden.OwnsPlayerAction(action)) return new PreparedAdloquium(() => eden.ReleasePlayer(action));
        if(OwnsAction(action))return PreparePlayerModel(action);
        if (action.Step == PlayerActionStep.Resolved && action.SourceSequence != 0 && owner is { Ended: false } &&
            ReferenceEquals(owner, game.LastRun) && game.Mode == SessionMode.Local && ZoneControl.Current?.IsContained == true &&
            periodicPlayerOwnership.TryGetValue(action.SourceSequence, out var retained)) return new RetainedPeriodic(retained);
        if (!EnsureOwner()) return null;
        if(action.Step==PlayerActionStep.Resolved&&action.ActionType==ActionType.Action&&action.ActionId==185&&game.Player?.Proxy?.ClassJob==28)
            return PreparePlayerAdloquium(action);
        if (action.Step == PlayerActionStep.Resolved && action.ActionType == ActionType.Action && game.Player?.Proxy is { } player &&
            CombatPeriodicDefinitions.TryGet(action.ActionId, player.ClassJob, 90, out var definition, out _))
        {
            var request = BuildPeriodicRequest(action, definition!);
            if (request == null) return null;
            var plan = periodic!.Prepare(request, out var result);
            var selectedOwner = owner;
            if (plan != null) return WithPlayerMana(action, new PreparedPeriodic(periodic, plan, () => game.World.Events.Elapsed, disposition =>
            {
                if (ReferenceEquals(owner, selectedOwner) && selectedOwner is { Ended: false })
                    periodicPlayerOwnership[action.SourceSequence] = disposition;
            }));
            Retain(result);
            return result.ResponseEmissionStarted ? new RetainedPeriodic(result.State == "applied"
                ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain) : null;
        }
        var prepared = resolver?.Prepare(action);
        return prepared == null ? null : WithPlayerMana(action, prepared);
    }

    public void ObserveAccepted(PlayerAction action)
    {
        if (game.EdenParty is { } eden) { eden.AcceptPlayer(action); return; }
        if(BeginPlayerModel(action))return;
        if (action.ActionType != ActionType.Action || !EnsureOwner()) return;
        if (game.Player is not { Proxy: { MaxMana: 10000 } proxy } player || transport == null ||
            !healerManaRules.TryGet(proxy.ClassJob, action.ActionId, 90, out var rule) || rule == null ||
            !Plugin.Framework.IsInFrameworkUpdateThread || !transport.TryBind(player, out var source) || source == null ||
            ActionManager.Addresses.GetActionCost.Value == 0 ||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(action.ActionId, out var row) || row.PrimaryCostType != 3 ||
            row.PrimaryCostValue * 100u != rule.BaselineCost || !row.IsPlayerAction || row.ClassJobLevel > 90)
            return;
        var baseline = ActionManager.GetActionCost(ActionType.Action, action.ActionId, 1, 0, 0, 0);
        var contextual = ActionManager.GetActionCost(ActionType.Action, action.ActionId, 1, 0, 1, 0);
        if (!HealerManaRules.MatchesNativeCost(rule, baseline, contextual, player.HasStatus(155))) return;
        playerMana ??= new(source);
        var quote = playerMana.Prepare(action.SourceSequence, (uint)baseline, (uint)contextual, proxy.Mana, proxy.MaxMana, out _);
        if (quote != null) playerManaQuotes.TryAdd(action.SourceSequence, (action.ActionId, action.TargetId, quote));
    }

    public void ObserveInterrupted(PlayerAction action)
    {
        if (game.EdenParty is { } eden) { eden.InterruptPlayer(action); return; }
        if(OwnsAction(action)){InterruptPlayerModel(action);return;}
        playerManaQuotes.Remove(action.SourceSequence);
    }

    private IPreparedPlayerActionResponse WithPlayerMana(PlayerAction action, IPreparedPlayerActionResponse response,Func<bool>? responseCurrent=null)
    {
        if (game.Player?.Proxy is not { } sourceProxy ||
            !healerManaRules.TryGet(sourceProxy.ClassJob, action.ActionId, 90, out var rule) || rule == null) return response;
        if (playerMana == null || transport == null || game.Player is not { } player ||
            !playerManaQuotes.TryGetValue(action.SourceSequence, out var accepted) || accepted.ActionId != action.ActionId || accepted.TargetId != action.TargetId)
        {
            Retain(new(Guid.NewGuid(), "unsupported", "No matching accepted native MP quote was retained.", ActionId: action.ActionId,
                SourceEntityId: game.Player?.EntityId ?? 0));
            return new RetainedPeriodic(PlayerActionResponseDisposition.Owned);
        }
        var ledger = playerMana;
        var quote = accepted.Quote;
        var selectedOwner = owner;
        var baseline = ActionManager.GetActionCost(ActionType.Action, action.ActionId, 1, 0, 0, 0);
        var contextual = ActionManager.GetActionCost(ActionType.Action, action.ActionId, 1, 0, 1, 0);
        var costConfirmed = HealerManaRules.MatchesNativeCost(rule, baseline, contextual, player.HasStatus(155));
        return new PreparedPlayerMana(() =>
        {
            if(responseCurrent!=null&&!responseCurrent())return PlayerActionResponseDisposition.Fallback;
            var ready = ReferenceEquals(owner, selectedOwner) && ReferenceEquals(owner, game.LastRun) && transport.Ready &&
                ReferenceEquals(playerMana, ledger) && transport.TryBind(player, out var current) && current == quote.Source &&
                costConfirmed && player.Proxy is { } liveProxy && liveProxy.ClassJob == rule.JobId;
            var native = player.Proxy;
            var result = ledger.Commit(quote, new(quote.Source, native?.Mana ?? 0, native?.MaxMana ?? 0, ready,
                    costConfirmed ? (uint)contextual : null),
                q => new(true, player.TrySpendMana(q.Cost), "Owned native MP write/readback through the existing status delivery."));
            if (playerManaResults.Count == 64) playerManaResults.Dequeue();
            playerManaResults.Enqueue(new { action.ActionId, action.SourceSequence, NativeBaselineCost = quote.BaselineCost,
                NativeContextualCost = contextual, AcceptedNativeContextualCost = quote.Cost, Result = result,
                Scope = "Pinned XIV in the Shell healer cost rules with installed CN baselines; supported direct/periodic responses only. Cost rechecked before status handlers at resolution; passive player recovery and unadapted modifiers remain separate." });
            if (result.State != "applied") return PlayerActionResponseDisposition.Uncertain;
            var disposition = response.Commit();
            return disposition == PlayerActionResponseDisposition.Fallback ? PlayerActionResponseDisposition.Uncertain : disposition;
        });

    }

    private bool EnsureOwner()
    {
        if (game.ActiveScenario is not DsrScenario&&!ActualDsrRun&&!DragonsongFight&&!BossModTrainingRun || game.LastRun is not { Ended: false, Paused: false } run) return false;
        if (!ReferenceEquals(owner, run))
        {
            ClearModels(); previousModelTime = game.World.Events.Elapsed;
            periodic?.Dispose(); manaRecovery?.Dispose(); transport?.ClearExactShields();
            owner = run;
            ActivateDirectHitSettlement();
            healingProbeReserved = false; healingValidation = null;
            encounterIncomingArm = null; encounterIncomingValidation = null; encounterIncomingBridge = null;
            playerMana = null; playerManaQuotes.Clear(); playerManaResults.Clear();
            npcStates.Clear(); activeNpcPlans.Clear(); periodicPlayerOwnership.Clear(); reportedGaps.Clear(); pendingVitals.Clear(); previousManaTime = game.World.Events.Elapsed;
            adloquiumResponses.Clear();adloquiumResults.Clear();
            transport = new(game.World, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread,
                () => ReferenceEquals(owner, game.LastRun) && !run.Ended && !run.Paused && game.Mode == SessionMode.Local &&
                    (ZoneControl.Current?.IsContained == true || Natives.Zone?.IsActive == true))
            {
                ObserveRegisteredSummonerPet = DragonsongFight,
                NumericalDragonsongBarriers = DragonsongFight && directHitsEnabled
            };
            transport.DamageAdmissionPolicy = (source, target, action, category) => game.ActiveScenario is DsrScenario dsr
                ? dsr.QuoteOutgoingDamage(source, target, action, category)
                : AnoMech.Scenarios.Dragonsong.DragonsongFight.QuoteOutgoingDamage(game.World, source, target, category, action);
            transport.EncounterTargetEffectPolicy = target => game.ActiveScenario is AnoMech.Scenarios.Dragonsong.DragonsongRun
                && AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is{} encounter
                ? encounter.EncounterTargetEffects(target) : [];
            game.World.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
            transport.EncounterFriendlyDamageRecipient = () =>
                AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.RescueRecipient;
            transport.EncounterRecoveryPolicy = target =>
                AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.RescueRecovery is { } grant
                    && ReferenceEquals(grant.Target.Actor, target) ? grant : null;
            ConfigureShieldFeedback(transport);
            ConfigureIncomingFeedback(transport);
            ConfigureResurrectionFeedback(transport);
            settlement = new(npcCatalog, transport);
            periodic = new(transport, Retain);
            periodicPhase = game.World.Rng.NextDouble() * CombatPeriodicDefinitions.ReferenceTickIntervalSeconds;
            dragonsongCombat = DragonsongFight ? new(this, ordinaryDecisionBudget: 1) : null;
            manaRecovery = game.ActiveScenario is DsrScenario||DragonsongFight?new(game.World, bot => !liveJobModels.ContainsKey(bot) && !activeNpcPlans.ContainsKey(bot) && transport.TryBind(bot, out _)):null;
            resolver = new(new CombatResolutionService(catalog, transport), BuildRequest, Retain);
            adloquium = new(catalog,transport);
            if(game.ActiveScenario is DsrScenario||DragonsongFight)
                foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())pendingVitals.Add(bot);
        }
        if(transport?.Ready!=true)return false;
        ConfigureShieldFeedback(transport);
        ConfigureIncomingFeedback(transport);
        ConfigureResurrectionFeedback(transport);
        return true;
    }

    public void Tick()
    {
        if (game.EdenParty is { } eden)
        {
            eden.RequestPlayerInput = PlayerAiEnabled && !game.Paused && game.Mode == SessionMode.Local &&
                ZoneControl.Current?.IsContained == true && Natives.UserActions.Enabled ?
                (action, player, target, _) => SubmitPlayerPartyAbility(action, player, target)?.Accepted == true : null;
            return;
        }
        if (!EnsureOwner())
        {
            if (owner == null || owner.Ended || !ReferenceEquals(owner, game.LastRun))
            { ClearModels(); periodic?.Dispose(); manaRecovery?.Dispose(); transport?.ClearExactShields(); }
            // Standalone Eden mechanics own their navigation without a party combat model.
            if (PlayerAiEnabled && !(game.Mode == SessionMode.Local && game.Zone == Scenarios.Fru.FruZone.Instance &&
                game.ActiveScenario != null && !game.Paused)) game.Player?.StopMoving();
            return;
        }
        if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { } fight)
        {
            var selected = DragonsongFight && directHitsEnabled && ConfirmedPracticeProfile is { Level: 90 };
            fight.SourceOwnsP6Healing = selected;
            fight.SourceOwnsP1Support = selected;
            fight.BenchmarkPlayer = selected && PracticeJobOverride.Current is { OwnsActualDsr: false } ? game.Player : null;
        }
        // The run can seat its NPC party after RunStarted (the fake host does this one frame later,
        // and the live client can replace a late doppel). Keep newly visible seats in the vitals
        // queue so the source model is initialized instead of remaining permanently idle.
        if (DragonsongFight)
            foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
                if (!liveJobModels.ContainsKey(bot)) pendingVitals.Add(bot);
        InitializeNpcVitals();
        InitializePlayerModel();
        if (DragonsongFight && ConfirmedPracticeProfile is { Level: 90 } &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true, ThordanOpeningPending: true } checkpoint)
        {
            checkpoint.ConsumeThordanOpening();
            try
            {
                var party = game.World.Party.AllMembers().Select(member =>
                {
                    var model = member is SimPartyNpc bot ? liveJobModels.GetValueOrDefault(bot) :
                        ReferenceEquals(member, playerModelActor) ? playerModel : null;
                    if (model == null || !transport!.TryBind(member, out var token) || token != model.SourceActor)
                        throw new InvalidOperationException($"No current job session for {member.EntityId:X8}.");
                    return model;
                }).ToArray();
                CombatJobModelBridge.EnterThordanOpening(party);
            }
            catch (Exception error)
            {
                game.World.Fail("P2 opening cooldown reset failed: " + error.Message, freeze: true);
                return;
            }
        }
        var now = game.World.Events.Elapsed;
        ApplyPlayerAiCeaseFire();
        var modelsStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        TickModels(now);
        var inputsStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        TickPlayerAi(now);
        periodic!.Tick(now);
        manaRecovery?.Tick();
        var decisionsStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        // An ordinary decision can query a job's action rows (17-33ms in the interpreted engine); keep it off
        // the frame that advanced every model, and to one a frame (in-game timings, 2026-11-13).
        if (DragonsongFight) dragonsongCombat?.Update(game.World, ordinaryDecisions: !modelsAdvancedThisFrame);
        var finished = System.Diagnostics.Stopwatch.GetTimestamp();
        if (System.Diagnostics.Stopwatch.GetElapsedTime(modelsStarted, finished).TotalMilliseconds >= 16 && Environment.TickCount64 >= nextCombatTimingReport)
        {
            nextCombatTimingReport = Environment.TickCount64 + 5000;
            DiagnosticLog.Warn($"[CombatTick] Models {System.Diagnostics.Stopwatch.GetElapsedTime(modelsStarted, inputsStarted).TotalMilliseconds:F2}ms; player/periodic {System.Diagnostics.Stopwatch.GetElapsedTime(inputsStarted, decisionsStarted).TotalMilliseconds:F2}ms; NPC decisions {System.Diagnostics.Stopwatch.GetElapsedTime(decisionsStarted, finished).TotalMilliseconds:F2}ms.");
        }
        if(game.ActiveScenario is not DsrScenario&&!DragonsongFight)return;
        var ticks = NpcOrdinaryState.SharedManaTicks(previousManaTime, now, 3);
        previousManaTime = now;
        if (ticks <= 0) return;
        foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
            if (!bot.Dead && !liveJobModels.ContainsKey(bot) && NpcCombatPresets.TryGet(bot.ClassJob, out var preset) && preset != null)
                bot.RestoreMana(checked((uint)(ticks * NpcOrdinaryState.ManaPerCombatTick(preset))));
    }

    private long nextCombatTimingReport;

    private void InitializeNpcVitals()
    {
        foreach (var bot in pendingVitals.ToArray())
        {
            if (!NpcCombatPresets.TryGet(bot.ClassJob, out var preset) || preset is not { MaxHealth: > 0 })
            { pendingVitals.Remove(bot); continue; }
            if (CurrentNpcPartyPreset(preset) is not { } composed) continue;
            preset = composed;
            var state = TryInitializeNpcVitals(bot, preset.MaxHealth, transport!.TryBind(bot, out _), maximum =>
                bot.Proxy is BattleCharaProxy native && native.ConfigurePracticeMaxHealth(maximum));
            if (state == NpcVitalsInitialization.Pending) continue;
            pendingVitals.Remove(bot);
            if (state == NpcVitalsInitialization.SkippedAfterDamage)
                DiagnosticLog.Warn("[Combat] NPC max HP initialization was skipped after damage: " + bot.DisplayName);
        }
    }

    internal enum NpcVitalsInitialization { Pending, Complete, SkippedAfterDamage, SkippedDead }

    internal static NpcVitalsInitialization TryInitializeNpcVitals(SimPartyNpc bot, uint maximum, bool bound, Func<uint, bool> configure)
    {
        if (!bound || bot.Proxy is not { Exists: true } native) return NpcVitalsInitialization.Pending;
        if (bot.Dead) return NpcVitalsInitialization.SkippedDead;
        if (native.MaxHealth == 0) return NpcVitalsInitialization.Pending;
        if (native.Health == 0) return NpcVitalsInitialization.SkippedDead;
        if (native.MaxHealth == maximum) return NpcVitalsInitialization.Complete;
        if (native.Health != native.MaxHealth) return NpcVitalsInitialization.SkippedAfterDamage;
        if (native.MaxMana != 10000) return NpcVitalsInitialization.Pending;
        return configure(maximum) ? NpcVitalsInitialization.Complete : NpcVitalsInitialization.Pending;
    }

    private NpcOrdinaryState State(SimPartyNpc source)
    {
        if (!npcStates.TryGetValue(source, out var state)) npcStates.Add(source, state = new());
        return state;
    }

    private void ReportNpcGap(SimPartyNpc source, SimCharacter target, uint actionId, string gap)
    {
        if (!reportedGaps.Add(source.EntityId + ":" + actionId + ":" + gap)) return;
        Retain(new(Guid.NewGuid(), "unsupported", gap, ActionId: actionId, SourceEntityId: source.EntityId, TargetEntityId: target.EntityId));
    }

    private static unsafe float? Range(uint actionId, int sheetRange)
    {
        if (sheetRange >= 0) return sheetRange;
        if (ActionManager.Addresses.GetActionRange.Value == 0) return null;
        var range = ActionManager.GetActionRange(actionId);
        return float.IsFinite(range) && range is >= 0 and <= 100 ? range : null;
    }

    private static byte DeliveryAttackType(uint sheetType, bool magic) => sheetType is >= 1 and <= 6 ? (byte)sheetType : magic ? (byte)5 : (byte)1;

    private NpcOrdinaryPlan PrepareNpcState(SimPartyNpc source, SimCharacter target, NpcCombatPreset preset,
        CombatPeriodicDefinition? periodicAction = null, NpcHealingAction? healingAction = null)
    {
        var relative = source.Position - target.Position;
        bool? flank = null;
        if (relative.X * relative.X + relative.Z * relative.Z > .0001f)
        {
            var facing = MathF.Abs(MathF.IEEERemainder(MathF.Atan2(relative.X, relative.Z) - target.Rotation, MathF.PI * 2));
            flank = facing >= MathF.PI / 4 && facing <= MathF.PI * .75f;
        }
        return State(source).Prepare(preset, checked((int)source.Proxy!.MaxMana), game.World.Events.Elapsed, flank, periodicAction, healingAction);
    }

    public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
    {
        plan = null;
        if(ReferenceEquals(world,game.World)&&EnsureOwner()&&CombatJobCatalog.Find(source.ClassJob)!=null)
            return TryPrepareModelSupport(source,preset,out plan);
        if (!ReferenceEquals(world, game.World) || !EnsureOwner() || source.ClassJob != preset.JobId || source.Proxy is not { MaxMana: 10000 } ||
            preset.JobId is not (24 or 28) || manaRecovery?.IsBusy(source) == true || activeNpcPlans.ContainsKey(source) ||
            !transport!.TryBind(source, out var from)) return false;
        var targets = new List<NpcHealingTarget<SimCharacter>>();
        foreach (var member in world.Party.AllMembers())
            if (member.Proxy is { } proxy && transport.TryBind(member, out var to))
                targets.Add(new(member, proxy.Health, proxy.MaxHealth, !member.Dead, true, true,
                    periodic!.NeedsRefresh(from!, to!, 158, world.Events.Elapsed)));
        var decision = NpcHealingPolicy.Select(preset.JobId, preset.Profile.Level, true, targets, new(.6m, 1000));
        if (decision.Target is not { } target || !KnownModifiers(source, target) || !transport.TryBind(target, out var targetToken)) return false;
        NpcHealingAction? heal = null;
        CombatPeriodicDefinition? hot = null;
        if (decision.Kind == NpcHealingKind.Direct)
        {
            if (!NpcHealingPolicy.TryGet(preset.JobId, preset.Profile.Level, out heal)) return false;
        }
        else if (decision.Kind != NpcHealingKind.Periodic ||
            !CombatPeriodicDefinitions.TryGet(decision.ActionId, preset.JobId, preset.Profile.Level, out hot, out _)) return false;
        var ordinary = PrepareNpcState(source, target, preset, hot, heal);
        if (!ordinary.Supported || !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(ordinary.ActionId, out var row)) return false;
        var range = NpcActionRange(source,row.Range);
        if (range == null) return false;
        if (System.Numerics.Vector3.Distance(source.Position, target.Position) <= range + source.HitboxRadius + target.HitboxRadius)
        {
            CombatResolutionResult result;
            var accepted = hot != null
                ? periodic!.Prepare(NpcPeriodicRequest(from!, targetToken!, source, target, preset, ordinary, Guid.NewGuid()), out result) != null
                : settlement!.Prepare(NpcRequest(from!, targetToken!, source, target, preset, ordinary, Guid.NewGuid(), row), out result) != null;
            if (!accepted) { ReportNpcGap(source, target, ordinary.ActionId, result.Reason); return false; }
        }
        plan = new(target, new(ordinary.CastMilliseconds / 1000f, ordinary.RecastMilliseconds / 1000f,
            checked((uint)ordinary.ManaCost), range.Value, ordinary.ActionId, ordinary));
        return true;
    }

    public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
    {
        plan = null;
        if (!ReferenceEquals(world, game.World) || !EnsureOwner() || source.ClassJob != preset.JobId || source.Proxy == null ||
            manaRecovery?.IsBusy(source) == true || activeNpcPlans.ContainsKey(source)) return false;
        if (CombatJobCatalog.Find(source.ClassJob)!=null) return TryPrepareModel(source, target, preset, out plan);
        if (!transport!.TryBind(source, out var sourceToken) || !transport.TryBind(target, out var targetToken) || source.Proxy.MaxMana != 10000) return false;
        CombatPeriodicDefinition? dot = null;
        var dotAction = preset.JobId switch { 24 => 16532u, 28 => 16540u, _ => 0u };
        if (CombatPeriodicDefinitions.TryGet(dotAction, preset.JobId, 90, out var candidate, out _) &&
            periodic!.NeedsRefresh(sourceToken!, targetToken!, candidate!.StatusId, world.Events.Elapsed)) dot = candidate;
        var ordinary = PrepareNpcState(source, target, preset, dot);
        if (!ordinary.Supported)
        {
            if (ordinary.BardPlan?.Reason != "Neither BRD lane is ready.") ReportNpcGap(source, target, ordinary.ActionId, ordinary.Reason);
            return false;
        }
        if (dot == null)
        {
            NpcOrdinaryState.TryGetFallbackSpec(ordinary, out var spec, out _);
            if (spec == null) npcCatalog.TryGet(ordinary.ActionId, out spec);
            if (spec is not { Effects.Length: 1 } || spec.Effects[0].Kind != CombatEffectKind.Damage)
            { ReportNpcGap(source, target, ordinary.ActionId, "No source-backed ordinary NPC damage definition is available."); return false; }
        }
        if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(ordinary.ActionId, out var row)) return false;
        if (!KnownModifiers(source, target)) return false;
        var range = NpcActionRange(source,row.Range);
        if (range == null) return false;
        if (System.Numerics.Vector3.Distance(source.Position, target.Position) <= range + source.HitboxRadius + target.HitboxRadius)
        {
            CombatResolutionResult result;
            var supported = dot == null
                ? settlement!.Prepare(NpcRequest(sourceToken!, targetToken!, source, target, preset, ordinary, Guid.NewGuid(), row), out result) != null
                : periodic!.Prepare(NpcPeriodicRequest(sourceToken!, targetToken!, source, target, preset, ordinary, Guid.NewGuid()), out result) != null;
            if (!supported)
            { ReportNpcGap(source, target, ordinary.ActionId, result.Reason); return false; }
        }
        plan = new(ordinary.CastMilliseconds / 1000f, ordinary.RecastMilliseconds / 1000f, checked((uint)ordinary.ManaCost), range.Value, ordinary.ActionId, ordinary);
        return true;
    }

    public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
    {
        if (modelPlans.TryGetValue(plan, out var model))
            return ReferenceEquals(world, game.World) && EnsureOwner() && model.Source == source && source.ClassJob == preset.JobId && BeginModel(source,plan);
        if (!ReferenceEquals(world, game.World) || !EnsureOwner() || source.ClassJob != preset.JobId ||
            activeNpcPlans.ContainsKey(source) || manaRecovery?.IsBusy(source) == true ||
            plan.NumericPlan is not { } numeric || numeric.ActionId != plan.ActionId || !State(source).MarkStarted(numeric)) return false;
        activeNpcPlans[source] = numeric;
        return true;
    }

    public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan)
    {
        if (modelPlans.ContainsKey(plan)) { CancelModel(source,plan); return; }
        if (plan.NumericPlan is { } numeric && npcStates.TryGetValue(source, out var state)) state.CancelStarted(numeric);
        if (activeNpcPlans.TryGetValue(source, out var current) && ReferenceEquals(current, plan.NumericPlan)) activeNpcPlans.Remove(source);
    }

    public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
    {
        if (modelPlans.ContainsKey(plan))
            return ReferenceEquals(world, game.World) && EnsureOwner() && source.ClassJob == preset.JobId && ResolveModel(source, target, plan);
        if (plan.NumericPlan is not { Supported: true } numeric || numeric.ActionId != plan.ActionId) return false;
        try { return ResolveNpc(world, source, target, preset, executionId, numeric); }
        finally { if (activeNpcPlans.TryGetValue(source, out var current) && ReferenceEquals(current, numeric)) activeNpcPlans.Remove(source); }
    }

    public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
    {
        if(modelPlans.ContainsKey(plan))return ReferenceEquals(world,game.World)&&EnsureOwner()&&source.ClassJob==preset.JobId&&ResolveModel(source,target,plan);
        if (!world.Party.AllMembers().Any(member => ReferenceEquals(member, target)) ||
            plan.NumericPlan is not { Supported: true } numeric || numeric.ActionId != plan.ActionId ||
            numeric.HealingAction == null && numeric.PeriodicAction?.Kind != CombatPeriodicKind.Healing) return false;
        try { return ResolveNpc(world, source, target, preset, executionId, numeric); }
        finally { if (activeNpcPlans.TryGetValue(source, out var current) && ReferenceEquals(current, numeric)) activeNpcPlans.Remove(source); }
    }

    public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId)
        => source.Proxy != null && ResolveNpc(world, source, target, preset, executionId, PrepareNpcState(source, target, preset));

    private bool ResolveNpc(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, NpcOrdinaryPlan ordinary)
    {
        if (!ReferenceEquals(world, game.World) || !EnsureOwner() || source.ClassJob != preset.JobId ||
            !transport!.TryBind(source, out var sourceToken) || !transport.TryBind(target, out var targetToken) ||
            source.Proxy == null) return false;
        var state = State(source);
        if (!ordinary.Supported || ordinary.JobId != preset.JobId || ordinary.Revision != state.Revision ||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(ordinary.ActionId, out var row)) return false;
        CombatResolutionResult result;
        if (ordinary.PeriodicAction != null)
        {
            var request = NpcPeriodicRequest(sourceToken!, targetToken!, source, target, preset, ordinary, executionId);
            var plan = periodic!.Prepare(request, out result);
            if (plan != null) result = periodic.Apply(plan, world.Events.Elapsed);
            else Retain(result);
        }
        else
        {
            result = settlement!.Resolve(NpcRequest(sourceToken!, targetToken!, source, target, preset, ordinary, executionId, row));
            Retain(result);
        }
        var committed = result.State == "applied" && state.Commit(ordinary, world.Events.Elapsed);
        if (committed && ordinary.ManaOnApplication > 0)
            source.RestoreMana(checked((uint)ordinary.ManaOnApplication));
        if (!committed) state.CancelStarted(ordinary);
        return committed;
    }

    private CombatResolutionRequest NpcRequest(CombatActorToken sourceToken, CombatActorToken targetToken,
        SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, NpcOrdinaryPlan ordinary, Guid executionId, Lumina.Excel.Sheets.Action row)
    {
        var formula = ordinary.HealingAction != null ? CombatResolutionFormula.Level90DirectHealing :
            preset.Action.Formula == DirectFormula.PhysicalDamage ? CombatResolutionFormula.PhysicalDamage : CombatResolutionFormula.CasterDamage;
        var modifiers = KnownModifiers(source, target);
        NpcOrdinaryState.TryGetFallbackSpec(ordinary, out var definition, out _);
        return new(executionId, sourceToken, targetToken, ordinary.ActionId, ordinary.Profile,
            new Dictionary<uint, int> { [68] = (int)preset.JobId, [72] = 90 }, formula,
            new(modifiers, (ordinary.ActionOverride?.Scope ?? preset.Action.Scope) + "; only reviewed neutral statuses; no random critical/direct-hit model",
                ExtraDamageMultiplier: ordinary.DamageMultiplier, ExtraDamageMultiplierSource: NpcOrdinaryState.SourceRevision),
            new((ushort)row.RowId, 0, 0, 0, ordinary.HealingAction != null ? (byte)0 : DeliveryAttackType(row.AttackType.RowId, preset.Action.Formula == DirectFormula.CasterDamage),
                "Reference NPC single-target delivery; inherited weapon subtype uses physical/magic classification, exact subtype and timing uncalibrated",
                ordinary.ActiveComboActionId != 0 ? CombatComboMarker.Continuation : CombatComboMarker.Starter),
            new(row.CanTargetAlly, NpcActionRange(source,row.Range), "Installed CN Action plus actual source NPC preset Item range"),
            ExclusiveResponseOwnership: true, ActiveComboActionId: ordinary.ActiveComboActionId, NpcActionDefinition: definition);
    }

    private CombatNumericProfile? PlayerNumericProfile(bool practiceActive, PracticeJobProfile? confirmed, CombatNumericProfile? captured)
    {
        if (practiceActive && directHitsEnabled && DragonsongFight && confirmed is { Level: 90 })
        {
            if (OwnsJobState && playerModelJob == confirmed.JobId) return playerModel!.BaseNumericProfile;
            return SelectNumericProfile(true, confirmed, null, CurrentNpcPartyPreset);
        }
        return SelectNumericProfile(practiceActive, confirmed, captured);
    }

    internal static CombatNumericProfile? SelectNumericProfile(bool practiceActive, PracticeJobProfile? confirmed,
        CombatNumericProfile? captured, Func<NpcCombatPreset, NpcCombatPreset?>? partyPreset = null)
    {
        if (!practiceActive) return captured;
        if (confirmed == null || !PracticeJobProfile.IsReviewed(confirmed)) return null;
        if (partyPreset == null) return confirmed.Profile;
        return NpcCombatPresets.TryGet(confirmed.JobId, out var preset) && preset != null ? partyPreset(preset)?.Profile : null;
    }

    private bool TryPlayerNumericContext(SimPlayer player, out CombatNumericProfile? numeric,
        out IReadOnlyDictionary<uint, int> selectedGlobals, out uint selectedJob, out int? spellSpeed)
    {
        numeric = null; selectedGlobals = globals; selectedJob = 0; spellSpeed = null;
        if (player.Proxy == null) return false;
        if (PracticeOverrideActive)
        {
            if(PracticeJobOverride.Current?.ConfirmedActualDsr is{} actual&&player.Proxy.ClassJob==actual.Practice.JobId)
            {
                numeric=actual.Attributes.Numeric;selectedGlobals=actual.Practice.Globals;selectedJob=actual.Practice.JobId;spellSpeed=actual.Practice.SpellSpeed;return true;
            }
            if(PracticeJobOverride.Current?.ConfirmedMnk100 is{} mnk&&player.Proxy.ClassJob==20&&player.EntityId==mnk.Stats.EntityId)
            {
                numeric=mnk.Profile;selectedGlobals=new Dictionary<uint,int>{{68,20},{72,100}};selectedJob=20;spellSpeed=mnk.Stats.SpellSpeed;return true;
            }
            var practice = ConfirmedPracticeProfile;
            if (practice == null || !PracticeJobProfile.IsReviewed(practice) || player.Proxy.ClassJob != practice.JobId) return false;
            numeric = PlayerNumericProfile(true, practice, null); selectedGlobals = practice.Globals; selectedJob = practice.JobId; spellSpeed = practice.SpellSpeed;
            return numeric != null;
        }
        if (profile?.Profiles.CurrentCoverage != true || profile.EntityId != player.EntityId) return false;
        selectedJob = profile.ClassJobId;
        numeric = profile.Profiles.ProjectedCoverage ? profile.Profiles.Projected605 : profile.Profiles.Current;
        spellSpeed = profile.Profiles.ProjectedCoverage ? profile.ProjectedSpellSpeed : profile.CurrentSpellSpeed;
        return numeric != null;
    }

    private CombatResolutionRequest? BuildRequest(PlayerAction action)
    {
        if (transport == null || game.Player is not { } player || player.Proxy == null ||
            !TryPlayerNumericContext(player, out var numeric, out var selectedGlobals, out var selectedJob, out _)) return null;
        catalog.TryGet(action.ActionId, out var spec);
        var sheet = Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>();
        if (!sheet.TryGetRow(action.ActionId, out var row)) return null;
        var definition = CombatHealerJobs.Find(player.Proxy.ClassJob);
        var category = row.ClassJobCategory.Value;
        var member = definition != null && category.GetType().GetProperty(definition.Category)?.GetValue(category) is true;
        var secondaryCoverage = JobActions.CoveredSecondaryEffects(action.ActionId, player.Proxy.ClassJob, 90);
        var rejection = CombatHealerJobs.ActionRejection(player.Proxy.ClassJob, selectedJob, 90,
            row.IsPlayerAction, member, row.ClassJobLevel, spec, selectedGlobals, secondaryCoverage);
        if (rejection != null)
        {
            if (reportedGaps.Add("player:" + action.ActionId + ":" + rejection))
                Retain(new(Guid.NewGuid(), "unsupported", rejection, ActionId: action.ActionId, SourceEntityId: player.EntityId));
            return null;
        }
        var target = game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>())
            .FirstOrDefault(actor => actor.GameObjectId.Id == action.TargetId);
        if (target == null || !transport.TryBind(player, out var sourceToken) || !transport.TryBind(target, out var targetToken)) return null;
        var kind = spec!.Effects[0].Kind;
        var formula = kind == CombatEffectKind.Heal ? CombatResolutionFormula.Level90DirectHealing : CombatResolutionFormula.CasterDamage;
        var role = PlayerCombo.RoleOf(action.ActionId);
        var marker = role == ComboRole.Continuation ? CombatComboMarker.Continuation : CombatComboMarker.Starter;
        var unmodified = KnownModifiers(player, target);
        return new(Guid.NewGuid(), sourceToken!, targetToken!, action.ActionId, numeric, selectedGlobals, formula,
            new(unmodified, "Explicit ordinary baseline with reviewed numeric-neutral statuses; no critical/direct-hit/random roll model."),
            new((ushort)action.ActionId, action.ActionId == 190 ? .1f : 0, 0, 0, kind == CombatEffectKind.Heal ? (byte)0 : DeliveryAttackType(row.AttackType.RowId, true),
                action.ActionId == 190 ? "Observed CN Physick190 ordinary response header" : "Reference single-target client delivery; action/spell id from installed CN Action row", marker),
            new(row.CanTargetAlly, Range(row.RowId, row.Range), "Installed CN Action target permissions and typed dynamic range"),
            SourceSequence: action.SourceSequence, ExclusiveResponseOwnership: true, CoveredSecondaryEffects: secondaryCoverage);
    }

    private static bool KnownModifiers(SimCharacter source, SimCharacter target) =>
        DsrCombatModifiers.OrdinaryOutgoingContextKnown(source.ActiveStatuses.Select(status => status.StatusId)) &&
        (target is ISimPartyMember
            ? DsrCombatModifiers.FriendlyHealingTargetContextKnown(target.ActiveStatuses.Select(status => status.StatusId))
            : DsrCombatModifiers.OrdinaryTargetContextKnown(target.ActiveStatuses.Select(status => status.StatusId)));

    private CombatPeriodicRequest NpcPeriodicRequest(CombatActorToken sourceToken, CombatActorToken targetToken,
        SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, NpcOrdinaryPlan ordinary, Guid executionId) =>
        new(executionId, sourceToken, targetToken, ordinary.PeriodicAction!, ordinary.Profile, preset.SpellSpeed, preset.JobId,
            new(KnownModifiers(source, target), "Reviewed neutral source/target statuses; reference noncritical periodic snapshot."),
            new((ushort)ordinary.ActionId, 0, 0, 0, ordinary.PeriodicAction!.Kind == CombatPeriodicKind.Healing ? (byte)0 : (byte)5,
                "Installed CN periodic action; reference application response and independent periodic presentation."),
            periodicPhase);

    private CombatPeriodicRequest? BuildPeriodicRequest(PlayerAction action, CombatPeriodicDefinition definition)
    {
        if (game.Player is not { Proxy: { } proxy } player ||
            !TryPlayerNumericContext(player, out var numeric, out var selectedGlobals, out var selectedJob, out var speed) ||
            selectedJob != proxy.ClassJob || definition.JobId != proxy.ClassJob ||
            !selectedGlobals.TryGetValue(68, out var job) || job != proxy.ClassJob || !selectedGlobals.TryGetValue(72, out var level) || level != 90 ||
            action.SourceSequence == 0 || transport == null) return null;
        if (!Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(action.ActionId, out var row) ||
            !row.IsPlayerAction || row.ClassJobLevel > 90) return null;
        var healer = CombatHealerJobs.Find(proxy.ClassJob);
        var category = row.ClassJobCategory.Value;
        if (healer == null || category.GetType().GetProperty(healer.Category)?.GetValue(category) is not true) return null;
        var target = game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>())
            .FirstOrDefault(actor => actor.GameObjectId.Id == action.TargetId);
        if (target == null || !KnownModifiers(player, target) || !transport.TryBind(player, out var from) || !transport.TryBind(target, out var to)) return null;
        if (numeric == null || speed == null) return null;
        return new(Guid.NewGuid(), from!, to!, definition, numeric, speed.Value, proxy.ClassJob,
            new(true, PracticeOverrideActive ? "Explicit local practice benchmark job90/SPS; not original account equipment; reviewed neutral periodic snapshot." : "Actual captured healer job/level/SPS and reviewed neutral statuses; reference periodic snapshot."),
            new((ushort)action.ActionId, 0, 0, 0, definition.Kind == CombatPeriodicKind.Healing ? (byte)0 : (byte)5,
                "Installed CN periodic action and actual player SourceSequence; application timing remains reference."),
            periodicPhase, action.SourceSequence);
    }

    private sealed class PreparedPeriodic(CombatPeriodicResolutionService service, CombatPeriodicApplicationPlan plan,
        Func<double> now, Action<PlayerActionResponseDisposition> retain) : IPreparedPlayerActionResponse
    {
        private PlayerActionResponseDisposition? result;
        public PlayerActionResponseDisposition Commit()
        {
            if (result is { } previous) return previous;
            var applied = service.Apply(plan, now());
            result = applied.ResponseEmissionStarted ? applied.State == "applied" ? PlayerActionResponseDisposition.Owned : PlayerActionResponseDisposition.Uncertain
                : PlayerActionResponseDisposition.Fallback;
            if (applied.ResponseEmissionStarted) retain(result.Value);
            return result.Value;
        }
    }

    private sealed class RetainedPeriodic(PlayerActionResponseDisposition disposition) : IPreparedPlayerActionResponse
    { public PlayerActionResponseDisposition Commit() => disposition; }

    private sealed class PreparedPlayerMana(Func<PlayerActionResponseDisposition> commit) : IPreparedPlayerActionResponse
    {
        private PlayerActionResponseDisposition? result;
        public PlayerActionResponseDisposition Commit()
        {
            if (result is { } retained) return retained;
            result = PlayerActionResponseDisposition.Uncertain;
            return (result = commit()).Value;
        }
    }

    private void Retain(CombatResolutionResult result)
    {
        if (results.Count == 64) results.Dequeue();
        results.Enqueue(result);
        DiagnosticLog.Info("[Combat] " + System.Text.Json.JsonSerializer.Serialize(result));
    }

    public void Dispose()
    {
        ClearModels();
            periodic?.Dispose(); manaRecovery?.Dispose(); transport?.ClearExactShields();
        game.RunStarting -= ConfigureDragonsongPreparation;
        game.RunStarted -= OnRunStarted;
        game.InstanceExited -= ClearNextRunNpcAi;
        game.InstanceExited -= ClearDirectHitSettlement;
        game.InstanceExited -= RestoreDragonsongCombatSetting;
        game.InstanceExited -= ClearPlayerAi;
        ClearPlayerAi();
        RestoreDragonsongCombatSetting();
        ClearDirectHitSettlement();
        ClearNextRunNpcAi();
        if (Natives.UserActions is UserActions actions && ReferenceEquals(actions.DirectResponseResolver, this)) actions.DirectResponseResolver = null;
        game.World.PrepareEnemyDamageAbsorption = null;
        owner = null; transport = null; resolver = null; settlement = null; profile = null; globals.Clear(); npcStates.Clear(); activeNpcPlans.Clear(); periodicPlayerOwnership.Clear(); reportedGaps.Clear(); pendingVitals.Clear();
        adloquium=null;adloquiumResponses.Clear();adloquiumResults.Clear();
    }
}

