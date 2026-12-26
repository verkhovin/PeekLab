using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.FileProviders;
using PeekLab.Domain;
using PeekLab.Panel;
using PeekLab.Panel.Maps;

var options = new ConfigurationBuilder().AddCommandLine(args).Build().Get<PanelOptions>() ?? new();
var secrets = Secrets.LoadOrCreate(options.DataDir);
var page = $"http://127.0.0.1:{options.Port}{RequestGuard.LoginPath}?key={secrets.PageKey}";

// A second start only opens the page of the first one.
if (await IsRunning(options.Port))
{
    Console.WriteLine("PeekLab is already running. Opening its page.");
    if (options.OpenBrowser) Open(page);
    return;
}

var app = PanelApp.Build(options, secrets);
try { await app.StartAsync(); }
catch (IOException e)
{
    Console.Error.WriteLine($"PeekLab cannot use port {options.Port}: {e.Message}");
    Environment.ExitCode = 1;
    return;
}
Console.WriteLine();
Console.WriteLine($"  PeekLab is running: http://127.0.0.1:{options.Port}");
Console.WriteLine("  Keep this window open while you play. Closing it also stops the CS2 server.");
Console.WriteLine();
if (options.OpenBrowser) Open(page);
// Closing the window. Windows ends this program as soon as the handler returns.
using var closed = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ => app.StopAsync(TimeSpan.FromSeconds(4)).Wait());
await app.WaitForShutdownAsync();

static async Task<bool> IsRunning(int port)
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
    try { return await http.GetStringAsync($"http://127.0.0.1:{port}{RequestGuard.PingPath}") == "peeklab"; }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }
}

static void Open(string url)
{
    try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
    catch (Exception e) { Console.WriteLine($"Could not open the browser: {e.Message}\nOpen this address yourself: {url}"); }
}

public static class PanelApp
{
    private const int MaxBody = 8 * 1024 * 1024;

    /// <param name="launcher">Replaced in tests.</param>
    public static WebApplication Build(PanelOptions options, Secrets secrets, IGameLauncher? launcher = null)
    {
        // No configuration files or variables, so that nothing can make it listen somewhere else.
        var builder = WebApplication.CreateEmptyBuilder(new() { ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseKestrelCore().ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, options.Port);
            k.Limits.MaxRequestBodySize = MaxBody;
            k.AddServerHeader = false;
        });
        builder.Logging.AddSimpleConsole(c => { c.SingleLine = true; c.TimestampFormat = "HH:mm:ss "; })
            .SetMinimumLevel(LogLevel.Information).AddFilter("Microsoft", LogLevel.Warning);
        builder.Services.AddRoutingCore();
        builder.Services.ConfigureHttpJsonOptions(j =>
        {
            foreach (var converter in Link.Json.Converters) j.SerializerOptions.Converters.Add(converter);
        });
        builder.Services.Configure<HostOptions>(h => h.ShutdownTimeout = TimeSpan.FromSeconds(4));
        builder.Services.AddSingleton(options).AddSingleton(secrets).AddSingleton<LiveFeed>().AddSingleton<RatingStore>().AddSingleton<ResultStore>().AddSingleton<PluginLink>()
            .AddSingleton<GameServer>().AddSingleton<IContentStore, FileContentStore>().AddSingleton<LibraryService>()
            .AddSingleton<EditorService>().AddSingleton<MapLibrary>();
        if (launcher is null) builder.Services.AddSingleton<IGameLauncher, Cs2Launcher>();
        else builder.Services.AddSingleton(launcher);

        var app = builder.Build();
        app.UseRequestGuard(secrets);
        app.UseWebSockets();
        if (Directory.Exists(options.WebDir))
        {
            var files = new PhysicalFileProvider(Path.GetFullPath(options.WebDir));
            app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = files,
                // Built files have a new name for each version, the page itself does not.
                OnPrepareResponse = f => f.Context.Response.Headers.CacheControl = f.File.Name == "index.html" ? "no-cache" : "max-age=31536000, immutable",
            });
        }
        app.UseRouting();
        app.MapPanelApi();

        var game = app.Services.GetRequiredService<GameServer>();
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            game.LinkUrl = $"{address.Replace("http://", "ws://")}{Link.Path}";
        });
        // Windows gives a closed window only a few seconds, so this comes before everything else.
        app.Lifetime.ApplicationStopping.Register(() => game.Stop().Wait(TimeSpan.FromSeconds(4)));
        return app;
    }
}
