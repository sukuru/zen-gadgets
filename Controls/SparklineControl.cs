using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace ZenGadgets.Controls;

public sealed class SparklineControl : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(double[]), typeof(SparklineControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryValuesProperty = DependencyProperty.Register(
        nameof(SecondaryValues), typeof(double[]), typeof(SparklineControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineColorProperty = DependencyProperty.Register(
        nameof(LineColor), typeof(Color), typeof(SparklineControl),
        new FrameworkPropertyMetadata(Color.FromRgb(56, 189, 248), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SecondaryLineColorProperty = DependencyProperty.Register(
        nameof(SecondaryLineColor), typeof(Color), typeof(SparklineControl),
        new FrameworkPropertyMetadata(Color.FromRgb(251, 113, 133), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AutoScaleProperty = DependencyProperty.Register(
        nameof(AutoScale), typeof(bool), typeof(SparklineControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MinAutoScaleMaxProperty = DependencyProperty.Register(
        nameof(MinAutoScaleMax), typeof(double), typeof(SparklineControl),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public double[]? Values { get => (double[]?)GetValue(ValuesProperty); set => SetValue(ValuesProperty, value); }
    public double[]? SecondaryValues { get => (double[]?)GetValue(SecondaryValuesProperty); set => SetValue(SecondaryValuesProperty, value); }
    public Color LineColor { get => (Color)GetValue(LineColorProperty); set => SetValue(LineColorProperty, value); }
    public Color SecondaryLineColor { get => (Color)GetValue(SecondaryLineColorProperty); set => SetValue(SecondaryLineColorProperty, value); }
    public bool AutoScale { get => (bool)GetValue(AutoScaleProperty); set => SetValue(AutoScaleProperty, value); }
    public double MinAutoScaleMax { get => (double)GetValue(MinAutoScaleMaxProperty); set => SetValue(MinAutoScaleMaxProperty, value); }

    private static readonly Pen GridPen = CreateGridPen();

    private static Pen CreateGridPen()
    {
        var b = new SolidColorBrush(Color.FromArgb(26, 148, 163, 184)); b.Freeze();
        var p = new Pen(b, 1.0) { DashStyle = new DashStyle(new double[] { 2, 3 }, 0) }; p.Freeze();
        return p;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 4 || h <= 4) return;

        double midY = Math.Round(h * 0.5) + 0.5;
        dc.DrawLine(GridPen, new Point(0, midY), new Point(w, midY));

        var primary = Values;
        var secondary = SecondaryValues;
        if ((primary == null || primary.Length < 2) && (secondary == null || secondary.Length < 2))
            return;

        double maxVal = 100.0;
        if (AutoScale)
        {
            double peak = MinAutoScaleMax;
            if (primary != null) for (int i = 0; i < primary.Length; i++) if (primary[i] > peak) peak = primary[i];
            if (secondary != null) for (int i = 0; i < secondary.Length; i++) if (secondary[i] > peak) peak = secondary[i];
            maxVal = peak * 1.15;
        }

        if (secondary != null && secondary.Length >= 2)
            DrawSeries(dc, secondary, w, h, maxVal, SecondaryLineColor, 34, 1.35, false);
        if (primary != null && primary.Length >= 2)
            DrawSeries(dc, primary, w, h, maxVal, LineColor, 68, 1.75, true);
    }

    private static void DrawSeries(DrawingContext dc, double[] data, double w, double h, double maxVal, Color color, byte fillAlpha, double strokeThickness, bool drawEndDot)
    {
        const int slots = 60;
        double padTop = 3.0, padBottom = 2.0, usableH = Math.Max(1.0, h - padTop - padBottom);
        double stepX = w / (slots - 1);
        int startIndex = Math.Max(0, slots - data.Length);

        var lineGeo = new StreamGeometry();
        var fillGeo = new StreamGeometry();
        Point lastPt = default;

        using (var lctx = lineGeo.Open())
        using (var fctx = fillGeo.Open())
        {
            for (int i = 0; i < data.Length; i++)
            {
                double x = (startIndex + i) * stepX;
                double y = padTop + usableH * (1.0 - Math.Clamp(data[i] / maxVal, 0.0, 1.0));
                Point pt = new(x, y);
                if (i == 0)
                {
                    lctx.BeginFigure(pt, false, false);
                    fctx.BeginFigure(new Point(x, h), true, true);
                    fctx.LineTo(pt, false, false);
                }
                else
                {
                    lctx.LineTo(pt, true, true);
                    fctx.LineTo(pt, false, true);
                }
                lastPt = pt;
            }
            fctx.LineTo(new Point(lastPt.X, h), false, false);
        }

        lineGeo.Freeze();
        fillGeo.Freeze();

        var fillBrush = new LinearGradientBrush(Color.FromArgb(fillAlpha, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), new Point(0, 0), new Point(0, 1));
        fillBrush.Freeze();
        dc.DrawGeometry(fillBrush, null, fillGeo);

        var strokeBrush = new SolidColorBrush(color); strokeBrush.Freeze();
        var pen = new Pen(strokeBrush, strokeThickness) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, lineGeo);

        if (drawEndDot)
        {
            var glow = new SolidColorBrush(Color.FromArgb(80, color.R, color.G, color.B)); glow.Freeze();
            dc.DrawEllipse(glow, null, lastPt, 4.5, 4.5);
            dc.DrawEllipse(strokeBrush, null, lastPt, 2.3, 2.3);
        }
    }
}
