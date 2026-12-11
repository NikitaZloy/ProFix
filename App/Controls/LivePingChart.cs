using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FlowDirection = System.Windows.FlowDirection;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace NetFix.Controls;

internal readonly record struct LatencySample(double AtSeconds, int? Milliseconds);

public sealed class LivePingChart : FrameworkElement
{
    private const int Seconds = 60;
    private static readonly bool Light = Services.ThemeService.IsLight;
    private static readonly Typeface AxisType = new("Segoe UI");
    private static readonly Brush AxisInk = Frozen(new SolidColorBrush(Light ? Color.FromRgb(70, 80, 99) : Color.FromRgb(155, 166, 191)));
    private static readonly Brush CurveInk = Frozen(new SolidColorBrush(Light ? Color.FromRgb(28, 99, 164) : Color.FromRgb(137, 212, 247)));
    private static readonly Brush AlertInk = Frozen(new SolidColorBrush(Light ? Color.FromRgb(155, 89, 29) : Color.FromRgb(248, 188, 120)));
    private static readonly Pen GridPen = Frozen(new Pen(new SolidColorBrush(Light ? Color.FromRgb(205, 214, 230) : Color.FromRgb(64, 74, 94)), 1));
    private static readonly Pen CurvePen = Frozen(new Pen(CurveInk, 2) { LineJoin = PenLineJoin.Round });
    private static readonly Pen AlertPen = Frozen(new Pen(AlertInk, 1) { DashStyle = DashStyles.Dash });
    private static readonly Brush Area = Frozen(new LinearGradientBrush(Color.FromArgb(110, 97, 135, 231),
        Color.FromArgb(7, 103, 137, 232), new Point(0, 0), new Point(0, 1)));
    private LatencySample[] _samples = [];
    private double _now;

    internal void SetSamples(LatencySample[] samples, double now)
    {
        _samples = samples;
        _now = now;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (RenderSize.Width < 100 || RenderSize.Height < 70) return;
        var plot = new Rect(32, 8, RenderSize.Width - 39, RenderSize.Height - 30);
        int peak = _samples.Select(s => s.Milliseconds ?? 0).DefaultIfEmpty().Max();
        int step = peak <= 150 ? 50 : peak <= 300 ? 100 : peak <= 600 ? 200 : 500;
        int max = step * Math.Max(3, (int)Math.Ceiling(peak / (double)step));
        for (int tick = 0; tick <= max; tick += step)
        {
            double y = plot.Bottom - tick / (double)max * plot.Height;
            dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            DrawText(dc, tick.ToString(), 1, y - 6);
        }

        Point At(int index, int value)
        {
            double age = Math.Clamp(_now - _samples[index].AtSeconds, 0, Seconds);
            return new(plot.Right - age / Seconds * plot.Width, plot.Bottom - value / (double)max * plot.Height);
        }

        for (int first = 0; first < _samples.Length;)
        {
            if (_samples[first].Milliseconds is null)
            {
                double x = At(first, 0).X;
                dc.DrawLine(AlertPen, new Point(x, plot.Top + 4), new Point(x, plot.Bottom));
                dc.DrawEllipse(AlertInk, null, new Point(x, plot.Bottom - 4), 2.5, 2.5);
                first++;
                continue;
            }
            int end = first + 1;
            while (end < _samples.Length && _samples[end].Milliseconds.HasValue &&
                _samples[end].AtSeconds - _samples[end - 1].AtSeconds <= 5) end++;

            var points = Enumerable.Range(first, end - first).Select(i => At(i, _samples[i].Milliseconds.GetValueOrDefault())).ToArray();
            if (points.Length > 1)
            {
                var area = new StreamGeometry();
                using (var fill = area.Open())
                {
                    fill.BeginFigure(new Point(points[0].X, plot.Bottom), true, true);
                    fill.PolyLineTo(points, false, false);
                    fill.LineTo(new Point(points[^1].X, plot.Bottom), false, false);
                }
                dc.DrawGeometry(Area, null, area);
                for (int i = 1; i < points.Length; i++) dc.DrawLine(CurvePen, points[i - 1], points[i]);
            }
            dc.DrawEllipse(CurveInk, null, points[^1], 3, 3);
            first = end;
        }
        DrawText(dc, "−60 с", plot.Left, plot.Bottom + 7);
        DrawText(dc, "Сейчас", plot.Right - 33, plot.Bottom + 7);
    }

    private void DrawText(DrawingContext dc, string label, double x, double y) =>
        dc.DrawText(new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            AxisType, 10.5, AxisInk, VisualTreeHelper.GetDpi(this).PixelsPerDip), new Point(x, y));

    private static T Frozen<T>(T value) where T : Freezable
    {
        value.Freeze();
        return value;
    }
}
