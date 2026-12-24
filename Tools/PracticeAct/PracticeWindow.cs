using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using static Moniqi.PracticeAct.ActWire;
using Dot = System.Drawing.Point;

namespace Moniqi.PracticeAct
{
    // Owned and painted by the ACT plugin on ACT's UI thread. Never gets game focus.
    internal sealed class PracticeWindow : Form
    {
        private static readonly Color TextInk = Color.FromArgb(238, 244, 252), Muted = Color.FromArgb(166, 187, 209),
            Gold = Color.FromArgb(255, 220, 139), Aqua = Color.FromArgb(113, 232, 209);
        private readonly Font regular = new Font("Microsoft YaHei UI", 9), bold = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
        private Frame frame;
        private Dot? drag;
        private bool painted;
        private const int W = 338;

        internal PracticeWindow()
        {
            Text = "ACT · 塔塔露练习时间轴";
            ShowInTaskbar = false;
            TopMost = true;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.FromArgb(16, 26, 42);
            DoubleBuffered = true;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Dot(Math.Max(area.Left, area.Right - W - 26), area.Top + 82);
            MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) drag = e.Location; };
            MouseMove += (_, e) =>
            {
                if (drag is Dot start && e.Button == MouseButtons.Left)
                    Location = new Dot(Left + e.X - start.X, Top + e.Y - start.Y);
            };
            MouseUp += (_, __) => drag = null;
        }

        protected override bool ShowWithoutActivation => true;
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x21) { message.Result = new IntPtr(3); return; } // WM_MOUSEACTIVATE
            base.WndProc(ref message);
        }

        internal bool Present(Frame value)
        {
            frame = value;
            ClientSize = new Size(W, 142);
            Opacity = .95;
            if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(Left, Top, W, 32))))
                Location = new Dot(Math.Max(Screen.PrimaryScreen.WorkingArea.Left, Screen.PrimaryScreen.WorkingArea.Right - W - 26), Screen.PrimaryScreen.WorkingArea.Top + 80);
            painted = false;
            if (!Visible) Show();
            Refresh();
            return Visible && painted;
        }

        private void Write(Graphics g, string text, Color ink, int x, int y, int width, Font style = null,
            TextFormatFlags align = TextFormatFlags.Left)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            TextRenderer.DrawText(g, text, style ?? regular, new Rectangle(x, y, width, 23), ink, align |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (frame == null) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var line = new Pen(Color.FromArgb(53, 76, 101));
            g.DrawRectangle(line, 0, 0, Width - 1, Height - 1);
            g.DrawLine(line, 14, 37, W - 14, 37);
            Write(g, "ACT", Aqua, 15, 7, 36, bold);
            var phase = frame.preview ? "联动预览" :
                string.IsNullOrWhiteSpace(frame.phase) ? PracticeEncounter.Duty(frame.page.zone) : frame.phase;
            Write(g, phase, TextInk, 57, 7, 188, bold);
            double seconds = frame.seconds >= 0 && frame.seconds < 86400 ? frame.seconds : 0;
            Write(g, frame.preview ? "示例" : frame.paused ? "已暂停" : TimeSpan.FromSeconds(seconds).ToString(@"mm\:ss"),
                Gold, 239, 7, 83, bold, TextFormatFlags.Right);
            DrawReport(g, seconds);
            painted = true;
        }

        private void DrawReport(Graphics g, double time)
        {
            int top = 46;
            if (frame.timeline)
            {
                var cues = (frame.cues ?? Array.Empty<Cue>()).Where(c => c != null && c.until >= time).Take(3).ToArray();
                if (cues.Length == 0) Write(g, "等待下一条练习提示", Muted, 16, top, 300);
                for (int i = 0; i < cues.Length; ++i)
                {
                    var cue = cues[i];
                    double left = cue.from - time;
                    using var bar = new SolidBrush(Color.FromArgb(i == 0 ? 55 : 24, Aqua));
                    g.FillRectangle(bar, 13, top + i * 28, (float)(312 * Math.Max(0, Math.Min(1, 1 - left / 25))), 24);
                    Write(g, cue.title, i == 0 ? TextInk : Muted, 19, top + i * 28, 225);
                    Write(g, left > 0 ? left.ToString("0.0", CultureInfo.InvariantCulture) + "s" : "当前", Aqua,
                        240, top + i * 28, 76, regular, TextFormatFlags.Right);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { regular.Dispose(); bold.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
