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

public sealed record ChartLine(string Name, Brush Brush, List<ChartPoint> Points, Func<double, string> Format);
/// <summary>Un panel por unidad: nunca se mezclan dos escalas en el mismo eje.</summary>
public sealed record ChartPanel(List<ChartLine> Lines, AxisScale Scale);
public sealed record ChartFrame(List<ChartPanel> Panels, long From, long To);

/// <summary>Gráfica grande: paneles apilados con el mismo eje de tiempo y un cursor común con los valores exactos.</summary>
public sealed class ChartView : FrameworkElement
{
    private const double AxisWidth = 74, TimeHeight = 22, PanelGap = 16, TopPad = 8;

    private static readonly Pen GridPen = MakePen(Color.FromRgb(0x25, 0x25, 0x2D));
    private static readonly Pen CursorPen = MakePen(Color.FromRgb(0x8B, 0x8F, 0x9C));
    private static readonly Pen TipPen = MakePen(Color.FromRgb(0x3A, 0x3A, 0x44));
    private static readonly Pen RingPen = MakePen(Color.FromRgb(0x0F, 0x0F, 0x14), 2);
    private static readonly Brush TipBrush = MakeBrush(Color.FromArgb(0xF2, 0x16, 0x16, 0x1C));
    private static readonly Typeface Face = new("Segoe UI");

    public static readonly DependencyProperty FrameProperty = DependencyProperty.Register(
        nameof(Frame), typeof(ChartFrame), typeof(ChartView), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public ChartFrame? Frame { get => (ChartFrame?)GetValue(FrameProperty); set => SetValue(FrameProperty, value); }

    private double? _cursorX;

    protected override void OnMouseMove(MouseEventArgs e) { _cursorX = e.GetPosition(this).X; InvalidateVisual(); }
    protected override void OnMouseLeave(MouseEventArgs e) { _cursorX = null; InvalidateVisual(); }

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
        foreach (var line in panel.Lines)
            ChartDrawing.DrawLine(dc, area, line.Points, f.From, f.To, s, line.Brush, 2, fill: panel.Lines.Count == 1);
        dc.Pop();
    }

    private void DrawTimeAxis(DrawingContext dc, ChartFrame f, Rect area)
    {
        const int parts = 5; // marcas enteras en 1, 5, 15 y 60 min
        double seconds = (f.To - f.From) / 1000.0;
        for (int i = 0; i <= parts; i++)
        {
            double ago = seconds * (parts - i) / parts;
            var text = ago < 0.5 ? Loc.T("ahora") : seconds <= 60 ? $"−{ago:0} s" : $"−{ago / 60:0.##} min";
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

        var title = Text(DateTime.Now.AddMilliseconds(time - Environment.TickCount64).ToString("HH:mm:ss"), 12, Palette.Text, bold: true);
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
