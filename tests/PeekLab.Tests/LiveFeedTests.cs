using Microsoft.AspNetCore.Http;
using PeekLab.Panel;
using Xunit;

namespace PeekLab.Tests;

public class LiveFeedTests
{
    [Fact]
    public async Task The_page_always_ends_with_the_newest_state()
    {
        var value = "none";
        using var started = new ManualResetEventSlim();
        using var overtaken = new ManualResetEventSlim();
        var feed = new LiveFeed { State = () => new { value } };
        using var close = new CancellationTokenSource();
        var body = new MemoryStream();
        var page = feed.Handle(new DefaultHttpContext { Response = { Body = body } }, close.Token);

        // The first change is slow, and a second one comes while its state is being made.
        feed.State = () =>
        {
            var now = value;
            if (now == "starting") { started.Set(); overtaken.Wait(500); }
            return new { value = now };
        };
        value = "starting";
        var slow = Task.Run(feed.Changed);
        started.Wait();
        value = "ready";
        await Task.Run(() => { feed.Changed(); overtaken.Set(); });
        await slow;
        await Task.Delay(100);
        await close.CancelAsync();
        await page;

        var events = System.Text.Encoding.UTF8.GetString(body.ToArray()).Split("\n\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Contains("ready", events[^1]);
    }
}
