using System;
using System.Linq;
using System.Windows;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class ConsoleWindow
    {
        private bool SupportsTargets(bool fru) => current?.capabilities?.Contains(
            fru ? ControlContract.FruTargetsFeature : ControlContract.DragonsongTargetsFeature) == true;
        private DragonsongTarget[] Pins(bool fru) => fru ? settings.fruTargets : settings.dragonsongTargets;

        private void InitializeDragonsongTargets()
        {
            LocalTargets.LoadPins(settings.dragonsongTargets);
            RoomTargets.LoadPins(settings.dragonsongTargets);
            LocalTargets.Changed += pins => SaveTargets(pins, LocalTargets.IsFru, RoomTargets);
            RoomTargets.Changed += pins => SaveTargets(pins, RoomTargets.IsFru, LocalTargets);
        }

        private void SaveTargets(DragonsongTarget[] pins, bool fru, DragonsongTargetEditor other)
        {
            if (fru) settings.fruTargets = pins.Length == 0 ? null : pins;
            else settings.dragonsongTargets = pins.Length == 0 ? null : pins;
            if (other.IsFru == fru) other.LoadPins(pins);
            if (!Save()) Notice.Text = "本次点名设置可用，但未能保存到本机。";
        }

        private void UpdateLocalTargetEditor()
        {
            if (LocalTargets == null) return;
            var duty = Id(Duty);
            var fru = duty == "fru";
            LocalTargets.Visibility = fru || duty == "dragonsong" ? Visibility.Visible : Visibility.Collapsed;
            if (LocalTargets.Visibility != Visibility.Visible) return;
            var info = current?.duties?.FirstOrDefault(d => d.id == duty);
            var opening = PracticeEntry.WithCustomSeed(info, Id(Phase));
            var phase = PracticeEntry.Available(info).FirstOrDefault(e => e.Id == opening)?.Label.Split(' ')[0];
            LocalTargets.Bind(fru, Pins(fru), fru && phase == "P2.5" ? "P3" : phase ?? "P1", current == null || SupportsTargets(fru));
        }

        private void UpdateRoomTargetEditor(RoomSnapshot room)
        {
            var id = Id(RoomScenario);
            var fru = id?.StartsWith("fru.", StringComparison.Ordinal) == true;
            RoomTargets.Visibility = room?.host == true && OpenLobby(room) && id?.StartsWith("fru.drill.", StringComparison.Ordinal) != true &&
                (fru || id?.StartsWith("dragonsong.", StringComparison.Ordinal) == true)
                ? Visibility.Visible : Visibility.Collapsed;
            if (RoomTargets.Visibility != Visibility.Visible) return;
            var rows = fru ? FruTargeting.Rows : DragonsongTargeting.Rows;
            var phase = rows.Select(r => r.Phase).FirstOrDefault(p =>
                (fru ? "fru." : "dragonsong.") + p.ToLowerInvariant().Replace(".", "") == id);
            RoomTargets.Bind(fru, Pins(fru), id == "fru.p25" ? "P3" : phase ?? "P1", SupportsTargets(fru));
        }

        private bool PrepareDragonsongTargets(ControlCommand command)
        {
            var host = command.action == "roomStart";
            if (host && command.roomOptions?.scenario?.StartsWith("fru.drill.", StringComparison.Ordinal) == true) return true;
            var duty = host ? command.roomOptions?.scenario?.Split('.')[0] : command.dutyId;
            if (!host && duty == "top" && command.action is "start" or "restart" or "jump")
                command.rerollOnRetry = FixedSeedCheck.IsChecked != true;
            if (duty is not ("dragonsong" or "fru") || !host && command.action is not ("start" or "restart" or "jump")) return true;
            var fru = duty == "fru";
            if (!host) command.rerollOnRetry = FixedSeedCheck.IsChecked != true;
            var editor = host ? RoomTargets : LocalTargets;
            if (editor.IsFru != fru) editor.Bind(fru, Pins(fru), "P1", SupportsTargets(fru));
            if (editor.Prepare(command, SupportsTargets(fru), out var problem)) return true;
            Notice.Text = problem;
            return false;
        }
    }
}
