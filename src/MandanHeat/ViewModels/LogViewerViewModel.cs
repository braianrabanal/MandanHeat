using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Media;
using MandanHeat.Controls;
using MandanHeat.Services;

namespace MandanHeat.ViewModels;

/// <summary>Archivo de registro de la lista.</summary>
public sealed class LogSessionVm(string path)
{
    private readonly FileInfo _file = new(path);
    public string FilePath { get; } = path;
    /// <summary>El nombre sin la fecha: «Diablo IV_2026-12-18_20-36-57.csv» → «Diablo IV».</summary>
    public string Title { get; } = Regex.Replace(Path.GetFileNameWithoutExtension(path), @"_\d{4}-\d\d-\d\d_\d\d-\d\d-\d\d$", "");
    public DateTime Date => _file.LastWriteTime;
    public string Detail => $"{Date:dd/MM/yyyy HH:mm} · {_file.Length / 1048576.0:0.0} MB";
    public string FullTitle => $"{Title} · {Date:dd/MM/yyyy HH:mm}";
    /// <summary>Lo que lee un lector de pantalla en la lista.</summary>
    public override string ToString() => FullTitle;
}

public sealed class LogEventVm(string time, string text, ICommand show)
{
    public string Time { get; } = time;
    public string Text { get; } = text;
    public ICommand ShowCommand { get; } = show;
}

public sealed class LogSeriesVm(LogColumn column, int slot, Brush brush, List<ChartPoint> points, Action<LogSeriesVm> remove) : ObservableObject
{
    private string _stats = "", _compareStats = "";
    public LogColumn Column { get; } = column;
    public string Name => Column.Name;
    public int Slot { get; } = slot;
    public Brush Brush { get; } = brush;
    public List<ChartPoint> Points { get; } = points;
    /// <summary>La misma medida en la sesión con la que se compara.</summary>
    public List<ChartPoint>? ComparePoints { get; set; }
    public string Stats { get => _stats; set => Set(ref _stats, value); }
    public string CompareStats { get => _compareStats; set { if (Set(ref _compareStats, value)) OnPropertyChanged(nameof(HasCompare)); } }
    public bool HasCompare => _compareStats.Length > 0;
    public ICommand RemoveCommand => new RelayCommand(() => remove(this));
}

/// <summary>Visor de registros: una sesión en la línea de tiempo y, si se quiere, otra encima para comparar.</summary>
public sealed class LogViewerViewModel(AppSettings settings) : ObservableObject
{
    private const long MinView = 10_000;
    private static readonly Brush ReferenceBrush = MakeReferenceBrush();

    private readonly List<string> _external = new();
    private LogSessionVm? _selected;
    private LogFile? _log, _compare;
    private string _title = "", _message = "", _compareTitle = "";
    private long _from, _to;
    private int _loadId;
    private ChartFrame? _frame;

    public ObservableCollection<LogSessionVm> Sessions { get; } = new();
    public ObservableCollection<LogEventVm> Events { get; } = new();
    public ObservableCollection<LogSeriesVm> Series { get; } = new();

    public ChartFrame? Frame { get => _frame; private set => Set(ref _frame, value); }
    public string Title { get => _title; private set => Set(ref _title, value); }
    /// <summary>Texto que ocupa el sitio de la gráfica: cargando, error o qué hacer.</summary>
    public string Message { get => _message; private set => Set(ref _message, value); }
    public string CompareTitle { get => _compareTitle; private set { if (Set(ref _compareTitle, value)) OnPropertyChanged(nameof(IsComparing)); } }
    public bool IsComparing => _compareTitle.Length > 0;
    public bool HasLog => _log != null;
    public bool HasNoEvents => HasLog && Events.Count == 0;
    public bool CanAdd => HasLog && Series.Count < ChartViewModel.MaxSeries;

    public ICommand ResetZoomCommand => new RelayCommand(() => SetView(0, Total));
    public ICommand StopComparingCommand => new RelayCommand(StopComparing);

    public LogSessionVm? Selected
    {
        get => _selected;
        set { if (Set(ref _selected, value) && value != null) _ = OpenAsync(value); }
    }

    private long Total => Math.Max(_log?.Duration ?? 0, _compare?.Duration ?? 0);

