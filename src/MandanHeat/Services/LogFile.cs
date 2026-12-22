using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace MandanHeat.Services;

/// <summary>Columna numérica de un registro. NaN = sin lectura.</summary>
public sealed class LogColumn(string name, string unit, string group, float[] values)
{
    public string Name { get; } = name;
    public string Unit { get; } = unit;
    /// <summary>Componente al que pertenece; solo lo indican los registros de HWiNFO.</summary>
    public string Group { get; } = group;
    public float[] Values { get; } = values;
}

/// <summary>Registro CSV de MandanHeat o de HWiNFO cargado en memoria.</summary>
public sealed class LogFile
{
    private LogFile(string path, DateTime start, long[] times, List<LogColumn> columns, long interval, bool closed)
    {
        FilePath = path;
        Start = start;
        Times = times;
        Columns = columns;
        IntervalMs = interval;
        ClosedProperly = closed;
    }

    public string FilePath { get; }
    public DateTime Start { get; }
    /// <summary>Milisegundos desde el inicio, siempre crecientes.</summary>
    public long[] Times { get; }
    public List<LogColumn> Columns { get; }
    /// <summary>Separación habitual entre muestras.</summary>
    public long IntervalMs { get; }
    /// <summary>false si falta lo que se escribe al terminar: el resumen (MandanHeat) o el pie (HWiNFO).</summary>
    public bool ClosedProperly { get; }
    public long Duration => Times[^1];
    /// <summary>Separación a partir de la cual se considera que hubo una pausa sin lecturas.</summary>
    public long GapMs => Math.Max(3000, IntervalMs * 5 / 2);

    public static LogFile Load(string path)
    {
        // ReadWrite: también se puede abrir el registro que se está grabando ahora mismo.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var reader = new StreamReader(stream, DetectEncoding(stream), detectEncodingFromByteOrderMarks: true, 1 << 16);
        bool summary = new[] { "_resumen.txt", "_summary.txt" }.Any(s => File.Exists(Path.ChangeExtension(path, null) + s));
        return Parse(reader, path, summary);
    }

    private static Encoding DetectEncoding(Stream stream)
    {
        var head = new byte[4096];
        int n = stream.Read(head, 0, head.Length);
        stream.Position = 0;
        var line = Array.IndexOf(head, (byte)'\n', 0, n);
        if (line > 0) n = line; // cortar en un salto de línea no parte ningún carácter
        else while (n > 0 && head[n - 1] >= 0x80) n--;
        try { new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(head, 0, n); return Encoding.UTF8; }
        catch (DecoderFallbackException) { return Encoding.Latin1; }
    }

