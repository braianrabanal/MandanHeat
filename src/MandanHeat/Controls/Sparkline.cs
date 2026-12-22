using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using MandanHeat.Services;

namespace MandanHeat.Controls;

/// <summary>Tramo de historial listo para dibujar.</summary>
public sealed record ChartSpan(List<ChartPoint> Points, long From, long To, AxisScale Scale);

/// <summary>Minigráfica sin ejes para las fichas de la vista simple.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty SpanProperty = DependencyProperty.Register(
        nameof(Span), typeof(ChartSpan), typeof(Sparkline), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public ChartSpan? Span { get => (ChartSpan?)GetValue(SpanProperty); set => SetValue(SpanProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        if (Span is not { } s || ActualWidth < 4 || ActualHeight < 4) return;
        var area = new Rect(1, 2, ActualWidth - 2, ActualHeight - 4);
        ChartDrawing.DrawLine(dc, area, s.Points, s.From, s.To, s.Scale, Stroke, 1.5, fill: true);
    }
}

internal static class ChartDrawing
{
    public static double X(Rect area, long time, long from, long to) => area.Left + area.Width * (time - from) / (to - from);
    public static double Y(Rect area, double value, AxisScale s) => area.Bottom - area.Height * (value - s.Min) / (s.Max - s.Min);

    /// <summary>Dibuja la línea (cortada en los huecos) y, si se pide, un relleno suave debajo.</summary>
    public static void DrawLine(DrawingContext dc, Rect area, List<ChartPoint> points, long from, long to, AxisScale scale,
                                Brush stroke, double thickness, bool fill)
    {
        points = ChartMath.Decimate(points, from, to, (int)area.Width);
        var line = new StreamGeometry();
        var below = new StreamGeometry();
        using (var l = line.Open())
        using (var b = below.Open())
        {
            int i = 0;
            while (i < points.Count)
            {
                if (points[i].IsGap) { i++; continue; }
                int start = i;
                var run = new List<Point>();
                for (; i < points.Count && !points[i].IsGap; i++)
                    run.Add(new Point(X(area, points[i].Time, from, to), Y(area, points[i].Value, scale)));
                // Una muestra aislada entre dos huecos también debe verse.
                if (i - start == 1) run.Add(new Point(run[0].X + 1, run[0].Y));

                l.BeginFigure(run[0], isFilled: false, isClosed: false);
                l.PolyLineTo(run, isStroked: true, isSmoothJoin: true);
                if (!fill) continue;
                b.BeginFigure(new Point(run[0].X, area.Bottom), isFilled: true, isClosed: true);
                b.PolyLineTo(run, isStroked: false, isSmoothJoin: false);
                b.LineTo(new Point(run[^1].X, area.Bottom), isStroked: false, isSmoothJoin: false);
            }
        }
        line.Freeze();
        below.Freeze();
        if (fill)
        {
            dc.PushOpacity(0.12);
            dc.DrawGeometry(stroke, null, below);
            dc.Pop();
        }
        var pen = new Pen(stroke, thickness) { LineJoin = PenLineJoin.Round };
        pen.Freeze();
        dc.DrawGeometry(null, pen, line);
    }
}
