using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MandanHeat.Services;

public sealed record LiveCpu(double? Temp, double? Load, double? Power);
public sealed record LiveGpu(double? Temp, double? HotSpot, double? Load, double? Power, double? Fan);
public sealed record LiveLiquid(double? Temp, double? Pump, IReadOnlyList<double> RadiatorFans);
public sealed record LiveRam(double? Load, double? UsedGb, double? TotalGb);
public sealed record LiveDisk(string Name, double? Temp, double? Used);
public sealed record LiveFps(double Value, double? FrameTime, double? Low1, string Game);

/// <summary>Lo que se comparte con otros programas del PC (por ejemplo, los botones de un Stream Deck).</summary>
public sealed record LiveSnapshot(
    string App, string Version, long Time,
    LiveCpu Cpu, LiveGpu Gpu, LiveLiquid Liquid, LiveRam Ram,
    IReadOnlyList<LiveDisk> Disks, LiveFps? Fps)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public string ToJson() => JsonSerializer.Serialize(this, Options);

    /// <summary>Redondea a un decimal; sin lectura, NaN o infinito → null (JSON no los admite).</summary>
    public static double? Num(double? v) => v is { } x && double.IsFinite(x) ? Math.Round(x, 1) : null;
}
