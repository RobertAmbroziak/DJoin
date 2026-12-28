using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using DJoin.Api.Data;
using DJoin.Api.Hubs;
using DJoin.Api.Services;

namespace DJoin.Api;

public static class Endpoints
{
    private const string TokenHeader = "X-Participant-Token";
    private const string PinHeader = "X-Admin-Pin";

    public static void MapPartyApi(this WebApplication app)
    {
        var api = app.MapGroup("/api");

        // ---------------- konfiguracja (ekran Ustawienia) ----------------
        var setup = api.MapGroup("/setup");

        setup.MapGet("/status", async (SettingsService st, YouTubeService yt, SpotifyService sp, PinGuard guard) => new
        {
            pinSet = await st.IsPinSetAsync(),
            setupCodeRequired = guard.SetupCodeRequired,
            youTube = await yt.IsSearchEnabledAsync(),
            spotify = await sp.IsConfiguredAsync()
        });

        setup.MapPost("/pin", async (PinRequest req, HttpContext ctx, SettingsService st, PinGuard guard) =>
        {
            if (string.IsNullOrWhiteSpace(req.Pin) || req.Pin.Trim().Length < 6) throw new AppException("PIN musi mieć min. 6 znaków.");
            if (await st.IsPinSetAsync())
            {
                if (!await guard.CheckAsync(ctx, () => st.VerifyPinAsync(req.CurrentPin))) throw new AppException("Zły obecny PIN.", 401);
            }
            else if (!await guard.CheckAsync(ctx, () => Task.FromResult(guard.VerifySetupCode(req.SetupCode))))
                throw new AppException("Zły kod instalacyjny.", 401);
            await st.SetPinAsync(req.Pin.Trim());
            return Results.Ok();
        });

        setup.MapPost("/verify", async (PinRequest req, HttpContext ctx, SettingsService st, PinGuard guard) =>
            await guard.CheckAsync(ctx, () => st.VerifyPinAsync(req.Pin)) ? Results.Ok() : Results.Json(new { error = "Zły PIN." }, statusCode: 401));

        var admin = setup.MapGroup("").AddEndpointFilter(RequireAdmin);

        admin.MapGet("/settings", async (HttpRequest http, SettingsService st, SpotifyService sp) =>
        {
            var yt = await st.GetAsync(SettingsService.YouTubeApiKey);
            return new SettingsDto(
                yt != null, yt == null ? null : "…" + yt[^Math.Min(4, yt.Length)..],
                await st.GetAsync(SettingsService.SpotifyClientId),
                await st.GetAsync(SettingsService.SpotifyClientSecret) != null,
                await st.GetAsync(SettingsService.PublicBaseUrl),
                await sp.RedirectUriAsync(http),
                await st.GetBaseUrlAsync(http),
                st.ConfiguredApiUrl != null);
        });

        admin.MapPut("/settings", async (SettingsUpdate req, SettingsService st) =>
        {
            var values = new Dictionary<string, string?>();
            if (req.YouTubeApiKey != null) values[SettingsService.YouTubeApiKey] = req.YouTubeApiKey;
            if (req.SpotifyClientId != null) values[SettingsService.SpotifyClientId] = req.SpotifyClientId;
            if (req.SpotifyClientSecret != null) values[SettingsService.SpotifyClientSecret] = req.SpotifyClientSecret;
            if (req.PublicBaseUrl != null)
            {
                var url = req.PublicBaseUrl.Trim().TrimEnd('/');
                if (url.Length > 0 && !Uri.TryCreate(url, UriKind.Absolute, out _)) throw new AppException("Nieprawidłowy adres URL.");
                values[SettingsService.PublicBaseUrl] = url;
            }
            await st.SetAsync(values);
            return Results.Ok();
        });

        admin.MapPost("/test/youtube", async (YouTubeService yt, CancellationToken ct) =>
        {
            var r = await yt.SearchAsync("test " + DateTime.UtcNow.Ticks % 1000, ct);
            return new { ok = true, message = $"Działa – znaleziono {r.Count} wyników." };
        });

        admin.MapPost("/test/spotify", async (SpotifyService sp, SettingsService st, CancellationToken ct) =>
        {
            var id = await st.GetAsync(SettingsService.SpotifyClientId);
            var secret = await st.GetAsync(SettingsService.SpotifyClientSecret);
            if (id == null || secret == null) throw new AppException("Najpierw zapisz Client ID i Secret.");
            await sp.TestAsync(id, secret, ct);
            var r = await sp.SearchAsync("Daft Punk", ct);
            return new { ok = true, message = $"Działa – znaleziono {r.Count} utworów." };
        });

        // ---------------- sesje ----------------

        api.MapPost("/sessions", async (CreateSessionRequest req, PartyService party) => await party.CreateAsync(req))
            .AddEndpointFilter(RequireAdmin);

        api.MapGet("/sessions/{code}/info", async (string code, AppDb db) =>
        {
            var s = await db.Sessions.AsNoTracking().FirstOrDefaultAsync(x => x.Code == code.ToUpper());
            return s == null ? Results.NotFound(new { error = "Nie ma takiej imprezy." }) : Results.Ok(new { s.Name, s.Code, ended = s.EndedAt != null });
        });

        api.MapPost("/sessions/{code}/join", async (string code, JoinRequest req, PartyService party) => await party.JoinAsync(code, req));

        var s = api.MapGroup("/sessions/{code}");

        s.MapGet("/state", async (string code, HttpRequest http, PartyService party) =>
            await party.StateAsync(await party.AuthAsync(code, Token(http))));

        s.MapGet("/summary", async (string code, HttpRequest http, PartyService party) =>
            await party.SummaryAsync(await party.AuthAsync(code, Token(http))));

        // wyszukiwanie
        s.MapGet("/search", async (string code, string source, string q, HttpRequest http, PartyService party,
            YouTubeService yt, SpotifyService sp, CancellationToken ct) =>
        {
            await party.AuthAsync(code, Token(http));
            if (string.IsNullOrWhiteSpace(q) || q.Length > 200) throw new AppException("Wpisz czego szukasz.");
            // wklejony link?
            var linked = (q.Contains("youtu") ? await yt.ResolveAsync(q, ct) : null) ?? await TryResolveSpotify(sp, q, ct);
            if (linked != null) return new List<SearchResultDto> { linked };
            return source == "spotify" ? await sp.SearchAsync(q, ct) : await yt.SearchAsync(q, ct);
        });

        // kolejka
        s.MapPost("/queue", async (string code, AddTrackRequest req, HttpRequest http, PartyService party) =>
        {
            await party.AddAsync(await party.AuthAsync(code, Token(http)), req);
            return Results.Ok();
        });
        s.MapPost("/queue/{id:guid}/vote", async (string code, Guid id, VoteRequest req, HttpRequest http, PartyService party) =>
        {
            await party.VoteAsync(await party.AuthAsync(code, Token(http)), id, req.Value);
            return Results.Ok();
        });
        s.MapDelete("/queue/{id:guid}", async (string code, Guid id, HttpRequest http, PartyService party) =>
        {
            await party.RemoveAsync(await party.AuthAsync(code, Token(http)), id);
            return Results.Ok();
        });
        s.MapPost("/queue/{id:guid}/move", async (string code, Guid id, MoveRequest req, HttpRequest http, PartyService party) =>
        {
            await party.MoveAsync(await party.AuthAsync(code, Token(http), hostOnly: true), id, req.Delta);
            return Results.Ok();
        });
        s.MapPost("/queue/{id:guid}/playnext", async (string code, Guid id, HttpRequest http, PartyService party) =>
        {
            await party.PlayNextAsync(await party.AuthAsync(code, Token(http), hostOnly: true), id);
            return Results.Ok();
        });

        // odtwarzanie (host)
        s.MapPost("/player/{action}", async (string code, string action, HttpRequest http, PartyService party) =>
        {
            var host = await party.AuthAsync(code, Token(http), hostOnly: true);
            await (action switch
            {
                "start" => party.StartAsync(host),
                "pause" => party.PauseAsync(host),
                "resume" => party.ResumeAsync(host),
                "next" => party.SkipAsync(host),
                "end" => party.EndAsync(host),
                _ => throw new AppException("Nieznana akcja.", 404)
            });
            return Results.Ok();
        });
        s.MapPost("/player/progress", async (string code, ProgressRequest req, HttpRequest http, PartyService party) =>
        {
            await party.ProgressAsync(await party.AuthAsync(code, Token(http), hostOnly: true), req);
            return Results.Ok();
        });
        s.MapPost("/player/ended", async (string code, EndedRequest req, HttpRequest http, PartyService party) =>
        {
            await party.EndedAsync(await party.AuthAsync(code, Token(http), hostOnly: true), req);
            return Results.Ok();
        });
        s.MapPut("/settings", async (string code, SessionSettingsRequest req, HttpRequest http, PartyService party) =>
        {
            await party.SetMaxDropAsync(await party.AuthAsync(code, Token(http), hostOnly: true), req.MaxDrop);
            return Results.Ok();
        });

        // Spotify – urządzenia hosta
        s.MapGet("/spotify/devices", async (string code, HttpRequest http, PartyService party, AppDb db, SpotifyService sp, CancellationToken ct) =>
        {
            var host = await party.AuthAsync(code, Token(http), hostOnly: true);
            var session = await db.Sessions.FirstAsync(x => x.Id == host.SessionId, ct);
            var devices = await sp.DevicesAsync(session, ct);
            await db.SaveChangesAsync(ct); // ewentualnie odświeżony token
            return devices;
        });
        s.MapPut("/spotify/device", async (string code, DeviceRequest req, HttpRequest http, PartyService party, AppDb db, PartyNotifier n) =>
        {
            var host = await party.AuthAsync(code, Token(http), hostOnly: true);
            var session = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            session.SpotifyDeviceId = string.IsNullOrEmpty(req.DeviceId) ? null : req.DeviceId;
            session.SpotifyDeviceName = req.Name;
            await db.SaveChangesAsync();
            await n.StateChanged(session.Id);
            return Results.Ok();
        });
        s.MapPost("/spotify/disconnect", async (string code, HttpRequest http, PartyService party, AppDb db, PartyNotifier n) =>
        {
            var host = await party.AuthAsync(code, Token(http), hostOnly: true);
            var session = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            session.SpotifyTokens = null;
            session.SpotifyDeviceId = null;
            session.SpotifyDeviceName = null;
            await db.SaveChangesAsync();
            await n.StateChanged(session.Id);
            return Results.Ok();
        });
        // adres do przekierowania przeglądarki na logowanie Spotify
        s.MapGet("/spotify/login-url", async (string code, HttpRequest http, PartyService party, SpotifyService sp) =>
        {
            var host = await party.AuthAsync(code, Token(http), hostOnly: true);
            return new { url = await sp.AuthorizeUrlAsync(host.SessionId, host.Id, http) };
        });

        api.MapGet("/spotify/callback", async (string? code, string? state, string? error, HttpRequest http,
            SpotifyService sp, SettingsService settings, AppDb db, PartyNotifier n, CancellationToken ct) =>
        {
            var st = state == null ? null : sp.ReadState(state);
            if (st == null) return Results.BadRequest("Nieprawidłowe lub przeterminowane logowanie Spotify. Spróbuj ponownie.");
            var session = await db.Sessions.FirstOrDefaultAsync(x => x.Id == st.Value.sessionId, ct);
            if (session == null) return Results.NotFound();
            if (error != null || code == null) return Results.Redirect($"{settings.FrontendUrl}/p/{session.Code}?spotify=error");
            await sp.ExchangeCodeAsync(session, code, http, ct);
            await db.SaveChangesAsync(ct);
            await n.StateChanged(session.Id);
            return Results.Redirect($"{settings.FrontendUrl}/p/{session.Code}?spotify=ok");
        });

        // ---------------- push ----------------

        api.MapGet("/push/vapid", async (PushService push) => new { publicKey = (await push.VapidAsync()).PublicKey });

        s.MapPost("/push", async (string code, PushSubRequest req, HttpRequest http, PartyService party, AppDb db) =>
        {
            var me = await party.AuthAsync(code, Token(http));
            var existing = await db.PushSubs.Where(p => p.Endpoint == req.Endpoint).ToListAsync();
            db.PushSubs.RemoveRange(existing);
            db.PushSubs.Add(new PushSub { Id = Guid.NewGuid(), ParticipantId = me.Id, Endpoint = req.Endpoint, P256dh = req.Keys.P256dh, Auth = req.Keys.Auth });
            await db.SaveChangesAsync();
            return Results.Ok();
        });
        s.MapDelete("/push", async (string code, [FromQuery] string endpoint, HttpRequest http, PartyService party, AppDb db) =>
        {
            var me = await party.AuthAsync(code, Token(http));
            await db.PushSubs.Where(p => p.ParticipantId == me.Id && p.Endpoint == endpoint).ExecuteDeleteAsync();
            return Results.Ok();
        });
    }

    private static async Task<SearchResultDto?> TryResolveSpotify(SpotifyService sp, string q, CancellationToken ct) =>
        q.Contains("spotify") ? await sp.ResolveAsync(q, ct) : null;

    private static string? Token(HttpRequest http) =>
        http.Headers.TryGetValue(TokenHeader, out var v) ? v.ToString() : null;

    private static async ValueTask<object?> RequireAdmin(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var st = ctx.HttpContext.RequestServices.GetRequiredService<SettingsService>();
        var pin = ctx.HttpContext.Request.Headers[PinHeader].ToString();
        var guard = ctx.HttpContext.RequestServices.GetRequiredService<PinGuard>();
        // brak nagłówka albo PIN jeszcze nieustawiony to nie próba zgadywania
        if (pin.Length == 0 || !await st.IsPinSetAsync() || !await guard.CheckAsync(ctx.HttpContext, () => st.VerifyPinAsync(pin)))
            return Results.Json(new { error = await st.IsPinSetAsync() ? "Zły PIN administratora." : "Najpierw ustaw PIN w Ustawieniach." }, statusCode: 401);
        return await next(ctx);
    }
}

