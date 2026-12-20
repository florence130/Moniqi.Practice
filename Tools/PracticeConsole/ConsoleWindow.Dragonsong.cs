using System;
using System.Linq;
using System.Windows;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private bool SupportsDragonsongTargets => current?.capabilities?.Contains(ControlContract.DragonsongTargetsFeature) == true;

        private void InitializeDragonsongTargets()
        {
            LocalTargets.LoadPins(settings.dragonsongTargets);
            RoomTargets.LoadPins(settings.dragonsongTargets);
            LocalTargets.Changed += pins => SaveTargets(pins, RoomTargets);
            RoomTargets.Changed += pins => SaveTargets(pins, LocalTargets);
        }

        private void SaveTargets(DragonsongTarget[] pins, DragonsongTargetEditor other)
        {
            settings.dragonsongTargets = pins.Length == 0 ? null : pins;
            other.LoadPins(pins);
            if (!Save()) Notice.Text = "本次点名设置可用，但未能保存到本机。";
        }

        private void UpdateLocalTargetEditor()
        {
            if (LocalTargets == null) return;
            LocalTargets.Visibility = Id(Duty) == "dragonsong" ? Visibility.Visible : Visibility.Collapsed;
            if (LocalTargets.Visibility != Visibility.Visible) return;
            LocalTargets.SetSupported(current == null || SupportsDragonsongTargets);
            var opening = Id(Phase);
            LocalTargets.Opening = DragonsongTargeting.Rows.Select(r => r.Phase).Distinct()
                .FirstOrDefault(phase => PracticeEntry.ForStage("dragonsong", phase)?.Id == opening);
        }

        private void UpdateRoomTargetEditor(RoomSnapshot room)
        {
            var id = Id(RoomScenario);
            RoomTargets.Visibility = room?.host == true && OpenLobby(room) && id?.StartsWith("dragonsong.", StringComparison.Ordinal) == true
                ? Visibility.Visible : Visibility.Collapsed;
            if (RoomTargets.Visibility != Visibility.Visible) return;
            RoomTargets.SetSupported(SupportsDragonsongTargets);
            RoomTargets.Opening = DragonsongTargeting.Rows.Select(r => r.Phase).Distinct()
                .FirstOrDefault(phase => "dragonsong." + phase.ToLowerInvariant().Replace(".", "") == id) ?? "P1";
        }

        private bool PrepareDragonsongTargets(ControlCommand command)
        {
            var host = command.action == "roomStart" && command.roomOptions?.scenario?.StartsWith("dragonsong.", StringComparison.Ordinal) == true;
            if (!host && !(command.dutyId == "dragonsong" && command.action is "start" or "restart" or "jump")) return true;
            if (!host) command.rerollOnRetry = FixedSeedCheck.IsChecked != true;
            var editor = host ? RoomTargets : LocalTargets;
            if (editor.Prepare(command, SupportsDragonsongTargets, out var problem)) return true;
            Notice.Text = problem;
            return false;
        }
    }
}
