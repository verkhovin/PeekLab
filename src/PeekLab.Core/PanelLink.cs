using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using PeekLab.Domain;

namespace PeekLab.Core;

/// <summary>
/// The live link to the backend that started this server. It works on its own threads, and the plugin
/// picks up messages in its tick. Without a backend there is no link, and chat commands still work.
/// </summary>
internal sealed class PanelLink : IDisposable
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(1);

    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentQueue<ToPlugin> _in = new();
    private readonly Uri _url;
    private readonly string _key;
    private Channel<FromPlugin>? _out;
    private long _lostAt = Environment.TickCount64;
    private int _connections;

    private PanelLink(Uri url, string key)
    {
        (_url, _key) = (url, key);
        _ = Task.Run(Run);
    }

    public static PanelLink? FromEnvironment() =>
        Uri.TryCreate(Environment.GetEnvironmentVariable(Link.UrlVariable), UriKind.Absolute, out var url)
        && Environment.GetEnvironmentVariable(Link.KeyVariable) is { Length: > 0 } key ? new(url, key) : null;

    /// <summary>Goes up with every new connection, which knows nothing about us yet.</summary>
    public int Connections => Volatile.Read(ref _connections);

    /// <summary>How long the backend has been gone.</summary>
    public TimeSpan LostFor => Volatile.Read(ref _lostAt) is > 0 and var at ? TimeSpan.FromMilliseconds(Environment.TickCount64 - at) : TimeSpan.Zero;

    public bool TryRead(out ToPlugin message) => _in.TryDequeue(out message!);

    public void Send(FromPlugin message) => Volatile.Read(ref _out)?.Writer.TryWrite(message);

    public void Dispose() => _stop.Cancel();

    private async Task Run()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { await Talk(); }
            // The backend may be starting, stopping or gone. The plugin decides what to do when it stays away.
            catch (Exception) { }
            Volatile.Write(ref _out, null);
            Interlocked.CompareExchange(ref _lostAt, Environment.TickCount64, 0);
            try { await Task.Delay(Retry, _stop.Token); } catch (OperationCanceledException) { }
        }
    }

    private async Task Talk()
    {
        using var socket = new ClientWebSocket();
        using var end = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        socket.Options.SetRequestHeader("Authorization", $"Bearer {_key}");
        socket.Options.SetRequestHeader(Link.VersionHeader, $"{Link.Version}");
        await socket.ConnectAsync(_url, end.Token);

        var messages = Channel.CreateUnbounded<FromPlugin>();
        Volatile.Write(ref _out, messages);
        Volatile.Write(ref _lostAt, 0);
        Interlocked.Increment(ref _connections);
        var sending = Task.Run(async () =>
        {
            await foreach (var message in messages.Reader.ReadAllAsync(end.Token))
                await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Link.Json), WebSocketMessageType.Text, true, end.Token);
        });
        try
        {
            while (await socket.ReadMessage<ToPlugin>(end.Token) is { } message) _in.Enqueue(message);
        }
        finally
        {
            await end.CancelAsync();
            try { await sending; } catch (Exception) { }
        }
    }
}
