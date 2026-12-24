using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    public partial class DragonsongTargetEditor : UserControl
    {
        private sealed class Item
        {
            public string Id { get; }
            private readonly string label;
            public Item(string id, string label) { Id = id; this.label = label; }
            public override string ToString() => label;
        }

        private readonly ComboBox[] choices = new ComboBox[8];
        private readonly TextBlock[] labels = new TextBlock[8];
        private DragonsongTarget[] pins = Array.Empty<DragonsongTarget>();
        private bool rendering;
        private string error;
        private bool supported = true;
        private bool visited;
        private string opening;
        internal bool IsFru { get; private set; }
        private IReadOnlyList<DragonsongTargeting.Row> Rows => IsFru ? FruTargeting.Rows : DragonsongTargeting.Rows;
        internal event Action<DragonsongTarget[]> Changed;
        private string Phase => (Stage.SelectedItem as Item)?.Id;
        private string MechanicId => (Mechanic.SelectedItem as Item)?.Id;
        private DragonsongTargeting.Row Current => Rows.FirstOrDefault(row => row.Id == MechanicId);

        public DragonsongTargetEditor()
        {
            InitializeComponent();
            var names = new[] { "MT", "ST", "H1", "H2", "D1", "D2", "D3", "D4" };
            for (int i = 0; i < names.Length; i++)
            {
                var cell = new DockPanel { Margin = new Thickness(4, 3, 4, 3) };
                labels[i] = new TextBlock { Text = names[i], Width = 28, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                choices[i] = new ComboBox { Tag = i, MinHeight = 30 };
                choices[i].SelectionChanged += ChoiceChanged;
                cell.Children.Add(labels[i]);
                cell.Children.Add(choices[i]);
                Cells.Children.Add(cell);
            }
            RefreshEditor();
        }

        internal void LoadPins(DragonsongTarget[] values)
        {
            pins = values ?? Array.Empty<DragonsongTarget>();
            RefreshEditor();
        }

        internal void Bind(bool fru, DragonsongTarget[] values, string stage, bool available)
        {
            var changed = IsFru != fru;
            IsFru = fru;
            if (changed || opening != stage)
            {
                opening = stage;
                visited = false;
            }
            if (changed) LoadPins(values);
            SetSupported(available);
            if (Panel.IsExpanded && !visited) SelectOpening();
        }

        internal void SetSupported(bool value)
        {
            if (supported == value) return;
            supported = value;
            UpdateStatus();
        }

        internal bool Prepare(ControlCommand command, bool available, out string message)
        {
            message = null;
            if (pins.Length == 0) return true;
            SetSupported(available);
            message = error ?? (!supported ? "当前游戏插件不支持指定点名，请更新并重载插件，或选择全部随机。" : null);
            if (message != null)
            {
                Panel.IsExpanded = true;
                Status.BringIntoView();
                return false;
            }
            var copy = pins.Select(p => p.Copy()).ToArray();
            if (IsFru) command.fruTargets = copy;
            else command.dragonsongTargets = copy;
            return true;
        }

        private void PanelExpanded(object sender, RoutedEventArgs e) => SelectOpening();

        private void SelectOpening()
        {
            if (visited) return;
            visited = true;
            var item = Stage.Items.OfType<Item>().FirstOrDefault(s => s.Id == opening);
            if (item != null) Stage.SelectedItem = item;
        }

        private void StageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!rendering) RefreshEditor();
        }

        private void MechanicChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!rendering) RefreshEditor();
        }

        private void ChoiceChanged(object sender, SelectionChangedEventArgs e)
        {
            if (rendering || sender is not ComboBox box || box.SelectedItem is not Item chosen || Current == null) return;
            var seat = (int)box.Tag;
            var list = pins.Where(p => p != null && (p.mechanic != MechanicId || p.seat != seat)).ToList();
            if (chosen.Id.Length != 0) list.Add(new DragonsongTarget { mechanic = MechanicId, seat = seat, choice = chosen.Id });
            Apply(list);
        }

        private void ClearClicked(object sender, RoutedEventArgs e)
        {
            var remove = new HashSet<string>(Rows.Where(row =>
                sender == ClearRow ? row.Id == MechanicId : row.Phase == Phase).Select(row => row.Id));
            Apply(pins.Where(p => sender != ClearAll && p != null && !remove.Contains(p.mechanic)));
        }

        private void Apply(IEnumerable<DragonsongTarget> values)
        {
            LoadPins(values.ToArray());
            Changed?.Invoke(pins);
        }

        private static void Select(ComboBox box, IEnumerable<Item> options, string id)
        {
            var items = options.ToArray();
            box.ItemsSource = items;
            box.SelectedItem = items.FirstOrDefault(item => item.Id == id) ?? items.FirstOrDefault();
        }

        private void RefreshEditor()
        {
            rendering = true;
            try
            {
                var rows = Rows;
                var id = MechanicId;
                bool Pinned(string key) => pins.Any(p => p?.mechanic == key);
                Select(Stage, rows.GroupBy(row => row.Phase).Select(group =>
                {
                    var count = group.Count(row => Pinned(row.Id));
                    return new Item(group.Key, group.Key + (count == 0 ? "" : $" · {count} 项"));
                }), Phase);
                var stageRows = rows.Where(row => row.Phase == Phase).ToArray();
                Select(Mechanic, stageRows.Select(row => new Item(row.Id, row.Title + (Pinned(row.Id) ? " · 已设" : ""))), id);
                var current = Current;
                Hint.Text = current.Hint;
                for (int s = 0; s < choices.Length; s++)
                {
                    var allowed = current.Allows(s);
                    var selected = pins.FirstOrDefault(p => p?.mechanic == current.Id && p.seat == s)?.choice;
                    var items = new List<Item> { new Item("", allowed ? "随机" : "不适用") };
                    items.AddRange(current.Choices.Where(pair => current.Allows(s, pair.Key)).Select(pair => new Item(pair.Key, pair.Value)));
                    Select(choices[s], items, selected);
                    choices[s].IsEnabled = allowed;
                    labels[s].Opacity = allowed ? 1 : .5;
                    labels[s].SetResourceReference(TextBlock.ForegroundProperty, selected == null ? "InkSecondary" : "Gold");
                    AutomationProperties.SetName(choices[s], current.Title + " " + labels[s].Text);
                }
                ClearRow.IsEnabled = Pinned(current.Id);
                ClearStage.IsEnabled = stageRows.Any(row => Pinned(row.Id));
                ClearAll.IsEnabled = pins.Length > 0;
                if (IsFru) FruTargeting.TryCreate(pins, out _, out error);
                else DragonsongTargeting.TryCreate(pins, out _, out error);
                UpdateStatus();
            }
            finally { rendering = false; }
        }

        private void UpdateStatus()
        {
            var count = pins.Count(p => p?.mechanic == MechanicId);
            var summary = pins.Length == 0 ? "全部随机" : $"已指定 {pins.Length} 个席位选项";
            var warning = error ?? (!supported && pins.Length > 0 ? "当前插件不支持指定点名，请更新并重载，或恢复全部随机。" : null);
            Panel.Header = (IsFru ? "伊甸" : "龙诗") + "点名设置 · " + (warning == null ? summary : "请检查设置");
            Status.Text = warning ?? (count == 0 ? "当前机制未指定" : $"当前机制已指定 {count} 人") + "  ·  " + summary;
            if (warning == null) Status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            else Status.Foreground = System.Windows.Media.Brushes.OrangeRed;
        }
    }
}
