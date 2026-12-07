using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace SMELTweaks.Views;

public sealed class CircularGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(CircularGauge),
        new PropertyMetadata(0.0, (d, e) => ((CircularGauge)d).Animate((double)e.NewValue)));
    static readonly DependencyProperty ShownProperty = DependencyProperty.Register(nameof(Shown), typeof(double), typeof(CircularGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(CircularGauge),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    double Shown { get => (double)GetValue(ShownProperty); set => SetValue(ShownProperty, value); }
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }

    void Animate(double v) => BeginAnimation(ShownProperty, new DoubleAnimation(Math.Clamp(v, 0, 100), TimeSpan.FromMilliseconds(600))
    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight, s = Math.Min(w, h), th = Math.Max(8, s * 0.075);
        var c = new Point(w / 2, h / 2);
        double r = s / 2 - th;
        if (r <= 0) return;
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), th), c, r, r);

        double sweep = Math.Min(359.9, 3.6 * Shown);
        if (sweep > 0.5)
        {
            double a0 = -Math.PI / 2, a1 = a0 + sweep * Math.PI / 180;
            var p0 = new Point(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0));
            var p1 = new Point(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(p0, false, false);
                ctx.ArcTo(p1, new Size(r, r), 0, sweep > 180, SweepDirection.Clockwise, true, false);
            }
            g.Freeze();
            var brush = (Brush)(TryFindResource("AccentGrad") ?? Brushes.Cyan);
            dc.DrawGeometry(null, new Pen(brush, th) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, g);
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var ft = new FormattedText($"{Shown:0}%", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, s * 0.2, Brushes.White, dpi);
        dc.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2 - 6));
        var lb = new FormattedText(Label ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, s * 0.1,
            new SolidColorBrush(Color.FromRgb(0x8A, 0x92, 0xB2)), dpi);
        dc.DrawText(lb, new Point(c.X - lb.Width / 2, c.Y + ft.Height / 2 - 8));
    }
}

public static class Smooth
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached("Value", typeof(double), typeof(Smooth),
        new PropertyMetadata(0.0, (d, e) =>
        {
            if (d is ProgressBar pb)
                pb.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty,
                    new DoubleAnimation((double)e.NewValue, TimeSpan.FromMilliseconds(350)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }));
    public static double GetValue(DependencyObject o) => (double)o.GetValue(ValueProperty);
    public static void SetValue(DependencyObject o, double v) => o.SetValue(ValueProperty, v);
}
