using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

public sealed class WorkshopEventHub : IAsyncDisposable
{
    private sealed class ClientConnection : IDisposable
    {
        public Guid Id { get; } = Guid.NewGuid();
        public WebSocket Socket { get; }
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public ClientConnection(WebSocket socket)
        {
            Socket = socket;
        }

        public void Dispose()
        {
            SendLock.Dispose();
        }
    }

    private readonly IClock _clock;
    private readonly TimeSpan _clockPeriod;
    private readonly ConcurrentDictionary<Guid, ClientConnection> _clients = new();
    private readonly CancellationTokenSource _cts = new();
    private Task? _clockLoopTask;
    private int _disposed;

    public WorkshopEventHub(IClock clock, TimeSpan? clockPeriod = null)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _clockPeriod = clockPeriod ?? TimeSpan.FromSeconds(1);
    }

    public void Start()
    {
        _clockLoopTask = Task.Run(() => RunClockLoopAsync(_cts.Token));
    }

    public async Task HandleClientAsync(WebSocket socket, CancellationToken requestAborted)
    {
        var conn = new ClientConnection(socket);
        _clients[conn.Id] = conn;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(requestAborted, _cts.Token);
        CancellationToken ct = linkedCts.Token;

        try
        {
            byte[] buffer = new byte[1024];
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                WebSocketReceiveResult result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown or client disconnect.
        }
        catch (WebSocketException)
        {
            // Client dropped connection abruptly.
        }
        finally
        {
            _clients.TryRemove(conn.Id, out _);
            await CloseQuietlyAsync(conn);
            conn.Dispose();
        }
    }

    public Task BroadcastOccupantMovedAsync(OccupantMovedEventMessage evt, CancellationToken ct = default)
    {
        byte[] payload = SerializeUtf8(evt);
        return BroadcastBytesAsync(payload, ct);
    }

    public Task BroadcastZonioStateAsync(ZonioStateEventMessage evt, CancellationToken ct = default)
    {
        byte[] payload = SerializeUtf8(evt);
        return BroadcastBytesAsync(payload, ct);
    }

    public Task BroadcastZonioUnitsDeltaAsync(ZonioUnitsDeltaEventMessage evt, CancellationToken ct = default)
    {
        byte[] payload = SerializeUtf8(evt);
        return BroadcastBytesAsync(payload, ct);
    }

    public Task BroadcastZonioUnitTelemetryAsync(ZonioUnitTelemetryEventMessage evt, CancellationToken ct = default)
    {
        byte[] payload = SerializeUtf8(evt);
        return BroadcastBytesAsync(payload, ct);
    }

    public Task BroadcastZonioRequestStatusAsync(ZonioRequestStatusEventMessage evt, CancellationToken ct = default)
    {
        byte[] payload = SerializeUtf8(evt);
        return BroadcastBytesAsync(payload, ct);
    }

    private async Task RunClockLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(_clockPeriod);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (_clients.IsEmpty)
                {
                    continue;
                }

                var msg = new ClockEventMessage
                {
                    protocol = WorkshopProtocol.Version,
                    type = "clock",
                    utc = WorkshopProtocol.FormatUtc(_clock.UtcNow),
                    source = _clock.Source ?? ""
                };
                byte[] payload = SerializeUtf8(msg);
                await BroadcastBytesAsync(payload, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private async Task BroadcastBytesAsync(byte[] payload, CancellationToken ct)
    {
        foreach (KeyValuePair<Guid, ClientConnection> kv in _clients)
        {
            ClientConnection conn = kv.Value;
            if (conn.Socket.State != WebSocketState.Open)
            {
                if (_clients.TryRemove(kv.Key, out ClientConnection? removed))
                {
                    removed.Dispose();
                }
                continue;
            }

            bool entered = false;
            try
            {
                await conn.SendLock.WaitAsync(ct);
                entered = true;
                if (conn.Socket.State == WebSocketState.Open)
                {
                    await conn.Socket.SendAsync(
                        new ArraySegment<byte>(payload),
                        WebSocketMessageType.Text,
                        endOfMessage: true,
                        cancellationToken: ct);
                }
            }
            catch
            {
                if (_clients.TryRemove(kv.Key, out ClientConnection? faulted))
                {
                    faulted.Dispose();
                }
            }
            finally
            {
                if (entered)
                {
                    try
                    {
                        conn.SendLock.Release();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Connection disposed concurrently on disconnect.
                    }
                }
            }
        }
    }

    private static async Task CloseQuietlyAsync(ClientConnection conn)
    {
        if (conn.Socket.State != WebSocketState.Open && conn.Socket.State != WebSocketState.CloseReceived)
        {
            return;
        }

        try
        {
            using var timeoutCts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));
            await conn.SendLock.WaitAsync(timeoutCts.Token);
            try
            {
                if (conn.Socket.State == WebSocketState.Open || conn.Socket.State == WebSocketState.CloseReceived)
                {
                    await conn.Socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closing", timeoutCts.Token);
                }
            }
            finally
            {
                conn.SendLock.Release();
            }
        }
        catch
        {
            conn.Socket.Abort();
        }
    }

    private static byte[] SerializeUtf8<T>(T message)
    {
        string json = JsonSerializer.Serialize(message, WorkshopProtocol.JsonOptions);
        return Encoding.UTF8.GetBytes(json);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        if (_clockLoopTask != null)
        {
            try
            {
                await _clockLoopTask;
            }
            catch (OperationCanceledException)
            {
            }
        }

        foreach (KeyValuePair<Guid, ClientConnection> kv in _clients)
        {
            if (_clients.TryRemove(kv.Key, out ClientConnection? conn))
            {
                await CloseQuietlyAsync(conn);
                conn.Dispose();
            }
        }

        _cts.Dispose();
    }
}
