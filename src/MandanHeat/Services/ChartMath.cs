using System;
using System.Collections.Generic;

namespace MandanHeat.Services;

public readonly record struct AxisScale(double Min, double Max, double Step);

/// <summary>Cálculos de las gráficas, sin dependencias de la interfaz.</summary>
public static class ChartMath
{
    /// <summary>
    /// Reduce los puntos a mínimo y máximo por tramo: un pico de un segundo se sigue viendo en la vista de una hora.
    /// </summary>
    public static List<ChartPoint> Decimate(List<ChartPoint> points, long from, long to, int buckets)
    {
        if (buckets < 1 || to <= from || points.Count <= buckets * 2) return points;

        var result = new List<ChartPoint>(buckets * 2);
        double width = (double)(to - from) / buckets;
        int i = 0;
        while (i < points.Count)
        {
            long bucket = (long)((points[i].Time - from) / width);
            ChartPoint? lo = null, hi = null;
            var first = points[i];
            for (; i < points.Count && (long)((points[i].Time - from) / width) == bucket; i++)
            {
                var p = points[i];
                if (p.IsGap) continue;
                if (lo is not { } l || p.Value < l.Value) lo = p;
                if (hi is not { } h || p.Value > h.Value) hi = p;
            }
            if (lo is not { } a || hi is not { } b) { result.Add(first); continue; } // tramo entero sin datos
            if (a.Time > b.Time) (a, b) = (b, a);
            result.Add(a);
            if (b.Time != a.Time) result.Add(b);
        }
        return result;
    }

    /// <summary>Escala con marcas redondas que contiene los datos. Los porcentajes van siempre de 0 a 100.</summary>
    public static AxisScale Scale(double min, double max, bool percent, double minSpan)
    {
        if (percent) return new AxisScale(0, Math.Max(100, max), 25);

        double span = Math.Max(max - min, Math.Max(minSpan, Math.Max(Math.Abs(max) * 0.02, 1e-3)));
        double center = (min + max) / 2;
        double lo = center - span / 2, hi = center + span / 2;
        if (min >= 0 && lo < 0) { lo = 0; hi = Math.Max(span, max); }

        double raw = span / 3;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        double n = raw / magnitude;
        double step = (n <= 1 ? 1 : n <= 2 ? 2 : n <= 5 ? 5 : 10) * magnitude;
        // El margen evita que un error de redondeo añada una marca de más.
        return new AxisScale(Math.Floor(lo / step + 1e-9) * step, Math.Ceiling(hi / step - 1e-9) * step, step);
    }

    /// <summary>Punto con valor más cercano a <paramref name="time"/>, o null si no hay ninguno a esa distancia.</summary>
    public static ChartPoint? Nearest(List<ChartPoint> points, long time, long maxDistance)
    {
        ChartPoint? best = null;
        long bestDistance = maxDistance;
        foreach (var p in points)
        {
            if (p.Time - time > maxDistance) break;
            long d = Math.Abs(p.Time - time);
            if (p.IsGap || d > bestDistance) continue;
            best = p;
            bestDistance = d;
        }
        return best;
    }
}
