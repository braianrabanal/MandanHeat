using System.Collections.Generic;
using System.Linq;
using MandanHeat.Services;
using Xunit;

namespace MandanHeat.Tests;

public class SensorHistoryTests
{
    private static (string, float?)[] V(params (string, float?)[] v) => v;

    [Fact]
    public void Devuelve_lo_grabado_en_orden()
    {
        var h = new SensorHistory();
        h.Record(1000, V(("a", 1)));
        h.Record(2000, V(("a", 2)));
        Assert.Equal(new[] { new ChartPoint(1000, 1), new ChartPoint(2000, 2) }, h.Get("a", 0));
    }

    [Fact]
    public void Un_sensor_no_leido_deja_hueco()
    {
        var h = new SensorHistory();
        h.Record(1000, V(("a", 1), ("b", 5)));
        h.Record(2000, V(("a", 2)));
        h.Record(3000, V(("a", 3), ("b", 6)));
        Assert.Equal(new[] { false, true, false }, h.Get("b", 0).Select(p => p.IsGap));
    }

    [Fact]
    public void Un_sensor_nuevo_no_tiene_valores_anteriores()
    {
        var h = new SensorHistory();
        h.Record(1000, V(("a", 1)));
        h.Record(2000, V(("b", 7)));
        Assert.True(h.Get("b", 0)[0].IsGap);
        Assert.Equal(7, h.Get("b", 0)[1].Value);
    }

    [Fact]
    public void Una_pausa_larga_corta_la_linea()
    {
        var h = new SensorHistory();
        h.Record(1000, V(("a", 1)));
        h.Record(500_000, V(("a", 2)));
        var p = h.Get("a", 0);
        Assert.Equal(3, p.Count);
        Assert.True(p[1].IsGap);
    }

    [Fact]
    public void Al_llenarse_descarta_lo_mas_antiguo()
    {
        var h = new SensorHistory(capacity: 3);
        for (int i = 1; i <= 5; i++) h.Record(i * 1000, V(("a", i)));
        Assert.Equal(new double[] { 3, 4, 5 }, h.Get("a", 0).Select(p => p.Value));
    }

    [Fact]
    public void Un_hueco_no_recupera_valores_viejos_tras_dar_la_vuelta()
    {
        var h = new SensorHistory(capacity: 2);
        h.Record(1000, V(("a", 1), ("b", 9)));
        h.Record(2000, V(("a", 2)));
        h.Record(3000, V(("a", 3)));
        Assert.All(h.Get("b", 0), p => Assert.True(p.IsGap));
    }

    [Fact]
    public void Filtra_por_tiempo_y_desconocido_es_vacio()
    {
        var h = new SensorHistory();
        for (int i = 1; i <= 5; i++) h.Record(i * 1000, V(("a", i)));
        Assert.Equal(new double[] { 4, 5 }, h.Get("a", 4000).Select(p => p.Value));
        Assert.Empty(h.Get("x", 0));
    }

    [Fact]
    public void Una_muestra_por_segundo()
    {
        var h = new SensorHistory();
        Assert.True(h.IsDue(100));
        h.Record(100, V(("a", 1)));
        Assert.False(h.IsDue(600));
        Assert.True(h.IsDue(1100));
    }

    [Fact]
    public void Guarda_una_hora_completa()
    {
        var h = new SensorHistory();
        for (int i = 0; i <= 3700; i++) h.Record(i * 1000L, V(("a", i)));
        Assert.True(h.Get("a", 100_000)[0].Time <= 100_000);
    }
}
