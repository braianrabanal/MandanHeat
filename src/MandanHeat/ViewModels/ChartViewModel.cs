using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows.Input;
using System.Windows.Media;
using LibreHardwareMonitor.Hardware;
using MandanHeat.Controls;
using MandanHeat.Services;

namespace MandanHeat.ViewModels;

/// <summary>Sensor que se puede añadir a la gráfica. <c>Type</c> = null son los FPS.</summary>
public sealed record ChartSource(string Id, string Name, SensorType? Type);

public sealed class ChartSeriesVm(ChartSource source, int slot, Brush brush, Action<ChartSeriesVm> remove) : ObservableObject
{
    private string _name = source.Name, _value = "—", _range = "";
    public string Id { get; } = source.Id;
    public SensorType? Type { get; } = source.Type;
    public int Slot { get; } = slot;
    public Brush Brush { get; } = brush;
    public string Name { get => _name; set => Set(ref _name, value); }
    public string Value { get => _value; set => Set(ref _value, value); }
    public string Range { get => _range; set => Set(ref _range, value); }
    public ICommand RemoveCommand => new RelayCommand(() => remove(this));
}

/// <summary>Panel de gráfica: qué sensores se ven y durante cuánto tiempo.</summary>
public sealed class ChartViewModel(MainViewModel main) : ObservableObject
{
    public const int MaxSeries = 6;

    // Orden fijo comprobado para daltonismo sobre fondo oscuro. Cada serie conserva su color al quitar otras.
    internal static readonly Brush[] Colors = new[] { "#338CED", "#E76624", "#00A888", "#D28E05", "#E24D8B", "#0AAC23" }
        .Select(c => { var b = (Brush)new BrushConverter().ConvertFromString(c)!; b.Freeze(); return b; }).ToArray();

    private int _minutes = 5;
    private ChartFrame? _frame;

    public ObservableCollection<ChartSeriesVm> Series { get; } = new();
    public ChartFrame? Frame { get => _frame; private set => Set(ref _frame, value); }
    public bool IsOpen => Series.Count > 0;
    public ICommand CloseCommand => new RelayCommand(() =>
    {
        Series.Clear();
        OnSeriesChanged();
    });
    public bool CanAdd => Series.Count < MaxSeries;

    public bool Is1 { get => _minutes == 1; set { if (value) SetMinutes(1); } }
    public bool Is5 { get => _minutes == 5; set { if (value) SetMinutes(5); } }
    public bool Is15 { get => _minutes == 15; set { if (value) SetMinutes(15); } }
    public bool Is60 { get => _minutes == 60; set { if (value) SetMinutes(60); } }

    private void SetMinutes(int minutes)
    {
        _minutes = minutes;
        Refresh();
    }

    public void Add(ChartSource source)
    {
        if (!CanAdd || Series.Any(s => s.Id == source.Id)) return;
        int slot = Enumerable.Range(0, MaxSeries).First(i => Series.All(s => s.Slot != i));
        Series.Add(new ChartSeriesVm(source, slot, Colors[slot], Remove));
        OnSeriesChanged();
    }

    private void Remove(ChartSeriesVm series)
    {
        Series.Remove(series);
        OnSeriesChanged();
    }

    private void OnSeriesChanged()
    {
        OnPropertyChanged(nameof(CanAdd));
        OnPropertyChanged(nameof(IsOpen));
        Refresh();
    }

    public List<(string Hardware, List<ChartSource> Sources)> Sources() => main.ChartSources();

    /// <summary>Lo llama el bucle principal con cada muestra, solo con la ventana a la vista.</summary>
    public void Refresh()
    {
        if (!IsOpen) { Frame = null; return; }
        long to = Environment.TickCount64, from = to - _minutes * 60_000L;
        var names = Sources().SelectMany(g => g.Sources).GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First().Name);
        var panels = new List<ChartPanel>();

        // Un panel por unidad, en el orden en que se añadieron.
        foreach (var group in Series.GroupBy(s => Unit(s.Type)))
        {
            var lines = new List<ChartLine>();
            double min = double.MaxValue, max = double.MinValue;
            foreach (var s in group)
            {
                if (names.TryGetValue(s.Id, out var name)) s.Name = name; // idioma o nombre cambiados
                var points = main.History.Get(s.Id, from);
                var values = points.Where(p => !p.IsGap).Select(p => p.Value).ToList();
                if (values.Count > 0)
                {
                    double lo = values.Min(), hi = values.Max();
                    min = Math.Min(min, lo);
                    max = Math.Max(max, hi);
                    s.Range = $"{Loc.T("mín")} {Format(s.Type, lo)}{Loc.T("  ·  máx")} {Format(s.Type, hi)}";
                }
                else s.Range = Loc.T("sin datos");
                s.Value = points.Count > 0 ? Format(s.Type, points[^1].Value) : "—";
                lines.Add(new ChartLine(s.Name, s.Brush, points, v => Format(s.Type, v)));
            }
            if (min > max) (min, max) = (0, 0);
            panels.Add(new ChartPanel(lines, Scale(group.First().Type, min, max)));
        }
        Frame = new ChartFrame(panels, from, to);
    }

    private static bool IsPercent(SensorType? t) => t is SensorType.Load or SensorType.Control or SensorType.Level or SensorType.Humidity;
    private static string Unit(SensorType? t) => t is null ? "fps" : IsPercent(t) ? "%" : t.Value.ToString();
    private static string Format(SensorType? t, double v) =>
        t is { } type ? SensorFormat.Short(type, (float)v) : double.IsNaN(v) ? "—" : $"{v:0} FPS";

    /// <summary>Escala con una amplitud mínima por unidad: medio grado de variación no debe parecer una montaña.</summary>
    public static AxisScale Scale(SensorType? type, double min, double max) =>
        ChartMath.Scale(min, max, IsPercent(type), type switch
        {
            null => 30,
            SensorType.Temperature => 10,
            SensorType.Power => 30,
            SensorType.Fan => 300,
            SensorType.Clock => 300,
            SensorType.Voltage => 0.05,
            _ => 0,
        });
}
