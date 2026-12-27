using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using PeekLab.Domain;

namespace PeekLab.Panel;

/// <summary>Sends every change to every open page, as server-sent events.</summary>
public sealed class LiveFeed
{
    private readonly ConcurrentDictionary<Channel<string>, bool> _pages = new();
    private readonly Lock _order = new();

    /// <summary>Whether somebody has PeekLab open in a browser.</summary>
    public bool HasPages => !_pages.IsEmpty;

    /// <summary>Makes the full current state.</summary>
    public Func<object>? State { get; set; }

    /// <summary>
    /// Changes can come from several threads at once. One at a time, so that a state that was made earlier is never sent
    /// after a newer one. The page would keep showing it.
    /// </summary>
    public void Changed()
    {
        lock (_order) Send("state", State?.Invoke());
    }
    public void LibraryChanged() => Send("library", true);
    public void Rep(RepReport rep) => Send("rep", rep);

    private void Send(string name, object? data)
    {
        if (data is null || _pages.IsEmpty) return;
        var text = Format(name, data);
        foreach (var page in _pages.Keys) page.Writer.TryWrite(text);
    }

    private static string Format(string name, object data) => $"event: {name}\ndata: {JsonSerializer.Serialize(data, Link.Json)}\n\n";

    public async Task Handle(HttpContext http, CancellationToken closing)
    {
        // A page that stops reading loses old events, not our memory. The full state follows at the next change.
        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropOldest });
        using var end = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, closing);
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-store";
        _pages[channel] = true;
        try
        {
            if (State is not null) await http.Response.WriteAsync(Format("state", State()), end.Token);
            await http.Response.Body.FlushAsync(end.Token);
            await foreach (var text in channel.Reader.ReadAllAsync(end.Token))
            {
                await http.Response.WriteAsync(text, end.Token);
                await http.Response.Body.FlushAsync(end.Token);
            }
        }
        catch (OperationCanceledException) { }
        finally { _pages.TryRemove(channel, out _); }
    }
}
