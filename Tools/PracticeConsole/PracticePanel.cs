using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Moniqi.Desktop
{
    // DPS rows are only for the explicit local display option.
    internal sealed class PracticePanel : Window
    {
        private readonly StackPanel body = new StackPanel();
        private readonly TextBlock title = new TextBlock { Foreground = Brushes.Aquamarine, FontWeight = FontWeights.SemiBold };
        private readonly List<(Grid Row, Border Bar, TextBlock Name, TextBlock Value)> rows = new();
        private static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(31, 77, 96));
        private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(113, 84, 37));
        private int used;
        internal event Action Dismiss;

        internal PracticePanel(Preferences settings)
        {
            Title = "塔塔露 · 练习悬浮窗";
            ShowInTaskbar = ShowActivated = false;
            Topmost = AllowsTransparency = true;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Background = Brushes.Transparent;
            Foreground = Brushes.White;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            FontSize = 13;
            Width = 286;
            SizeToContent = SizeToContent.Height;
            var area = SystemParameters.WorkArea;
            Left = settings.panelLeft ?? Math.Max(area.Left, area.Right - Width - 28);
            Top = settings.panelTop ?? area.Top + 72;
            var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (!desktop.Contains(new Rect(Left, Top, Width, 48))) { Left = Math.Max(area.Left, area.Right - Width - 28); Top = area.Top + 72; }
            var card = new Border { Background = new SolidColorBrush(Color.FromArgb(232, 12, 22, 35)),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7, 10, 9), Child = body };
            Content = card;
            var header = new DockPanel { Margin = new Thickness(3, 0, 0, 4), Cursor = Cursors.SizeAll };
            var close = new TextBlock { Text = "×", FontSize = 16, Width = 24, TextAlignment = TextAlignment.Center,
                ToolTip = "本轮隐藏，点「测试联动」可恢复", Cursor = Cursors.Hand };
            DockPanel.SetDock(close, Dock.Right);
            close.MouseLeftButtonDown += (_, e) => { e.Handled = true; Dismiss?.Invoke(); };
            header.Children.Add(close);
            header.Children.Add(title);
            body.Children.Add(header);
            header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                try { DragMove(); } catch (InvalidOperationException) { return; }
                settings.panelLeft = Left; settings.panelTop = Top;
            };
            SourceInitialized += (_, __) => ((HwndSource)PresentationSource.FromVisual(this)).AddHook(KeepFocus);
        }

        private static IntPtr KeepFocus(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
        {
            if (message != 0x0021) return IntPtr.Zero;
            handled = true;
            return new IntPtr(3);
        }

        private void Add(string name, string value, double fraction = 0, bool self = false, bool heading = false)
        {
            if (rows.Count == used)
            {
                var grid = new Grid { Height = 22, Margin = new Thickness(0, 1, 0, 0) };
                var bar = new Border { HorizontalAlignment = HorizontalAlignment.Left, CornerRadius = new CornerRadius(3) };
                var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 82, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis };
                var number = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(0, 0, 5, 0), FontWeight = FontWeights.SemiBold };
                grid.Children.Add(bar); grid.Children.Add(label); grid.Children.Add(number);
                rows.Add((grid, bar, label, number)); body.Children.Add(grid);
            }
            var row = rows[used++];
            row.Row.Visibility = Visibility.Visible;
            row.Row.SetValue(TextElement.ForegroundProperty, heading ? Brushes.Aquamarine : Brushes.White);
            row.Name.Text = name;
            row.Value.Text = value;
            row.Bar.Width = (Width - 20) * Math.Min(1, Math.Max(0, fraction));
            row.Bar.Background = self ? Gold : Blue;
        }

        internal void Present(ActOverlays.PanelFrame frame)
        {
            used = 0;
            title.Text = frame.Preview ? "练习预览 · 25 秒" : "塔塔露 · 副本练习";
            if (!frame.ActTimeline && frame.Timeline is ActOverlays.Clock clock)
            {
                Add(clock.paused ? "时间轴 · 暂停" : "时间轴", TimeSpan.FromSeconds(Math.Max(0, clock.seconds)).ToString(@"mm\:ss"), heading:true);
                foreach (var cue in clock.items.Where(c => c != null && c.until >= clock.seconds).OrderBy(c => c.from)
                    .GroupBy(c => (c.from, c.title)).Select(g => g.First()).Take(6))
                {
                    bool future = cue.from > clock.seconds;
                    Add(cue.title, (future ? "+" : "") + ((future ? cue.from : cue.until) - clock.seconds).ToString("F1") + " s");
                }
            }
            if (frame.LocalMeter && !frame.ActMeter && frame.Meter != null)
            {
                static double Dps(Dictionary<string, string> row) => double.Parse(row["encdps"], CultureInfo.InvariantCulture);
                var total = (Dictionary<string, string>)frame.Meter["Encounter"];
                var members = ((Dictionary<string, object>)frame.Meter["Combatant"]).Values.Cast<Dictionary<string, string>>().ToArray();
                Add("全队 DPS　" + total["duration"], Dps(total).ToString("N0"), heading:true);
                var peak = Math.Max(1, members.Max(Dps));
                foreach (var member in members.OrderByDescending(Dps))
                    Add(member["Job"] + "　" + member["name"], Dps(member).ToString("N0"), Dps(member) / peak, member["name"] == "YOU");
            }
            for (int i = used; i < rows.Count; i++) rows[i].Row.Visibility = Visibility.Collapsed;
            if (used == 0) Hide();
            else if (!IsVisible) Show();
        }
    }
}
