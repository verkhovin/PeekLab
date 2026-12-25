using PeekLab.Domain;

namespace PeekLab.Panel;

/// <summary>
/// Any website that is open in the same browser can send requests to this program, and it starts programs. So every request
/// needs the right host and origin, and a secret that other websites cannot read or send.
/// </summary>
public static class RequestGuard
{
    public const string Cookie = "peeklab", LoginPath = "/open", PingPath = "/ping";

    public static void UseRequestGuard(this WebApplication app, Secrets secrets)
    {
        var link = app.Services.GetRequiredService<PluginLink>();
        app.Use(async (http, next) =>
        {
            var (request, port) = (http.Request, http.Connection.LocalPort);
            // A foreign name that points to this PC must not work.
            if (!IsOwn(request.Host.Value, port)) { await Refuse(http, 403, "Unknown host."); return; }

            var origin = request.Headers.Origin.ToString();
            if (origin == "" ? !IsSafe(request.Method) && request.Path != Link.Path : !IsOwnOrigin(origin, port))
            {
                await Refuse(http, 403, "Requests from other websites are not allowed.");
                return;
            }

            http.Response.Headers.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers["Referrer-Policy"] = "no-referrer";

            if (request.Path == PingPath) { await next(http); return; }
            if (request.Path == Link.Path)
            {
                // A browser always sends an origin with a web socket. The plugin never does.
                if (origin != "" || link.Key is not { } key || !Secrets.Same(request.Headers.Authorization, $"Bearer {key}")) await Refuse(http, 401, "Wrong key.");
                else await next(http);
                return;
            }
            if (request.Path == LoginPath && HttpMethods.IsGet(request.Method))
            {
                if (!Secrets.Same(request.Query["key"], secrets.PageKey)) { await Refuse(http, 401, "Wrong key. Start PeekLab again to open the panel."); return; }
                http.Response.Cookies.Append(Cookie, secrets.PageKey, new() { HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(365), Path = "/" });
                http.Response.Redirect("/");
                return;
            }
            if (!Secrets.Same(request.Cookies[Cookie], secrets.PageKey)) { await Refuse(http, 401, "Start PeekLab again to open the panel in this browser."); return; }
            await next(http);
        });
    }

    private static bool IsSafe(string method) => HttpMethods.IsGet(method) || HttpMethods.IsHead(method);

    private static bool IsOwn(string? host, int port) => host == $"127.0.0.1:{port}" || host == $"localhost:{port}";

    private static bool IsOwnOrigin(string origin, int port) => origin.StartsWith("http://", StringComparison.Ordinal) && IsOwn(origin["http://".Length..], port);

    private static Task Refuse(HttpContext http, int status, string message)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = "text/plain; charset=utf-8";
        return http.Response.WriteAsync(message);
    }
}
