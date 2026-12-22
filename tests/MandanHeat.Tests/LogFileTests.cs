using System;
using System.IO;
using System.Linq;
using System.Text;
using MandanHeat.Services;
using Xunit;

namespace MandanHeat.Tests;

public class LogFileTests
{
    private static LogFile Parse(string text, bool summary = true) => LogFile.Parse(new StringReader(text), "x.csv", summary);

    private const string Own = "Date,Time,CPU (Tctl/Tdie) [°C],GPU (TGP) [W],FPS [FPS],Frametime [ms],FPS 1% low [FPS],Juego\n";

    [Fact]
    public void Lee_un_registro_de_MandanHeat()
    {
        var log = Parse(Own + "18.12.2026,20:36:57.619,68.5,100,120.5,8.3,,\"a,b.exe\"\n18.12.2026,20:36:58.619,70,,,,,\n");
        Assert.Equal(new DateTime(2026, 12, 18, 20, 36, 57, 619), log.Start);
        Assert.Equal(new long[] { 0, 1000 }, log.Times);
        Assert.Equal(new[] { "CPU (Tctl/Tdie)", "GPU (TGP)", "FPS", "Frametime" }, log.Columns.Select(c => c.Name));
        Assert.Equal("°C", log.Columns[0].Unit);
        Assert.Equal(70, log.Columns[0].Values[1]);
        Assert.True(float.IsNaN(log.Columns[1].Values[1]));
        Assert.True(log.ClosedProperly);
        Assert.False(Parse(Own + "18.12.2026,20:36:57.619,1,,,,,\n18.12.2026,20:36:58.619,1,,,,,\n", summary: false).ClosedProperly);
    }

    [Fact]
    public void Lee_HWiNFO_con_pie_columnas_de_texto_y_medianoche()
    {
        var log = Parse("Date,Time,\"CPU (Tctl/Tdie) [°C]\",\"PROCHOT [Yes/No]\",\n9.11.2026,23:59:59.500,76.5,No,\n10.11.2026,0:0:1.500,77,No,\n" +
                        "Date,Time,\"CPU (Tctl/Tdie) [°C]\",\"PROCHOT [Yes/No]\",\n,,CPU [#0]: Ryzen,CPU [#0]: Ryzen,\n", summary: false);
        Assert.Equal("CPU [#0]: Ryzen", Assert.Single(log.Columns).Group);
        Assert.Equal(2, log.Times.Length);
        Assert.InRange(log.Times[1], 1000, 2500);
        Assert.True(log.ClosedProperly);
    }

    [Fact]
    public void Lee_el_formato_de_Excel_en_espanol()
    {
        var log = Parse(Own.Replace(',', ';') + "18.12.2026;20:36:57.619;68,5;100;;;;\n18.12.2026;20:36:58.619;70;100;;;;\n");
        Assert.Equal(68.5f, log.Columns[0].Values[0]);
    }

    [Fact]
    public void Un_registro_cortado_a_media_linea_se_abre()
    {
        var log = Parse(Own + "18.12.2026,20:36:57.619,68,100,,,,\n18.12.2026,20:36:58.619,69,100,,,,\n18.12.2026,20:36:5", summary: false);
        Assert.Equal(2, log.Times.Length);
        Assert.Equal(LogEventKind.Cut, Assert.Single(LogAnalysis.Events(log)).Kind);

        log = Parse(Own + "18.12.2026,20:36:57.619,68,100,,,,\n18.12.2026,20:36:58.619,69,1", summary: false);
        Assert.Equal(69, log.Columns[0].Values[1]);
        Assert.True(float.IsNaN(log.Columns[1].Values[1]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nombre,precio\n1,2\n")]
    [InlineData("Date,Time,A [W]\n")]
    public void Un_archivo_que_no_es_un_registro_da_un_error_claro(string text) =>
        Assert.Throws<FormatException>(() => Parse(text));

    [Fact]
    public void El_tiempo_avanza_aunque_se_atrase_el_reloj()
    {
        var log = Parse(Own + "25.10.2026,2:59:59.000,1,,,,,\n25.10.2026,2:0:0.000,2,,,,,\n25.10.2026,2:0:1.000,3,,,,,\n");
        Assert.Equal(new long[] { 0, 1000, 2000 }, log.Times);
    }

    [Fact]
    public void Encuentra_pausas_y_caidas_de_FPS()
    {
        var sb = new StringBuilder(Own);
        var t = new DateTime(2026, 12, 18, 20, 0, 0);
        for (int i = 0; i < 100; i++)
        {
            if (i == 70) t = t.AddSeconds(17);
            int fps = i is 40 or 41 ? 25 : 140;
            sb.Append(t.ToString("dd.MM.yyyy,HH:mm:ss.fff")).Append($",60,300,{fps},7,,x.exe\n");
            t = t.AddSeconds(1);
        }
        var events = LogAnalysis.Events(Parse(sb.ToString()));
        Assert.Equal(new[] { LogEventKind.FpsDrop, LogEventKind.Pause }, events.Select(e => e.Kind));
        Assert.Equal((140d, 25d), (events[0].A, events[0].B));
        Assert.Equal(18, events[1].A);
        Assert.Contains(Parse(sb.ToString()).Points(Parse(sb.ToString()).Columns[0]), p => p.IsGap);
    }

    [Fact]
    public void Empareja_columnas_entre_MandanHeat_y_HWiNFO()
    {
        const string rows = "\n1.1.2026,0:0:1.000,1,2\n1.1.2026,0:0:2.000,1,2\n";
        var hw = Parse("Date,Time,\"Total Board Power (TBP) [W]\",\"Temperatura de punto caliente de GPU [°C]\"" + rows);
        var own = Parse("Date,Time,GPU punto caliente [°C],GPU (TGP) [W]" + rows);
        Assert.Equal(2, LogAnalysis.MainColumns(hw).Count);
        Assert.Equal("Temperatura de punto caliente de GPU", LogAnalysis.Match(hw, own.Columns[0])!.Name);
        Assert.Equal("Total Board Power (TBP)", LogAnalysis.Match(hw, own.Columns[1])!.Name);
    }
}
