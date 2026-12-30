using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using MandanHeat.Services;
using Xunit;

namespace MandanHeat.Tests;

public class LiveDataServerTests
{
    /// <summary>Envía el texto tal cual y devuelve la respuesta completa.</summary>
    private static string Send(int port, string request)
    {
        using var client = new TcpClient();
        client.Connect("127.0.0.1", port);
        client.ReceiveTimeout = 5000;
        var stream = client.GetStream();
        stream.Write(Encoding.ASCII.GetBytes(request));
        var sb = new StringBuilder();
        var buffer = new byte[4096];
        int n;
        while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) sb.Append(Encoding.UTF8.GetString(buffer, 0, n));
        return sb.ToString();
    }

    private static string Request(int port, string line, string extra = "", string? host = null) =>
        $"{line} HTTP/1.1\r\nHost: {host ?? $"127.0.0.1:{port}"}\r\nConnection: close\r\n{extra}\r\n";

    private static LiveDataServer Start(List<string>? commands = null)
    {
        var server = new LiveDataServer(() => "{\"a\":1}", c => { commands?.Add(c); return c == "window/toggle"; });
        server.Start(0);
        return server;
    }

    [Fact]
    public void Devuelve_las_metricas()
    {
        using var s = Start();
        var r = Send(s.Port, Request(s.Port, "GET /metrics"));
        Assert.StartsWith("HTTP/1.1 200", r);
        Assert.EndsWith("{\"a\":1}", r);
    }

    [Fact]
    public void Atiende_varias_peticiones_en_la_misma_conexion()
    {
        using var s = Start();
        var r = Send(s.Port, $"GET /metrics HTTP/1.1\r\nHost: localhost:{s.Port}\r\n\r\n" + Request(s.Port, "GET /metrics"));
        Assert.Equal(3, r.Split("HTTP/1.1 200").Length);
    }

    [Fact]
    public void Solo_hay_cliente_despues_de_pedir_metricas_y_avisa_una_vez()
    {
        using var s = Start();
        int arrived = 0;
        s.ClientArrived += () => Interlocked.Increment(ref arrived);
        Assert.False(s.HasClient);
        Send(s.Port, Request(s.Port, "GET /metrics"));
        Send(s.Port, Request(s.Port, "GET /metrics"));
        Assert.True(s.HasClient);
        Assert.Equal(1, arrived);
        s.Stop();
        Assert.False(s.HasClient);
    }

    [Fact]
    public void Una_orden_necesita_la_cabecera()
    {
        var commands = new List<string>();
        using var s = Start(commands);
        Assert.StartsWith("HTTP/1.1 403", Send(s.Port, Request(s.Port, "POST /window/toggle")));
        Assert.StartsWith("HTTP/1.1 403", Send(s.Port, Request(s.Port, "POST /window/toggle", "X-MandanHeat: 1\r\nOrigin: https://ejemplo.com\r\n")));
        Assert.Empty(commands);
        Assert.StartsWith("HTTP/1.1 200", Send(s.Port, Request(s.Port, "POST /window/toggle", "X-MandanHeat: 1\r\n")));
        Assert.Equal(new[] { "window/toggle" }, commands);
    }

    [Fact]
    public void Una_orden_por_GET_o_desconocida_no_hace_nada()
    {
        var commands = new List<string>();
        using var s = Start(commands);
        Assert.StartsWith("HTTP/1.1 404", Send(s.Port, Request(s.Port, "GET /window/toggle", "X-MandanHeat: 1\r\n")));
        Assert.Empty(commands);
        Assert.StartsWith("HTTP/1.1 404", Send(s.Port, Request(s.Port, "POST /otra", "X-MandanHeat: 1\r\n")));
    }

    [Fact]
    public void Rechaza_otro_dominio_que_apunte_a_este_PC()
    {
        using var s = Start();
        Assert.StartsWith("HTTP/1.1 403", Send(s.Port, Request(s.Port, "GET /metrics", host: $"malo.com:{s.Port}")));
        Assert.False(s.HasClient);
    }

    [Fact]
    public void Rechaza_cabeceras_enormes_y_sigue_funcionando()
    {
        using var s = Start();
        Assert.StartsWith("HTTP/1.1 431", Send(s.Port, "GET /metrics HTTP/1.1\r\nX: " + new string('a', 8192 - 26)));
        Assert.StartsWith("HTTP/1.1 200", Send(s.Port, Request(s.Port, "GET /metrics")));
    }

    [Fact]
    public void El_JSON_no_lleva_NaN_y_redondea()
    {
        var json = new LiveSnapshot("MandanHeat", "1.0", 5,
            new LiveCpu(LiveSnapshot.Num(61.26), LiveSnapshot.Num(double.NaN), null),
            new LiveGpu(null, null, null, null, null), new LiveLiquid(null, null, new[] { 900.0 }),
            new LiveRam(null, null, null), new[] { new LiveDisk("D", 40, 71) },
            new LiveFps(144, null, LiveSnapshot.Num(double.PositiveInfinity), "Juego")).ToJson();
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(61.3, root.GetProperty("cpu").GetProperty("temp").GetDouble());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("cpu").GetProperty("load").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("fps").GetProperty("low1").ValueKind);
        Assert.Equal(900.0, root.GetProperty("liquid").GetProperty("radiatorFans")[0].GetDouble());
    }
}
