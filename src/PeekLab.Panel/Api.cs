using System.Text;
using System.Text.Json;
using PeekLab.Domain;

namespace PeekLab.Panel;

public sealed record StartServer(string Map);
public sealed record SetValue(string Name, string Value);
public sealed record ResetValue(string? Name);
public sealed record ChoosePreset(string? Id);
public sealed record RepeatArena(int Times);
public sealed record ExportRequest(IReadOnlyList<ContentRef> Items, string Name, string Author);
public sealed record PackFile(string File, string Text);
public sealed record ImportRequest(string File, string Text, IReadOnlyList<ImportChoice> Choices);

/// <summary>
/// The web API, described in docs/web-api.md. Every action is a fixed method here. Nothing takes a path, a program or a console command.
/// </summary>
public static class PanelApi
{
    // One user and one server for now. Every request already says which, so that more can come later.
    public const string OnlyServer = "local", OnlyUser = "owner";

    public static void MapPanelApi(this WebApplication app)
    {
        var (game, link, library, live) = (app.Services.GetRequiredService<GameServer>(), app.Services.GetRequiredService<PluginLink>(),
            app.Services.GetRequiredService<LibraryService>(), app.Services.GetRequiredService<LiveFeed>());
        var ratings = app.Services.GetRequiredService<RatingStore>();
        live.State = () => new { server = game.View, game = link.State, ratings = ratings.View };
        link.Content = () => library.ForPlugin(OnlyUser);

        app.MapGet(RequestGuard.PingPath, () => "peeklab");
        app.Map(Link.Path, link.Handle);

        var api = app.MapGroup("/api");
        api.MapGet("/live", (HttpContext http, IHostApplicationLifetime life) => live.Handle(http, life.ApplicationStopping));
        api.MapGet("/settings", () => Settings.All.Select(s => new { s.Name, s.Kind, s.Group, s.Label, s.Unit, s.Min, s.Max, affectsDifficulty = Settings.AffectsDifficulty(s.Name) }));
        api.MapGet("/weapons", () => Settings.Weapons);

        var server = api.MapGroup("/servers/{server}").AddEndpointFilter(async (context, next) =>
            context.HttpContext.GetRouteValue("server") as string == OnlyServer ? await next(context) : Results.NotFound());
        server.MapPost("/start", async (StartServer body) => Answer(await game.Start(body.Map ?? "")));
        server.MapPost("/stop", async () => { await game.Stop(); return Answer(null); });

        var practice = server.MapGroup("/practice");
        practice.MapPost("/start", async (PracticeRequest body) =>
            body.Mode is null || body.Arenas is null || body.Settings is null ? Results.BadRequest()
            : body.Arenas.Count == 0 ? Answer("Choose at least one arena.")
            : Answer(await link.Run(PanelAction.Start, start: body)));
        practice.MapPost("/stop", async () => Answer(await link.Run(PanelAction.Stop)));
        practice.MapPost("/next", async () => Answer(await link.Run(PanelAction.Next)));
        practice.MapPost("/prev", async () => Answer(await link.Run(PanelAction.Prev)));
        practice.MapPost("/restart", async () => Answer(await link.Run(PanelAction.Restart)));
        practice.MapPost("/repeat", async (RepeatArena body) => Answer(await link.Run(PanelAction.Repeat, times: body.Times)));
        practice.MapPost("/set", async (SetValue body) => Answer(await link.Run(PanelAction.Set, name: body.Name, value: body.Value)));
        practice.MapPost("/reset", async (ResetValue body) => Answer(await link.Run(PanelAction.Reset, name: body.Name)));
        practice.MapPost("/preset", async (ChoosePreset body) => Answer(await link.Run(PanelAction.Preset, name: body.Id)));

        api.MapGet("/library", () => Show(library.Load(OnlyUser)));
        api.MapPost("/library/check", (PackFile body) => Results.Json(library.Check(OnlyUser, FileName(body.File), body.Text ?? ""), Link.Json));
        api.MapPost("/library/import", async (ImportRequest body) =>
            body.Choices is null ? Results.BadRequest() : Answer(await library.Import(OnlyUser, FileName(body.File), body.Text ?? "", body.Choices)));
        api.MapPost("/library/export", (ExportRequest body) =>
            library.Export(OnlyUser, body.Items ?? [], body.Name ?? "", body.Author ?? "") is { File: { } file, Text: { } text }
                ? Results.File(Encoding.UTF8.GetBytes(text), "application/json", file) : Answer("Choose something to export."));
        api.MapPost("/library/copy", async (ContentRef body) => Answer(await library.Copy(OnlyUser, body)));
        api.MapPost("/library/delete", async (ContentRef body) => Answer(await library.Delete(OnlyUser, body)));
    }

    /// <summary>200 when it worked, or 409 with a sentence for the user.</summary>
    private static IResult Answer(string? problem) =>
        problem is null ? Results.Json(new { }, Link.Json) : Results.Json(new { problem }, Link.Json, statusCode: StatusCodes.Status409Conflict);

    /// <summary>Only shown in messages.</summary>
    private static string FileName(string? file) => string.IsNullOrWhiteSpace(file) ? "file" : file.Length > 100 ? file[..100] : file;

    private static object Show(Library library) => new
    {
        sets = library.Sets.Select(s => new
        {
            s.Item.Id, s.Item.Name, s.Item.Author, s.Item.Map, s.Item.Mode, s.BuiltIn,
            arenas = s.Item.Arenas.Select(a => new { a.Id, a.Name, spots = a.BotSpots.Count, a.Overrides }),
        }),
        presets = library.Presets.Select(p => new { p.Item.Id, p.Item.Name, p.Item.Mode, p.Item.Settings, p.BuiltIn }),
        issues = library.Issues.Select(i => new { i.IsError, text = i.ToString() }),
    };
}
