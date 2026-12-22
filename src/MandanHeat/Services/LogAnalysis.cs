using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MandanHeat.Services;

public enum LogEventKind { Pause, FpsDrop, Cut }

/// <summary>Momento destacado. Pausa: <c>A</c> = segundos sin lecturas. Caída: FPS antes (<c>A</c>) y mínimo (<c>B</c>).</summary>
public readonly record struct LogEvent(LogEventKind Kind, long Time, long End, double A = 0, double B = 0);

/// <summary>Busca en un registro las columnas principales y los momentos sospechosos.</summary>
public static class LogAnalysis
{
    // En orden de preferencia: nombres de MandanHeat y de HWiNFO, en español e inglés.
    private static readonly string[] Fps = { "^FPS$", "^Framerate.*(avg|promedio)", "^Framerate(?!.*(1%|0.1%|low))" };
    private static readonly string[] HotSpot = { "^GPU punto caliente$", "^GPU Hot ?Spot( Temperature)?$", "punto caliente de GPU$", "^GPU.*Hot ?Spot" };
    private static readonly string[] CpuTemp = { @"^CPU \(Tctl/Tdie\)$", "^CPU Package$", "^CPU.*(Package|Paquete)" };
    private static readonly string[] GpuPower = { @"^GPU \(TGP\)$", "^Total Board Power", "^GPU (Total|Package|Board) Power", "^GPU Power$", "^GPU Package$" };

    /// <summary>Lo que se muestra al abrir un registro: FPS, punto caliente de la GPU, CPU y potencia de la GPU.</summary>
    public static List<LogColumn> MainColumns(LogFile log) =>
        new[] { Find(log, "FPS", Fps), Find(log, "°C", HotSpot), Find(log, "°C", CpuTemp), Find(log, "W", GpuPower) }
            .OfType<LogColumn>().ToList();

    private static LogColumn? Find(LogFile log, string unit, string[] patterns) => patterns
        .Select(p => log.Columns.FirstOrDefault(c => c.Unit == unit && Regex.IsMatch(c.Name, p, RegexOptions.IgnoreCase)))
        .FirstOrDefault(c => c != null);

    /// <summary>La misma medida en otro registro, aunque uno sea de MandanHeat y el otro de HWiNFO.</summary>
    public static LogColumn? Match(LogFile other, LogColumn column)
    {
        var same = other.Columns.Where(c => c.Name == column.Name && c.Unit == column.Unit).ToList();
        if (same.Count > 0) return same.FirstOrDefault(c => c.Group == column.Group) ?? same[0];
        foreach (var patterns in new[] { Fps, HotSpot, CpuTemp, GpuPower })
            if (patterns.Any(p => Regex.IsMatch(column.Name, p, RegexOptions.IgnoreCase)))
                return Find(other, column.Unit, patterns);
        return null;
    }

    public static List<LogEvent> Events(LogFile log)
    {
        var events = new List<LogEvent>();
        for (int i = 1; i < log.Times.Length; i++)
            if (log.Times[i] - log.Times[i - 1] > log.GapMs)
                events.Add(new LogEvent(LogEventKind.Pause, log.Times[i - 1], log.Times[i], (log.Times[i] - log.Times[i - 1]) / 1000.0));

        if (Find(log, "FPS", Fps) is { } fps) events.AddRange(FpsDrops(log.Times, fps.Values));
        if (!log.ClosedProperly) events.Add(new LogEvent(LogEventKind.Cut, log.Duration, log.Duration));
        return events.OrderBy(e => e.Time).ToList();
    }

    /// <summary>
    /// Bajada brusca: menos de la mitad de la mediana de los 20 valores anteriores.
    /// Las seguidas (menos de 10 s entre ellas) cuentan como una sola.
    /// </summary>
    private static List<LogEvent> FpsDrops(long[] times, float[] values)
    {
        const int window = 20;
        var drops = new List<LogEvent>();
        var recent = new Queue<float>();
        for (int i = 0; i < values.Length; i++)
        {
            float v = values[i];
            if (float.IsNaN(v) || v < 1) { recent.Clear(); continue; } // sin juego
            if (recent.Count >= window / 2)
            {
                double usual = recent.Order().ElementAt(recent.Count / 2);
                if (usual >= 30 && v < usual / 2)
                {
                    if (drops.Count > 0 && times[i] - drops[^1].End < 10_000)
                        drops[^1] = drops[^1] with { End = times[i], B = Math.Min(drops[^1].B, v) };
                    else drops.Add(new LogEvent(LogEventKind.FpsDrop, times[i], times[i], usual, v));
                }
            }
            recent.Enqueue(v);
            if (recent.Count > window) recent.Dequeue();
        }
        return drops;
    }
}
