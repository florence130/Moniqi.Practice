#nullable enable
using System;
using System.Linq;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    // Combat belongs to the host. Voice and model are per client. Snapshot polling
    // must not replace an unsaved choice when only the other group has changed.
    internal sealed class AiSettingsEditor
    {
        private enum Authority { Local, Host, Guest }
        private static Authority Role(RuntimeSnapshot snapshot) => !RoomDisplay.InRoom(snapshot)
            ? Authority.Local : snapshot.room.host ? Authority.Host : Authority.Guest;
        private static bool Supports(RuntimeSnapshot snapshot, string feature) =>
            snapshot.capabilities?.Contains(feature) == true;

        private Authority role;
        private string? runtime;
        private AiBonusSettings? saved;
        internal bool Advanced { get; private set; }
        internal bool HasTankSlider { get; private set; }
        internal bool GlobalReduction { get; private set; }
        internal string ReductionLabel => GlobalReduction ? "全局减伤" : "AI 坦克减伤";
        internal string ReductionHint => GlobalReduction
            ? "默认 10%。单机和联机的全体队员（包括本人、托管玩家和 AI）均享受减伤。部分机制不可减免。联机时由房主设置。"
            : "当前插件只降低 AI 坦克队友受到的可减免伤害。联机时由房主设置。";
        internal bool CanEditCombat { get; private set; }
        internal bool CanEditAppearance { get; private set; }
        internal bool ShowButtons => role != Authority.Guest || Advanced;
        internal bool CanEditTank => HasTankSlider && CanEditCombat;
        internal bool Visible => saved != null;
        internal string Hint => (Advanced, role) switch
        {
            (false, Authority.Guest) => "伤害和治疗提升跟随房主。",
            (false, _) => "当前插件支持调整伤害和治疗提升。",
            (_, Authority.Guest) => "战斗设置跟随房主。语音和模型可单独调整，仅对本机生效。",
            (_, Authority.Host) => "战斗设置同步全队。语音和模型仅对本机生效。",
            _ => "进本前可保存。0 档沿用原治疗策略，档位越高越早治疗。"
        };

        internal (bool Combat, bool Appearance) Observe(RuntimeSnapshot? snapshot, Func<string, bool> can)
        {
            if (snapshot?.aiBonuses is not { } next || !next.IsValid())
            {
                saved = null;
                CanEditCombat = CanEditAppearance = HasTankSlider = GlobalReduction = Advanced = false;
                return default;
            }
            var nextRole = Role(snapshot);
            var advanced = Supports(snapshot, ControlContract.AiSettingsFeature);
            var tank = Supports(snapshot, ControlContract.PartyAssistsFeature) && next.tankReductionPercent.HasValue;
            var global = tank && Supports(snapshot, ControlContract.GlobalReductionFeature);
            var reset = saved == null || runtime != snapshot.runtimeId || role != nextRole || Advanced != advanced;
            var combat = reset || tank != HasTankSlider || global != GlobalReduction || !SameCombat(next, saved!, tank);
            var appearance = reset || !SameAppearance(next, saved!);
            role = nextRole;
            runtime = snapshot.runtimeId;
            Advanced = advanced;
            HasTankSlider = tank;
            GlobalReduction = global;
            CanEditCombat = role != Authority.Guest && can("setAiBonuses");
            CanEditAppearance = advanced && (role == Authority.Guest ? can("setAiPresentation") : CanEditCombat);
            if (combat || appearance) saved = next.Copy();
            return (combat, appearance);
        }

        private static bool SameCombat(AiBonusSettings a, AiBonusSettings b, bool tank) =>
            a.damagePercent == b.damagePercent && a.healingPercent == b.healingPercent &&
            a.healingPriority == b.healingPriority && a.autoStop == b.autoStop &&
            (!tank || a.tankReductionPercent == b.tankReductionPercent);

        private static bool SameAppearance(AiBonusSettings draft, AiBonusSettings baseline)
        {
            if (draft.muteVoices != baseline.muteVoices) return false;
            if (draft.model != AiBonusSettings.NpcLookup) return draft.model == baseline.model;
            var query = baseline.model == AiBonusSettings.NpcLookup ? baseline.npc : baseline.model.ToString();
            return (AiBonusSettings.IsNpc(baseline.model) || baseline.model == AiBonusSettings.NpcLookup) && draft.npc == query;
        }

        private bool Changed(AiBonusSettings draft, AiBonusSettings baseline) =>
            CanEditCombat && !SameCombat(draft, baseline, CanEditTank) ||
            CanEditAppearance && !SameAppearance(draft, baseline);

        internal bool CanSave(AiBonusSettings draft) => saved != null && draft.IsValid() && Changed(draft, saved);
        internal bool CanReset(AiBonusSettings draft) => saved != null && Changed(draft, Defaults);
        internal static AiBonusSettings Defaults => new AiBonusSettings
        {
            damagePercent = AiBonusSettings.DefaultDamage,
            healingPercent = AiBonusSettings.DefaultHealing,
            tankReductionPercent = AiBonusSettings.DefaultTankReduction
        };

        internal ControlCommand? Command(AiBonusSettings draft, RuntimeSnapshot? latest, Func<string, bool> can)
        {
            if (!CanSave(draft) || latest?.aiBonuses is not { } current || !current.IsValid() ||
                latest.runtimeId != runtime || Role(latest) != role) return null;
            var action = role == Authority.Guest ? "setAiPresentation" : "setAiBonuses";
            if (!can(action) || Advanced != Supports(latest, ControlContract.AiSettingsFeature)) return null;
            var tank = Supports(latest, ControlContract.PartyAssistsFeature) && current.tankReductionPercent.HasValue;
            if (tank != HasTankSlider || (tank && Supports(latest, ControlContract.GlobalReductionFeature)) != GlobalReduction ||
                CanEditCombat && !SameCombat(current, saved!, tank) ||
                CanEditAppearance && !SameAppearance(current, saved!)) return null;
            // A guest never sends stale host values, even on a host update between click and submit.
            var result = CanEditCombat ? draft.Copy() : current.Copy();
            result.tankReductionPercent = CanEditTank ? draft.tankReductionPercent : null;
            result.model = CanEditAppearance ? draft.model : current.model;
            result.npc = CanEditAppearance ? draft.npc : current.npc;
            result.muteVoices = CanEditAppearance ? draft.muteVoices : current.muteVoices;
            return new ControlCommand { action = action, dutyId = latest.dutyId, aiBonuses = result };
        }
    }
}
