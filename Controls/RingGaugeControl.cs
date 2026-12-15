using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using FontFamily = System.Windows.Media.FontFamily;

namespace ZenGadgets.Controls;

public sealed class RingGaugeControl : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGaugeControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentColorProperty = DependencyProperty.Register(
        nameof(AccentColor), typeof(Color), typeof(RingGaugeControl),
        new FrameworkPropertyMetadata(Color.FromRgb(56, 189, 248), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(RingGaugeControl),
        new FrameworkPropertyMetadata(5.5, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SubLabelProperty = DependencyProperty.Register(
        nameof(SubLabel), typeof(string), typeof(RingGaugeControl),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoSeverityColorProperty = DependencyProperty.Register(
        nameof(AutoSeverityColor), typeof(bool), typeof(RingGaugeControl),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public Color AccentColor { get => (Color)GetValue(AccentColorProperty); set => SetValue(AccentColorProperty, value); }
    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }
    public string SubLabel { get => (string)GetValue(SubLabelProperty); set => SetValue(SubLabelProperty, value); }
    public bool AutoSeverityColor { get => (bool)GetValue(AutoSeverityColorProperty); set => SetValue(AutoSeverityColorProperty, value); }

    private static readonly SolidColorBrush TrackBrush = Freeze(Color.FromArgb(45, 148, 163, 184));
    private static readonly SolidColorBrush TextPrimaryBrush = Freeze(Color.FromRgb(241, 245, 249));
    private static readonly SolidColorBrush TextMutedBrush = Freeze(Color.FromRgb(148, 163, 184));
    private static readonly Typeface ValueTypeface = new(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface LabelTypeface = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 10) return;

        double val = Math.Clamp(Value, 0, 100);
        double thickness = Math.Clamp(StrokeThickness, 2, size * 0.22);
        double radius = (size - thickness) / 2.0;
        Point center = new(ActualWidth / 2.0, ActualHeight / 2.0);

        var trackPen = new Pen(TrackBrush, thickness);
        trackPen.Freeze();
        dc.DrawEllipse(null, trackPen, center, radius, radius);

        Color activeColor = AccentColor;
        if (AutoSeverityColor)
        {
            if (val >= 88) activeColor = Color.FromRgb(248, 113, 113);
            else if (val >= 72) activeColor = Color.FromRgb(251, 191, 36);
        }

        if (val > 0.3)
        {
            var arcBrush = Freeze(activeColor);
            var arcPen = new Pen(arcBrush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            arcPen.Freeze();

            if (val >= 99.6)
            {
                dc.DrawEllipse(null, arcPen, center, radius, radius);
            }
            else
            {
                double sweepAngle = val / 100.0 * 360.0;
                double startRad = -Math.PI / 2.0;
                double endRad = startRad + sweepAngle * Math.PI / 180.0;

                Point startPt = new(center.X + radius * Math.Cos(startRad), center.Y + radius * Math.Sin(startRad));
                Point endPt = new(center.X + radius * Math.Cos(endRad), center.Y + radius * Math.Sin(endRad));

                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(startPt, false, false);
                    ctx.ArcTo(endPt, new Size(radius, radius), 0, sweepAngle > 180.0, SweepDirection.Clockwise, true, false);
                }
                geo.Freeze();
                dc.DrawGeometry(null, arcPen, geo);
            }
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        bool hasSub = !string.IsNullOrEmpty(SubLabel);
        var valueText = new FormattedText($"{val:0}%", CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
            ValueTypeface, Math.Max(9.5, size * (hasSub ? 0.24 : 0.27)), TextPrimaryBrush, dpi);

        if (hasSub)
        {
            var subText = new FormattedText(SubLabel, CultureInfo.InvariantCulture, System.Windows.FlowDirection.LeftToRight,
                LabelTypeface, Math.Max(8.0, size * 0.15), TextMutedBrush, dpi);
            double topY = center.Y - (valueText.Height + subText.Height - 2) / 2.0;
            dc.DrawText(valueText, new Point(center.X - valueText.Width / 2.0, topY));
            dc.DrawText(subText, new Point(center.X - subText.Width / 2.0, topY + valueText.Height - 2));
        }
        else
        {
            dc.DrawText(valueText, new Point(center.X - valueText.Width / 2.0, center.Y - valueText.Height / 2.0));
        }
    }
}
