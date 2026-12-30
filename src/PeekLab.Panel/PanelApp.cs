using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.FileProviders;
using PeekLab.Domain;
using PeekLab.Panel.Maps;
using PeekLab.Panel.Setup;

namespace PeekLab.Panel;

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
            .AddSingleton<EditorService>().AddSingleton<MapLibrary>().AddSingleton<ServerSetup>().AddSingleton<Updater>().AddSingleton<SetupService>()
            .AddHostedService<IdleWatch>();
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
