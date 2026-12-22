using System;
using System.Collections.Generic;

namespace MandanHeat.Services;

/// <summary>Muestra de una gráfica. <c>Time</c> en ms de <see cref="Environment.TickCount64"/>; un valor NaN es un hueco.</summary>
public readonly record struct ChartPoint(long Time, double Value)
{
    public bool IsGap => double.IsNaN(Value);
}

/// <summary>
/// Historial en memoria de la última hora: un anillo con eje de tiempo común a todos los sensores.
/// Lo que no se lee en un ciclo queda como hueco, nunca con el valor anterior.
/// </summary>
public sealed class SensorHistory(int capacity = 4000)
{
    /// <summary>Separación a partir de la cual se corta la línea (ventana oculta sin lecturas, suspensión del PC…).</summary>
    public const long GapMs = 10_000;
    private const long SampleMs = 900; // una por segundo, con margen para la imprecisión del temporizador

    private readonly long[] _times = new long[capacity];
    private readonly Dictionary<string, float[]> _values = new();
    private int _next, _count;

    public bool IsDue(long now) => _count == 0 || now - _times[(_next - 1 + capacity) % capacity] >= SampleMs;

    public void Record(long now, IEnumerable<(string Id, float? Value)> values)
    {
        foreach (var ring in _values.Values) ring[_next] = float.NaN;
        foreach (var (id, value) in values)
        {
            if (!_values.TryGetValue(id, out var ring))
            {
                ring = new float[capacity];
                Array.Fill(ring, float.NaN);
                _values[id] = ring;
            }
            ring[_next] = value ?? float.NaN;
        }
        _times[_next] = now;
        _next = (_next + 1) % capacity;
        if (_count < capacity) _count++;
    }

    /// <summary>Muestras desde <paramref name="from"/>, en orden, con un hueco donde hubo una pausa larga.</summary>
    public List<ChartPoint> Get(string id, long from)
    {
        var result = new List<ChartPoint>();
        if (!_values.TryGetValue(id, out var ring)) return result;

        // Se busca hacia atrás para no recorrer toda la hora cuando solo se piden los últimos segundos.
        int n = 0;
        while (n < _count && _times[Index(_count - 1 - n)] >= from) n++;
        for (int i = _count - n; i < _count; i++)
        {
            int k = Index(i);
            if (result.Count > 0 && _times[k] - result[^1].Time > GapMs)
                result.Add(new ChartPoint(result[^1].Time + 1, double.NaN));
            result.Add(new ChartPoint(_times[k], ring[k]));
        }
        return result;
    }

    /// <summary>Posición en el anillo de la muestra <paramref name="i"/> (0 = la más antigua).</summary>
    private int Index(int i) => (_next - _count + i + capacity) % capacity;
}
