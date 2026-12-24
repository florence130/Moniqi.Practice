using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Moniqi.Desktop
{
    // Theme-only paint. Draw the shadow behind the border so the controls and
    // text are never rasterized through an Effect, including when scrolling.
    public sealed class ConsoleCard : Border
    {
        public static readonly DependencyProperty StationeryProperty = DependencyProperty.Register(
            nameof(Stationery), typeof(bool), typeof(ConsoleCard),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public bool Stationery
        {
            get => (bool)GetValue(StationeryProperty);
            set => SetValue(StationeryProperty, value);
        }

        private static readonly Brush Shade = (Brush)new SolidColorBrush(Color.FromArgb(4, 100, 75, 84)).GetAsFrozen();

        protected override void OnRender(DrawingContext dc)
        {
            if (Stationery)
            {
                for (int i = 7; i > 0; i--)
                {
                    double radius = CornerRadius.TopLeft + i;
                    dc.DrawRoundedRectangle(Shade, null, new Rect(-i, 3 - i, ActualWidth + 2 * i, ActualHeight + 2 * i),
                        radius, radius);
                }
            }
            base.OnRender(dc);
            if (Stationery) ChristmasPattern.Draw(dc, RenderSize, true);
        }
    }

    // Both patterns are actual WPF drawings, independent of the avatar, banner
    // and ornaments. Their size stays constant as the window and panels resize.
    public sealed class ChristmasPattern : FrameworkElement
    {
        private static readonly DrawingImage Star = Sprite(
            "M0,-7 L2,-2.5 6.9,-2 3.3,1.4 4.2,6 0,3.6 -4.6,5.6 -3.7,1 -6.6,-2.8 -1.9,-2.7Z",
            "#ABC98085");
        private static readonly DrawingImage Glint = Sprite(
            "M0,-7 Q.6,-1 5,0 Q.6,.8 0,7 Q-.6,.8 -5,0 Q-.6,-1 0,-7Z", "#B5BE8689");
        private static readonly DrawingImage Ribbon = Sprite(
            "M0,0 C-9,-8 -16,-7 -15,-2 C-14,4 -3,1 0,0 C7,-8 16,-7 15,-2 C14,3 6,2 0,0 M0,0 C-1,3 -11,9 -7,18 M0,0 C2,2 9,8 7,15",
            "#AFC38489", true);
        private static readonly Brush Speck = (Brush)new SolidColorBrush(Color.FromArgb(102, 160, 127, 135)).GetAsFrozen();

        private static DrawingImage Sprite(string data, string color, bool outline = false)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            var pen = outline ? new Pen(brush, 1.65) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round } : null;
            var sprite = new DrawingImage(new GeometryDrawing(outline ? null : brush, pen, Geometry.Parse(data)));
            sprite.Freeze();
            return sprite;
        }

        protected override void OnRender(DrawingContext dc) => Draw(dc, RenderSize, false);

        internal static void Draw(DrawingContext dc, Size size, bool card)
        {
            double w = size.Width, h = size.Height;
            if (w < 40 || h < 40) return;
            dc.PushOpacity(card ? 0.40 : 0.86);
            int count = Math.Min(card ? 55 : 210, 3 + (int)(w * h / (card ? 5600 : 6800)));
            for (int i = 0; i < count; i++)
            {
                double x = 17 + (w - 34) * ((i * 0.618034 + 0.956) % 1);
                double y = 17 + (h - 34) * ((i * 0.414214 + 0.041) % 1);
                if (i % 4 == 1 || i % 4 == 3)
                {
                    double r = .7 + i % 3 * .38;
                    dc.DrawEllipse(Speck, null, new Point(x, y), r, r);
                    continue;
                }
                var image = i % 22 == 8 ? Ribbon : i % 4 == 0 ? Star : Glint;
                double width = image == Ribbon ? (card ? 18 : 25) : (card ? 7 : 9) + i % 5;
                double height = width * image.Height / image.Width;
                dc.DrawImage(image, new Rect(x - width / 2, y - height / 2, width, height));
            }
            dc.Pop();
        }
    }
}
