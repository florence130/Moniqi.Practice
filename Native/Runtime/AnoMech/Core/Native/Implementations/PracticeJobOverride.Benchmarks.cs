#nullable enable
using System;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations.Pointers;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Gauge;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class PracticeJobOverride
{
    // A command always observes fresh native state. The catalogue shares that observation
    // only within a single framework callback, never across ticks or preparation stages.
    public bool CanApply(uint jobId, int level, out string reason) =>
        new BenchmarkChecks(this).CanApply(jobId, level, out reason);

    internal ref struct BenchmarkChecks(PracticeJobOverride owner)
    {
        private BenchmarkAccess? observed;

        internal bool CanApply(uint jobId, int level, out string reason, ClassJob? row = null)
        {
            if (owner.changed && (owner.actualMnk100 != null || owner.actualDsr != null))
            {
                reason = "Restore the current-equipment profile before selecting a practice benchmark.";
                return false;
            }
            if (!PracticeJobProfile.TryGet(jobId, level, out _))
            {
                reason = "Only the 21 standard level-80/i475 or level-90 local practice profiles are supported.";
                return false;
            }
            var access = observed ??= owner.ObserveBenchmarkAccess();
            var index = access.BlockReason != null ? -1 :
                row is { } job && job.RowId == jobId ? (int)job.ExpArrayIndex :
                TryIndex(jobId, access.LevelSlots, out var found) ? found : -1;
            return access.CheckTarget(index, out reason);
        }
    }

    internal readonly record struct BenchmarkAccess(string? BlockReason, int LevelSlots = 0, bool DeliveryReady = false)
    {
        internal const string InvalidIndex = "Original class or target experience-array index is unsupported.";

        internal bool CheckTarget(int index, out string reason)
        {
            if (BlockReason != null)
            {
                reason = BlockReason;
                return false;
            }
            reason = InvalidIndex;
            if (index < 0 || index >= LevelSlots) return false;
            reason = "A required previously bound native delivery entry is unavailable.";
            if (!DeliveryReady) return false;
            reason = "Local identity, level, gauge and complete native weapon data cache; real inventory, appearance, hotbar and account unlocks are not changed.";
            return true;
        }
    }

    private BenchmarkAccess ObserveBenchmarkAccess()
    {
        const string NotReady = "A contained Framework-thread Ready state with no prior restoration failure is required.";
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !readyContained() || ZoneControl.Current?.IsContained != true || failure != null) return new(NotReady);
        if (ValidateActiveWeaponContext() is { } weaponFailure) return new(weaponFailure);
        if (Current != null && !ReferenceEquals(Current, this) && Current.RestorationBlockedReason() != null) return new(NotReady);
        var player = (BattleChara*)(Plugin.ObjectTable.LocalPlayer?.Address ?? 0);
        var ui = UIState.Instance();
        var gauge = JobGaugeManager.Instance();
        var am = ActionManager.Instance();
        if (player == null || ui == null || gauge == null || gauge->CurrentGauge == null || am == null ||
            player->EntityId is 0 or 0xE0000000 || player->EntityId != ui->PlayerState.EntityId ||
            player->ClassJob != ui->PlayerState.CurrentClassJobId || player->ClassJob != gauge->ClassJobId ||
            player->CastInfo.IsCasting || am->ActionQueued || CombatJobCatalog.Find(player->ClassJob) == null || player->Level == 0 ||
            (changed && saved != null && (saved.Player != (nint)player || saved.Entity != player->EntityId)))
            return new("Player, player-state and gauge identity must agree, with no cast or queued action.");
        if (PendingInputRejection(player->CastInfo.IsCasting, am->ActionQueued, am->AnimationLock,
            am->CastActionId != 0 && am->CastTimeTotal > am->CastTimeElapsed,
            am->AreaTargetingActionId != 0, am->LastUsedActionSequence, am->LastHandledActionSequence) is { } pending)
        {
            return new($"{pending} Cast {am->CastActionId} ({am->CastTimeElapsed:F3}/{am->CastTimeTotal:F3}s), " +
                $"animation lock {am->AnimationLock:F3}s, ground targeting {am->AreaTargetingActionId}, " +
                $"last submitted {am->LastUsedActionSequence}, last handled {am->LastHandledActionSequence}.");
        }
        var slots = ui->PlayerState.ClassJobLevels.Length;
        if (!TryIndex(player->ClassJob, slots, out _)) return new(BenchmarkAccess.InvalidIndex);
        var deliveryReady = PacketDispatcherPointers.HandleUpdateClassInfoPacket != null &&
            PacketDispatcherPointers.HandleActorGaugePacket != null &&
            PacketDispatcherPointers.HandleStatusEffectListDoublePacket != null &&
            PacketDispatcherPointers.HandlePlayerStatsPacket != null &&
            PacketDispatcherPointers.HandleUpdateRecastTimesPacket != null;
        return new(null, slots, deliveryReady);
    }
}
