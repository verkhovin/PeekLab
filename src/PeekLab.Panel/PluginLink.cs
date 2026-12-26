using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using PeekLab.Domain;

namespace PeekLab.Panel;

/// <summary>The backend's end of the live link. The newest connection counts.</summary>
public sealed class PluginLink(LiveFeed live, RatingStore ratings, ResultStore results, ILogger<PluginLink> log)
{
    private static readonly TimeSpan ReplyLimit = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, TaskCompletionSource<string?>> _waiting = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly Lock _lock = new();
    private WebSocket? _socket;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The secret of the server that runs now. It is new for each start, so that a server left over from
    /// an earlier backend cannot connect. That server then stops by itself.
    /// </summary>
    public string? Key { get; private set; }
    /// <summary>What the plugin said last, or null when it is not connected.</summary>
    public GameState? State { get; private set; }
    /// <summary>Why the plugin was turned away, or null.</summary>
    public string? Refused { get; private set; }
    /// <summary>Completes at the next change of <see cref="State"/> or <see cref="Refused"/>.</summary>
    public Task Changed { get { lock (_lock) return _changed.Task; } }
    /// <summary>Makes the content for a new connection.</summary>
    public Func<PluginContent>? Content { get; set; }

    public async Task Handle(HttpContext http)
    {
        if (!http.WebSockets.IsWebSocketRequest) { http.Response.StatusCode = 400; return; }
        if (http.Request.Headers[Link.VersionHeader] != $"{Link.Version}")
        {
            Set(null, "The plugin on the server does not fit this version of PeekLab. Run scripts/deploy.ps1.");
            http.Response.StatusCode = 400;
            return;
        }
        using var socket = await http.WebSockets.AcceptWebSocketAsync();
        lock (_lock) _socket = socket;
        log.LogInformation("The plugin connected");
        try
        {
            await SendContent();
            if (ratings.ForPlugin() is { } known) await Send(new(Ratings: known));
            while (await socket.ReadMessage<FromPlugin>(http.RequestAborted) is { } message)
            {
                if (_socket != socket) return;
                if (message.State is { } state) Set(state, null);
                if (message.Reply is { } reply && _waiting.TryRemove(reply.Id, out var waiting)) waiting.TrySetResult(reply.Error);
                if (message.Rep is not { } rep) continue;
                live.Rep(rep);
                results.Record(rep);
                if (rep.Rating is not null) ratings.Record(rep.Mode, rep.Rating);
                live.Changed();
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or JsonException or InvalidDataException)
        {
            log.LogInformation("The link ended: {Reason}", e.Message);
        }
        finally
        {
            var mine = false;
            lock (_lock) if (_socket == socket) (_socket, mine) = (null, true);
            if (mine) Set(null, null);
        }
    }

    /// <summary>Carries out a command in the game. Returns what to tell the player when it did not work.</summary>
    public async Task<string?> Run(PanelAction action, PracticeRequest? start = null, string? name = null, string? value = null, int? times = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var reply = _waiting[id] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            if (!await Send(new(Command: new(id, action, start, name, value, times)))) return "The server is not ready yet.";
            return await reply.Task.WaitAsync(ReplyLimit);
        }
        catch (TimeoutException) { return "The server did not answer in time."; }
        finally { _waiting.TryRemove(id, out _); }
    }

    public async Task SendContent()
    {
        if (Content is not null) await Send(new(Content: Content()));
    }

    /// <summary>Lets a new server connect.</summary>
    public string Open()
    {
        Set(null, null);
        return Key = Secrets.NewKey();
    }

    /// <summary>Forgets a server that has stopped.</summary>
    public void Drop()
    {
        Key = null;
        lock (_lock) { _socket?.Abort(); _socket = null; }
        Set(null, null);
    }

    private async Task<bool> Send(ToPlugin message)
    {
        if (_socket is not { State: WebSocketState.Open } socket) return false;
        await _sending.WaitAsync();
        try
        {
            await socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Link.Json), WebSocketMessageType.Text, true, CancellationToken.None);
            return true;
        }
        catch (Exception e) when (e is WebSocketException or ObjectDisposedException or InvalidOperationException) { return false; }
        finally { _sending.Release(); }
    }

    private void Set(GameState? state, string? refused)
    {
        TaskCompletionSource before;
        lock (_lock)
        {
            (State, Refused) = (state, refused);
            (before, _changed) = (_changed, new(TaskCreationOptions.RunContinuationsAsynchronously));
        }
        before.SetResult();
        live.Changed();
    }
}
