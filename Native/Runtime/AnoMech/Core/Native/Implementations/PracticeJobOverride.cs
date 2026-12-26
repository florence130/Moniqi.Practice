using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class PracticeJobOverride(Func<bool> readyContained)
{
    public static PracticeJobOverride? Current { get; private set; }
    internal uint? EncounterMaxHealth { get; set; }
    private Snapshot? saved;
    private bool changed;
    private bool restoreIssued;
    private string? failure;
    private string? lastRejection;
    private int selectedJob;
    private int selectedLevel;
    private CombatEquipment90? selectedEquipment;
    internal CombatEquipment90? ConfirmedEquipment =>
        selectedEquipment is { } equipment && ReferenceEquals(ConfirmedProfile, equipment.Practice) ? equipment : null;
    internal CombatEquipment90? ConfirmedEquipment90 =>
        ConfirmedEquipment is { Practice.Level: 90 } equipment ? equipment : null;
    internal CombatEquipment90? ConfirmedEquipment80 =>
        ConfirmedEquipment is { Practice.Level: 80 } equipment ? equipment : null;
    private readonly PracticeWeaponCacheSession weaponContext=new(new PracticeWeaponNativeMemory());
    private PracticeWeaponPreparation? weaponPreparation;
    // The native client must remain on the original class/level while the
    // weapon data cache is prepared.  Keep that identity separate from the
    // level requested for the practice profile.  Reusing one field here made
    // an Lv.80 request validate against the player's current Lv.90/100 level
    // and then commit with the wrong level.
    private int preparationJob, preparationOriginalLevel, preparationRequestedLevel;

    public bool Active => changed;
    public int SelectedJob => selectedJob;
    public int OriginalJob => saved?.ClassInfo.ClassJobId ?? 0;
    public int OriginalLevel => saved?.CharacterLevel ?? 0;
    public bool RestorationPending => changed || BattleCharaProxy.VitalContextsPending || BattleCharaProxy.EffectContextsPending;
    public string State => failure != null ? "restore-blocked" : changed ? "active" : lastRejection != null ? "rejected-restored" : saved == null ? "unselected" : "restored";
    public string Reason => failure ?? lastRejection ?? (changed && selectedEquipment != null ?
        $"{selectedEquipment.Practice.Level} 级练习配装，装等同步 {selectedEquipment.Attributes.ItemLevel}，模拟队伍加成 {selectedEquipment.Attributes.PartyBonusPercent}%，无食物。" : changed ? actualDsr!=null?
        $"当前装备同步90级／装等605；{(actualDsr.ConfiguredPartyJobs==null?"进入前的小队加成":"模拟队伍加成 "+actualDsr.Attributes.PartyBonusPercent+"%")}，无食物药水；退出时恢复原始属性、量谱、冷却和生命魔力。":actualMnk100!=null?"当前装备武僧100练习：使用实际属性，退出时恢复原始量谱、冷却和生命魔力。":"Local job/level/gauge, benchmark attributes and complete native weapon data cache; appearance, hotbar and locked-action support remain unvalidated." : "No active local job override.");
    public int EffectiveJob => Plugin.Framework.IsInFrameworkUpdateThread ? Plugin.ObjectTable.LocalPlayer?.ClassJob.RowId is { } job ? checked((int)job) : 0 : 0;
    public int EffectiveLevel => Plugin.Framework.IsInFrameworkUpdateThread ? Plugin.ObjectTable.LocalPlayer?.Level ?? 0 : 0;
    public PracticeJobProfile? ConfirmedProfile
    {
        get
        {
            if(actualDsr!=null)return ConfirmedActualDsr?.Practice;
            var level = selectedLevel;
            if (!changed || saved == null || failure != null || !Plugin.Framework.IsInFrameworkUpdateThread || ZoneControl.Current?.IsContained != true ||
                !PracticeJobProfile.TryGet(checked((uint)selectedJob), level, out var profile) || profile == null) return null;
            profile = selectedEquipment?.Practice ?? profile;
            if(ValidateActiveWeaponContext()!=null)return null;
            var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
            var ui = UIState.Instance();
            var gauge = JobGaugeManager.Instance();
            if (player == null || ui == null || gauge == null || gauge->CurrentGauge == null ||
                (nint)player != saved.Player || player->EntityId != saved.Entity || ui->PlayerState.EntityId != saved.Entity ||
                player->ClassJob != selectedJob || player->Level != level || ui->PlayerState.CurrentClassJobId != selectedJob ||
                ui->PlayerState.CurrentLevel != level || ui->PlayerState.SyncedLevel != 0 || ui->PlayerState.IsLevelSynced || gauge->ClassJobId != selectedJob ||
                player->MaxHealth != (BattleCharaProxy.LocalPlayer.ExpectedVitalMaximum ?? EncounterMaxHealth ?? profile.MaxHealth) || player->MaxMana != profile.MaxMana) return null;
            foreach (var (attribute, value) in selectedEquipment?.NativeAttributes ?? BenchmarkAttributes(profile))
                if (ui->PlayerState.Attributes[(int)attribute] != value) return null;
            return profile;
        }
    }

    private sealed class Snapshot
    {
        public nint Player;
        public uint Entity;
        public UpdateClassInfoPacket ClassInfo;
        public byte CharacterLevel;
        public short[] Levels = [];
        public int[] Experience = [];
        public ActorGaugePacket Gauge;
        public byte[] GaugeValues = [];
        public RecastDetail[] Recasts = [];
        public PlayerStatsPacket Stats;
        public uint Health, MaximumHealth, Mana, MaximumMana;
        public long CapturedAt;
        public nint ClassRow;
    }

    internal static bool Supported(uint jobId, int level) => CombatJobCatalog.Find(jobId) != null && level is 80 or 90;

    public bool CanApply(uint jobId, int level, out string reason)
    {
        if((actualMnk100!=null||actualDsr!=null)&&changed){reason="Restore the current-equipment profile before selecting a practice benchmark.";return false;}
        reason = "Only the 21 standard level-80/i475 or level-90 local practice profiles are supported.";
        if (!Supported(jobId, level) || !PracticeJobProfile.TryGet(jobId, level, out _)) return false;
        reason = "A contained Framework-thread Ready state with no prior restoration failure is required.";
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !readyContained() || ZoneControl.Current?.IsContained != true || failure != null) return false;
        if(ValidateActiveWeaponContext() is{} weaponFailure){reason=weaponFailure;return false;}
        if (Current != null && !ReferenceEquals(Current, this) && Current.RestorationBlockedReason() != null) return false;
        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var ui = UIState.Instance();
        var gauge = JobGaugeManager.Instance();
        var am = ActionManager.Instance();
        reason = "Player, player-state and gauge identity must agree, with no cast or queued action.";
        if (player == null || ui == null || gauge == null || gauge->CurrentGauge == null || am == null ||
            player->EntityId is 0 or 0xE0000000 || player->EntityId != ui->PlayerState.EntityId ||
            player->ClassJob != ui->PlayerState.CurrentClassJobId || player->ClassJob != gauge->ClassJobId ||
            player->CastInfo.IsCasting || am->ActionQueued || CombatJobCatalog.Find(player->ClassJob) == null || player->Level == 0 ||
            (changed && saved != null && (saved.Player != (nint)player || saved.Entity != player->EntityId))) return false;
        if (PendingInputRejection(player->CastInfo.IsCasting, am->ActionQueued, am->AnimationLock,
            am->CastActionId != 0 && am->CastTimeTotal > am->CastTimeElapsed,
            am->AreaTargetingActionId != 0, am->LastUsedActionSequence, am->LastHandledActionSequence) is { } pending)
        {
            reason = $"{pending} Cast {am->CastActionId} ({am->CastTimeElapsed:F3}/{am->CastTimeTotal:F3}s), " +
                $"animation lock {am->AnimationLock:F3}s, ground targeting {am->AreaTargetingActionId}, " +
                $"last submitted {am->LastUsedActionSequence}, last handled {am->LastHandledActionSequence}.";
            return false;
        }
        reason = "Original class or target experience-array index is unsupported.";
        if (!TryIndex(player->ClassJob, ui->PlayerState.ClassJobLevels.Length, out _) ||
            !TryIndex(jobId, ui->PlayerState.ClassJobLevels.Length, out _)) return false;
        reason = "A required previously bound native delivery entry is unavailable.";
        if (PacketDispatcherPointers.HandleUpdateClassInfoPacket == null || PacketDispatcherPointers.HandleActorGaugePacket == null ||
            PacketDispatcherPointers.HandleStatusEffectListDoublePacket == null || PacketDispatcherPointers.HandlePlayerStatsPacket == null ||
            PacketDispatcherPointers.HandleUpdateRecastTimesPacket == null) return false;
        reason = "Local identity, level, gauge and complete native weapon data cache; real inventory, appearance, hotbar and account unlocks are not changed.";
        return true;
    }

    private static double PreparationClock=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
    public void BeginWeaponPreparation(uint jobId,int level=90)
    {
        if(actualMnk100!=null&&changed)throw new InvalidOperationException("Restore the actual MNK100 session before selecting a benchmark job.");
        if(weaponPreparation?.Status.State is "pending" or "ready")throw new InvalidOperationException("A native weapon preparation is already pending.");
        if(!CanApply(jobId,level,out var reason))throw new InvalidOperationException(reason);
        preparationJob = EffectiveJob;
        preparationOriginalLevel = EffectiveLevel;
        preparationRequestedLevel = level;
        weaponPreparation=new(new PracticeWeaponNativeMemory(),PracticeWeaponProfile.Find(jobId),PreparationClock);
    }
    public PracticeWeaponPreparationStatus PollWeaponPreparation()
    {
        if(weaponPreparation==null)return new("failed","No native Item preparation exists.",0,0,0);
        if(weaponPreparation.Status.State is "pending" or "ready")
        {
            if (EffectiveJob != preparationJob ||
                EffectiveLevel != preparationOriginalLevel ||
                !CanApply(weaponPreparation.Status.Job, preparationRequestedLevel, out var reason))
                weaponPreparation.Cancel("Practice readiness or original job/level changed before Item preparation commit.");
        }
        return weaponPreparation.Poll(PreparationClock);
    }
    public void CancelWeaponPreparation()=>weaponPreparation?.Cancel();
    public void CommitWeaponPreparation(CombatEquipment90? equipment = null)
    {
        var status=PollWeaponPreparation();
        if(status.State!="ready")throw new InvalidOperationException(status.Reason);
        var prepared=weaponPreparation!.Take(PreparationClock);
        ApplyPrepared(prepared.Profile.Job, preparationRequestedLevel, prepared, equipment);
    }
    public void Apply(uint jobId,int level=90)
    {
        BeginWeaponPreparation(jobId,level);
        var status=PollWeaponPreparation();
        if(status.State!="ready"){CancelWeaponPreparation();throw new InvalidOperationException(status.Reason);}
        CommitWeaponPreparation();
    }
    internal static bool MatchesLevel80Party(CombatEquipment90? equipment, uint jobId,
        AnoMech.Core.Game.SessionMode? mode, Scenarios.IZone? zone)
    {
        if (equipment is not CombatGear475 { ConfiguredPartyJobs: { } roster } || equipment.Practice.JobId != jobId) return false;
        if (mode is AnoMech.Core.Game.SessionMode.Host or AnoMech.Core.Game.SessionMode.Peer)
            return Plugin.Multiplayer?.TryResolveScenario() is Multiplayer.IRoomScaledEncounter { RequiredLevel: 80 } room &&
                room.Phase.Zone == zone && roster.Count == 8 && roster.Contains(jobId);
        if (mode != AnoMech.Core.Game.SessionMode.Local) return false;
        if (zone == Scenarios.Training.TrainingZone.Instance) return roster.Count == 1 && roster[0] == jobId;
        return zone == Scenarios.Tea.TeaZone.Instance && roster.Count == 8 && roster.Contains(jobId);
    }

    private void ApplyPrepared(uint jobId, int level,PreparedPracticeWeapon preparedWeapon, CombatEquipment90? equipment)
    {
        if (!CanApply(jobId, level, out var reason)) throw new InvalidOperationException(reason);
        if (level == 80 && !MatchesLevel80Party(equipment, jobId, Plugin.Game.Mode, Plugin.Game.Zone))
            throw new InvalidOperationException("Level 80 requires confirmed i475 equipment for the current local party.");
        if (equipment != null && (equipment is not CombatGear635 && equipment is not CombatGear475 || equipment.Practice.JobId != jobId ||
            equipment.Practice.Level != level || level != 80 && equipment.ConfiguredPartyJobs?.Count != 8))
            throw new InvalidOperationException("The selected encounter equipment must match the prepared job and party.");
        if(!PracticeWeaponCacheSession.SameIdentity(preparedWeapon.Owner,new PracticeWeaponNativeMemory().Read()))
            throw new InvalidOperationException("Prepared weapon owner changed before the first practice job mutation.");
        var player = (BattleChara*)Plugin.ObjectTable.LocalPlayer!.Address;
        var state = &UIState.Instance()->PlayerState;
        if (!changed) saved = Capture(player, state);
        Current = this;
        changed = true;
        selectedJob = checked((int)jobId);
        selectedLevel = level;
        selectedEquipment = equipment;
        restoreIssued = false;
        lastRejection = null;
        try
        {
            var packet = new UpdateClassInfoPacket { ClassJobId = checked((byte)jobId), CurrentLevel = checked((ushort)level), ClassJobLevel = checked((ushort)level) };
            PacketDispatcherPointers.HandleUpdateClassInfoPacket(0, &packet);
            SendCharacter(player, packet.ClassJobId, checked((byte)level), player->Health, player->MaxHealth, player->Mana, player->MaxMana,
                ZoneControl.Current?.EntryConsumables);
            var gauge = new ActorGaugePacket { ClassJobId = packet.ClassJobId };
            PacketDispatcherPointers.HandleActorGaugePacket(JobGaugeManager.Instance(), &gauge);
            if (!PracticeJobProfile.TryGet(jobId, level, out var profile) || profile == null)
                throw new InvalidOperationException("The explicit practice benchmark is unavailable.");
            profile = equipment?.Practice ?? profile;
            var attributes = equipment?.NativeAttributes ?? BenchmarkAttributes(profile);
            var stats = CaptureStats(state);
            foreach (var (attribute, value) in attributes)
            {
                var row = Plugin.DataManager.GetExcelSheet<BaseParam>().GetRow(attribute);
                if (row.PacketIndex is < 0 or >= PlayerStatsPacket.AttributesCapacity)
                    throw new InvalidOperationException("A benchmark attribute has no native packet mapping.");
                stats.Attributes[row.PacketIndex] = value;
            }
            PacketDispatcherPointers.HandlePlayerStatsPacket(0, &stats);
            SendCharacter(player, packet.ClassJobId, checked((byte)level), profile.MaxHealth, profile.MaxHealth, profile.MaxMana, profile.MaxMana);
            RecastTimes.ClearAll();
            if (player->ClassJob != jobId || player->Level != level || state->CurrentClassJobId != jobId ||
                state->CurrentLevel != level || state->SyncedLevel != 0 || state->IsLevelSynced || JobGaugeManager.Instance()->ClassJobId != jobId)
                throw new InvalidOperationException("The requested native job/level/gauge did not read back consistently.");
            foreach (var (attribute, value) in attributes)
                if (state->Attributes[(int)attribute] != value) throw new InvalidOperationException("The explicit benchmark attribute did not read back.");
            if (player->Health != profile.MaxHealth || player->MaxHealth != profile.MaxHealth || player->Mana != profile.MaxMana || player->MaxMana != profile.MaxMana)
                throw new InvalidOperationException("The explicit benchmark HP/MP did not read back.");
            weaponContext.Apply(PracticeWeaponProfile.Find(jobId),preparedWeapon);
        }
        catch (Exception error)
        {
            lastRejection = failure = error.GetType().Name + ": " + error.Message;
            try { Restore(); }
            catch (Exception restoreError)
            {
                failure = lastRejection + "; restoration outstanding: " + restoreError.Message;
                throw new InvalidOperationException(failure, error);
            }
            throw new InvalidOperationException(lastRejection + "; original Ready state restored; selection rejected.", error);
        }
    }

    internal static string? PendingInputRejection(bool casting, bool queued, float animationLock, bool timedCast,
        bool groundTargeting, ushort usedSequence, ushort handledSequence)
        => !AnoMech.Core.Combat.CombatAutomaticInput.ControlsReady(casting, queued, animationLock, timedCast, groundTargeting) || usedSequence != handledSequence
            ? "Finish or cancel all native casts, animation lock, targeting and unconfirmed action input before changing the practice job." : null;

    public void Restore() => Restore(null);

    internal void Restore(ActorGaugePacket? entryGauge)
    {
        CancelWeaponPreparation();
        SourceJobGaugeMirror.RestoreSummonerBuddyPet();
        if(BattleCharaProxy.VitalContextsPending||BattleCharaProxy.EffectContextsPending)throw new InvalidOperationException("Retire all source vital/effect leases before restoring the practice job.");
        if (!changed || saved == null) return;
        if (!Plugin.Framework.IsInFrameworkUpdateThread || ZoneControl.Current?.IsContained != true)
            throw new InvalidOperationException("Practice job restoration requires the contained Framework thread.");
        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var ui = UIState.Instance();
        var am = ActionManager.Instance();
        var manager = JobGaugeManager.Instance();
        if (player == null || ui == null || am == null || manager == null ||
            (nint)player != saved.Player || player->EntityId != saved.Entity || ui->PlayerState.EntityId != saved.Entity)
            throw new InvalidOperationException("The captured practice-job owner changed; restoration remains outstanding.");
        // Session exit restores the pre-entry gauge. An in-place job change
        // uses the snapshot taken when the override first acquired this actor.
        if (entryGauge is { } baseline && baseline.ClassJobId == saved.ClassInfo.ClassJobId)
        {
            saved.Gauge = baseline;
            saved.GaugeValues = new ReadOnlySpan<byte>(baseline.Values, ActorGaugePacket.ValuesLength).ToArray();
        }
        if (saved.Gauge.ClassJobId != saved.ClassInfo.ClassJobId)
            throw new InvalidOperationException("The captured gauge does not belong to the original job.");
        TraceGaugeRestore("before", saved, manager, am);
        am->ActionQueued = false;
        weaponContext.Restore();
        var state = &ui->PlayerState;
        var packet = saved.ClassInfo;
        PacketDispatcherPointers.HandleUpdateClassInfoPacket(0, &packet);
        SendCharacter(player, packet.ClassJobId, saved.CharacterLevel, saved.Health, saved.MaximumHealth, saved.Mana, saved.MaximumMana);
        saved.Levels.CopyTo(state->ClassJobLevels);
        saved.Experience.CopyTo(state->ClassJobExperience);
        var stats = saved.Stats;
        PacketDispatcherPointers.HandlePlayerStatsPacket(0, &stats);
        for (var i = 0; i < saved.Recasts.Length; ++i)
        {
            var target = am->GetRecastGroupDetail(i);
            if (target == null) throw new InvalidOperationException("A captured recast group is unavailable.");
            var expected = RestoredRecast(saved.Recasts[i], (float)Stopwatch.GetElapsedTime(saved.CapturedAt).TotalSeconds);
            *target = expected;
            if (!target->Equals(expected)) throw new InvalidOperationException("A restored recast did not read back.");
        }
        am->ActionQueued = false;
        // The cross-job packet can switch the implementation before it accepts
        // the saved fields. Only retry against the confirmed original gauge.
        var gauge = saved.Gauge;
        PacketDispatcherPointers.HandleActorGaugePacket(manager, &gauge);
        if (manager->CurrentGauge != null && manager->ClassJobId == saved.ClassInfo.ClassJobId &&
            player->ClassJob == manager->ClassJobId && state->CurrentClassJobId == manager->ClassJobId &&
            !GaugePacketMatches(manager->ClassJobId, saved.GaugeValues, GaugeBytes(manager)))
        {
            TraceGaugeRestore("retry", saved, manager, am);
            JobGaugeEdit.Restore(saved.Gauge);
        }
        TraceGaugeRestore("after", saved, manager, am);
        restoreIssued = true;
        if (VerifyRestore() is { } blocked) { failure = blocked; throw new InvalidOperationException(blocked); }
        failure = null;
        changed = false;
        EncounterMaxHealth = null;
        selectedEquipment = null;
        selectedLevel = 0;
        lastDsrMedicine = null;
        actualMnk100=null;actualMnk100Weapon=null;actualDsr=null;actualDsrCapture=null;actualDsrWeapon=null;actualDsrParty=null;
    }

    private static ReadOnlySpan<byte> GaugeBytes(JobGaugeManager* manager) =>
        new((byte*)manager + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength);

    private static void TraceGaugeRestore(string step, Snapshot original, JobGaugeManager* manager, ActionManager* am)
    {
        var expected = original.GaugeValues;
        var job = original.ClassInfo.ClassJobId;
        var actual = manager->CurrentGauge == null ? ReadOnlySpan<byte>.Empty : GaugeBytes(manager);
        var mask = GaugePacketMask(job);
        DiagnosticLog.Info($"[PracticeGauge] restore={step} originalJob={job} liveJob={manager->ClassJobId} " +
            $"expected={Convert.ToHexString(expected)} actual={Convert.ToHexString(actual)} fields={Convert.ToHexString(mask)} " +
            $"queued={am->ActionQueued} cast={am->CastActionId} pending={am->LastUsedActionSequence != am->LastHandledActionSequence}");
    }

    internal static RecastDetail RestoredRecast(RecastDetail original, float elapsed)
    {
        if (!original.IsActive) return original;
        if (original.Elapsed + elapsed < original.Total) original.Elapsed += elapsed;
        else { original.IsActive = false; original.Elapsed = 0; }
        return original;
    }

    public string? RestorationBlockedReason() => BattleCharaProxy.VitalContextsPending||BattleCharaProxy.EffectContextsPending ? "Source vital/effect leases remain outstanding before native restoration." : !changed ? null : !Plugin.Framework.IsInFrameworkUpdateThread
        ? "Practice-job restoration cannot be verified off the Framework thread."
        : restoreIssued ? VerifyRestore() ?? failure : "The original practice job has not been restored.";

    public string? ValidateActiveWeaponContext()
    {
        if(BattleCharaProxy.ValidateEffectContexts() is{} effectFailure){failure??=effectFailure;return failure;}
        if(BattleCharaProxy.ValidateVitalContexts() is{} vitalFailure){failure??=vitalFailure;return failure;}
        if(!changed)return null;
        if(actualDsr!=null&&ValidateActualDsr() is{} dsrFailure){failure??=dsrFailure;return failure;}
        if(actualMnk100!=null&&ValidateActualMnk100() is{} actualFailure){failure??=actualFailure;return failure;}
        if(weaponContext.Validate() is{} reason)failure??=reason;
        return failure;
    }

    internal string? VitalMaximumPreflight(uint baseline,uint before)
    {
        if(failure!=null||!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true)return "Native vital context is not a ready contained Framework owner.";
        var player=(BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address??0);if(player==null||player->MaxHealth!=before)return "Local vital maximum changed before the source transition.";
        var profile=actualDsr?.Practice ?? selectedEquipment?.Practice;
        if(profile==null)PracticeJobProfile.TryGet((uint)selectedJob,selectedLevel,out profile);
        var expectedBaseline = EncounterMaxHealth ?? profile?.MaxHealth ?? 0;
        if(changed&&(saved==null||(nint)player!=saved.Player||player->EntityId!=saved.Entity||player->ClassJob!=selectedJob||profile==null||expectedBaseline!=baseline))return "Vital lease baseline differs from the exact practice job and actor.";
        return null;
    }

    private string? VerifyRestore()
    {
        if (saved == null) return "The original practice-job snapshot is unavailable.";
        if(actualDsrWeapon!=null&&ValidateActualDsrEquipment() is{} dsrWeaponFailure)return dsrWeaponFailure;
        if(actualMnk100Weapon!=null&&ValidateActualMnk100Weapon() is{} weaponFailure)return weaponFailure;
        if(weaponContext.Active)return "The original complete native weapon cache has not been restored.";
        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var ui = UIState.Instance();
        var gauge = JobGaugeManager.Instance();
        if (player == null || ui == null || gauge == null || gauge->CurrentGauge == null ||
            (nint)player != saved.Player || player->EntityId != saved.Entity || ui->PlayerState.EntityId != saved.Entity)
            return "The practice-job restoration identity is unavailable.";
        var state = &ui->PlayerState;
        if (player->ClassJob != saved.ClassInfo.ClassJobId || player->Level != saved.CharacterLevel ||
            state->CurrentClassJobId != saved.ClassInfo.ClassJobId || state->CurrentLevel != saved.ClassInfo.CurrentLevel ||
            state->SyncedLevel != saved.ClassInfo.SyncedLevel || state->IsLevelSynced != (saved.ClassInfo.SyncedLevel != 0) ||
            state->BaseRestedExperience != saved.ClassInfo.BaseRestedExperience || gauge->ClassJobId != saved.ClassInfo.ClassJobId ||
            state->CurrentClassJobRow != saved.ClassRow ||
            !state->ClassJobLevels.SequenceEqual(saved.Levels) || !state->ClassJobExperience.SequenceEqual(saved.Experience))
            return "Original player-state/character job, level, experience or gauge identity has not read back.";
        if (!GaugePacketMatches(saved.ClassInfo.ClassJobId, saved.GaugeValues, GaugeBytes(gauge)))
            return "Original job-gauge packet values have not read back.";
        if (player->Health != saved.Health || player->MaxHealth != saved.MaximumHealth || player->Mana != saved.Mana || player->MaxMana != saved.MaximumMana)
            return "Original practice HP/MP and maxima have not read back.";
        foreach (var row in Plugin.DataManager.GetExcelSheet<BaseParam>())
            if (row.RowId < state->Attributes.Length && row.PacketIndex is >= 0 and < PlayerStatsPacket.AttributesCapacity &&
                state->Attributes[(int)row.RowId] != saved.Stats.Attributes[row.PacketIndex]) return "Original practice attributes have not read back.";
        for (var i = 0; i < PlayerStatsPacket.BaseStatsCapacity; ++i)
            if ((&state->BaseStrength)[i] != saved.Stats.BaseStats[i]) return "Original practice base attributes have not read back.";
        return null;
    }

    internal static byte[] GaugePacketMask(uint jobId)
    {
        var type = jobId switch
        {
            19 => typeof(PaladinGauge), 21 => typeof(WarriorGauge), 32 => typeof(DarkKnightGauge), 37 => typeof(GunbreakerGauge),
            24 => typeof(WhiteMageGauge), 28 => typeof(ScholarGauge), 33 => typeof(AstrologianGauge), 40 => typeof(SageGauge),
            20 => typeof(MonkGauge), 22 => typeof(DragoonGauge), 30 => typeof(NinjaGauge), 34 => typeof(SamuraiGauge),
            39 => typeof(ReaperGauge), 41 => typeof(ViperGauge), 23 => typeof(BardGauge), 31 => typeof(MachinistGauge),
            38 => typeof(DancerGauge), 25 => typeof(BlackMageGauge), 27 => typeof(SummonerGauge), 35 => typeof(RedMageGauge),
            42 => typeof(PictomancerGauge), _ => throw new InvalidOperationException("Unsupported native gauge identity.")
        };
        var mask = new byte[ActorGaugePacket.ValuesLength];
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            var offset = checked((int)Marshal.OffsetOf(type, field.Name)) - 8;
            if (offset < 0 || offset >= mask.Length) continue;
            var valueType = field.FieldType.IsEnum ? Enum.GetUnderlyingType(field.FieldType) : field.FieldType;
            var size = (int)typeof(System.Runtime.CompilerServices.Unsafe).GetMethod(nameof(System.Runtime.CompilerServices.Unsafe.SizeOf))!
                .MakeGenericMethod(valueType).Invoke(null, null)!;
            for (var i = offset; i < Math.Min(mask.Length, offset + size); i++) mask[i] = 1;
        }
        return mask;
    }

    internal static bool GaugePacketMatches(uint jobId, ReadOnlySpan<byte> expected, ReadOnlySpan<byte> actual)
    {
        if (expected.Length != ActorGaugePacket.ValuesLength || actual.Length != ActorGaugePacket.ValuesLength) return false;
        var mask = GaugePacketMask(jobId);
        // ReceivePacketValues updates the current job's fields, leaving other union bytes untouched.
        for (var i = 0; i < mask.Length; i++) if (mask[i] != 0 && expected[i] != actual[i]) return false;
        return true;
    }

    public object CaptureSnapshot()
    {
        var ui = Plugin.Framework.IsInFrameworkUpdateThread ? UIState.Instance() : null;
        var manager = Plugin.Framework.IsInFrameworkUpdateThread ? JobGaugeManager.Instance() : null;
        var player = Plugin.Framework.IsInFrameworkUpdateThread ? (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0) : null;
        var gaugeValues = manager == null || manager->CurrentGauge == null ? null :
            new ReadOnlySpan<byte>((byte*)manager + ActorGaugePacket.ManagerValuesOffset, ActorGaugePacket.ValuesLength).ToArray();
        var levels = new List<object>();
        var actionChecks = new List<object>();
        foreach (var job in CombatJobCatalog.Jobs.Select(j => j.JobId))
            if (ui != null && TryIndex(job, ui->PlayerState.ClassJobLevels.Length, out var index))
                levels.Add(new { JobId = job, CurrentRecordedLevel = ui->PlayerState.ClassJobLevels[index],
                    OriginalRecordedLevel = saved?.Levels[index], OriginalRecordedExperience = saved?.Experience[index] });
        if (changed && ConfirmedProfile != null && player != null && ActionManager.Addresses.GetActionStatus.Value != 0 && TryIndex((uint)selectedJob, saved!.Levels.Length, out var selectedIndex))
            foreach (var id in selectedJob switch {24 => new uint[] {135,137,25861,25862}, 28 => new uint[] {190,16540},
                _ => NpcCombatPresets.TryGet((uint)selectedJob,out var preset) && preset != null ? new[] {preset.Action.ActionId} : Array.Empty<uint>()})
                if (Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var row))
                    actionChecks.Add(new { ActionId = id, Name = row.Name.ToString(), RequiredLevel = row.ClassJobLevel,
                        OriginalRecordedJobLevel = saved.Levels[selectedIndex], Result = CanUse(id, player->GetGameObjectId().Id),
                        Scope = "Read-only native availability; action execution, quest unlocks and complete effects are separate evidence." });
        return new { EffectContexts=BattleCharaProxy.CaptureEffectContexts(),VitalContexts=BattleCharaProxy.CaptureVitalContexts(), Active = changed, RestoreIssued = restoreIssued, Failure = failure, LastRejection = lastRejection,
            SelectedJob = changed ? selectedJob : 0, EffectiveJob, EffectiveLevel,
            OriginalJob = saved?.ClassInfo.ClassJobId, OriginalLevel = saved?.CharacterLevel,
            NativePlayerStateJob = ui == null ? 0 : ui->PlayerState.CurrentClassJobId,
            NativePlayerStateLevel = ui == null ? 0 : ui->PlayerState.CurrentLevel,
            NativeGaugeJob = manager == null ? 0 : manager->ClassJobId,
            OriginalGaugePayload = saved == null ? null : Convert.ToHexString(saved.GaugeValues),
            CurrentGaugePayload = gaugeValues == null ? null : Convert.ToHexString(gaugeValues),
            OriginalGaugeFieldMask = saved == null ? null : Convert.ToHexString(GaugePacketMask(saved.ClassInfo.ClassJobId)),
            OriginalGaugeFieldsMatch = saved == null || gaugeValues == null || manager->ClassJobId != saved.ClassInfo.ClassJobId
                ? (bool?)null : GaugePacketMatches(saved.ClassInfo.ClassJobId, saved.GaugeValues, gaugeValues),
            NativeProfileConfirmed = ConfirmedProfile != null||ConfirmedMnk100!=null, ActualMnk100=actualMnk100, ActualDsr=actualDsr, RecordedLevels = levels, ActionAvailability = actionChecks,
            Health = player == null ? 0u : player->Health, MaxHealth = player == null ? 0u : player->MaxHealth,
            Mana = player == null ? 0u : player->Mana, MaxMana = player == null ? 0u : player->MaxMana,
            OriginalArraysMatch = saved != null && ui != null && ui->PlayerState.ClassJobLevels.SequenceEqual(saved.Levels) &&
                ui->PlayerState.ClassJobExperience.SequenceEqual(saved.Experience),
            WeaponContext=weaponContext.Snapshot,WeaponPreparation=weaponPreparation?.Status,
            WeaponAppearanceExplicitlyWritten = false, HotbarExplicitlyWritten = false, QuestUnlocksExplicitlyWritten = false,
            Scope = "Local job/level/gauge, benchmark attributes and complete native weapon data cache; appearance/hotbar completeness and locked-action execution require separate validation." };
    }

    public object CanUse(uint actionId, ulong targetId = 0xE0000000)
    {
        if (!Plugin.Framework.IsInFrameworkUpdateThread || ZoneControl.Current?.IsContained != true ||
            saved == null || Plugin.ObjectTable.LocalPlayer?.Address != saved.Player || Plugin.ObjectTable.LocalPlayer.EntityId != saved.Entity ||
            ActionManager.Addresses.GetActionStatus.Value == 0)
            throw new InvalidOperationException("Read-only action availability requires the same contained owner and a resolved typed entry.");
        var manager = ActionManager.Instance();
        if (manager == null) throw new InvalidOperationException("ActionManager is unavailable.");
        var rawStatus = manager->GetActionStatus(ActionType.Action, actionId, targetId);
        return new { ActionId = actionId, TargetId = targetId, RawStatus = rawStatus, Available = rawStatus == 0,
            AccountUnlockChanged = false, Scope = "Native action-status readback; no action request was sent." };
    }

    private static bool TryIndex(uint jobId, int length, out int index)
    {
        index = -1;
        if (!Plugin.DataManager.GetExcelSheet<ClassJob>().TryGetRow(jobId, out var row)) return false;
        index = row.ExpArrayIndex;
        return index >= 0 && index < length;
    }

    private static Snapshot Capture(BattleChara* player, PlayerState* state)
    {
        if (!TryIndex(player->ClassJob, state->ClassJobLevels.Length, out var index) || state->ClassJobExperience[index] < 0)
            throw new InvalidOperationException("The original job experience entry is unavailable.");
        var gauge = JobGaugeEdit.Capture() ?? throw new InvalidOperationException("The original job gauge is unavailable.");
        if (gauge.ClassJobId != player->ClassJob || gauge.ClassJobId != state->CurrentClassJobId)
            throw new InvalidOperationException("The original job gauge changed before capture.");
        var stats = CaptureStats(state);
        var recasts = new RecastDetail[UpdateRecastTimesPacket.Capacity];
        var am = ActionManager.Instance();
        for (var i = 0; i < recasts.Length; ++i)
        {
            var recast = am->GetRecastGroupDetail(i);
            if (recast == null) throw new InvalidOperationException("All recast groups must be captured before changing job.");
            recasts[i] = *recast;
        }
        return new Snapshot { Player = (nint)player, Entity = player->EntityId,
            ClassInfo = new() { ClassJobId = player->ClassJob, CurrentLevel = checked((ushort)state->CurrentLevel),
                ClassJobLevel = checked((ushort)state->ClassJobLevels[index]), SyncedLevel = checked((ushort)state->SyncedLevel),
                ClassJobExp = checked((uint)state->ClassJobExperience[index]), BaseRestedExperience = state->BaseRestedExperience },
            CharacterLevel = player->Level, Levels = state->ClassJobLevels.ToArray(), Experience = state->ClassJobExperience.ToArray(),
            Gauge = gauge, GaugeValues = new ReadOnlySpan<byte>(gauge.Values, ActorGaugePacket.ValuesLength).ToArray(),
            Recasts = recasts, Stats = stats, Health = player->Health, MaximumHealth = player->MaxHealth,
            Mana = player->Mana, MaximumMana = player->MaxMana, CapturedAt = Stopwatch.GetTimestamp(), ClassRow = state->CurrentClassJobRow };
    }

    private static PlayerStatsPacket CaptureStats(PlayerState* state)
    {
        var packet = new PlayerStatsPacket();
        foreach (var row in Plugin.DataManager.GetExcelSheet<BaseParam>())
            if (row.RowId < state->Attributes.Length && row.PacketIndex is >= 0 and < PlayerStatsPacket.AttributesCapacity)
                packet.Attributes[row.PacketIndex] = state->Attributes[(int)row.RowId];
        for (var i = 0; i < PlayerStatsPacket.BaseStatsCapacity; ++i) packet.BaseStats[i] = (&state->BaseStrength)[i];
        return packet;
    }

    internal static IReadOnlyDictionary<uint, int> BenchmarkAttributes(PracticeJobProfile profile)
    {
        var job = CombatJobCatalog.Find(profile.JobId) ?? throw new InvalidOperationException("Unknown standard job profile.");
        var primary = job.Role == "healer" ? PlayerAttribute.Mind : job.Role == "caster" ? PlayerAttribute.Intelligence :
            job.Role == "ranged" || job.Key is "NIN" or "VPR" ? PlayerAttribute.Dexterity : PlayerAttribute.Strength;
        var result = new Dictionary<uint,int>
        {
            [(uint)primary] = profile.Profile.MainStat,
            [(uint)PlayerAttribute.Vitality] = profile.Vitality,
            [(uint)PlayerAttribute.Determination] = profile.Profile.Determination,
            [(uint)PlayerAttribute.Tenacity] = profile.Profile.Tenacity,
            [(uint)PlayerAttribute.SpellSpeed] = profile.SpellSpeed,
            [(uint)PlayerAttribute.SkillSpeed] = profile.SkillSpeed,
            [(uint)PlayerAttribute.Piety] = profile.Piety,
            [(uint)(job.Role is "healer" or "caster" ? PlayerAttribute.AttackMagicPotency : PlayerAttribute.AttackPower)] = profile.Profile.MainStat,
        };
        if(job.Role == "healer") result[(uint)PlayerAttribute.HealingMagicPotency] = profile.Profile.MainStat;
        return result;
    }

    private static void SendCharacter(BattleChara* player, byte job, byte level, uint health, uint maximum, uint mana, uint maxMana,
        InnConsumables? inn = null)
    {
        var packet = new StatusEffectListDoublePacket { ClassJob = job, Level = level, Level_2 = level,
            CurrentHP = health, MaxHP = maximum, CurrentMP = checked((ushort)mana), MaxMP = checked((ushort)maxMana), DamageShield = player->ShieldValue };
        var statuses = player->StatusManager.Status;
        for (var i = 0; i < statuses.Length && i < 60; ++i)
        {
            var offset = i < 30 ? StatusEffectListDoublePacket.StatusesOffset : StatusEffectListDoublePacket.ExtraStatusesOffset;
            var slot = (StatusEffectListStatus*)((byte*)&packet + offset) + i % 30;
            var status = statuses[i];
            if (inn?.Matches(player->EntityId, status.StatusId, status.Param, status.SourceObject.ObjectId) == true) continue;
            *slot = new() { StatusId = status.StatusId, Param = status.Param, RemainingTime = status.RemainingTime, SourceEntityId = status.SourceObject.ObjectId };
        }
        inn?.Project(player->EntityId);
        PacketDispatcherPointers.HandleStatusEffectListDoublePacket(player->EntityId, &packet, 0);
    }
}
