#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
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
    private readonly Queue<CombatResolutionResult> results = new();
    private readonly HashSet<string> reportedGaps = new();
    private CombatProfileObservation? profile;
    private CombatMnk100Context? mnk100Capture;
    private Dictionary<uint, int> globals = new();
    private ScenarioSession? owner;
    private OwnedWorldCombatTransport? transport;
    private CombatResolutionService? settlement;
    private CombatPeriodicResolutionService? periodic;
    private readonly HashSet<SimPartyNpc> pendingVitals = new();
    private bool healingProbeReserved;
    private object? healingValidation;
    private object? allJobsValidation;
    private string reason = "Capture a current profile before entering practice.";
    public IReadOnlyList<CombatResolutionResult> Results => results.ToArray();
    private bool PracticeOverrideActive => PracticeJobOverride.Current?.Active == true;
    private PracticeJobProfile? ConfirmedPracticeProfile => PracticeOverrideActive ? PracticeJobOverride.Current?.ConfirmedProfile : null;
    private bool DefaultSelectedTraining100 => SelectedTrainingRun && game.CombatSession?.Scenario is Scenarios.Training.TrainingScenario { Level: 100 } && !PracticeOverrideActive &&
        game.Player?.Proxy is { Exists: true, Level: 100 } trainee && CombatGear100.Find(trainee.ClassJob, 100) != null;
    public bool ProfileReady => PracticeOverrideActive ? ConfirmedPracticeProfile != null||PracticeJobOverride.Current?.ConfirmedMnk100!=null : profile?.Profiles.CurrentCoverage == true;
    public object Snapshot => new { Reason = reason, Profile = PracticeOverrideActive ? null : profile, Mnk100Capture=mnk100Capture, PracticeProfile = ConfirmedPracticeProfile, LastResults = Results,
        NativePeriodicStatuses = CaptureNativePeriodicStatuses(), HealingValidation = healingValidation,
        ExactShields = transport?.CaptureExactShields(), IncomingFeedback = IncomingFeedbackSnapshot, ResurrectionFeedback = ResurrectionFeedbackSnapshot,
        EncounterIncoming = EncounterIncomingSnapshot, BossMod = BossModSnapshot,
        PartyAiStartup = PartyAiStartupSnapshot, DirectHitSettlement = DirectHitSettlementSnapshot, Attributes = AttributeSnapshot,
        PlayerInputSettlement = (Natives.UserActions as UserActions)?.InputSettlement,
        AllJobsEngine = allJobsValidation, JobModels = JobModelSnapshot,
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
        var activePreset = practiceActive && mnk100 == null && (actual?.Practice ?? practice) is { Level: 90 } current90 &&
            NpcCombatPresets.TryGet(current90.JobId, out var foundPreset) ? foundPreset : null;
        var defaultGear = DefaultSelectedTraining100 ? CombatGear100.Find(game.Player!.Proxy!.ClassJob, 100) : null;
        var defaultNumeric = defaultGear == null ? null : CombatGear100.Numeric(defaultGear);
        var reportedModel = game.ActiveScenario is Scenarios.Training.Training100Scenario && game.Player is { } trainee
            ? game.PartyCombat?.Model(trainee)
            : game.ActiveScenario is Scenarios.ActionLab.ActionLabScenario && game.Player is { } fighter
                ? game.PartyCombat?.ExistingPlayerModel(fighter) : playerModel;
        var dsrCalibrated = PlayerDragonsong && directHitsEnabled && activePreset != null;
        var numeric = actual?.Attributes.Numeric??mnk100?.Profile??preview?.Numeric??defaultNumeric??PlayerNumericProfile(practiceActive, practice, profile?.Profiles.ProjectedCoverage == true ? profile.Profiles.Projected605 : profile?.Profiles.Current);
        string Actor(uint entityId) => entityId == game.Player?.EntityId ? "玩家" :
            game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).FirstOrDefault(a => a.EntityId == entityId) switch
            { SimPartyNpc bot => bot.DisplayName, SimEnemy enemy => enemy.DisplayName, _ => entityId.ToString("X8") };
        var snapshot = new CombatSnapshot
        {
            jobBridgeScope="21职业源内核共用执行链；机制覆盖与实机验证范围分别记录",
            jobModels=CaptureJobModels(),
            state = numeric == null ? "unavailable" : SelectedTrainingRun && DragonsongPlayerReady || PlayerDragonsong && directHitsEnabled && (actual != null || activePreset != null) ? "active" : "reference",
            profileScope = actual!=null?dsrCalibrated?"绝龙诗 90 级／装等同步 605 实战配装（满队、含食物耐力与满镶嵌副属性校准）":$"实际装备同步90级／装等605；{(actual.ConfiguredPartyJobs==null?"进入前的小队加成":"模拟队伍加成 "+actual.Attributes.PartyBonusPercent+"%")}，无食物药水":mnk100!=null?"武僧100当前装备与实际属性；伤害治疗数值待实机核对":practiceActive ? practice == null ? "练习职业未完成原生确认；数值不可用" : dsrCalibrated ? "绝龙诗 90 级／装等同步 605 练习配装（满队、含食物耐力与满镶嵌副属性校准）" : SelectedTrainingRun ? "木人练习 90 级／装等 605 基准配装" : "本地 90 级／装等 605 练习配装（开场后自动计入满队、食物耐力与爆发药）" : defaultGear!=null ? "木人练习 100 级／装等 735 基准配装" : preview!=null?"进入前实际装备的90／605预览；尚未启用，不代表当前游戏属性": numeric == null ? "等待进入前属性" : profile!.Profiles.ProjectedCoverage ? "i605 装备同步参考属性" : "当前装备参考属性；未完成副本同步",
            reason = practiceActive ? PracticeJobOverride.Current?.Reason ?? "Practice profile unavailable." : preview!=null?attributeCaptureReason:reason, mainStat = numeric?.MainStat ?? 0, weaponDamage = numeric?.WeaponDamage ?? 0,
            level=numeric?.Level??0,
            criticalHit=actual != null ? dsrCalibrated ? Math.Max(actual.Attributes.HitAttributes.CriticalHit, activePreset!.CriticalHit) : actual.Attributes.HitAttributes.CriticalHit : mnk100?.Stats.CriticalHit??activePreset?.CriticalHit??preview?.HitAttributes.CriticalHit??0,
            directHit=actual != null ? dsrCalibrated ? Math.Max(actual.Attributes.HitAttributes.DirectHit, activePreset!.DirectHit) : actual.Attributes.HitAttributes.DirectHit : mnk100?.Stats.DirectHit??activePreset?.DirectHit??preview?.HitAttributes.DirectHit??0,
            determination=numeric?.Determination??0,tenacity=numeric?.Tenacity??0,
            skillSpeed=actual?.Attributes.HitAttributes.SkillSpeed??mnk100?.Stats.SkillSpeed??activePreset?.SkillSpeed??preview?.HitAttributes.SkillSpeed??0,
            spellSpeed=actual?.Attributes.HitAttributes.SpellSpeed??mnk100?.Stats.SpellSpeed??activePreset?.SpellSpeed??preview?.HitAttributes.SpellSpeed??0,
            numericProfile=reportedModel?.NumericProfileId??"",healingProfile=reportedModel?.HealingProfileId??"",
            settledDirectHits=reportedModel?.SettledDirectHits??0,settledDirectHeals=reportedModel?.SettledDirectHeals??0,
            periodicProfile=reportedModel?.PeriodicProfileId??"",settledPeriodicDamage=reportedModel?.SettledPeriodicDamage??0,settledPeriodicHealing=reportedModel?.SettledPeriodicHealing??0,
            autoProfile=reportedModel?.AutoProfileId??"",settledAutoHits=reportedModel?.SettledAutoHits??0,
            petProfile=reportedModel?.PetProfileId??"",settledPetHits=reportedModel?.SettledPetHits??0,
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
        if (defaultGear is { } gear100 && defaultNumeric is { } numeric100)
        {
            snapshot.state = "active";
            snapshot.profileScope = "木人练习 100 级／装等 735 基准配装";
            snapshot.reason = "显示战斗基础值，临时药效与团队增益按释放时结算。";
            snapshot.numericProfile = numeric100.Source;
            snapshot.level = numeric100.Level;
            snapshot.weaponDamage = numeric100.WeaponDamage;
            snapshot.mainStat = numeric100.MainStat;
            snapshot.criticalHit = gear100.CriticalHit;
            snapshot.directHit = gear100.DirectHit;
            snapshot.determination = gear100.Determination;
            snapshot.tenacity = gear100.Tenacity;
            snapshot.skillSpeed = gear100.SkillSpeed;
            snapshot.spellSpeed = gear100.SpellSpeed;
        }
        var preparingUmad = game.Zone == Scenarios.Umad.UmadZone.Instance && game.PartyCombat == null && game.ActiveScenario == null;
        // In the ready room the simulated player may not have been created yet.
        // Preview the local job without applying an encounter HP override.
        var partyActor = preparingUmad ? Natives.BattleCharas.LocalPlayer : game.Player?.Proxy;
        var partyGear = preparingUmad && partyActor is { Exists: true, Level: 100 } ready
            ? CombatGear100.Find(ready.ClassJob, 100, Scenarios.Umad.UmadRun.Equipment) : game.PartyCombat?.PlayerGear;
        if (partyGear is { } gear && partyActor is { Exists: true, Level: 100 } actor && actor.ClassJob == gear.Job)
        {
            var encounterStats = game.PartyCombat?.PlayerNumeric ?? CombatGear100.Numeric(gear);
            snapshot.state = preparingUmad ? "reference" : "active";
            snapshot.profileScope = gear.RaidSet != null ? PracticeEntry.UmadEquipment + (preparingUmad ? " · 预览" : " · 满队含食物") :
                game.ActiveScenario switch
            {
                Scenarios.Training.Training100Scenario => "木人练习 100 级／装等 735 基准配装",
                Scenarios.ActionLab.ActionLabScenario => "动作练习场 100 级／装等 735 基准配装",
                _ => "100 级／装等同步 735 练习配装（满队、含食物）"
            };
            snapshot.reason = gear.RaidSet != null ? PracticeEntry.UmadProfile : "显示战斗基础值，临时药效与团队增益按释放时结算。";
            snapshot.numericProfile = encounterStats.Source;
            snapshot.level = encounterStats.Level;
            snapshot.weaponDamage = encounterStats.WeaponDamage;
            snapshot.mainStat = encounterStats.MainStat;
            snapshot.criticalHit = gear.CriticalHit;
            snapshot.directHit = gear.DirectHit;
            snapshot.determination = gear.Determination;
            snapshot.tenacity = gear.Tenacity;
            snapshot.skillSpeed = gear.SkillSpeed;
            snapshot.spellSpeed = gear.SpellSpeed;
        }
        if (LocalEncounter90 is { } encounter) CaptureEncounter90(snapshot, encounter.Sync, preparing: false);
        else if (game.Mode == SessionMode.Local && game.Zone == Scenarios.Top.TopZone.Instance && game.ActiveScenario == null)
            CaptureEncounter90(snapshot, CombatJobSync.Level90Item635V1, preparing: true);
        else if (game.Mode == SessionMode.Local && game.ActiveScenario == null &&
            (game.Zone == Scenarios.Tea.TeaZone.Instance ||
             game.Zone == Scenarios.Training.TrainingZone.Instance && practice?.Level == 80))
            CaptureEncounter90(snapshot, CombatJobSync.Level80Item475V1, preparing: true);
        return snapshot;
    }

    public ClientCombatRuntime(RuntimeGame game)
    {
        this.game = game;
        using var source = typeof(ClientCombatRuntime).Assembly.GetManifestResourceStream("Moniqi.Combat.Actions.json")
            ?? throw new InvalidOperationException("The embedded combat catalog is unavailable.");
        using var reader = new StreamReader(source);
        var json = reader.ReadToEnd();
        catalog = CombatActionCatalog.FromJson(json);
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
        if (Plugin.Multiplayer is { } multiplayer) multiplayer.PeerCombatRuntime = this;
        game.RunStarting += ConfigureDragonsongPreparation;
        game.PreparingPlayer += TickPreparedPlayer;
        game.RunStarted += OnRunStarted;
        game.RunEnding += OnCombatRunEnding;
        game.InstanceExited += ClearNextRunNpcAi;
        game.InstanceExited += ClearDirectHitSettlement;
        game.InstanceExited += RestoreDragonsongCombatSetting;
        game.InstanceExited += ClearPlayerAi;
    }

    // A Dragonsong run with the duty's numbers on (Configuration.DragonsongRealDamage): the bots fight
    // through DragonsongPartyCombat. Plan: Sources/DSR-SIM-PLAN.md.
    // The local player owns one model in either input mode. Only a local run or
    // a host may construct the party driver and settle unclaimed NPCs.
    private bool SharedRoomModel => game.CombatSession?.Scenario is Multiplayer.IRoomCombatScenario and not ICombatEncounter100;
    private bool RoomCombatHost => game.Mode == SessionMode.Host && SharedRoomModel;
    private bool RoomCombatPeer => game.Mode == SessionMode.Peer && SharedRoomModel;
    private bool Level100RoomPeer => game.Mode == SessionMode.Peer && game.CombatSession?.Scenario is
        Scenarios.Fru.Encounter.FruEncounterScenario or Scenarios.Umad.UmadRun;
    private bool DragonsongFight => RoomCombatHost && game.CombatSession?.Scenario is Multiplayer.RoomDragonsongCombatRun ||
        game.Zone == AnoMech.Scenarios.Dragonsong.DragonsongZone.Instance && Plugin.Config.DragonsongRealDamage &&
        game.Mode == SessionMode.Local && (game.ActiveScenario != null || game.Opening?.Parameters.Scenario is Scenarios.Dragonsong.DragonsongRun);
    private bool PlayerDragonsong => DragonsongFight || RoomCombatPeer && game.CombatSession?.Scenario is Multiplayer.RoomDragonsongCombatRun;
    private AnoMech.Scenarios.Dragonsong.DragonsongPartyCombat? dragonsongCombat;

    private void OnCombatRunEnding(ScenarioSession ending)
    {
        if (!ReferenceEquals(owner, ending) || !PlayerDragonsong && ending.Scenario is not
            (ICombatEncounter90 or Scenarios.Training.TrainingScenario { UsesSelectedProfile: true })) return;
        ClearModels();
        periodic?.Dispose();
        periodic = null;
        if (transport != null && game.World.PrepareEnemyDamageAbsorption == transport.PrepareEncounterShieldAbsorption)
            game.World.PrepareEnemyDamageAbsorption = null;
        transport?.ClearExactShields();
        transport = null;
        settlement = null;
        dragonsongCombat = null;
        pendingVitals.Clear();
        owner = null;
        if (ending.Scenario is ICombatEncounter90) directHitsEnabled = false;
    }

    internal CombatJobModelBridge? CurrentPlayerModel =>
        game.CombatSession is { Ended: false } && game.Player is { } player
            ? game.PartyCombat != null ? game.PartyCombat.ExistingPlayerModel(player)
                : OwnsDsrPlayerModel && playerModelFailure == null ? playerModel : null
            : null;

    internal bool WaitingForPreparedPlayer()
    {
        if (game.Opening is not { } opening ||
            !SharedPlayerRun && opening.Parameters.Scenario is not ICombatEncounter100) return false;
        if (!game.OpeningEnginePending) game.PreparePlayerInput();
        return !ReferenceEquals(game.Opening, opening) || !opening.PlayerModelReady ||
            CurrentPlayerModel is not { Faulted: false };
    }

    // Native buttons can arrive between two batched updates. Flush exactly
    // the same elapsed interval that acceptance would otherwise advance.
    internal string? PrepareNativeButton(uint button)
    {
        if (button == 0 || game.CombatSession is not { Ended: false } || game.Player is not { } player ||
            game.PartyCombat == null && (!SharedPlayerRun || transport?.JobSync.IsSynchronized() != true)) return null;
        if (game.Paused || player.Dead || player.ActionsLocked || player.ResurrectionActionLocked)
            return "当前无法使用技能。";
        if (game.World.Party.ActionLevelCap is { } level && !game.World.Party.AllowsActionLevel(button))
            return $"当前副本的技能等级上限为 {level} 级。";
        if (game.Opening == null)
        {
            if (game.PartyCombat is { } party)
            {
                if (party.Model(player) is { SharedLocalInput: true, Faulted: false } current)
                    party.AdvancePlayerInput(player, current);
            }
            else AdvanceForPlayerInput(game.World.Events.Elapsed);
        }
        if (CurrentPlayerModel is not { Faulted: false } model) return "职业技能正在准备，请稍后再试。";
        return model.ManualButtonBlock(button);
    }

    internal bool AlreadyQueued(uint button, ulong target)
    {
        if (CurrentPlayerModel is not { SharedLocalInput: true, Faulted: false } model ||
            !(game.PartyCombat?.HasQueuedPlayerInput ?? manualQueue.HasPending)) return false;
        var selfOnly = model.SelfOnlyButton(button);
        return game.PartyCombat?.HasCommittedRelease(button, target, selfOnly) ??
            manualQueue.HasCommittedRelease(button, target, selfOnly);
    }

    private void TickPreparedPlayer(float delta)
    {
        if (game.Opening is not { } opening || !game.ZoneReady ||
            game.Player is not { Dead: false, Proxy.Exists: true } player) return;
        // A zero delta is a synchronous player input. Leave its frame and the
        // player's own initialization free of optional party preparation.
        var prepareNpc = delta > 0 && opening.PlayerModelReady && opening.Ready &&
            game.Mode is SessionMode.Local or SessionMode.Host && opening.Remaining is not <= .5f;
        if (opening.Parameters.Scenario is ICombatEncounter100)
        {
            if (Level100RoomPeer) EnsurePeerLevel100Party();
            else game.PreparePartyCombat();
            if (game.PartyCombat is not { } party || party.Model(player) is not { Faulted: false } model) return;
            opening.PlayerModelReady = true;
            if (Level100RoomPeer) PublishPeerLocalOwnership();
            party.AdvancePreparation(player, model, opening.TakePlayerTime(model, delta, party.HasQueuedPlayerInput));
            if (prepareNpc && !party.HasQueuedPlayerInput) party.PrepareNextNpc();
            return;
        }
        if (!SharedPlayerRun || !EnsureOwner()) return;
        InitializePlayerModel();
        if (playerModel is not { Faulted: false } prepared || playerModelFailure != null) return;
        opening.PlayerModelReady = true;
        if (RoomCombatPeer) PublishPeerLocalOwnership();
        // Only the seated player's job runs here. No enemy, auto-attack or NPC AI
        // is entitled to advance until the encounter starts.
        var seconds = opening.TakePlayerTime(prepared, delta, manualQueue.HasPending);
        if (prepared.AdvancePreparedPlayer(seconds))
        {
            SynchronizePlayerModel();
            if (playerModelJob == 28)
            {
                if (playerEffects != null) playerEffects.TickScholarFairy(game.World.Events.Elapsed, player, prepared);
                else TickEncounterFairies(game.World.Events.Elapsed);
            }
        }
        if (prepareNpc && !manualQueue.HasPending && directHitsEnabled && (DragonsongFight || LocalEncounter90 != null))
            transport!.PrepareNextNpc(PrepareNpcModel);
    }

    private CombatJobModelBridge? PrepareNpcModel(SimPartyNpc bot) =>
        NpcCombatPresets.TryGet(bot.ClassJob, out var preset) && preset is { MaxHealth: > 0 }
            ? Model(bot, preset, prepareNpc: true) : null;

    private void OnRunStarted(RunScenarioParams parameters, bool local)
    {
        if (ReferenceEquals(owner, game.LastRun) && owner is { Interactive: true })
            playerModel?.EnterPreparedEncounter(game.World, manualQueue);
        if (game.PartyCombat is Scenarios.Fru.Encounter.FruPartyCombat or LiveCombatParty100)
            game.PartyCombat.PlayerDelegated = () => PlayerAiEnabled;
        if (local && parameters.Scenario is (Scenarios.Training.Training100Scenario or Scenarios.ActionLab.ActionLabScenario) && game.PartyCombat is { } training)
        {
            results.Clear();
            training.ObserveSettlement = Retain;
            return;
        }
        if (!local && !RoomCombatHost && !RoomCombatPeer || !UsesClientCombat) return;
        try
        {
            if (EnsureOwner() && !RoomCombatPeer)
            {
                PublishDragonsongOwnership();
                if (game.LastRun is { Interactive: true }) InitializePlayerModel();
            }
        }
        catch (Exception error) { DiagnosticLog.Warn("[Combat] Run initialization failed: " + error); }
    }

    public void CaptureBeforeEntry()
    {
        profile = null; mnk100Capture=null; globals.Clear(); results.Clear();
        attributeCapture=null;EntryPreset=null;attributeCaptureReason="No current attribute capture.";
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
        game.PreparePlayerInput();
        if (game.PartyCombat is { } party && party.OwnsPlayerAction(action)) return new PreparedModelResponse(() => party.ReleasePlayer(action));
        return OwnsAction(action) ? PreparePlayerModel(action) : null;
    }

    public void ObserveAccepted(PlayerAction action)
    {
        game.PreparePlayerInput();
        if (action.ActionType == ActionType.Item)
        {
            if (game.PartyCombat is { } itemParty) itemParty.AcceptMedicineItem(action);
            else if (playerModel is { } itemModel && playerModelActor is { } itemActor && itemActor.IsAlive() && !itemActor.ActionsLocked)
                itemModel.TryUseMedicineItem(action.ActionId);
            return;
        }
        if (game.PartyCombat is { } party) { party.AcceptPlayer(action); return; }
        BeginPlayerModel(action);
    }

    public void ObserveInterrupted(PlayerAction action)
    {
        game.PreparePlayerInput();
        if (game.PartyCombat is { } party) { party.InterruptPlayer(action); return; }
        if (OwnsAction(action)) InterruptPlayerModel(action, SynchronizePlayerModel);
    }

    private readonly Dictionary<SimPartyNpc, (Multiplayer.PeerCast Origin, DsrNpcCastPlan Plan)> assistedCasts = [];
    private readonly Dictionary<SimPartyNpc, Queue<ushort>> assistedFinished = [];

    // Peer buttons compete for the same GCD, charges, MP and cast slot as the host's AI.
    internal bool ActForAssistedSeat(SimPartyNpc bot, Multiplayer.ActedMessage input, SimCharacter? target)
    {
        if (!RoomCombatHost || !EnsureOwner() || game.World.Party.Get(bot.Role) != bot || !bot.IsAlive() ||
            bot.ActionsLocked || input.Input == 0 || !NpcCombatPresets.TryGet(bot.ClassJob, out var preset) || preset == null) return false;
        if (!assistedFinished.TryGetValue(bot, out var finished)) assistedFinished.Add(bot, finished = new());
        if (finished.Contains(input.Input)) return false;
        void Finish(ushort id)
        {
            if (finished.Count >= 64) finished.Dequeue();
            finished.Enqueue(id);
        }
        if (assistedCasts.TryGetValue(bot, out var cast))
        {
            if (cast.Origin.Matches(input))
            {
                assistedCasts.Remove(bot);
                Finish(input.Input);
                if (input.Step == PlayerActionStep.Resolved && cast.Origin.IsCurrent(game.World) &&
                    cast.Plan.PreparedTarget is { } recipient && recipient.IsActive) return ResolveModel(bot, recipient, cast.Plan);
                CancelModel(bot, cast.Plan);
                return input.Step == PlayerActionStep.Interrupted;
            }
            if (cast.Origin.Input == input.Input || input.Step != PlayerActionStep.CastStarted) return false;
            assistedCasts.Remove(bot);
            Finish(cast.Origin.Input);
            CancelModel(bot, cast.Plan);
        }
        if (input.Step == PlayerActionStep.Interrupted || activeModelPlans.Contains(bot) ||
            Model(bot, preset) is not { Faulted: false } model) return false;
        CatchUpNpcModel(bot, model);
        if (Multiplayer.PeerCombatInput.Prepare(game.World, transport!, model, bot, input, target) is not { } manual) return false;
        var skill = manual.Skill;
        target = manual.Target;
        // A real player does not reserve resources for an NPC script or wait for an AI healing slot.
        var plan = new DsrNpcCastPlan(skill.CastSeconds, skill.RecastSeconds, skill.ManaCost, manual.Row.EffectiveRange,
            skill.ActionId, SourceOwnedMana: true, SourceOwnedCadence: true) { PreparedTarget = target };
        modelPlans.Add(plan, new(bot, target, model, skill, Guid.NewGuid().ToString("N"), manual.Friendly,
            manual.Targets, manual.Friends, GroundPosition: manual.Ground, Manual: manual));
        if (!BeginModel(bot, plan)) { modelPlans.Remove(plan); return false; }
        Plugin.Multiplayer?.ObservePeerRelease(model, modelPlans[plan].Sequence, input, manual.ReleaseAction);
        if (input.Step == PlayerActionStep.CastStarted)
        {
            assistedCasts[bot] = (Multiplayer.PeerCast.Start(game.World, input, plan.CastSeconds), plan);
            return true;
        }
        Finish(input.Input);
        return ResolveModel(bot, plan.PreparedTarget ?? target, plan);
    }

    private bool UsesClientCombat => game.ActiveScenario is DsrScenario || ActualDsrRun || SharedPlayerRun;

    private bool EnsureOwner()
    {
        if (!UsesClientCombat || game.CombatSession is not { Ended: false, Paused: false } run) return false;
        if (!ReferenceEquals(owner, run))
        {
            ClearModels(); previousModelTime = game.World.Events.Elapsed;
            periodic?.Dispose(); transport?.ClearExactShields();
            owner = run;
            if (SelectedTrainingRun || LocalEncounter90 != null) results.Clear();
            ActivateDirectHitSettlement();
            healingProbeReserved = false; healingValidation = null;
            encounterIncomingArm = null; encounterIncomingValidation = null; encounterIncomingBridge = null;
            reportedGaps.Clear(); pendingVitals.Clear();
            transport = new(game.World, Guid.NewGuid(), () => 1, () => Plugin.Framework.IsInFrameworkUpdateThread,
                () => ReferenceEquals(run, game.CombatSession) && !run.Ended && !run.Paused && (game.Mode == SessionMode.Local || RoomCombatHost || RoomCombatPeer) &&
                    (ZoneControl.Current?.IsContained == true || Natives.Zone?.IsActive == true))
            {
                ObserveRegisteredSummonerPet = SharedPlayerRun,
                PlayerDelegated = LocalEncounter90 != null || PlayerDragonsong ? () => PlayerAiEnabled : null,
                JobSync = LocalEncounter90 is { } selected ? selected.Sync :
                    DefaultSelectedTraining100 ? CombatJobContracts.ForLevel(100) :
                    (PlayerDragonsong || SelectedTrainingRun && game.CombatSession?.Scenario is Scenarios.Training.TrainingScenario { Level: 90 }) && directHitsEnabled
                        ? CombatJobContracts.ForLevel(90) : CombatJobSync.Standalone
            };
            transport.DamageAdmissionPolicy = (source, target, action, category) => LocalEncounter90 is { } encounter90
                ? encounter90.QuoteDamage(source, target) : game.ActiveScenario is DsrScenario dsr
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
            dragonsongCombat = LocalEncounter90 is { } local
                ? new(this, ordinaryDecisionBudget: 1) { OrdinaryTarget = local.PreferredTarget }
                : DragonsongFight ? new(this, ordinaryDecisionBudget: 1) : null;
            if(game.ActiveScenario is DsrScenario||DragonsongFight || LocalEncounter90 != null)
                foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())pendingVitals.Add(bot);
        }
        if(transport?.Ready!=true)return false;
        ConfigureShieldFeedback(transport);
        ConfigureIncomingFeedback(transport);
        ConfigureResurrectionFeedback(transport);
        return true;
    }

    // RunStarted precedes the first scheduled formation and player input. Publish both
    // sides of ownership together, and refresh them if the transport becomes ready later.
    private void PublishDragonsongOwnership()
    {
        if (AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { } fight)
        {
            var selected = DragonsongFight && directHitsEnabled && ConfirmedPracticeProfile is { Level: 90 };
            if (selected && dragonsongCombat != null) fight.SourceOwnsActions = OwnsRequiredActions;
            fight.SourceOwnsP6Healing = selected;
            fight.SourceOwnsP1Support = selected;
            fight.BenchmarkPlayer = selected ? game.Player : null;
        }
    }

    public void Tick()
    {
        if (game.Opening != null) return;
        if (Plugin.Multiplayer is { IsLan: true, IsHost: false } lanRoom && (RoomCombatPeer || Level100RoomPeer))
        {
            if (game.Paused) return;
            if (game.Player?.Proxy is not { Exists: true })
            {
                lanRoom.SetPeerLocalCombat(false);
                return;
            }
            if (game.World.PrepareEnemyDamageAbsorption == null)
            {
                if (RoomCombatPeer && transport is { Ready: true } && ReferenceEquals(owner, game.LastRun))
                    game.World.PrepareEnemyDamageAbsorption = transport.PrepareEncounterShieldAbsorption;
                else if (Level100RoomPeer) game.PartyCombat?.RestorePeerAbsorption();
            }
        }
        if (Level100RoomPeer) EnsurePeerLevel100Party();
        if (game.PartyCombat is Scenarios.Fru.Encounter.FruPartyCombat or LiveCombatParty100)
        {
            var party = game.PartyCombat;
            var eden = EdenParty;
            var peer100 = Level100RoomPeer;
            var modelInput = peer100 && Natives.UserActions is not Core.UserActions.UserActions;
            var inputReady = modelInput
                ? ZoneControl.Current?.IsContained == true || Natives.Zone?.IsActive == true
                : ZoneControl.Current?.IsContained == true && Natives.UserActions.Enabled;
            var aiReady = game.ActiveScenario is not Scenarios.Training.TrainingScenario && PlayerAiEnabled && !game.Paused &&
                (game.Mode is SessionMode.Local or SessionMode.Host || peer100) && inputReady;
            if (aiReady && modelInput)
            {
                party.RequestPlayerInput = (action, player, target, cast) =>
                    !party.HasQueuedPlayerInput && SubmitPeerLevel100AiAction(action, player, target, cast);
                party.RequestPlayerField = (action, player, point, cast) =>
                    !party.HasQueuedPlayerInput && SubmitPeerLevel100AiField(action, player, point, cast);
                party.OwnsSteeredRequest = null;
                party.ReadPlayerGcdRemaining = null;
                if (eden != null) eden.DragoonAiActive = false;
            }
            else if (aiReady)
            {
                party.RequestPlayerInput = (action, player, target, _) =>
                    !party.HasQueuedPlayerInput && SubmitPlayerPartyAbility(action, player, target)?.Accepted == true;
                party.OwnsSteeredRequest = OwnsSteeredRequest;
                party.ReadPlayerGcdRemaining = ReadPlayerGcdRemaining;
                party.RequestPlayerField = (action, player, point, cast) =>
                    !party.HasQueuedPlayerInput && SubmitLevel100PlayerField(action, player, point, cast);
                if (eden != null) eden.DragoonAiActive = game.Player?.Proxy?.ClassJob == 22 &&
                    Plugin.ObjectTable.LocalPlayer is { Level: 100 } local && local.ClassJob.RowId == 22;
            }
            else
            {
                party.RequestPlayerInput = null;
                party.RequestPlayerField = null;
                party.OwnsSteeredRequest = null;
                party.ReadPlayerGcdRemaining = null;
                if (eden != null) eden.DragoonAiActive = false;
            }
            if (eden is { DragoonAiActive: true } && !party.HasQueuedPlayerInput) TickEdenDragoon(eden);
            if (peer100)
            {
                PublishPeerLocalOwnership();
                ReportPeerStatusChanges();
            }
            return;
        }
        if (Level100RoomPeer)
        {
            if (game.PartyCombat != null)
            {
                PublishPeerLocalOwnership();
                ReportPeerStatusChanges();
            }
            return;
        }
        if (game.PartyCombat != null) return;
        if (!EnsureOwner())
        {
            if (owner == null || owner.Ended || !ReferenceEquals(owner, game.LastRun))
            { ClearModels(); periodic?.Dispose(); transport?.ClearExactShields(); }
            // Standalone Eden mechanics own their navigation without a party combat model.
            if (PlayerAiEnabled && game.Opening is not { Requested: true, Parameters.SelectedAi: 0, Parameters.Scenario: Scenarios.Dragonsong.DragonsongRun } &&
                !(game.Mode == SessionMode.Local && game.Zone == Scenarios.Fru.FruZone.Instance &&
                game.ActiveScenario != null && !game.Paused)) game.Player?.StopMoving();
            return;
        }
        if (RoomCombatPeer)
        {
            TickRoomPeerSeat();
            return;
        }
        PublishDragonsongOwnership();
        // The run can seat its NPC party after RunStarted (the fake host does this one frame later,
        // and the live client can replace a late doppel). Keep newly visible seats in the vitals
        // queue so the source model is initialized instead of remaining permanently idle.
        if (DragonsongFight || LocalEncounter90 != null)
            foreach (var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())
                if (!liveJobModels.ContainsKey(bot) && Plugin.Multiplayer?.RemoteCombatSeat(bot) != true) pendingVitals.Add(bot);
        InitializeNpcVitals();
        InitializePlayerModel();
        if (DragonsongFight && ConfirmedPracticeProfile is { Level: 90 } &&
            AnoMech.Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { SourceOwnsActions: true, ThordanOpeningPending: true } checkpoint)
        {
            checkpoint.ConsumeThordanOpening();
            try
            {
                var roster = game.World.Party.AllMembers().ToArray();
                var party = roster.Where(member => !RoomCombatHost || Plugin.Multiplayer?.RemoteCombatSeat(member) != true).Select(member =>
                {
                    if (RoomCombatHost && member is SimNetworkPuppet puppet)
                        return Plugin.Multiplayer?.RemoteJobModel(puppet) ?? throw new InvalidOperationException($"No room job session for {puppet.DisplayName}.");
                    var model = member is SimPartyNpc bot ? liveJobModels.GetValueOrDefault(bot) :
                        ReferenceEquals(member, playerModelActor) ? playerModel : null;
                    if (model == null || !transport!.TryBind(member, out var token) || token != model.SourceActor)
                        throw new InvalidOperationException($"No current job session for {member.EntityId:X8}.");
                    return model;
                }).ToArray();
                CombatJobModelBridge.EnterThordanOpening(party, roster.Length - party.Length);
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
        if (assistedCasts.Count != 0)
            foreach (var (seat, cast) in assistedCasts.ToArray())
                if (!cast.Origin.IsCurrent(game.World) || !seat.IsAlive() || seat.ActionsLocked ||
                    game.World.Party.Get(seat.Role) != seat)
                {
                    assistedCasts.Remove(seat);
                    CancelModel(seat, cast.Plan);
                    if (assistedFinished.TryGetValue(seat, out var recent))
                    {
                        if (recent.Count >= 64) recent.Dequeue();
                        recent.Enqueue(cast.Origin.Input);
                    }
                }
        if (LocalEncounter90 != null) transport?.TickEncounterBarriers();
        TickModels(now);
        if (RoomCombatHost && Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { Phase: "P7", HasFinalRaidPlan90: false } final &&
            Plugin.Multiplayer is { } room && game.World.Party.AllMembers().Count(room.RemoteCombatSeat) is > 0 and var remote &&
            liveJobModels.Count + remote == 7 && playerModel is { Faulted: false } host)
            final.InitializeFinalRaidPlan(game.World, liveJobModels.Values.Append(host), remote);
        if (playerModelJob == 28 && playerModelActor is { } scholar && playerModel is { } model)
            playerEffects?.TickScholarFairy(now, scholar, model);
        TickEncounterFairies(now);
        var inputsStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        TickPlayerAi(now);
        periodic!.Tick(now);
        var decisionsStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        // An ordinary decision can query a job's action rows (17-33ms in the interpreted engine); keep it off
        // the frame that advanced every model, and to one a frame (in-game timings, 2026-11-13).
        if (DragonsongFight || LocalEncounter90 != null)
            dragonsongCombat?.Update(game.World, ordinaryDecisions: !modelsAdvancedThisFrame || IsP1Preparing);
        var finished = System.Diagnostics.Stopwatch.GetTimestamp();
        if (System.Diagnostics.Stopwatch.GetElapsedTime(modelsStarted, finished).TotalMilliseconds >= 16 && Environment.TickCount64 >= nextCombatTimingReport)
        {
            nextCombatTimingReport = Environment.TickCount64 + 5000;
            DiagnosticLog.Warn($"[CombatTick] Models {System.Diagnostics.Stopwatch.GetElapsedTime(modelsStarted, inputsStarted).TotalMilliseconds:F2}ms; player/periodic {System.Diagnostics.Stopwatch.GetElapsedTime(inputsStarted, decisionsStarted).TotalMilliseconds:F2}ms; NPC decisions {System.Diagnostics.Stopwatch.GetElapsedTime(decisionsStarted, finished).TotalMilliseconds:F2}ms.");
        }
    }

    private long nextCombatTimingReport;

    private void InitializeNpcVitals()
    {
        foreach (var bot in pendingVitals.ToArray())
        {
            if (!NpcCombatPresets.TryGet(bot.ClassJob, out var preset) || preset is not { MaxHealth: > 0 })
            { pendingVitals.Remove(bot); continue; }
            if (CurrentNpcPartyPreset(preset) is not { } composed) continue;
            var equipment = EquipmentFor(bot.ClassJob);
            if (LocalEncounter90 != null && equipment == null) continue;
            var targetMaxHealth = equipment?.Practice.MaxHealth ?? (DragonsongFight && directHitsEnabled
                ? CombatConfiguredPartyAttributes.FedPartyMaxHealth(preset, composed)
                : composed.MaxHealth);
            var state = TryInitializeNpcVitals(bot, targetMaxHealth, transport!.TryBind(bot, out _), maximum =>
                bot.Proxy?.ConfigurePracticeMaxHealth(maximum) == true);
            // A manual seat can engage auto-attacks before its first skill and before
            // the proxy accepts max HP synchronization. Keep retrying vitals separately.
            if (RoomCombatHost && !liveJobModels.ContainsKey(bot) && Plugin.Multiplayer?.IsManualRoomSeat(bot) == true &&
                !Plugin.Multiplayer.RemoteCombatSeat(bot) && bot.IsAlive())
                Model(bot, preset);
            if (state == NpcVitalsInitialization.Pending) continue;
            if (equipment != null && state == NpcVitalsInitialization.Complete) Model(bot, preset);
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

    public bool TryPrepareSupport(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, out DsrNpcSupportPlan? plan)
    {
        plan = null;
        return ReferenceEquals(world, game.World) && EnsureOwner() && LocalEncounter90?.CombatComplete != true &&
            CombatJobCatalog.Find(source.ClassJob) != null &&
            TryPrepareModelSupport(source, preset, out plan);
    }

    public bool TryPrepare(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, out DsrNpcCastPlan? plan)
    {
        plan = null;
        return ReferenceEquals(world, game.World) && EnsureOwner() && source.ClassJob == preset.JobId && source.Proxy != null &&
            CombatJobCatalog.Find(source.ClassJob) != null && TryPrepareModel(source, target, preset, out plan);
    }

    public bool BeginPrepared(SimWorld world, SimPartyNpc source, NpcCombatPreset preset, DsrNpcCastPlan plan)
        => modelPlans.TryGetValue(plan, out var model) && ReferenceEquals(world, game.World) && EnsureOwner() &&
           model.Source == source && source.ClassJob == preset.JobId && BeginModel(source, plan);

    public void CancelPrepared(SimPartyNpc source, DsrNpcCastPlan plan)
    {
        if (modelPlans.ContainsKey(plan)) CancelModel(source, plan);
    }

    public bool ResolvePrepared(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        => modelPlans.ContainsKey(plan) && ReferenceEquals(world, game.World) && EnsureOwner() &&
           source.ClassJob == preset.JobId && ResolveModel(source, target, plan);

    public bool ResolveSupportPrepared(SimWorld world, SimPartyNpc source, SimCharacter target, NpcCombatPreset preset, Guid executionId, DsrNpcCastPlan plan)
        => modelPlans.ContainsKey(plan) && ReferenceEquals(world, game.World) && EnsureOwner() &&
           source.ClassJob == preset.JobId && ResolveModel(source, target, plan);

    public bool Resolve(SimWorld world, SimPartyNpc source, SimEnemy target, NpcCombatPreset preset, Guid executionId) => false;

    private CombatNumericProfile? PlayerNumericProfile(bool practiceActive, PracticeJobProfile? confirmed, CombatNumericProfile? captured)
    {
        if (practiceActive && directHitsEnabled && PlayerDragonsong && confirmed is { Level: 90 })
        {
            if (OwnsDsrPlayerModel && playerModelJob == confirmed.JobId) return playerModel!.BaseNumericProfile;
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
        if (LocalEncounter90 != null)
        {
            if (PlayerEquipment90() is not { } equipment) return false;
            numeric = equipment.Attributes.Numeric;
            selectedGlobals = equipment.Practice.Globals;
            selectedJob = equipment.Practice.JobId;
            spellSpeed = equipment.Practice.SpellSpeed;
            return true;
        }
        if (!PracticeOverrideActive && SelectedTrainingRun && player.Proxy.Level == 100 &&
            CombatGear100.Find(player.Proxy.ClassJob, 100) is { } gear)
        {
            numeric = CombatGear100.Numeric(gear);
            selectedGlobals = new Dictionary<uint, int> { [68] = checked((int)gear.Job), [72] = 100 };
            selectedJob = gear.Job;
            spellSpeed = gear.SpellSpeed;
            return true;
        }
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
        if (RoomCombatPeer && NpcCombatPresets.TryGet(player.Proxy.ClassJob, out var roomPreset) && roomPreset != null &&
            CurrentNpcPartyPreset(roomPreset) is { } composedPeer)
        {
            numeric = composedPeer.Profile;
            selectedGlobals = new Dictionary<uint, int> { [68] = checked((int)roomPreset.JobId), [72] = 90 };
            selectedJob = roomPreset.JobId;
            spellSpeed = roomPreset.SpellSpeed;
            return true;
        }
        if (profile?.Profiles.CurrentCoverage != true || profile.EntityId != player.EntityId) return false;
        selectedJob = profile.ClassJobId;
        numeric = profile.Profiles.ProjectedCoverage ? profile.Profiles.Projected605 : profile.Profiles.Current;
        spellSpeed = profile.Profiles.ProjectedCoverage ? profile.ProjectedSpellSpeed : profile.CurrentSpellSpeed;
        return numeric != null;
    }

    private void Retain(CombatResolutionResult result)
    {
        if (results.Count == 64) results.Dequeue();
        results.Enqueue(result);
        DiagnosticLog.Info("[Combat] " + System.Text.Json.JsonSerializer.Serialize(result));
        if (RoomCombatPeer || Level100RoomPeer)
            Plugin.Multiplayer?.ReportPeerLocalCombatResult(result.IssuedSequence, result);
    }

    private readonly record struct PeerStatusKey(uint Actor, ushort StatusId, ulong SourceId);
    private readonly record struct PublishedStatus(SimStatus Status, SimCharacter Actor, ushort Stacks,
        long Revision, bool Hidden, long SourceLife, long TargetLife);
    private readonly Dictionary<PeerStatusKey, PublishedStatus> peerStatusReported = [];
    private readonly HashSet<PeerStatusKey> peerStatusPresent = [];

    // Statuses the owner applied live on the peer's SimCharacters. Send only add/reapply/remove
    // changes (not every timer tick) through the same shared actor identity the HP result uses.
    internal void ReportPeerStatusChanges()
    {
        if (!PeerCombatModelOwned() || game.Player is not { } player ||
            Plugin.Multiplayer is not { CanReportSeatChanges: true } room) return;
        room.ReportPeerViews();
        room.ReportPeerShieldChanges();
        peerStatusPresent.Clear();
        IEnumerable<SimCharacter> actors = game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimEnemy>());
        foreach (var actor in actors)
        {
            if (!actor.IsActive) continue;
            foreach (var status in actor.ActiveStatuses)
            {
                if (!status.IsActive || status.RoomObservation || status.SourceObject.Id != player.GameObjectId.Id ||
                    room.UsesDedicatedStatusTransport(status.StatusId)) continue;
                var key = new PeerStatusKey(actor.EntityId, status.StatusId, status.SourceObject.Id);
                peerStatusPresent.Add(key);
                if (!peerStatusReported.TryGetValue(key, out var old) || !ReferenceEquals(old.Actor, actor) ||
                    !ReferenceEquals(old.Status, status) || old.Stacks != status.Stacks ||
                    old.Revision != status.Revision || old.Hidden != status.Hidden)
                {
                    // A local grant can precede the host's actor mapping. Leave it
                    // unpublished until the current spawn can enter the room stream.
                    if (!room.ReportPeerLocalCombatStatus(actor, status, status.Stacks, status.Hidden, true)) continue;
                    peerStatusReported[key] = new(status, actor, status.Stacks, status.Revision, status.Hidden,
                        player.LifeRevision, actor.LifeRevision);
                }
            }
        }
        foreach (var (key, old) in peerStatusReported)
        {
            if (peerStatusPresent.Contains(key)) continue;
            // An old withdrawal must not be stamped with the revived player's life.
            if (old.Actor.IsActive && old.TargetLife == old.Actor.LifeRevision && old.SourceLife == player.LifeRevision &&
                !room.ReportPeerLocalCombatStatus(old.Actor, old.Status, old.Stacks, old.Hidden, false)) continue;
            peerStatusReported.Remove(key);
        }
    }


    internal bool RoomSeatReady => game.Player is { Proxy.Exists: true } player &&
        (RoomCombatPeer ? PeerCombatModelOwned() : Level100RoomPeer &&
            game.PartyCombat?.RoomSeatReady(player) == true);

    private bool PeerCombatModelOwned()
    {
        if (RoomCombatPeer)
            return playerModel is { Faulted: false } && playerModelFailure == null &&
                playerModelActor is { } player && ReferenceEquals(player, game.Player);
        if (Level100RoomPeer) return game.PartyCombat is { OwnsPlayerJobState: true };
        return false;
    }

    internal bool AwaitingSeatRelease => RoomCombatPeer && playerModelActor is { Dead: false } player &&
        ReferenceEquals(player, game.Player) && playerModel is { Faulted: false } model && playerModelFailure == null &&
        (manualQueue.HasPending || model.AwaitingInputResponse);

    private bool PeerDelegated => Plugin.Multiplayer is { } multiplayer && multiplayer.DelegatedSeat(multiplayer.MyPeerId);

    private void EnsurePeerLevel100Party()
    {
        if (!Level100RoomPeer ||
            game.CombatSession is not { Ended: false, Paused: false } run || game.Player is not { } player ||
            player.Proxy is not { Exists: true, Level: 100 }) return;
        // Only the input source changes. Do not dispose the job, queue, casts or
        // medicine/charge timers when the host confirms a control revision.
        if (game.PartyCombat != null) return;
        peerStatusReported.Clear();
        bool Current() => ReferenceEquals(run, game.CombatSession) && !run.Ended && !run.Paused && Level100RoomPeer;
        CombatParty100 party = run.Scenario is Scenarios.Umad.UmadRun umad
            ? new LiveCombatParty100(game.World, new Scenarios.Umad.PeerUmadEncounter(game.World, umad), Current)
            : new Scenarios.Fru.Encounter.FruPartyCombat(game.World, new PeerFruPartyEncounter(game.World), Current);
        party.PlayerDelegated = () => PlayerAiEnabled;
        party.ObserveSettlement = Retain;
        party.PlayerReleased = action => Plugin.Multiplayer?.ReportPeerOwnedAction(action);
        if (!game.AttachPeerPartyCombat(party))
        {
            party.Dispose();
            return;
        }
        try { party.Model(player); }
        catch (Exception error) { DiagnosticLog.Warn("[Level100Peer] player model initialization failed: " + error.Message); }
    }

    private ushort peerAiSequence = 0x6000;

    private ushort NextPeerSequence()
    {
        do peerAiSequence = unchecked((ushort)(peerAiSequence + 1));
        while (peerAiSequence == 0 || manualQueue.Reserved(peerAiSequence) || game.PartyCombat?.PlayerSequenceReserved(peerAiSequence) == true);
        return peerAiSequence;
    }

    private bool SubmitPeerLevel100AiAction(uint action, SimCharacter player, SimCharacter target, float castSeconds)
    {
        if (!Level100RoomPeer || target == null) return false;
        var sequence = NextPeerSequence();
        var resolved = new PlayerAction(castSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, action, target.GameObjectId.Id, castSeconds, sequence);
        return SubmitPeerAiInput(resolved, target);
    }

    private bool SubmitPeerLevel100AiField(uint action, SimPlayer player, System.Numerics.Vector3 point, float castSeconds)
    {
        if (!Level100RoomPeer) return false;
        // Caster fields need an issued native location and sequence. The model
        // consumes the hook response, never a synthetic location acknowledgement.
        if (LocalPlayerInputHooks.CasterField(action))
            return ZoneControl.Current?.IsContained == true && SubmitLevel100PlayerField(action, player, point, castSeconds);
        var sequence = NextPeerSequence();
        var started = new PlayerAction(castSeconds > 0 ? PlayerActionStep.CastStarted : PlayerActionStep.Resolved,
            ActionType.Action, action, CombatPlannedNativeInput.GroundTarget, castSeconds, sequence, point);
        return SubmitPeerAiInput(started, player);
    }

    private bool OwnsModelInput => LocalEncounter90 != null ? OwnsDsrPlayerModel &&
        playerModel is { Faulted: false } && playerModelFailure == null : PeerCombatModelOwned();

    private bool SubmitPeerAiInput(PlayerAction input, SimCharacter target)
    {
        if (!PlayerAiEnabled || game.Player is not { } player || !OwnsModelInput || !OwnsAction(input) ||
            ManualActionOrigin.Capture(game.World, player, target, target.Dead) is not { } origin) return false;
        var party = game.PartyCombat;
        var model = playerModel;
        try
        {
            ObserveAccepted(input);
            if (party != null ? !party.HasPlayerRequest(input) :
                !playerSourceInputs.TryGetValue(input.SourceSequence, out var request) ||
                request.Action != input.ActionId || request.Target != input.TargetId) return false;
            if (input.Step != PlayerActionStep.CastStarted)
            {
                return Prepare(input)?.Commit() == PlayerActionResponseDisposition.Owned;
            }
            if (game.Mode == SessionMode.Peer) Plugin.Multiplayer?.ReportPeerOwnedAction(input);
            // An accepted cast survives a controller change. It cannot survive
            // a different party/pull, death, interruption or a changed target.
            var resolved = input with { Step = PlayerActionStep.Resolved, CastSeconds = 0 };
            game.Events.AddUnowned(Math.Max(.01f, input.CastSeconds), () =>
            {
                if (!ReferenceEquals(game.PartyCombat, party) || !ReferenceEquals(model, playerModel) || !OwnsModelInput) return;
                try
                {
                    if (origin.CanRelease && Prepare(resolved)?.Commit() == PlayerActionResponseDisposition.Owned) return;
                    var interrupted = resolved with { Step = PlayerActionStep.Interrupted };
                    ObserveInterrupted(interrupted);
                    if (game.Mode == SessionMode.Peer) Plugin.Multiplayer?.ReportPeerOwnedAction(interrupted);
                }
                finally { ReportPeerStatusChanges(); }
            });
            return true;
        }
        finally { ReportPeerStatusChanges(); }
    }

    // A handled response stays exclusive even when the model declines it. The
    // host must never repeat a guest's press to find out whether it succeeded.
    internal bool TryRoutePeerManualAction(PlayerAction action)
    {
        if (action.ActionType != ActionType.Action || !Level100RoomPeer && !RoomCombatPeer) return false;
        try
        {
            if (Level100RoomPeer) EnsurePeerLevel100Party();
            else
            {
                if (!EnsureOwner()) return false;
                InitializePlayerModel();
            }
            PublishPeerLocalOwnership();
            if (!PeerCombatModelOwned() || !OwnsAction(action)) return false;
            try
            {
                if (action.Step == PlayerActionStep.Interrupted) ObserveInterrupted(action);
                else
                {
                    // A completion reuses its accepted cast. The seat ignores a
                    // duplicate observation and keeps the original target/point.
                    ObserveAccepted(action);
                    if (action.Step == PlayerActionStep.Resolved && Prepare(action)?.Commit() != PlayerActionResponseDisposition.Owned)
                        ManualActionSeat.Decline(action, "unconfirmed local release, no replay");
                }
                return true;
            }
            finally { ReportPeerStatusChanges(); }
        }
        catch (Exception error)
        {
            if (RoomCombatPeer) playerModelFailure = error.Message;
            PublishPeerLocalOwnership();
            Core.DiagnosticLog.Warn($"[RoomCombat] peer local action {action.ActionId}: {error}");
            return true;
        }
    }

    private void PublishPeerLocalOwnership()
    {
        if (!RoomCombatPeer && !Level100RoomPeer) return;
        var owned = PeerCombatModelOwned();
        Plugin.Multiplayer?.SetPeerLocalCombat(owned && (Plugin.Multiplayer?.IsLan != true || game.Player?.Proxy?.Exists == true));
    }

    private void TickRoomPeerSeat()
    {
        InitializePlayerModel();
        PublishPeerLocalOwnership();
        if (playerModel is not { Faulted: false } model || playerModelFailure != null) return;
        if (Scenarios.Dragonsong.DragonsongFight.Of(game.World) is { RoomProjection: true, ThordanOpeningPending: true } checkpoint)
        {
            try
            {
                CombatJobModelBridge.EnterThordanOpening([model], remoteSeats: 7);
                checkpoint.ConsumeThordanOpening();
                SynchronizePlayerModel();
            }
            catch (Exception error) { playerModelFailure = error.Message; return; }
        }
        var now = game.World.Events.Elapsed;
        // The peer has no NPC models. Its player still needs the same clocks,
        // party-effect observations and incoming receipts as the host player.
        ApplyPlayerAiCeaseFire();
        TickModels(now);
        if (!PeerCombatModelOwned()) { PublishPeerLocalOwnership(); return; }
        if (playerModelJob == 28 && playerModelActor is { } localScholar)
            playerEffects?.TickScholarFairy(now, localScholar, model);
        TickEncounterFairies(now);
        // A confirmed Deployment Tactics still spreads the original shield
        // if manual input takes over before the next preparation decision.
        if (IsP1Preparing && playerModelJob == 28 && playerModelActor is { } scholar)
            SettleOpeningDeployment(scholar, model);
        TickPlayerAi(now);
        periodic?.Tick(now);
        ReportPeerStatusChanges();
    }

    public void Dispose()
    {
        ClearModels();
        periodic?.Dispose(); transport?.ClearExactShields();
        game.RunStarting -= ConfigureDragonsongPreparation;
        game.PreparingPlayer -= TickPreparedPlayer;
        game.RunStarted -= OnRunStarted;
        game.RunEnding -= OnCombatRunEnding;
        game.InstanceExited -= ClearNextRunNpcAi;
        game.InstanceExited -= ClearDirectHitSettlement;
        game.InstanceExited -= RestoreDragonsongCombatSetting;
        game.InstanceExited -= ClearPlayerAi;
        ClearPlayerAi();
        RestoreDragonsongCombatSetting();
        ClearDirectHitSettlement();
        ClearNextRunNpcAi();
        if (Natives.UserActions is UserActions actions && ReferenceEquals(actions.DirectResponseResolver, this)) actions.DirectResponseResolver = null;
        if (Plugin.Multiplayer?.PeerCombatRuntime == this) Plugin.Multiplayer.PeerCombatRuntime = null;
        if (transport != null && game.World.PrepareEnemyDamageAbsorption == transport.PrepareEncounterShieldAbsorption)
            game.World.PrepareEnemyDamageAbsorption = null;
        owner = null; transport = null; settlement = null; profile = null; globals.Clear(); reportedGaps.Clear(); pendingVitals.Clear();
    }
}
