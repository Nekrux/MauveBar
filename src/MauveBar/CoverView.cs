using System;
using System.Windows;
using System.Windows.Media;

namespace MauveBar;

internal sealed class CoverView : FrameworkElement
{
    private static readonly Brush Placeholder = Freeze(new SolidColorBrush(Color.FromArgb(190, 48, 48, 55)));
    private static readonly Pen Track = Freeze(new Pen(new SolidColorBrush(Color.FromArgb(100, 220, 220, 228)), 1.5));
    private static readonly Pen Progress = CreateProgressPen();
    private static readonly Geometry Note = Freeze(Geometry.Parse("M 12,7 L 12,20 C 12,23 5,24 5,20 C 5,17 9,17 10,18 L 10,5 L 21,3 L 21,16 C 21,19 14,20 14,16 C 14,13 18,13 19,14 L 19,6 Z"));
    private ImageSource? _image;
    private Brush? _cover;
    private double _fraction;
    private bool _available;
    public CoverView() { Width = 34; Height = 34; IsHitTestVisible = false; }

    private static T Freeze<T>(T f) where T : Freezable { f.Freeze(); return f; }
    private static Pen CreateProgressPen()
    {
        var p = new Pen(Palette.Accent, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        return Freeze(p);
    }

    public void Update(ImageSource? image, bool available, double fraction)
    {
        bool changed = false;
        if (!ReferenceEquals(image, _image))
        {
            _image = image;
            _cover = image == null ? null : Freeze(new ImageBrush(image) { Stretch = Stretch.UniformToFill });
            changed = true;
        }
        if (_available != available || Math.Abs(_fraction - fraction) >= .002 || (fraction == 0 && _fraction != 0))
        {
            _available = available; _fraction = fraction; changed = true;
        }
        if (changed) InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double radius = Math.Min(ActualWidth, ActualHeight) / 2 - 1.7;
        if (radius <= 4) return;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(_cover ?? Placeholder, null, center, radius - 3, radius - 3);
        if (_cover == null)
        {
            dc.PushTransform(new TranslateTransform(center.X - 8, center.Y - 8));
            dc.PushTransform(new ScaleTransform(.64, .64));
            dc.DrawGeometry(Palette.Muted, null, Note);
            dc.Pop(); dc.Pop();
        }
        dc.DrawEllipse(null, Track, center, radius, radius);
        if (!_available || _fraction <= 0) return;
        if (_fraction >= .999) { dc.DrawEllipse(null, Progress, center, radius, radius); return; }
        double angle = _fraction * 2 * Math.PI;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(center.X, center.Y - radius), false, false);
            ctx.ArcTo(new Point(center.X + Math.Sin(angle) * radius, center.Y - Math.Cos(angle) * radius),
                new Size(radius, radius), 0, _fraction > .5, SweepDirection.Clockwise, true, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(null, Progress, geometry);
    }
}