    public static LogFile Parse(TextReader reader, string path, bool hasSummary)
    {
        var headerLine = reader.ReadLine() ?? throw new FormatException("El archivo está vacío.");
        char sep = headerLine.StartsWith("Date;", StringComparison.OrdinalIgnoreCase) ? ';' : ',';
        var header = Split(headerLine, sep);
        if (header.Count < 3 || !header[0].Equals("Date", StringComparison.OrdinalIgnoreCase) || !header[1].Equals("Time", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("No parece un registro de MandanHeat ni de HWiNFO.");
        var culture = CultureInfo.GetCultureInfo(sep == ';' ? "es-ES" : "");

        var data = new List<float>?[header.Count];
        var times = new List<long>();
        DateTime start = default, previous = default;
        string[]? groups = null;
        bool footer = false;
        int cutColumn = -1;

        while (reader.ReadLine() is { } line)
        {
            // HWiNFO termina repitiendo la cabecera y, debajo, el componente de cada columna.
            if (line.StartsWith("Date" + sep, StringComparison.OrdinalIgnoreCase))
            {
                footer = true;
                if (reader.ReadLine() is { } g) groups = Split(g, sep).ToArray();
                break;
            }

            int pos = 0;
            if (!Next(line, sep, ref pos, out var date) || !Next(line, sep, ref pos, out var time) || !TryTime(date, time, out var at)) continue;
            if (times.Count == 0) { start = at; times.Add(0); }
            else
            {
                // Si el reloj de Windows se atrasa, el registro sigue avanzando.
                long step = (long)(at - previous).TotalMilliseconds;
                times.Add(times[^1] + (step > 0 ? step : step == 0 ? 1 : 1000));
            }
            previous = at;

            int row = times.Count - 1;
            int c = 2;
            for (; c < header.Count && Next(line, sep, ref pos, out var cell); c++)
            {
                if (cell.IsEmpty || !float.TryParse(cell, NumberStyles.Float, culture, out var v) || !float.IsFinite(v)) continue;
                var list = data[c] ??= new List<float>();
                while (list.Count < row) list.Add(float.NaN);
                list.Add(v);
            }
            cutColumn = c < header.Count ? c - 1 : -1;
        }
        if (times.Count < 2) throw new FormatException("El registro no tiene muestras suficientes.");

        // Última línea a medias: su última cifra puede estar incompleta (6 en vez de 68).
        if (cutColumn >= 2 && data[cutColumn] is { } cut && cut.Count == times.Count) cut[^1] = float.NaN;

        var columns = new List<LogColumn>();
        for (int c = 2; c < header.Count; c++)
        {
            if (data[c] is not { } list) continue; // columnas vacías o de texto (Sí/No, nombre del juego…)
            while (list.Count < times.Count) list.Add(float.NaN);
            var (name, unit) = SplitUnit(header[c]);
            columns.Add(new LogColumn(name, unit, groups != null && c < groups.Length ? groups[c] : "", list.ToArray()));
        }

        var steps = times.Zip(times.Skip(1), (a, b) => b - a).Order().ToList();
        bool own = header.Contains("FPS 1% low [FPS]");
        return new LogFile(path, start, times.ToArray(), columns, steps[steps.Count / 2], own ? hasSummary : footer);
    }

    /// <summary>Puntos de una columna, con un hueco donde hubo una pausa.</summary>
    public List<ChartPoint> Points(LogColumn column)
    {
        var result = new List<ChartPoint>(Times.Length);
        for (int i = 0; i < Times.Length; i++)
        {
            if (i > 0 && Times[i] - Times[i - 1] > GapMs) result.Add(new ChartPoint(Times[i - 1] + 1, double.NaN));
            result.Add(new ChartPoint(Times[i], column.Values[i]));
        }
        return result;
    }

    private static (string Name, string Unit) SplitUnit(string header)
    {
        int open = header.LastIndexOf('[');
        return open > 0 && header.EndsWith(']') ? (header[..open].Trim(), header[(open + 1)..^1]) : (header.Trim(), "");
    }

    /// <summary>
    /// Fecha «9.11.2026» y hora «21:25:8.307» (HWiNFO no rellena con ceros). Se exigen los milisegundos:
    /// si el PC se colgó a mitad de una línea, una hora incompleta no debe pasar por buena.
    /// </summary>
    private static bool TryTime(ReadOnlySpan<char> date, ReadOnlySpan<char> time, out DateTime result) =>
        DateTime.TryParseExact($"{date} {time}", "d.M.yyyy H:m:s.fff",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out result);

    private static List<string> Split(string line, char sep)
    {
        var list = new List<string>();
        int pos = 0;
        while (Next(line, sep, ref pos, out var cell)) list.Add(cell.ToString().Replace("\"\"", "\""));
        return list;
    }

    /// <summary>Lee la celda que empieza en <paramref name="pos"/> sin crear cadenas (hay registros de millones de celdas).</summary>
    private static bool Next(string line, char sep, ref int pos, out ReadOnlySpan<char> cell)
    {
        cell = default;
        if (pos > line.Length) return false;
        if (pos < line.Length && line[pos] == '"')
        {
            int end = pos + 1;
            while (end < line.Length && (line[end] != '"' || (end + 1 < line.Length && line[end + 1] == '"')))
                end += line[end] == '"' ? 2 : 1;
            end = Math.Min(end, line.Length);
            cell = line.AsSpan(pos + 1, end - pos - 1);
            int after = line.IndexOf(sep, end);
            pos = after < 0 ? line.Length + 1 : after + 1;
            return true;
        }
        int next = line.IndexOf(sep, pos);
        if (next < 0) next = line.Length;
        cell = line.AsSpan(pos, next - pos);
        pos = next + 1;
        return true;
    }
}
