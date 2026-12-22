using System.Collections.Generic;
using System.Linq;
using MandanHeat.Services;
using Xunit;

namespace MandanHeat.Tests;

public class ChartMathTests
{
    [Fact]
    public void Reducir_conserva_los_picos()
    {
        var pts = Enumerable.Range(0, 3600).Select(i => new ChartPoint(i * 1000L, i == 1777 ? 110 : 60)).ToList();
        var r = ChartMath.Decimate(pts, 0, 3_600_000, 300);
        Assert.True(r.Count <= 600);
        Assert.Contains(r, p => p.Value == 110);
    }

    [Fact]
    public void Reducir_conserva_huecos_y_orden()
    {
        var pts = Enumerable.Range(0, 1000)
            .Select(i => new ChartPoint(i * 1000L, i is >= 400 and < 500 ? double.NaN : i)).ToList();
        var r = ChartMath.Decimate(pts, 0, 1_000_000, 50);
        Assert.Contains(r, p => p.IsGap);
        Assert.Equal(r.OrderBy(p => p.Time).Select(p => p.Time), r.Select(p => p.Time));
    }

    [Fact]
    public void Pocos_puntos_no_se_tocan()
    {
        var pts = new List<ChartPoint> { new(0, 1), new(1000, 2) };
        Assert.Equal(pts, ChartMath.Decimate(pts, 0, 2000, 100));
    }

    [Fact]
    public void Porcentaje_siempre_de_0_a_100()
    {
        var s = ChartMath.Scale(3, 7, percent: true, minSpan: 0);
        Assert.Equal((0d, 100d), (s.Min, s.Max));
    }

    [Theory]
    [InlineData(61, 87, 10)]
    [InlineData(0, 0, 200)]
    [InlineData(1.05, 1.05, 0.05)]
    [InlineData(2487, 2487, 0)]
    public void Escala_contiene_los_datos_y_nunca_es_plana(double min, double max, double span)
    {
        var s = ChartMath.Scale(min, max, false, span);
        Assert.True(s.Min <= min && s.Max >= max && s.Max > s.Min && s.Step > 0);
        Assert.InRange((s.Max - s.Min) / s.Step, 1, 8);
        Assert.True(s.Min >= 0);
    }

    [Fact]
    public void Mas_cercano_ignora_huecos_y_puntos_lejanos()
    {
        var pts = new List<ChartPoint> { new(1000, 1), new(2000, double.NaN), new(9000, 3) };
        Assert.Equal(1, ChartMath.Nearest(pts, 1400, 1500)!.Value.Value);
        Assert.Null(ChartMath.Nearest(pts, 5000, 1500));
    }
}
