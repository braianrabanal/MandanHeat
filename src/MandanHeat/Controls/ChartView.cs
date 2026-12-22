using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using MandanHeat.Services;
using MandanHeat.ViewModels;

namespace MandanHeat.Controls;

public sealed record ChartLine(string Name, Brush Brush, List<ChartPoint> Points, Func<double, string> Format)
{
    /// <summary>Línea de referencia (la otra sesión al comparar): más fina, debajo y sin marcar su máximo.</summary>
    public bool IsReference { get; init; }
}
/// <summary>Un panel por unidad: nunca se mezclan dos escalas en el mismo eje.</summary>
public sealed record ChartPanel(List<ChartLine> Lines, AxisScale Scale);
/// <summary>Franja que señala un momento destacado.</summary>
public readonly record struct ChartMark(long From, long To);
public sealed record ChartFrame(List<ChartPanel> Panels, long From, long To)
{
    /// <summary>Texto de un instante. Sin él se trata de la gráfica en directo: «−1 min», «ahora».</summary>
    public Func<long, string>? TimeLabel { get; init; }
    public List<ChartMark> Marks { get; init; } = new();
    /// <summary>Señala el máximo de cada línea.</summary>
    public bool ShowPeaks { get; init; }
}

/// <summary>Gráfica grande: paneles apilados con el mismo eje de tiempo y un cursor común con los valores exactos.</summary>
public sealed class ChartView : FrameworkElement
{
    private const double AxisWidth = 74, TimeHeight = 22, PanelGap = 16, TopPad = 8;

    private static readonly Pen GridPen = MakePen(Color.FromRgb(0x25, 0x25, 0x2D));
    private static readonly Pen CursorPen = MakePen(Color.FromRgb(0x8B, 0x8F, 0x9C));
    private static readonly Pen TipPen = MakePen(Color.FromRgb(0x3A, 0x3A, 0x44));
    private static readonly Pen RingPen = MakePen(Color.FromRgb(0x0F, 0x0F, 0x14), 2);
    private static readonly Brush TipBrush = MakeBrush(Color.FromArgb(0xF2, 0x16, 0x16, 0x1C));
    private static readonly Pen MarkPen = MakePen(Color.FromRgb(0xFF, 0x1E, 0x3C));
    private static readonly Brush MarkBrush = MakeBrush(Color.FromArgb(0x38, 0xFF, 0x1E, 0x3C));
    private static readonly Typeface Face = new("Segoe UI");

    public static readonly DependencyProperty FrameProperty = DependencyProperty.Register(
        nameof(Frame), typeof(ChartFrame), typeof(ChartView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ChartFrame? Frame { get => (ChartFrame?)GetValue(FrameProperty); set => SetValue(FrameProperty, value); }

    /// <summary>Permite acercar con la rueda, mover arrastrando y volver con doble clic.</summary>
    public bool IsInteractive { get; set; }
    public event Action<long, long>? ViewRequested;
    public event Action? ResetRequested;

    private double? _cursorX;
    private (double X, long From, long To)? _drag;

    private double PlotWidth => ActualWidth - AxisWidth - 12;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        double x = e.GetPosition(this).X;
        _cursorX = x;
        if (_drag is { } d && PlotWidth > 0)
        {
            long shift = (long)((d.X - x) / PlotWidth * (d.To - d.From));
            ViewRequested?.Invoke(d.From + shift, d.To + shift);
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e) { _cursorX = null; InvalidateVisual(); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!IsInteractive || Frame is not { } f) return;
        if (e.ClickCount == 2) { ResetRequested?.Invoke(); return; }
        _drag = (e.GetPosition(this).X, f.From, f.To);
        CaptureMouse();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) => ReleaseMouseCapture();
    protected override void OnLostMouseCapture(MouseEventArgs e) => _drag = null;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!IsInteractive || Frame is not { } f || PlotWidth <= 0) return;
        // El instante bajo el cursor se queda en su sitio.
        double at = Math.Clamp((e.GetPosition(this).X - AxisWidth) / PlotWidth, 0, 1);
        double span = f.To - f.From, next = span * Math.Pow(0.8, e.Delta / 120.0);
        long from = f.From + (long)((span - next) * at);
        ViewRequested?.Invoke(from, from + (long)next);
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // para recibir el ratón en toda la superficie
        if (Frame is not { } f) return;
        if (f.Panels.Count == 0)
        {
            var empty = Text(Loc.T("Añade un sensor para ver su gráfica."), 14, Palette.Muted);
            dc.DrawText(empty, new Point((ActualWidth - empty.Width) / 2, (ActualHeight - empty.Height) / 2));
            return;
        }