    /// <summary>Vuelve a leer la carpeta de registros (al entrar en la vista o al terminar una grabación).</summary>
    public void Reload()
    {
        var current = _selected?.FilePath;
        IEnumerable<string> files = Array.Empty<string>();
        try { if (Directory.Exists(settings.LogFolder)) files = Directory.GetFiles(settings.LogFolder, "*.csv"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        Sessions.Clear();
        foreach (var s in files.Concat(_external.Where(File.Exists)).Distinct(StringComparer.OrdinalIgnoreCase)
                     .Select(f => new LogSessionVm(f)).OrderByDescending(s => s.Date)) Sessions.Add(s);

        // Se conserva la sesión abierta sin volver a cargarla.
        _selected = Sessions.FirstOrDefault(s => s.FilePath == current);
        OnPropertyChanged(nameof(Selected));
        if (_log == null) Message = Loc.T(Sessions.Count == 0
            ? "Todavía no hay registros. Pulsa «Grabar registro» mientras juegas y aparecerán aquí."
            : "Elige una sesión de la lista.");
    }

    /// <summary>Abre un CSV de fuera de la carpeta de registros.</summary>
    public void OpenExternal(string path)
    {
        if (!_external.Contains(path)) _external.Add(path);
        Reload();
        Selected = Sessions.FirstOrDefault(s => s.FilePath.Equals(path, StringComparison.OrdinalIgnoreCase));
    }

    private async Task OpenAsync(LogSessionVm session)
    {
        int id = ++_loadId;
        Clear();
        Message = Loc.T("Abriendo el registro…");
        var log = await LoadAsync(session);
        if (id != _loadId || log == null) return; // entretanto se eligió otra sesión

        _log = log;
        Message = "";
        Title = $"{session.Title} · {log.Start:dd/MM/yyyy HH:mm} · {Duration(log.Duration)}";
        foreach (var e in LogAnalysis.Events(log)) Events.Add(new LogEventVm($"{log.Start.AddMilliseconds(e.Time):HH:mm:ss}", Describe(e), new RelayCommand(() => ShowEvent(e))));
        var main = LogAnalysis.MainColumns(log);
        foreach (var c in main.Count > 0 ? main : log.Columns.Take(1).ToList()) AddSeries(c);
        OnPropertyChanged(nameof(HasLog));
        OnPropertyChanged(nameof(HasNoEvents));
        OnPropertyChanged(nameof(CanAdd));
        SetView(0, Total);
    }

    private async Task<LogFile?> LoadAsync(LogSessionVm session)
    {
        int id = _loadId;
        try { return await Task.Run(() => LogFile.Load(session.FilePath)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            if (id == _loadId) Message = Loc.F("No se pudo abrir «{0}»: {1}", Path.GetFileName(session.FilePath), Loc.T(ex.Message));
            return null;
        }
    }

    public async void CompareWith(LogSessionVm session)
    {
        int id = _loadId;
        var log = await LoadAsync(session);
        if (id != _loadId || log == null || _log == null) return;
        _compare = log;
        CompareTitle = session.FullTitle;
        foreach (var s in Series) SetCompare(s);
        SetView(0, Total);
    }

    private void StopComparing()
    {
        _compare = null;
        CompareTitle = "";
        foreach (var s in Series) SetCompare(s);
        SetView(0, Total);
    }

    private void Clear()
    {
        _log = _compare = null;
        Title = CompareTitle = "";
        Events.Clear();
        Series.Clear();
        Frame = null;
        OnPropertyChanged(nameof(HasLog));
        OnPropertyChanged(nameof(HasNoEvents));
        OnPropertyChanged(nameof(CanAdd));
    }

    /// <summary>Columnas que se pueden añadir, agrupadas por componente (HWiNFO) o por unidad (MandanHeat).</summary>
    public IEnumerable<IGrouping<string, LogColumn>> Available() =>
        (_log?.Columns ?? new()).Where(c => Series.All(s => s.Column != c))
            .GroupBy(c => c.Group.Length > 0 ? c.Group : c.Unit.Length > 0 ? c.Unit : Loc.T("Otros"));

    public void Add(LogColumn column)
    {
        if (!CanAdd) return;
        AddSeries(column);
        OnPropertyChanged(nameof(CanAdd));
        Refresh();
    }

    private void AddSeries(LogColumn column)
    {
        int slot = Enumerable.Range(0, ChartViewModel.MaxSeries).First(i => Series.All(s => s.Slot != i));
        var series = new LogSeriesVm(column, slot, ChartViewModel.Colors[slot], _log!.Points(column), Remove);
        SetCompare(series);
        Series.Add(series);
    }

    private void Remove(LogSeriesVm series)
    {
        Series.Remove(series);
        OnPropertyChanged(nameof(CanAdd));
        Refresh();
    }

    private void SetCompare(LogSeriesVm series) =>
        series.ComparePoints = _compare != null && LogAnalysis.Match(_compare, series.Column) is { } c ? _compare.Points(c) : null;

    private void ShowEvent(LogEvent e)
    {
        long margin = Math.Max(60_000, (e.End - e.Time) * 2);
        SetView(e.Time - margin, e.End + margin);
    }

    /// <summary>Cambia el tramo visible sin salirse del registro.</summary>
    public void SetView(long from, long to)
    {
        long span = Math.Clamp(to - from, Math.Min(MinView, Total), Total);
        _from = Math.Clamp(from, 0, Total - span);
        _to = _from + span;
        Refresh();
    }

    public void Refresh()
    {
        if (_log is not { } log || _to <= _from) return;
        var panels = new List<ChartPanel>();
        // Un panel por unidad. Al comparar, uno por sensor: dos sesiones y varios sensores juntos no se distinguirían.
        foreach (var group in Series.GroupBy(s => (s.Column.Unit, Slot: _compare == null ? -1 : s.Slot)))
        {
            var unit = group.Key.Unit;
            var lines = new List<ChartLine>();
            double min = double.MaxValue, max = double.MinValue;
            string Format(double v) => FormatValue(unit, v);
            foreach (var s in group)
            {
                var points = Slice(s.Points);
                s.Stats = Stats(points);
                lines.Add(new ChartLine(s.Name, s.Brush, points, Format));
                if (s.ComparePoints == null) { s.CompareStats = _compare == null ? "" : Loc.T("no está en la otra sesión"); continue; }
                var other = Slice(s.ComparePoints);
                s.CompareStats = Stats(other);
                lines.Add(new ChartLine($"{s.Name} ({Loc.T("comparada")})", ReferenceBrush, other, Format) { IsReference = true });
            }
            if (min > max) (min, max) = (0, 0);
            panels.Add(new ChartPanel(lines, ChartMath.Scale(min, max, unit == "%", MinSpan(unit))));

            string Stats(List<ChartPoint> points)
            {
                var v = points.Where(p => !p.IsGap && p.Time >= _from && p.Time <= _to).Select(p => p.Value).ToList();
                if (v.Count == 0) return Loc.T("sin datos");
                min = Math.Min(min, v.Min());
                max = Math.Max(max, v.Max());
                return Loc.F("mín {0} · media {1} · máx {2}", Format(v.Min()), Format(v.Average()), Format(v.Max()));
            }
        }

        Frame = new ChartFrame(panels, _from, _to)
        {
            // Al comparar cuenta el tiempo desde el inicio de cada sesión; con una sola, la hora real.
            TimeLabel = _compare != null ? Duration : t => log.Start.AddMilliseconds(t).ToString("HH:mm:ss"),
            Marks = LogAnalysis.Events(log).Select(e => new ChartMark(e.Time, e.End)).ToList(),
            ShowPeaks = true,
        };
    }

    /// <summary>Puntos del tramo visible y uno más a cada lado, para que la línea llegue a los bordes.</summary>
    private List<ChartPoint> Slice(List<ChartPoint> points)
    {
        int first = points.FindIndex(p => p.Time >= _from), last = points.FindLastIndex(p => p.Time <= _to);
        if (first < 0 || last < 0) return new();
        first = Math.Max(0, first - 1);
        last = Math.Min(points.Count - 1, last + 1);
        return points.GetRange(first, last - first + 1);
    }

    private static Brush MakeReferenceBrush() { var b = new SolidColorBrush(Color.FromRgb(0xA4, 0xA7, 0xB2)); b.Freeze(); return b; }

    private static string Describe(LogEvent e) => e.Kind switch
    {
        LogEventKind.Pause => Loc.F("{0:0} s sin lecturas: posible congelamiento", e.A),
        LogEventKind.FpsDrop => Loc.F("Caída de FPS: de {0:0} a {1:0}", e.A, e.B),
        _ => Loc.T("El registro termina sin cerrarse: posible cuelgue"),
    };

    private static string Duration(long ms) => TimeSpan.FromMilliseconds(ms).ToString(@"h\:mm\:ss");

    private static string FormatValue(string unit, double v)
    {
        var number = unit switch
        {
            "°C" or "%" or "W" or "RPM" or "MHz" or "FPS" or "MB" => $"{v:0}",
            "V" => $"{v:0.000}",
            "ms" or "GB" or "x" => $"{v:0.0}",
            _ => $"{v:0.##}",
        };
        return unit is "°C" or "%" ? number + unit : $"{number} {unit}".TrimEnd();
    }

    private static double MinSpan(string unit) => unit switch
    {
        "°C" => 10, "W" or "FPS" => 30, "RPM" or "MHz" => 300, "V" => 0.05, _ => 0,
    };
}
