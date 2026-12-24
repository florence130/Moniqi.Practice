using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moniqi.Desktop
{
    internal sealed class ChairStrategyWindow : Window
    {
        internal readonly Dictionary<string, string> Result;
        private readonly List<(string Key, ChairProfile.Option Option, Choice Input)> fields = new();

        private sealed class Choice
        {
            internal readonly System.Windows.Controls.Control Control;
            public string SelectedValue
            {
                get => Control is CheckBox toggle ? toggle.IsChecked == true ? "1" : "0" : (string)((ComboBox)Control).SelectedValue;
                set
                {
                    if (Control is CheckBox toggle) toggle.IsChecked = value == "1";
                    else ((ComboBox)Control).SelectedValue = value;
                }
            }
            internal Choice(Dictionary<string, string> values)
            {
                if (values.Count == 2 && values.TryGetValue("1", out var on) && on == "开启" &&
                    values.TryGetValue("0", out var off) && off == "关闭")
                {
                    Control = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Content = "开启" };
                    return;
                }
                var box = new ComboBox { ItemsSource = values, DisplayMemberPath = "Value", SelectedValuePath = "Key",
                    Padding = new Thickness(6, 4, 6, 4), MinHeight = 30, MaxDropDownHeight = 350 };
                box.SelectionChanged += (_, __) => box.ToolTip = box.Text;
                Control = box;
            }
        }

        internal ChairStrategyWindow(IEnumerable<ChairProfile> profiles, Dictionary<string, string> saved)
        {
            Result = saved == null ? new Dictionary<string, string>() : new Dictionary<string, string>(saved);
            Title = "宝宝椅 · 攻略设置"; Width = 730; Height = 630; MinWidth = 565; MinHeight = 395;
            MaxHeight = SystemParameters.WorkArea.Height;
            FontFamily = new FontFamily("Microsoft YaHei UI"); FontSize = 13;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
            var root = new DockPanel { Margin = new Thickness(20) }; Content = root;
            var note = new TextBlock { Text = "默认值取自所选原版。更改仅在练习端生效，不写回 ACT。只按练习席位播报，不改游戏标点。",
                Margin = new Thickness(0, 0, 0, 14), TextWrapping = TextWrapping.Wrap };
            DockPanel.SetDock(note, Dock.Top); root.Children.Add(note);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 15, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
            Button Add(string title)
            {
                var button = new Button { Content = title, Padding = new Thickness(15, 5, 15, 5), Margin = new Thickness(8, 0, 0, 0) };
                buttons.Children.Add(button); return button;
            }
            Add("恢复作者默认").Click += (_, __) => { foreach (var field in fields) field.Input.SelectedValue = field.Option.Default; };
            Add("取消").IsCancel = true;
            var save = Add("应用"); save.IsDefault = true;
            save.Click += (_, __) =>
            {
                foreach (var field in fields)
                {
                    var key = field.Input.SelectedValue;
                    if (key == null || key == field.Option.Default) Result.Remove(field.Key);
                    else Result[field.Key] = key;
                }
                DialogResult = true;
            };
            var tabs = new TabControl(); root.Children.Add(tabs);
            foreach (var profile in profiles.OrderBy(p => p.Group))
            {
                var page = new StackPanel { Margin = new Thickness(12, 10, 14, 10) };
                tabs.Items.Add(new TabItem { Header = (profile.Group == "U6a" ? "龙诗 · " : "伊甸 · ") + profile.Version,
                    Padding = new Thickness(15, 7, 15, 7), Content = new ScrollViewer
                    { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page } });
                var groups = profile.Options.Where(o => o.ShowForSpeech).GroupBy(o =>
                    o.Key.Length > 1 && o.Key[0] == 'P' && char.IsDigit(o.Key[1]) ? o.Key.Substring(0, 2) : "")
                    .OrderBy(g => g.Key);
                foreach (var group in groups)
                {
                    var section = new StackPanel { Margin = new Thickness(8, 5, 8, 8) };
                    page.Children.Add(new Expander { Header = group.Key == "" ? "通用" : group.Key + " 攻略设置",
                        IsExpanded = group.Key == "", Margin = new Thickness(0, 6, 0, 6), Content = section });
                    foreach (var choice in group) AddChoice(choice, section);
                }
                void AddChoice(ChairProfile.Option choice, StackPanel section)
                {
                    string key = profile.OptionKey(choice.Key);
                    var values = choice.Choices();
                    if (values.Count < 2 || !values.ContainsKey(choice.Default)) return;
                    var row = new Grid { Margin = new Thickness(0, 5, 0, 5) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54, GridUnitType.Star) });
                    var box = new Choice(values);
                    box.SelectedValue = Result.TryGetValue(key, out var stored) && stored != null && values.ContainsKey(stored) ? stored : choice.Default;
                    var label = new Label { Target = box.Control, VerticalContentAlignment = VerticalAlignment.Center,
                        Content = new TextBlock { Text = choice.DisplayName, TextWrapping = TextWrapping.Wrap } };
                    Grid.SetColumn(box.Control, 1); row.Children.Add(label); row.Children.Add(box.Control); section.Children.Add(row);
                    fields.Add((key, choice, box));
                }
            }
        }
    }
}
