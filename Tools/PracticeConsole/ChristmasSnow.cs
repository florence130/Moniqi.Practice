using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Moniqi.Desktop
{
    // An independent translucent foreground. No frame touches input or layout.
    public sealed class ChristmasSnow : FrameworkElement
    {
        private const int Maximum = 120;
        private static readonly DrawingImage Flake = MakeFlake();
        private static readonly Brush Powder = (Brush)new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)).GetAsFrozen();
        private static readonly Brush Blush = (Brush)new SolidColorBrush(Color.FromArgb(82, 183, 138, 151)).GetAsFrozen();
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background)
            { Interval = TimeSpan.FromMilliseconds(50) };
        private readonly Stopwatch elapsed = new Stopwatch();
        private Window owner;

        public ChristmasSnow()
        {
            IsHitTestVisible = false;
            Focusable = false;
            timer.Tick += (_, __) => InvalidateVisual();
            Loaded += (_, __) => UpdateAnimation();
            IsVisibleChanged += (_, __) => UpdateAnimation();
            Unloaded += (_, __) => Detach();
        }

        private void UpdateAnimation()
        {
            if (!IsLoaded || !IsVisible)
            {
                Detach();
                return;
            }
            if (owner == null)
            {
                owner = Window.GetWindow(this);
                if (owner == null) return;
                owner.StateChanged += WindowChanged;
                owner.Closed += WindowClosed;
                SystemParameters.StaticPropertyChanged += MotionChanged;
            }
            if (owner.WindowState == WindowState.Minimized || !SystemParameters.ClientAreaAnimation)
            {
                Pause();
                return;
            }
            elapsed.Start();
            timer.Start();
        }

        private void WindowChanged(object sender, EventArgs args) => UpdateAnimation();
        private void WindowClosed(object sender, EventArgs args) => Detach();
        private void MotionChanged(object sender, PropertyChangedEventArgs args)
        {
            if (string.IsNullOrEmpty(args.PropertyName) || args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
                UpdateAnimation();
        }

        private void Pause()
        {
            timer.Stop();
            elapsed.Stop();
        }

        private void Detach()
        {
            Pause();
            if (owner == null) return;
            owner.StateChanged -= WindowChanged;
            owner.Closed -= WindowClosed;
            SystemParameters.StaticPropertyChanged -= MotionChanged;
            owner = null;
        }

        private static DrawingImage MakeFlake()
        {
            var rim = new Pen(new SolidColorBrush(Color.FromArgb(93, 171, 133, 146)), 2.2)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var pen = new Pen(new SolidColorBrush(Color.FromArgb(218, 255, 255, 255)), 1)
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            var branch = Geometry.Parse("M 0,0 V -7 M -2,-5.8 L 0,-4 2,-5.8");
            var group = new DrawingGroup();
            for (int i = 0; i < 6; i++)
            {
                var arm = new DrawingGroup { Transform = new RotateTransform(i * 60) };
                arm.Children.Add(new GeometryDrawing(null, rim, branch));
                arm.Children.Add(new GeometryDrawing(null, pen, branch));
                group.Children.Add(arm);
            }
            var sprite = new DrawingImage(group);
            sprite.Freeze();
            return sprite;
        }

        protected override void OnRender(DrawingContext drawing)
            => DrawSnow(drawing, ActualWidth, ActualHeight, elapsed.Elapsed.TotalSeconds);

        private static void DrawSnow(DrawingContext drawing, double w, double h, double t)
        {
            if (w <= 0 || h <= 0) return;
            int count = Math.Min(Maximum, 25 + (int)(w * h / 13500));
            // Keep the full sideways drift inside the window. Recycle only once
            // even the largest flake has cleared the bottom edge.
            double inset = Math.Min(20, w / 2);
            double drift = Math.Min(10, inset / 2);
            double span = h + 24;
            for (int i = 0; i < count; i++)
            {
                double x = inset + (w - 2 * inset) * ((i * 0.618034 + 0.086) % 1)
                    + Math.Sin(t * (0.52 + i % 4 * 0.12) + i) * drift;
                double y = ((i * 0.414214 + 0.07) * span + t * (15 + i * 7 % 18)) % span - 12;
                if (i % 3 == 0)
                {
                    double size = 11 + i % 10;
                    drawing.DrawImage(Flake, new Rect(x - size / 2, y - size / 2, size, size));
                }
                else
                {
                    double r = 0.9 + (i % 4) * 0.41;
                    drawing.DrawEllipse(i % 4 == 0 ? Blush : Powder, null, new Point(x, y), r, r);
                }
            }
        }
    }
}
