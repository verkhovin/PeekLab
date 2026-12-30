using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using PeekLab.Domain;
using PeekLab.Panel;
using Xunit;

namespace PeekLab.Tests;

/// <summary>The real backend on a free port, with a pretended game server and plugin.</summary>
public sealed class PanelTests : IAsyncLifetime
{
    private sealed class FakeGame : IGameLauncher, IGameProcess
    {
        private TaskCompletionSource _exited = new();
        public string? Problem { get; set; }
        public IReadOnlyList<string> Maps => ["de_mirage", "de_nuke"];
        public string LogPath => "console.log";
        public int Starts, Kills;
        public IReadOnlyList<string> Args = [];
        public IReadOnlyDictionary<string, string> Env = new Dictionary<string, string>();
        public Task Exited => _exited.Task;
        public int? ExitCode => null;

        public IGameProcess Start(IReadOnlyList<string> args, IReadOnlyDictionary<string, string> environment)
        {
            (Args, Env, _exited) = (args, environment, new());
            Starts++;
            return this;
        }

        public void Crash() => _exited.TrySetResult();
        public void Kill() { Kills++; _exited.TrySetResult(); }
    }

    private static readonly GameState Mirage = new("de_mirage", PlayerState.Ready, [new("repeek", "Re-peek", "", new Dictionary<string, string>())], null);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"peeklab-test-{Guid.NewGuid():N}");
    private readonly FakeGame _game = new();
    private WebApplication _app = null!;
    private Uri _url = null!;
    private HttpClient _http = null!;
    private PluginRatings _ratings = null!;
    private const string Local = "/api/servers/local";

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "web"));
        File.WriteAllText(Path.Combine(_folder, "web", "index.html"), "the page");
        var options = new PanelOptions
        {
            Port = 0, GamePort = FreePort(), ServerDir = Path.Combine(_folder, "server"), DataDir = Path.Combine(_folder, "data"), WebDir = Path.Combine(_folder, "web"),
            ContentDir = Path.Combine(AppContext.BaseDirectory, "content"), StartLimit = TimeSpan.FromSeconds(3), MapLimit = TimeSpan.FromSeconds(2),
            LeaveLimit = TimeSpan.FromSeconds(0.5), LeaveLimitNewMap = TimeSpan.FromSeconds(2), ServerArgs = "+test 1",
        };
        var secrets = Secrets.LoadOrCreate(options.DataDir);
        Assert.Equal(secrets, Secrets.LoadOrCreate(options.DataDir));
        _app = PanelApp.Build(options, secrets, _game);
        await _app.StartAsync();
        _url = new(_app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        _http = new() { BaseAddress = _url };
        _http.DefaultRequestHeaders.Add("Origin", _url.GetLeftPart(UriPartial.Authority));
        // The first visit sets the cookie.
        var first = await _http.GetAsync($"/open?key={secrets.PageKey}");
        Assert.Equal("the page", await first.Content.ReadAsStringAsync());
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        Directory.Delete(_folder, true);
    }

    private static int FreePort()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }

    private async Task<string?> Post(string path, object? body = null)
    {
        var answer = await _http.PostAsync(path, JsonContent.Create(body ?? new { }));
        if (answer.StatusCode == HttpStatusCode.OK) return null;
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        return (await answer.Content.ReadFromJsonAsync<JsonObject>())!["problem"]!.GetValue<string>();
    }

    private ServerView View => _app.Services.GetRequiredService<GameServer>().View;

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private async Task<ClientWebSocket> Plugin(string? key = null, string? version = null, string? origin = null)
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Authorization", $"Bearer {key ?? _game.Env[Link.KeyVariable]}");
        socket.Options.SetRequestHeader(Link.VersionHeader, version ?? $"{Link.Version}");
        if (origin is not null) socket.Options.SetRequestHeader("Origin", origin);
        await socket.ConnectAsync(new($"ws://{_url.Authority}{Link.Path}"), default);
        return socket;
    }

    private static Task Say(ClientWebSocket socket, FromPlugin message) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Link.Json), WebSocketMessageType.Text, true, default);

    private async Task<ClientWebSocket> Ready()
    {
        Assert.Null(await Post($"{Local}/start", new { map = "de_mirage" }));
        var plugin = await Plugin();
        await Say(plugin, new(State: Mirage));
        await Until(() => View.Status == ServerStatus.Ready);
        Assert.NotNull((await plugin.ReadMessage<ToPlugin>(default))!.Content);
        _ratings = (await plugin.ReadMessage<ToPlugin>(default))!.Ratings!;
        return plugin;
    }

    // ---- requests that must be refused ----

    [Theory]
    [InlineData("evil.example", null, true, 403)]
    [InlineData("127.0.0.1:1", null, true, 403)]
    [InlineData(null, "https://evil.example", true, 403)]
    [InlineData(null, "null", true, 403)]
    [InlineData(null, "http://127.0.0.1:1", true, 403)]
    [InlineData(null, "", true, 403)]
    [InlineData(null, null, false, 401)]
    [InlineData(null, null, true, 200)]
    public async Task Only_our_own_page_can_do_something(string? host, string? origin, bool cookie, int expected)
    {
        using var http = new HttpClient(new HttpClientHandler { UseCookies = false });
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_url, $"{Local}/start")) { Content = JsonContent.Create(new { map = "de_mirage" }) };
        if (host is not null) request.Headers.Host = host;
        if (origin != "") request.Headers.Add("Origin", origin ?? _url.GetLeftPart(UriPartial.Authority));
        if (cookie) request.Headers.Add("Cookie", $"{RequestGuard.Cookie}={_app.Services.GetRequiredService<Secrets>().PageKey}");
        Assert.Equal(expected, (int)(await http.SendAsync(request)).StatusCode);
        Assert.Equal(expected == 200 ? 1 : 0, _game.Starts);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/api/library")]
    [InlineData("/api/live")]
    [InlineData("/open")]
    [InlineData("/open?key=wrong")]
    public async Task Nothing_can_be_read_without_the_key(string path)
    {
        using var http = new HttpClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(new Uri(_url, path))).StatusCode);
    }

    [Fact]
    public void The_server_is_found_where_the_setup_put_it()
    {
        var note = Path.Combine(_folder, "server-folder.txt");
        var home = new HomeFolders(_folder);
        var normal = home.FindServer(note);
        Assert.Equal(Path.Combine(_folder, ".peeklab", "server"), normal);
        Directory.CreateDirectory(_folder);
        File.WriteAllText(note, "D:\\Games\\Übung\n");
        Assert.Equal("D:\\Games\\Übung", home.FindServer(note));
        File.WriteAllText(note, " ");
        Assert.Equal(normal, home.FindServer(note));
    }

    [Fact]
    public async Task Other_content_types_and_large_or_strange_bodies_are_refused()
    {
        var path = $"{Local}/start";
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await _http.PostAsync(path, new StringContent("""{"map":"de_mirage"}""", Encoding.UTF8, "text/plain"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsync(path, new StringContent("{", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await _http.PostAsync("/api/library/check", JsonContent.Create(new { file = "x", text = new string('x', 9_000_000) }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.PostAsync("/api/servers/other/start", JsonContent.Create(new { map = "de_mirage" }))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/anything")).StatusCode);
        Assert.Equal(0, _game.Starts);
    }

    [Fact]
    public async Task Only_the_plugin_of_the_running_server_can_connect()
    {
        await Assert.ThrowsAsync<WebSocketException>(() => Plugin("anything"));
        Assert.Null(await Post($"{Local}/start", new { map = "de_mirage" }));
        var first = _game.Env[Link.KeyVariable];
        await Assert.ThrowsAsync<WebSocketException>(() => Plugin("wrong"));
        await Assert.ThrowsAsync<WebSocketException>(() => Plugin(origin: _url.GetLeftPart(UriPartial.Authority)));
        (await Plugin()).Dispose();
        await Post($"{Local}/stop");
        await Post($"{Local}/start", new { map = "de_mirage" });
        await Assert.ThrowsAsync<WebSocketException>(() => Plugin(first));
    }

    // ---- server ----

    [Fact]
    public async Task Server_starts_and_stops()
    {
        using var plugin = await Ready();
        Assert.Equal(["+map", "de_mirage", "+test", "1"], _game.Args.TakeLast(4));
        Assert.Equal($"ws://{_url.Authority}{Link.Path}", _game.Env[Link.UrlVariable]);
        Assert.Contains("already running", await Post($"{Local}/start", new { map = "de_mirage" }));
        Assert.Null(await Post($"{Local}/stop"));
        Assert.Equal((ServerStatus.Stopped, 1, 1), (View.Status, _game.Starts, _game.Kills));
        Assert.False(View.Connected);
    }

    [Theory]
    [InlineData("de_mirage; quit")]
    [InlineData("de_dust99")]
    [InlineData("")]
    [InlineData(null)]
    public async Task Unknown_maps_are_refused(string? map)
    {
        Assert.Contains("not on this server", await Post($"{Local}/start", new { map }));
        Assert.Equal(0, _game.Starts);
    }

    [Fact]
    public async Task Failures_have_a_readable_reason()
    {
        _game.Problem = "There is no server.";
        Assert.Equal("There is no server.", await Post($"{Local}/start", new { map = "de_mirage" }));
        Assert.Equal((ServerStatus.Failed, "There is no server."), (View.Status, View.Problem));
        _game.Problem = null;

        await Post($"{Local}/start", new { map = "de_mirage" });
        _game.Crash();
        await Until(() => View.Status == ServerStatus.Failed);
        Assert.Contains("while it was starting", View.Problem);

        await Post($"{Local}/start", new { map = "de_mirage" });
        await Until(() => View.Status == ServerStatus.Failed);
        Assert.Contains("did not answer", View.Problem);

        await Post($"{Local}/start", new { map = "de_mirage" });
        await Assert.ThrowsAsync<WebSocketException>(() => Plugin(version: "0"));
        await Until(() => View.Status == ServerStatus.Failed);
        Assert.Contains("another version of PeekLab", View.Problem);

        using var plugin = await Ready();
        _game.Crash();
        await Until(() => View.Status == ServerStatus.Failed);
        Assert.Contains("unexpectedly", View.Problem);
    }

    [Fact]
    public async Task The_map_changes_while_the_server_runs()
    {
        Assert.Contains("not ready", await Post($"{Local}/map", new { map = "de_nuke" }));
        using var plugin = await Ready();
        Assert.Contains("not on this server", await Post($"{Local}/map", new { map = "de_nuke; quit" }));
        Assert.Null(await Post($"{Local}/map", new { map = "de_mirage" }));

        async Task<string?> Change(string? error)
        {
            var answer = Post($"{Local}/map", new { map = "de_nuke" });
            var command = (await plugin.ReadMessage<ToPlugin>(default))!.Command!;
            Assert.Equal((PanelAction.Map, "de_nuke"), (command.Action, command.Name));
            await Say(plugin, new(Reply: new(command.Id, error)));
            return await answer;
        }
        Assert.Equal("No.", await Change("No."));
        Assert.Null(View.NextMap);
        Assert.Null(await Change(null));
        Assert.Equal(("de_mirage", "de_nuke"), (View.Map, View.NextMap));
        Assert.Contains("already loading", await Post($"{Local}/map", new { map = "de_nuke" }));
        await Say(plugin, new(State: Mirage with { Map = "de_nuke" }));
        await Until(() => View is { Map: "de_nuke", NextMap: null, Status: ServerStatus.Ready });
        Assert.Equal(1, _game.Starts);
    }

    [Fact]
    public async Task A_map_that_never_loads_does_not_block_the_page()
    {
        using var plugin = await Ready();
        var answer = Post($"{Local}/map", new { map = "de_nuke" });
        await Say(plugin, new(Reply: new((await plugin.ReadMessage<ToPlugin>(default))!.Command!.Id, null)));
        Assert.Null(await answer);
        Assert.NotNull(View.NextMap);
        await Until(() => View.NextMap is null);
    }

    [Fact]
    public async Task The_server_stops_when_the_player_leaves()
    {
        var gone = Mirage with { Player = PlayerState.None };
        Assert.Null(await Post($"{Local}/start", new { map = "de_mirage" }));
        using var plugin = await Plugin();
        await Say(plugin, new(State: gone));
        await Until(() => View.Status == ServerStatus.Ready);
        // Nobody has joined yet.
        await Task.Delay(900);
        Assert.Equal(0, _game.Kills);

        // Back in time.
        await Say(plugin, new(State: Mirage));
        await Say(plugin, new(State: gone));
        await Task.Delay(200);
        await Say(plugin, new(State: Mirage));
        await Task.Delay(900);
        Assert.Equal(0, _game.Kills);

        // The game of the player loads the new map.
        await Say(plugin, new(State: gone with { Map = "de_nuke" }));
        await Task.Delay(900);
        Assert.Equal(0, _game.Kills);
        await Say(plugin, new(State: Mirage with { Map = "de_nuke" }));
        await Task.Delay(100);

        await Say(plugin, new(State: gone with { Map = "de_nuke" }));
        await Until(() => View.Status == ServerStatus.Stopped);
        Assert.Equal(1, _game.Kills);
        // It can start again at once.
        Assert.Null(await Post($"{Local}/start", new { map = "de_mirage" }));
    }

    [Fact]
    public async Task A_used_port_is_reported()
    {
        using var other = new UdpClient(new IPEndPoint(IPAddress.Loopback, int.Parse(View.Address.Split(':')[1])));
        Assert.Contains("already uses port", await Post($"{Local}/start", new { map = "de_mirage" }));
        Assert.Equal(0, _game.Starts);
    }

    // ---- practice ----

    [Fact]
    public async Task Commands_reach_the_plugin_and_its_answer_comes_back()
    {
        Assert.Equal("The server is not ready yet.", await Post($"{Local}/practice/next"));
        using var plugin = await Ready();

        var start = Post($"{Local}/practice/start", new { mode = "repeek", arenas = new[] { new { set = "a", arena = "b" } }, preset = "easy", settings = new { reactionMs = "300" } });
        var command = (await plugin.ReadMessage<ToPlugin>(default))!.Command!;
        Assert.Equal((PanelAction.Start, "repeek", new ArenaRef("a", "b"), "easy", "300"),
            (command.Action, command.Start!.Mode, command.Start.Arenas.Single(), command.Start.Preset, command.Start.Settings["reactionMs"]));
        await Say(plugin, new(Reply: new(command.Id, "Join a team first.")));
        Assert.Equal("Join a team first.", await start);

        var set = Post($"{Local}/practice/set", new { name = "botCount", value = "2" });
        command = (await plugin.ReadMessage<ToPlugin>(default))!.Command!;
        Assert.Equal((PanelAction.Set, "botCount", "2"), (command.Action, command.Name, command.Value));
        await Say(plugin, new(Reply: new(command.Id, null)));
        Assert.Null(await set);

        Assert.Equal("Choose at least one arena.", await Post($"{Local}/practice/start", new { mode = "repeek", arenas = Array.Empty<object>(), settings = new { } }));
    }

    [Fact]
    public async Task Pages_get_every_change_live()
    {
        using var stream = new StreamReader(await _http.GetStreamAsync("/api/live"));
        async Task<(string Name, JsonNode Data)> Next()
        {
            var name = (await stream.ReadLineAsync())!["event: ".Length..];
            var data = JsonNode.Parse((await stream.ReadLineAsync())!["data: ".Length..])!;
            await stream.ReadLineAsync();
            return (name, data);
        }
        async Task<JsonNode> Wait(string name, Func<JsonNode, bool> fits)
        {
            while (true) if (await Next().WaitAsync(TimeSpan.FromSeconds(5)) is var (n, data) && n == name && fits(data)) return data;
        }
        Assert.Equal("stopped", (await Next()).Data["server"]!["status"]!.GetValue<string>());
        using var plugin = await Ready();
        await Wait("state", d => d["server"]!["status"]!.GetValue<string>() == "ready" && d["game"]!["player"]!.GetValue<string>() == "ready");
        await Say(plugin, new(Rep: new("hold", "s", "a", true, 1.5, 4, 4)));
        Assert.Equal(4, (await Wait("rep", _ => true))["kills"]!.GetValue<int>());
        await Say(plugin, new(Rep: new("hold", "s", "a", true, 1.5, 4, 4, new(new(1016, 1), 16))));
        var hold = (await Wait("state", d => d["ratings"]!["modes"]!["hold"] is not null))["ratings"]!["modes"]!["hold"]!;
        Assert.Equal((1016, "[1000,1016]"), (hold["value"]!.GetValue<double>(), hold["history"]!.ToJsonString()));
        Assert.Null(await Post("/api/library/copy", new { kind = "preset", id = "easy" }));
        await Wait("library", _ => true);
    }

    // ---- rating ----

    private RatingStore Store(string folder = "data") => new(new() { DataDir = Path.Combine(_folder, folder), ContentDir = Path.Combine(AppContext.BaseDirectory, "content") },
        Microsoft.Extensions.Logging.Abstractions.NullLogger<RatingStore>.Instance);

    [Fact]
    public async Task Ratings_are_kept_and_go_to_the_next_server()
    {
        using (var plugin = await Ready())
        {
            Assert.Empty(_ratings.Modes);
            Assert.NotNull(RatingRules.Parse("rules", _ratings.Rules).Rules);
            // Without a rating change the rep did not count.
            await Say(plugin, new(Rep: new("clear", "s", "a", true, 1.5, 4, 4)));
            await Say(plugin, new(Rep: new("hold", "s", "a", false, 1.5, 0, 4, new(new(976, 1), -24))));
            await Until(() => Store().ForPlugin()!.Modes.Count == 1);
        }
        await Post($"{Local}/stop");
        using var next = await Ready();
        Assert.Equal(new ModeRating(976, 1), _ratings.Modes["hold"]);
    }

    [Fact]
    public async Task Results_are_kept_for_each_arena()
    {
        ResultStore Results() => new(new() { DataDir = Path.Combine(_folder, "data") }, Microsoft.Extensions.Logging.Abstractions.NullLogger<ResultStore>.Instance);
        using var plugin = await Ready();
        await Say(plugin, new(Rep: new("hold", "s", "a", true, 1, 4, 4)));
        await Say(plugin, new(Rep: new("hold", "s", "a", false, 1, 0, 4, new(new(976, 1), -24))));
        await Say(plugin, new(Rep: new("hold", "s", "a", true, 1, 4, 4, Again: true)));
        await Say(plugin, new(Rep: new("hold", "s", "b", true, 1, 4, 4)));
        await Until(() => Results().View.Count == 2);
        var store = Results();
        Assert.Equal((2, "True False"), (store.View["s/a"].Reps, string.Join(' ', store.View["s/a"].Recent)));
        for (var i = 0; i < 25; i++) store.Record(new("hold", "s", "a", true, 1, 4, 4));
        Assert.Equal((27, 20, true), (Results().View["s/a"].Reps, Results().View["s/a"].Recent.Count, Results().View["s/a"].Recent.All(w => w)));
        File.WriteAllText(Path.Combine(_folder, "data", "results.json"), """{ "s/a": { "reps": 5 } }""");
        Assert.Empty(Results().View);
    }

    [Fact]
    public void Only_the_last_changes_are_kept()
    {
        var store = Store();
        for (var i = 1; i <= 250; i++) store.Record("hold", new(new(1000 + i, i), 1));
        var hold = Store().View!.Modes["hold"];
        Assert.Equal((1250, 250, 201, 1050), (hold.Value, hold.Reps, hold.History.Count, hold.History[0]));
        Assert.True(int.Parse(hold.Settings["reactionMs"]) < int.Parse(store.View!.Start.Settings["reactionMs"]));
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("""{ "hold": { "value": 5 } }""")]
    [InlineData("""{ "hold": null }""")]
    public void A_broken_rating_file_is_set_aside(string text)
    {
        var path = Path.Combine(_folder, "data", "ratings.json");
        File.WriteAllText(path, text);
        Assert.Empty(Store().View!.Modes);
        Assert.Equal(text, File.ReadAllText(path + ".broken"));
    }

    // ---- editor ----

    private async Task<(JsonObject? Body, string? Problem)> Ask(string path, object body)
    {
        var answer = await _http.PostAsync(path, JsonContent.Create(body));
        var json = await answer.Content.ReadFromJsonAsync<JsonObject>();
        return answer.StatusCode == HttpStatusCode.OK ? (json, null) : (null, json!["problem"]!.GetValue<string>());
    }

    private static void Finish(JsonObject set)
    {
        var arena = set["arenas"]![0]!;
        arena["playerSpawns"] = JsonNode.Parse("""[{ "pos": [0, 0, 0], "yaw": 0 }]""");
        arena["botSpots"] = JsonNode.Parse("""[{ "id": "a", "pos": [100, 0, 0], "yaw": 180, "fromTheFuture": 5 }]""");
    }

    [Fact]
    public async Task New_arenas_are_kept_as_a_draft_until_they_are_saved()
    {
        var (file, _) = await Ask("/api/editor/new", new { map = "de_mirage", mode = "hold", name = "My Ünique spots!", author = "" });
        var set = file!["json"]!.AsObject();
        Assert.Equal("my-nique-spots", set["id"]!.GetValue<string>());
        Assert.False(Directory.Exists(Path.Combine(_folder, "data", "drafts")));

        // Half finished is fine for a draft, but not for the library.
        var (kept, _) = await Ask("/api/editor/keep", new { text = set.ToJsonString() });
        Assert.Contains(kept!["issues"]!.AsArray(), i => i!["field"]!.GetValue<string>() == "arenas[0].playerSpawns" && i["arena"]!.GetValue<string>() == "arena-1");
        Assert.Equal("There are 2 problems to fix first.", await Post("/api/editor/save", new { text = set.ToJsonString() }));
        Assert.True((await Library())["drafts"]![0]!["isNew"]!.GetValue<bool>());

        // The rules of the mode count too.
        Finish(set);
        (kept, _) = await Ask("/api/editor/keep", new { text = set.ToJsonString() });
        Assert.Contains("swing", kept!["issues"]!.AsArray().Single(i => i!["isError"]!.GetValue<bool>())!["message"]!.GetValue<string>());
        set["mode"] = "repeek";
        Assert.Null(await Post("/api/editor/save", new { text = set.ToJsonString() }));
        Assert.Empty((await Library())["drafts"]!.AsArray());
        Assert.Contains("my-nique-spots", await Ids("sets"));

        // Fields that this version does not know survive.
        (file, _) = await Ask("/api/editor/open", new { id = "my-nique-spots" });
        Assert.Equal(5, file!["json"]!["arenas"]![0]!["botSpots"]![0]!["fromTheFuture"]!.GetValue<int>());
        Assert.False(file["isDraft"]!.GetValue<bool>());
    }

    [Fact]
    public async Task A_draft_of_a_saved_set_can_be_opened_again_or_thrown_away()
    {
        var (file, _) = await Ask("/api/editor/new", new { map = "de_mirage", mode = "repeek", name = "Mine", author = "" });
        var set = file!["json"]!.AsObject();
        Finish(set);
        await Post("/api/editor/save", new { text = set.ToJsonString() });
        set["name"] = "Changed";
        await Post("/api/editor/keep", new { text = set.ToJsonString() });
        (file, _) = await Ask("/api/editor/open", new { id = "mine" });
        Assert.Equal(("Changed", true), (file!["json"]!["name"]!.GetValue<string>(), file["isDraft"]!.GetValue<bool>()));
        Assert.Equal("Mine", (await Library())["sets"]!.AsArray().Single(s => s!["id"]!.GetValue<string>() == "mine")!["name"]!.GetValue<string>());

        Assert.Null(await Post("/api/editor/discard", new { id = "mine" }));
        (file, _) = await Ask("/api/editor/open", new { id = "mine" });
        Assert.Equal("Mine", file!["json"]!["name"]!.GetValue<string>());

        await Post("/api/editor/keep", new { text = set.ToJsonString() });
        await Post("/api/library/delete", new { kind = "arenaSet", id = "mine" });
        Assert.Empty((await Library())["drafts"]!.AsArray());
    }

    [Fact]
    public async Task Built_in_arenas_open_as_a_copy()
    {
        var (file, _) = await Ask("/api/editor/open", new { id = "mirage-hold" });
        Assert.Equal(("mirage-hold-2", "Mirage"), (file!["json"]!["id"]!.GetValue<string>(), file["copyOf"]!.GetValue<string>()));
        Assert.DoesNotContain(file["issues"]!.AsArray(), i => i!["isError"]!.GetValue<bool>());
        file["json"]!["id"] = "mirage-hold";
        Assert.Equal("Built-in content cannot be changed.", await Post("/api/editor/save", new { text = file["json"]!.ToJsonString() }));
        Assert.Equal("Built-in content cannot be changed.", await Post("/api/editor/keep", new { text = file["json"]!.ToJsonString() }));
    }

    [Fact]
    public async Task Developers_can_edit_the_built_in_arenas_themselves()
    {
        var content = Path.Combine(_folder, "content");
        var path = Path.Combine(content, "arenas", "de_mirage", "hold", "mirage-hold.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "content", "arenas", "de_mirage", "hold", "mirage-hold.json"), path);
        var before = File.ReadAllLines(path);
        FileContentStore Store(bool edit) => new(new() { DataDir = Path.Combine(_folder, "own"), ContentDir = content, EditBuiltIn = edit });
        var services = _app.Services;
        EditorService Editor(FileContentStore store) => new(store, new(store, services.GetRequiredService<PluginLink>(), services.GetRequiredService<LiveFeed>()), services.GetRequiredService<LiveFeed>(), _game);

        var store = Store(true);
        var editor = Editor(store);
        var file = editor.Open("", "mirage-hold").File!;
        Assert.Equal(("mirage-hold", null), (file.Json["id"]!.GetValue<string>(), file.CopyOf));

        // A browser drops the .0 of whole numbers. Only the real change may reach the file.
        var text = System.Text.RegularExpressions.Regex.Replace(file.Json.ToJsonString(), @"(\d)\.0(?=[,\]}])", "$1");
        Assert.NotEqual(file.Json.ToJsonString(), text);
        var set = JsonNode.Parse(text)!.AsObject();
        set["arenas"]![0]!["name"] = "Changed";
        Assert.Null(editor.Keep("", set.ToJsonString()).Problem);

        // Without the option, that draft is out of the way and everything is a copy again.
        var player = Editor(Store(false));
        Assert.Empty(player.Drafts("", Store(false).Load("")));
        Assert.Equal("mirage-hold-2", player.Open("", "mirage-hold").File!.Json["id"]!.GetValue<string>());

        Assert.True(editor.Open("", "mirage-hold").File!.IsDraft);
        Assert.Null(await editor.Save("", set.ToJsonString()));
        var after = File.ReadAllLines(path);
        Assert.Equal(before.Length, after.Length);
        Assert.Equal("""      "name": "Changed",""", Assert.Single(after.Except(before)));
        Assert.Single(before.Zip(after), p => p.First != p.Second);
        Assert.Empty(store.Drafts(""));
        Assert.False(Directory.Exists(Path.Combine(_folder, "own", "arenas")));
        Assert.True(store.Load("").Sets.Single().BuiltIn);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{ "id": "../secrets" }""")]
    [InlineData("""{ "id": "a/b" }""")]
    [InlineData("""{ "id": 5 }""")]
    [InlineData("""{ "id": "a", "id": "b" }""")]
    public async Task Drafts_cannot_leave_their_folder(string text)
    {
        Assert.Equal("This is not an arena set.", await Post("/api/editor/keep", new { text }));
        Assert.Equal("This is not an arena set.", await Post("/api/editor/save", new { text }));
        Assert.NotNull(await Post("/api/editor/discard", new { id = "../secrets" }));
        Assert.True(File.Exists(Path.Combine(_folder, "data", "secrets.json")));
    }

    [Fact]
    public async Task Maps_come_from_the_files_of_the_game()
    {
        var csgo = Path.Combine(_folder, "server", "game", "csgo");
        Assert.Contains("could not be read", (await (await _http.GetAsync("/api/maps/de_nuke")).Content.ReadFromJsonAsync<JsonObject>())!["problem"]!.GetValue<string>());
        MapFileTests.WriteMap(csgo, "de_nuke");
        var map = (await _http.GetFromJsonAsync<JsonObject>("/api/maps/de_nuke"))!;
        Assert.Equal((-3453, 7168, 2), (map["x"]!.GetValue<double>(), map["size"]!.GetValue<double>(), map["floors"]!.AsArray().Count));
        Assert.Equal("[[0,1,2,3]]", map["shapes"]!.ToJsonString());
        var picture = await _http.GetAsync("/api/maps/de_nuke/floors/0");
        Assert.Equal("image/png", picture.Content.Headers.ContentType!.MediaType);
        // This floor has no picture in the archive.
        Assert.Equal((true, false), (map["floors"]![0]!["hasPicture"]!.GetValue<bool>(), map["floors"]![1]!["hasPicture"]!.GetValue<bool>()));
        foreach (var bad in new[] { "/api/maps/de_nuke/floors/1", "/api/maps/de_nuke/floors/-1", "/api/maps/other/floors/0" })
            Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync(bad)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await _http.GetAsync("/api/maps/..%2F..%2Fsecrets")).StatusCode);
    }

    [Fact]
    public async Task The_built_in_modes_are_known_without_a_server() =>
        Assert.Equal(["clear", "hold", "repeek"], (await _http.GetFromJsonAsync<JsonArray>("/api/modes"))!.Select(m => m!["id"]!.GetValue<string>()));

    // ---- library ----

    private async Task<JsonObject> Library() => (await _http.GetFromJsonAsync<JsonObject>("/api/library"))!;
    private async Task<string[]> Ids(string list) => (await Library())[list]!.AsArray().Select(s => s!["id"]!.GetValue<string>()).ToArray();

    [Fact]
    public async Task The_library_has_what_a_preview_draws()
    {
        var arenas = (await Library())["sets"]!.AsArray().First(s => s!["mode"]!.GetValue<string>() == "hold")!["arenas"]!.AsArray();
        Assert.All(arenas, a => Assert.Equal(3, a!["playerSpawns"]![0]!["pos"]!.AsArray().Count));
        var swing = arenas.SelectMany(a => a!["botSpots"]!.AsArray()).First(b => b!["swing"] is not null)!["swing"]!;
        Assert.Contains(swing["directions"]![0]!.GetValue<string>(), new[] { "left", "right" });
        Assert.True(swing["maxDistance"]!.GetValue<double>() > 0);
    }

    [Fact]
    public async Task A_pack_from_one_pc_works_on_another()
    {
        var export = await _http.PostAsync("/api/library/export", JsonContent.Create(new
        {
            items = new[] { new { kind = "arenaSet", id = "mirage-hold" }, new { kind = "preset", id = "easy" } }, name = "Für Freunde / v1", author = "me",
        }));
        Assert.Equal("f-r-freunde-v1.peeklab.json", export.Content.Headers.ContentDisposition!.FileName);
        var text = await export.Content.ReadAsStringAsync();

        // The other PC has none of it.
        text = text.Replace("mirage-hold", "from-a-friend").Replace("\"easy\"", "\"easy-friend\"");
        var check = await (await _http.PostAsync("/api/library/check", JsonContent.Create(new { file = "f", text }))).Content.ReadFromJsonAsync<JsonObject>();
        Assert.Equal(2, check!["items"]!.AsArray().Count);
        Assert.DoesNotContain("from-a-friend", await Ids("sets"));
        Assert.Null(await Post("/api/library/import", new { file = "f", text, choices = new[] { new { kind = "arenaSet", id = "from-a-friend", action = "add" }, new { kind = "preset", id = "easy-friend", action = "skip" } } }));
        Assert.Contains("from-a-friend", await Ids("sets"));
        Assert.DoesNotContain("easy-friend", await Ids("presets"));
        Assert.True(File.Exists(Path.Combine(_folder, "data", "arenas", "de_mirage", "hold", "from-a-friend.json")));
    }

    [Fact]
    public async Task Taken_ids_need_a_choice_and_built_in_content_stays()
    {
        const string pack = """{ "formatVersion": 1, "id": "easy", "name": "Mine", "settings": { "reactionMs": 5 } }""";
        Task<string?> Import(string id, string action, string? text = null) =>
            Post("/api/library/import", new { file = "f", text = text ?? pack, choices = new[] { new { kind = "preset", id, action } } });
        Assert.Contains("exists already", await Import("easy", "add"));
        Assert.Contains("built in", await Import("easy", "replace"));
        Assert.Null(await Import("easy", "keepBoth"));
        Assert.Contains("easy-2", await Ids("presets"));
        Assert.Null(await Import("easy-2", "replace", pack.Replace("\"easy\"", "\"easy-2\"").Replace("Mine", "Newer")));
        Assert.Equal("Newer", (await Library())["presets"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == "easy-2")!["name"]!.GetValue<string>());
        Assert.Contains("Built-in", await Post("/api/library/delete", new { kind = "preset", id = "easy" }));
        Assert.Null(await Post("/api/library/delete", new { kind = "preset", id = "easy-2" }));
        Assert.Contains("does not exist", await Post("/api/library/delete", new { kind = "preset", id = "easy-2" }));
        Assert.Contains("does not exist", await Post("/api/library/delete", new { kind = "arenaSet", id = "../../secrets" }));
        Assert.True(File.Exists(Path.Combine(_folder, "data", "secrets.json")));
    }

    [Fact]
    public async Task The_plugin_gets_new_content_at_once()
    {
        using var plugin = await Ready();
        Assert.Null(await Post("/api/library/copy", new { kind = "arenaSet", id = "mirage-clear" }));
        var content = (await plugin.ReadMessage<ToPlugin>(default))!.Content!;
        Assert.Contains(content.Sets, s => ArenaLoader.Parse("x", s).Set is { Id: "mirage-clear-2", Name: var n } && n.EndsWith("(copy)"));
    }

    [Fact]
    public async Task A_broken_file_of_the_user_is_shown_and_does_not_stop_the_others()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "data", "presets"));
        File.WriteAllText(Path.Combine(_folder, "data", "presets", "broken.json"), "{");
        var library = await Library();
        Assert.Contains("broken.json", library["issues"]!.AsArray().Single()!["text"]!.GetValue<string>());
        Assert.Equal(3, library["presets"]!.AsArray().Count);
    }

    [Fact]
    public void A_server_that_would_load_no_plugins_does_not_start()
    {
        var csgo = Path.Combine(_folder, "server", "game", "csgo");
        var core = Path.Combine(csgo, "addons", "counterstrikesharp", "plugins", "PeekLab.Core");
        foreach (var bin in new[] { "win64", "linuxsteamrt64" }) Directory.CreateDirectory(Path.Combine(_folder, "server", "game", "bin", bin));
        Directory.CreateDirectory(core);
        File.WriteAllText(Path.Combine(_folder, "server", "game", "bin", "win64", "cs2.exe"), "");
        File.WriteAllText(Path.Combine(_folder, "server", "game", "bin", "linuxsteamrt64", "cs2"), "");
        File.WriteAllText(Path.Combine(core, "PeekLab.Core.dll"), "");
        var launcher = new Cs2Launcher(new() { ServerDir = Path.Combine(_folder, "server") });

        File.WriteAllText(Path.Combine(csgo, "gameinfo.gi"), "Game\tcsgo");
        Assert.Contains("not finished", launcher.Problem);
        File.WriteAllText(Path.Combine(csgo, "gameinfo.gi"), "Game\tcsgo/addons/metamod\nGame\tcsgo");
        Assert.Null(launcher.Problem);
    }

    [Fact]
    public async Task Ends_by_itself_only_without_a_page_and_without_a_player()
    {
        var options = new PanelOptions
        {
            Port = 0, GamePort = FreePort(), ServerDir = Path.Combine(_folder, "server"), DataDir = Path.Combine(_folder, "idle"), WebDir = Path.Combine(_folder, "web"),
            ContentDir = Path.Combine(AppContext.BaseDirectory, "content"), Tray = true, IdleLimit = TimeSpan.FromSeconds(0.6),
        };
        var secrets = Secrets.LoadOrCreate(options.DataDir);
        var game = new FakeGame();
        await using var app = PanelApp.Build(options, secrets, game);
        await app.StartAsync();
        var ended = app.Lifetime.ApplicationStopping;
        var url = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
        using var http = new HttpClient { BaseAddress = url };
        http.DefaultRequestHeaders.Add("Origin", url.GetLeftPart(UriPartial.Authority));
        await http.GetAsync($"/open?key={secrets.PageKey}");

        // An open page.
        var page = await http.GetAsync("/api/live", HttpCompletionOption.ResponseHeadersRead);
        await Task.Delay(1500);
        Assert.False(ended.IsCancellationRequested);

        // A closed page, but a player on the server.
        Assert.True((await http.PostAsJsonAsync($"{Local}/start", new { map = "de_mirage" })).IsSuccessStatusCode);
        using var plugin = new ClientWebSocket();
        plugin.Options.SetRequestHeader("Authorization", $"Bearer {game.Env[Link.KeyVariable]}");
        plugin.Options.SetRequestHeader(Link.VersionHeader, $"{Link.Version}");
        await plugin.ConnectAsync(new($"ws://{url.Authority}{Link.Path}"), default);
        await Say(plugin, new(State: Mirage));
        await Until(() => app.Services.GetRequiredService<GameServer>().View.Status == ServerStatus.Ready);
        page.Dispose();
        await Task.Delay(1500);
        Assert.False(ended.IsCancellationRequested);

        // The player left. The server ends together with PeekLab.
        await Say(plugin, new(State: Mirage with { Player = PlayerState.None }));
        await Until(() => ended.IsCancellationRequested && game.Kills == 1);
    }
}
