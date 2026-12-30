using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MandanHeat.Services;

/// <summary>
/// Servidor HTTP mínimo que comparte las métricas con otros programas de este PC. Solo escucha en 127.0.0.1.
/// GET /metrics → JSON. POST /window/toggle → mostrar u ocultar la ventana.
/// La orden exige la cabecera X-MandanHeat, que una página web no puede enviar sin permiso, y se comprueba
/// el Host para que ningún dominio externo apuntado a 127.0.0.1 pueda leer nada.
/// </summary>
public sealed class LiveDataServer : IDisposable
{
    public const int DefaultPort = 28765;
    public const string CommandHeader = "X-MandanHeat";
    private const int MaxHeaderBytes = 8192;
    private const int MaxConnections = 8;
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan ClientWindow = TimeSpan.FromSeconds(5);

    private readonly Func<string> _snapshot;
    private readonly Func<string, bool> _command;
    private readonly SemaphoreSlim _slots = new(MaxConnections);
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private long _lastRequest = -1;

    /// <param name="snapshot">Devuelve el último JSON.</param>
    /// <param name="command">Ejecuta una orden ("window/toggle"); false = no existe.</param>
    public LiveDataServer(Func<string> snapshot, Func<string, bool> command)
    {
        _snapshot = snapshot;
        _command = command;
    }

    public bool IsRunning => _listener != null;
    public int Port { get; private set; }

    /// <summary>true mientras algún programa esté pidiendo métricas: solo entonces hace falta leer sensores para él.</summary>
    public bool HasClient
    {
        get
        {
            long last = Interlocked.Read(ref _lastRequest);
            return IsRunning && last >= 0 && Environment.TickCount64 - last < ClientWindow.TotalMilliseconds;
        }
    }

    /// <summary>Un programa empieza a pedir métricas tras un rato sin nadie. Llega desde un hilo de fondo.</summary>
    public event Action? ClientArrived;

    public void Start(int port)
    {
        Stop();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start(MaxConnections);
        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        _ = AcceptAsync(listener, _cts.Token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        _listener?.Stop();
        _listener = null;
        Interlocked.Exchange(ref _lastRequest, -1);
    }

    public void Dispose() => Stop();

    private async Task AcceptAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (SocketException) when (!ct.IsCancellationRequested)
            {
                await Task.Delay(100, CancellationToken.None).ConfigureAwait(false); // el cliente se fue antes de aceptarlo
                continue;
            }
            catch
            {
                return;
            }

            if (!_slots.Wait(0)) { client.Dispose(); continue; }
            _ = Task.Run(async () =>
            {
                try { await ServeAsync(client, ct).ConfigureAwait(false); }
                catch { /* un cliente que falla no afecta a los demás */ }
                finally { client.Dispose(); _slots.Release(); }
            }, CancellationToken.None);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken ct)
    {
        client.NoDelay = true;
        var stream = client.GetStream();
        var buffer = new byte[MaxHeaderBytes];
        int length = 0;

        while (!ct.IsCancellationRequested)
        {
            int end;
            while ((end = HeaderEnd(buffer, length)) < 0)
            {
                if (length == buffer.Length) { await SendAsync(stream, 431, null, close: true, ct).ConfigureAwait(false); return; }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(IdleTimeout);
                int read = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token).ConfigureAwait(false);
                if (read == 0) return;
                length += read;
            }

            var head = Encoding.ASCII.GetString(buffer, 0, end);
            int used = end + 4;
            Buffer.BlockCopy(buffer, used, buffer, 0, length - used);
            length -= used;

            var (status, body, close) = Handle(head);
            await SendAsync(stream, status, body, close, ct).ConfigureAwait(false);
            if (close) return;
        }
    }

    private static int HeaderEnd(byte[] buffer, int length) =>
        buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8);

    private (int Status, string? Body, bool Close) Handle(string head)
    {
        var lines = head.Split("\r\n");
        var request = lines[0].Split(' ');
        if (request.Length != 3) return (400, null, true);

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0) headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        // Ninguna petición lleva cuerpo: si lo trae, se responde y se corta para no confundirlo con la siguiente.
        bool hasBody = headers.ContainsKey("Transfer-Encoding") ||
                       (headers.TryGetValue("Content-Length", out var len) && len != "0");
        bool close = hasBody || (headers.TryGetValue("Connection", out var c) && c.Equals("close", StringComparison.OrdinalIgnoreCase));

        if (!headers.TryGetValue("Host", out var host) || (host != $"127.0.0.1:{Port}" && host != $"localhost:{Port}"))
            return (403, null, true);

        var (method, path) = (request[0], request[1]);
        if (path == "/metrics")
        {
            if (method != "GET") return (405, null, close);
            bool wasIdle = !HasClient;
            Interlocked.Exchange(ref _lastRequest, Environment.TickCount64);
            if (wasIdle) ClientArrived?.Invoke();
            return (200, _snapshot(), close);
        }

        if (method != "POST") return (404, null, close);
        if (!headers.ContainsKey(CommandHeader) || headers.ContainsKey("Origin")) return (403, null, true);
        return _command(path.TrimStart('/')) ? (200, "{\"ok\":true}", close) : (404, null, close);
    }

    private static async Task SendAsync(Stream stream, int status, string? body, bool close, CancellationToken ct)
    {
        var reason = status switch
        {
            200 => "OK", 400 => "Bad Request", 403 => "Forbidden", 404 => "Not Found",
            405 => "Method Not Allowed", _ => "Request Header Fields Too Large",
        };
        var content = Encoding.UTF8.GetBytes(body ?? "");
        var head = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {content.Length}\r\n" +
            $"Cache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nConnection: {(close ? "close" : "keep-alive")}\r\n\r\n");
        var all = new byte[head.Length + content.Length];
        head.CopyTo(all, 0);
        content.CopyTo(all, head.Length);
        await stream.WriteAsync(all, ct).ConfigureAwait(false);
    }
}
