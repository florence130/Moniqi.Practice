#nullable enable
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private const string TrainingGearScope = "木人练习 100 级／装等 735 基准配装";
    private const string BaseStatsReason = "显示战斗基础值，临时药效与团队增益按释放时结算。";

    public CombatSnapshot Capture()
    {
        var practiceActive = PracticeOverrideActive;
        var practice = ConfirmedPracticeProfile;
        var mnk100 = PracticeJobOverride.Current?.ConfirmedMnk100;
        var actual = PracticeJobOverride.Current?.ConfirmedActualDsr;
        var preview = !practiceActive && actual == null && mnk100 == null ? attributeCapture?.Dsr90 : null;
        var activePreset = practiceActive && mnk100 == null && (actual?.Practice ?? practice) is { Level: 90 } current90 &&
            NpcCombatPresets.TryGet(current90.JobId, out var foundPreset) ? foundPreset : null;
        var defaultGear = DefaultSelectedTraining100 ? CombatGear100.Find(game.Player!.Proxy!.ClassJob, 100) : null;
        var defaultNumeric = defaultGear == null ? null : CombatGear100.Numeric(defaultGear);
        var reportedModel = ReportedPlayerModel();
        var calibrated = PlayerDragonsong && directHitsEnabled && activePreset != null;
        var numeric = actual?.Attributes.Numeric ?? mnk100?.Profile ?? preview?.Numeric ?? defaultNumeric ??
            PlayerNumericProfile(practiceActive, practice, profile?.Profiles.ProjectedCoverage == true
                ? profile.Profiles.Projected605 : profile?.Profiles.Current);
        var active = SelectedTrainingRun && DragonsongPlayerReady ||
            PlayerDragonsong && directHitsEnabled && (actual != null || activePreset != null);
        var hits = actual?.Attributes.HitAttributes;
        var critical = hits?.CriticalHit ?? mnk100?.Stats.CriticalHit ?? activePreset?.CriticalHit ?? preview?.HitAttributes.CriticalHit ?? 0;
        var direct = hits?.DirectHit ?? mnk100?.Stats.DirectHit ?? activePreset?.DirectHit ?? preview?.HitAttributes.DirectHit ?? 0;
        if (calibrated && hits != null)
        {
            critical = Math.Max(critical, activePreset!.CriticalHit);
            direct = Math.Max(direct, activePreset.DirectHit);
        }

        var snapshot = new CombatSnapshot
        {
            jobBridgeScope = "21职业源内核共用执行链；机制覆盖与实机验证范围分别记录",
            jobModels = CaptureJobModels(),
            state = numeric == null ? "unavailable" : active ? "active" : "reference",
            profileScope = ProfileScope(),
            reason = practiceActive ? PracticeJobOverride.Current?.Reason ?? "Practice profile unavailable."
                : preview != null ? attributeCaptureReason : reason,
            mainStat = numeric?.MainStat ?? 0,
            weaponDamage = numeric?.WeaponDamage ?? 0,
            level = numeric?.Level ?? 0,
            criticalHit = critical,
            directHit = direct,
            determination = numeric?.Determination ?? 0,
            tenacity = numeric?.Tenacity ?? 0,
            skillSpeed = hits?.SkillSpeed ?? mnk100?.Stats.SkillSpeed ?? activePreset?.SkillSpeed ?? preview?.HitAttributes.SkillSpeed ?? 0,
            spellSpeed = hits?.SpellSpeed ?? mnk100?.Stats.SpellSpeed ?? activePreset?.SpellSpeed ?? preview?.HitAttributes.SpellSpeed ?? 0,
            numericProfile = reportedModel?.NumericProfileId ?? "",
            healingProfile = reportedModel?.HealingProfileId ?? "",
            settledDirectHits = reportedModel?.SettledDirectHits ?? 0,
            settledDirectHeals = reportedModel?.SettledDirectHeals ?? 0,
            periodicProfile = reportedModel?.PeriodicProfileId ?? "",
            settledPeriodicDamage = reportedModel?.SettledPeriodicDamage ?? 0,
            settledPeriodicHealing = reportedModel?.SettledPeriodicHealing ?? 0,
            autoProfile = reportedModel?.AutoProfileId ?? "",
            settledAutoHits = reportedModel?.SettledAutoHits ?? 0,
            petProfile = reportedModel?.PetProfileId ?? "",
            settledPetHits = reportedModel?.SettledPetHits ?? 0,
            attributeCapture = attributeCaptureReason,
            events = results.Select(CaptureEvent).ToArray()
        };
        if (defaultGear != null && defaultNumeric != null)
            ApplyGear100(snapshot, defaultGear, defaultNumeric, TrainingGearScope, preparing: false);
        CapturePartyGear(snapshot);
        CaptureSyncedGear(snapshot, practice?.Level);
        return snapshot;

        string ProfileScope()
        {
            if (actual != null)
            {
                if (calibrated) return "绝龙诗 90 级／装等同步 605 实战配装（满队、含食物耐力与满镶嵌副属性校准）";
                var bonus = actual.ConfiguredPartyJobs == null ? "进入前的小队加成" : $"模拟队伍加成 {actual.Attributes.PartyBonusPercent}%";
                return $"实际装备同步90级／装等605；{bonus}，无食物药水";
            }
            if (mnk100 != null) return "武僧100当前装备与实际属性；伤害治疗数值待实机核对";
            if (practiceActive)
            {
                if (practice == null) return "练习职业未完成原生确认；数值不可用";
                if (calibrated) return "绝龙诗 90 级／装等同步 605 练习配装（满队、含食物耐力与满镶嵌副属性校准）";
                return SelectedTrainingRun ? "木人练习 90 级／装等 605 基准配装" : "本地 90 级／装等 605 练习配装（开场后自动计入满队、食物耐力与爆发药）";
            }
            if (defaultGear != null) return TrainingGearScope;
            if (preview != null) return "进入前实际装备的90／605预览；尚未启用，不代表当前游戏属性";
            if (numeric == null) return "等待进入前属性";
            return profile!.Profiles.ProjectedCoverage ? "i605 装备同步参考属性" : "当前装备参考属性；未完成副本同步";
        }
    }

    private CombatJobModelBridge? ReportedPlayerModel() => game.ActiveScenario switch
    {
        Scenarios.Training.Training100Scenario when game.Player is { } trainee => game.PartyCombat?.Model(trainee),
        Scenarios.ActionLab.ActionLabScenario when game.Player is { } fighter => game.PartyCombat?.ExistingPlayerModel(fighter),
        _ => playerModel
    };

    private CombatEventSnapshot CaptureEvent(CombatResolutionResult result) => new()
    {
        executionId = result.ExecutionId.ToString("D"),
        actionId = result.ActionId,
        action = Natives.Data.ActionName(result.ActionId),
        source = ActorName(result.SourceEntityId),
        target = ActorName(result.TargetEntityId),
        state = result.State,
        nominalAmount = result.NominalAmount,
        appliedDelta = result.AppliedDelta,
        healthBefore = result.HealthBefore,
        healthAfter = result.HealthAfter,
        shieldAbsorbed = result.ShieldAbsorbed,
        shieldRemaining = result.ShieldRemaining,
        calibration = result.Calibration,
        reason = result.Reason,
        formulaRevision = result.FormulaRevision,
        sourceEntityId = result.SourceEntityId,
        targetEntityId = result.TargetEntityId,
        hasNumericEvidence = result.CalculationSteps?.ContainsKey("variance") == true,
        critical = result.CalculationSteps?.GetValueOrDefault("critical") == 1,
        direct = result.CalculationSteps?.GetValueOrDefault("direct") == 1,
        sourceTime = (double)(result.CalculationSteps?.GetValueOrDefault("sourceTime") ?? 0),
        snapshotTime = (double)(result.CalculationSteps?.GetValueOrDefault("snapshotTime") ?? 0),
        applicationTime = (double)(result.CalculationSteps?.GetValueOrDefault("applicationTime") ?? 0),
        calculation = result.CalculationSteps?.Select(p => new CombatCalculationStep { name = p.Key, value = (double)p.Value }).ToArray() ?? []
    };

    private string ActorName(uint entityId)
    {
        if (entityId == game.Player?.EntityId) return "玩家";
        return game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>())
            .FirstOrDefault(a => a.EntityId == entityId) switch
        {
            SimPartyNpc bot => bot.DisplayName,
            SimEnemy enemy => enemy.DisplayName,
            _ => entityId.ToString("X8")
        };
    }

    private void CapturePartyGear(CombatSnapshot snapshot)
    {
        var preparingUmad = game.Zone == Scenarios.Umad.UmadZone.Instance && game.PartyCombat == null && game.ActiveScenario == null;
        // In the ready room the simulated player may not have been created yet.
        // Preview the local job without applying an encounter HP override.
        var partyActor = preparingUmad ? Natives.BattleCharas.LocalPlayer : game.Player?.Proxy;
        var partyGear = preparingUmad && partyActor is { Exists: true, Level: 100 } ready
            ? CombatGear100.Find(ready.ClassJob, 100, Scenarios.Umad.UmadRun.Equipment) : game.PartyCombat?.PlayerGear;
        if (partyGear is not { } gear || partyActor is not { Exists: true, Level: 100 } actor || actor.ClassJob != gear.Job) return;
        var numeric = game.PartyCombat?.PlayerNumeric ?? CombatGear100.Numeric(gear);
        var scope = gear.RaidSet != null ? PracticeEntry.UmadEquipment + (preparingUmad ? " · 预览" : " · 满队含食物") :
            game.ActiveScenario switch
            {
                Scenarios.Training.Training100Scenario => TrainingGearScope,
                Scenarios.ActionLab.ActionLabScenario => "动作练习场 100 级／装等 735 基准配装",
                _ => "100 级／装等同步 735 练习配装（满队、含食物）"
            };
        ApplyGear100(snapshot, gear, numeric, scope, preparingUmad);
    }

    private static void ApplyGear100(CombatSnapshot snapshot, CombatGear100.Stats gear, CombatNumericProfile numeric,
        string scope, bool preparing)
    {
        snapshot.state = preparing ? "reference" : "active";
        snapshot.profileScope = scope;
        snapshot.reason = gear.RaidSet != null ? PracticeEntry.UmadProfile : BaseStatsReason;
        snapshot.numericProfile = numeric.Source;
        snapshot.level = numeric.Level;
        snapshot.weaponDamage = numeric.WeaponDamage;
        snapshot.mainStat = numeric.MainStat;
        snapshot.criticalHit = gear.CriticalHit;
        snapshot.directHit = gear.DirectHit;
        snapshot.determination = gear.Determination;
        snapshot.tenacity = gear.Tenacity;
        snapshot.skillSpeed = gear.SkillSpeed;
        snapshot.spellSpeed = gear.SpellSpeed;
    }

    private void CaptureSyncedGear(CombatSnapshot snapshot, int? practiceLevel)
    {
        if (LocalEncounter90 is { } encounter) CaptureEncounter90(snapshot, encounter.Sync, preparing: false);
        else if (game.Mode == SessionMode.Local && game.Zone == Scenarios.Top.TopZone.Instance && game.ActiveScenario == null)
            CaptureEncounter90(snapshot, CombatJobSync.Level90Item635V1, preparing: true);
        else if (game.Mode == SessionMode.Local && game.ActiveScenario == null &&
            (game.Zone == Scenarios.Tea.TeaZone.Instance ||
             game.Zone == Scenarios.Training.TrainingZone.Instance && practiceLevel == 80))
            CaptureEncounter90(snapshot, CombatJobSync.Level80Item475V1, preparing: true);
    }
}