        double width = ActualWidth - AxisWidth - 12;
        double height = (ActualHeight - TopPad - TimeHeight - PanelGap * (f.Panels.Count - 1)) / f.Panels.Count;
        if (width < 40 || height < 20) return;

        var areas = f.Panels.Select((_, i) => new Rect(AxisWidth, TopPad + i * (height + PanelGap), width, height)).ToList();
        for (int i = 0; i < areas.Count; i++) DrawPanel(dc, f, f.Panels[i], areas[i]);
        DrawTimeAxis(dc, f, areas[^1]);
        if (_cursorX is { } x && x >= AxisWidth && x <= AxisWidth + width) DrawCursor(dc, f, areas, x);
    }

    private void DrawPanel(DrawingContext dc, ChartFrame f, ChartPanel panel, Rect area)
    {
        var s = panel.Scale;
        var format = panel.Lines[0].Format;
        int marks = (int)Math.Round((s.Max - s.Min) / s.Step);
        int every = Math.Max(1, (int)Math.Ceiling(marks * 18 / area.Height)); // sin etiquetas encimadas en paneles bajos
        for (int i = 0; i <= marks; i += every)
        {
            double value = s.Min + i * s.Step;
            double y = Math.Round(ChartDrawing.Y(area, value, s)) + 0.5;
            dc.DrawLine(GridPen, new Point(area.Left, y), new Point(area.Right, y));
            var label = Text(format(value), 11, Palette.Muted);
            dc.DrawText(label, new Point(area.Left - 8 - label.Width, y - label.Height / 2));
        }

        dc.PushClip(new RectangleGeometry(new Rect(area.Left, area.Top - 2, area.Width, area.Height + 4)));
        foreach (var m in f.Marks.Where(m => m.To >= f.From && m.From <= f.To))
        {
            double x = ChartDrawing.X(area, m.From, f.From, f.To), end = ChartDrawing.X(area, m.To, f.From, f.To);
            dc.DrawRectangle(MarkBrush, null, new Rect(x, area.Top, Math.Max(1, end - x), area.Height));
            dc.DrawLine(MarkPen, new Point(x, area.Top), new Point(x, area.Bottom));
        }
        foreach (var line in panel.Lines.OrderByDescending(l => l.IsReference))
            ChartDrawing.DrawLine(dc, area, line.Points, f.From, f.To, s, line.Brush, line.IsReference ? 1.2 : 2,
                fill: panel.Lines.Count == 1);
        dc.Pop();
        if (f.ShowPeaks) foreach (var line in panel.Lines.Where(l => !l.IsReference)) DrawPeak(dc, f, line, area, s);
    }

    private void DrawPeak(DrawingContext dc, ChartFrame f, ChartLine line, Rect area, AxisScale scale)
    {
        ChartPoint? peak = null;
        foreach (var p in line.Points)
            if (!p.IsGap && p.Time >= f.From && p.Time <= f.To && (peak is not { } best || p.Value > best.Value)) peak = p;
        if (peak is not { } top) return;
        double x = ChartDrawing.X(area, top.Time, f.From, f.To), y = ChartDrawing.Y(area, top.Value, scale);
        dc.DrawEllipse(line.Brush, RingPen, new Point(x, y), 5, 5);
        var label = Text(line.Format(top.Value), 11, Palette.Text, bold: true);
        double left = x + 9 + label.Width > area.Right ? x - 9 - label.Width : x + 9;
        dc.DrawText(label, new Point(left, Math.Clamp(y - label.Height / 2, area.Top - 4, area.Bottom - label.Height)));
    }

    private void DrawTimeAxis(DrawingContext dc, ChartFrame f, Rect area)
    {
        const int parts = 5; // marcas enteras en 1, 5, 15 y 60 min
        double seconds = (f.To - f.From) / 1000.0;
        for (int i = 0; i <= parts; i++)
        {
            double ago = seconds * (parts - i) / parts;
            var text = f.TimeLabel is { } at ? at(f.From + (f.To - f.From) * i / parts) : ago < 0.5 ? Loc.T("ahora") : seconds <= 60 ? $"−{ago:0} s" : $"−{ago / 60:0.##} min";
            var label = Text(text, 11, Palette.Muted);
            double x = area.Left + area.Width * i / parts;
            x = i == 0 ? x : i == parts ? x - label.Width : x - label.Width / 2;
            dc.DrawText(label, new Point(x, area.Bottom + 6));
        }
    }

    private void DrawCursor(DrawingContext dc, ChartFrame f, List<Rect> areas, double x)
    {
        long time = f.From + (long)((x - areas[0].Left) / areas[0].Width * (f.To - f.From));
        dc.DrawLine(CursorPen, new Point(x, areas[0].Top), new Point(x, areas[^1].Bottom));

        long reach = Math.Max(1500, (f.To - f.From) / 200);
        var rows = new List<(Brush Brush, FormattedText Name, FormattedText Value)>();
        for (int i = 0; i < areas.Count; i++)
            foreach (var line in f.Panels[i].Lines)
            {
                var p = ChartMath.Nearest(line.Points, time, reach);
                if (p is { } hit)
                    dc.DrawEllipse(line.Brush, RingPen,
                        new Point(ChartDrawing.X(areas[i], hit.Time, f.From, f.To), ChartDrawing.Y(areas[i], hit.Value, f.Panels[i].Scale)), 5, 5);
                rows.Add((line.Brush, Text(line.Name, 12, Palette.Muted), Text(p is { } v ? line.Format(v.Value) : "—", 12, Palette.Text, bold: true)));
            }

        var title = Text(f.TimeLabel?.Invoke(time) ?? DateTime.Now.AddMilliseconds(time - Environment.TickCount64).ToString("HH:mm:ss"), 12, Palette.Text, bold: true);
        double w = Math.Max(title.Width, rows.Max(r => r.Name.Width + r.Value.Width) + 34) + 20;
        double h = 14 + title.Height + rows.Count * 19;
        double left = x + 14 + w > ActualWidth ? x - 14 - w : x + 14;
        double top = areas[0].Top + 6;
        dc.DrawRoundedRectangle(TipBrush, TipPen, new Rect(left, top, w, h), 4, 4);
        dc.DrawText(title, new Point(left + 10, top + 6));
        double y = top + 10 + title.Height;
        foreach (var r in rows)
        {
            dc.DrawRectangle(r.Brush, null, new Rect(left + 10, y + 7, 10, 3));
            dc.DrawText(r.Name, new Point(left + 26, y));
            dc.DrawText(r.Value, new Point(left + w - 10 - r.Value.Width, y));
            y += 19;
        }
    }

    private FormattedText Text(string text, double size, Brush brush, bool bold = false)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (bold) t.SetFontWeight(FontWeights.SemiBold);
        return t;
    }

    private static SolidColorBrush MakeBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen MakePen(Color c, double thickness = 1) { var p = new Pen(MakeBrush(c), thickness); p.Freeze(); return p; }
}
