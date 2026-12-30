using System.Text;
using System.Text.Json;
using PeekLab.Domain;
using PeekLab.Panel.Setup;

namespace PeekLab.Panel;

public sealed record StartServer(string Map);
public sealed record SetValue(string Name, string Value);
public sealed record ResetValue(string? Name);
public sealed record ChoosePreset(string? Id);
public sealed record RepeatArena(int Times);
public sealed record ExportRequest(IReadOnlyList<ContentRef> Items, string Name, string Author);
public sealed record PackFile(string File, string Text);
public sealed record NewArenas(string Map, string Mode, string Name, string Author);
public sealed record OpenArenas(string Id);
public sealed record EditedArenas(string Text);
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
        var results = app.Services.GetRequiredService<ResultStore>();
        var setup = app.Services.GetRequiredService<SetupService>();
        live.State = () =>
        {
            // The plugin connects a moment before the server counts as ready.
            var (view, state) = (game.View, link.State);
            return new { server = view, game = view.Status == ServerStatus.Starting ? null : state, ratings = ratings.View, results = results.View, setup = setup.View, version = ServerSetup.Version };
        };
        link.Content = () => library.ForPlugin(OnlyUser);

        app.MapGet(RequestGuard.PingPath, () => $"peeklab {ServerSetup.Version}");
        app.Map(Link.Path, link.Handle);

        var api = app.MapGroup("/api");
        api.MapGet("/live", (HttpContext http, IHostApplicationLifetime life) => live.Handle(http, life.ApplicationStopping));
        api.MapGet("/settings", () => Settings.All.Select(s => new { s.Name, s.Kind, s.Group, s.Label, s.Unit, s.Min, s.Max, s.Help, s.Options, affectsDifficulty = Settings.AffectsDifficulty(s.Name) }));
        api.MapGet("/weapons", () => Settings.Weapons);

        api.MapPost("/quit", (HttpContext http, IHostApplicationLifetime life) =>
        {
            http.Response.OnCompleted(() => { life.StopApplication(); return Task.CompletedTask; });
            return Answer(null);
        });

        api.MapPost("/update/skip", () => { setup.SkipUpdate(); return Answer(null); });

        var server = api.MapGroup("/servers/{server}").AddEndpointFilter(async (context, next) =>
            context.HttpContext.GetRouteValue("server") as string == OnlyServer ? await next(context) : Results.NotFound());
        // CS2 may have been updated since PeekLab started. The page shows the setup.
        server.MapPost("/start", async (StartServer body) => setup.BeginIfNeeded()
            ? Answer("PeekLab prepares the practice server first. Start again when it is ready.") : Answer(await game.Start(body.Map ?? "")));
        server.MapPost("/repair", () => Answer(setup.Repair()));
        server.MapPost("/find-game", async () => Answer(await setup.AskForGame()));
        server.MapPost("/map", async (StartServer body) => Answer(await game.ChangeMap(body.Map ?? "")));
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

        var (editor, maps) = (app.Services.GetRequiredService<EditorService>(), app.Services.GetRequiredService<Maps.MapLibrary>());
        api.MapGet("/modes", () => Results.Json(EditorService.ModeInfos, Link.Json));
        api.MapGet("/maps/{map}", (string map) =>
        {
            var (info, problem) = maps.Find(map);
            return info is null ? Answer(problem) : Results.Json(info, Link.Json);
        });
        api.MapGet("/maps/{map}/floors/{floor:int}", (string map, int floor, HttpContext http) =>
        {
            if (maps.Picture(map, floor) is not { } picture) return Results.NotFound();
            // The picture belongs to Valve and changes with updates of the game.
            http.Response.Headers.CacheControl = "private, no-cache";
            return Results.Bytes(picture, "image/png");
        });
        api.MapPost("/editor/new", (NewArenas body) => Opened(editor.New(OnlyUser, body.Map ?? "", body.Mode ?? "", body.Name ?? "", body.Author ?? "")));
        api.MapPost("/editor/open", (OpenArenas body) => Opened(editor.Open(OnlyUser, body.Id ?? "")));
        api.MapPost("/editor/keep", (EditedArenas body) =>
        {
            var (issues, problem) = editor.Keep(OnlyUser, body.Text ?? "");
            return issues is null ? Answer(problem) : Results.Json(new { issues }, Link.Json);
        });
        api.MapPost("/editor/save", async (EditedArenas body) => Answer(await editor.Save(OnlyUser, body.Text ?? "")));
        api.MapPost("/editor/discard", (OpenArenas body) => Answer(editor.Discard(OnlyUser, body.Id ?? "")));

        api.MapGet("/library", () =>
        {
            var content = library.Load(OnlyUser);
            return Show(content, editor.Drafts(OnlyUser, content));
        });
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

    private static IResult Opened((EditorFile? File, string? Problem) result) =>
        result.File is null ? Answer(result.Problem) : Results.Json(result.File, Link.Json);

    /// <summary>Only shown in messages.</summary>
    private static string FileName(string? file) => string.IsNullOrWhiteSpace(file) ? "file" : file.Length > 100 ? file[..100] : file;

    private static float[] Place(PeekLab.Api.Vec3 p) => [p.X, p.Y, p.Z];

    private static object Show(Library library, IReadOnlyList<DraftInfo> drafts) => new
    {
        drafts,
        sets = library.Sets.Select(s => new
        {
            s.Item.Id, s.Item.Name, s.Item.Author, s.Item.Map, s.Item.Mode, s.BuiltIn, s.CanEdit,
            arenas = s.Item.Arenas.Select(a => new
            {
                a.Id, a.Name, spots = a.BotSpots.Count, a.Overrides,
                // For the previews, with the names of the arena format.
                playerSpawns = a.PlayerSpawns.Select(p => new { pos = Place(p.Position), p.Yaw }),
                botSpots = a.BotSpots.Select(b => new { b.Id, pos = Place(b.Position), b.Yaw, b.Swing }),
                route = a.Route.Select(z => new { pos = Place(z.Position), z.Radius }),
            }),
        }),
        presets = library.Presets.Select(p => new { p.Item.Id, p.Item.Name, p.Item.Mode, p.Item.Settings, p.BuiltIn }),
        issues = library.Issues.Select(i => new { i.IsError, text = i.ToString() }),
    };
}
