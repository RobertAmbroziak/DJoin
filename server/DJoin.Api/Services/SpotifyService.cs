using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using DJoin.Api.Data;

namespace DJoin.Api.Services;

/// <summary>
/// Spotify:
/// - wyszukiwanie: token "client credentials" aplikacji (goście nie potrzebują konta),
/// - odtwarzanie: aplikacja Spotify na telefonie hosta, sterowana przez Web API (wymaga Premium hosta).
/// Client ID / Secret wpisywane w Ustawieniach.
/// </summary>
public sealed partial class SpotifyService(HttpClient http, SettingsService settings, IDataProtectionProvider dp, ILogger<SpotifyService> log)
{
    private const string Api = "https://api.spotify.com/v1";
    private const string Scopes = "user-read-playback-state user-modify-playback-state";
    private readonly IDataProtector _tokens = dp.CreateProtector("DJoin.SpotifyTokens.v1");
    private readonly ITimeLimitedDataProtector _state = dp.CreateProtector("DJoin.SpotifyState.v1").ToTimeLimitedDataProtector();

    private string? _appToken;
    private DateTimeOffset _appTokenExpires;
    private string? _appTokenClientId;

    public async Task<bool> IsConfiguredAsync() =>
        await settings.GetAsync(SettingsService.SpotifyClientId) != null &&
        await settings.GetAsync(SettingsService.SpotifyClientSecret) != null;

    public async Task<string> RedirectUriAsync(HttpRequest? req) => await settings.GetBaseUrlAsync(req) + "/api/spotify/callback";

    // ---------------- wyszukiwanie ----------------

    public async Task<List<SearchResultDto>> SearchAsync(string query, CancellationToken ct)
    {
        var token = await AppTokenAsync(ct);
        using var req = new HttpRequestMessage(HttpMethod.Get,
            $"{Api}/search?type=track&limit=10&q={Uri.EscapeDataString(query.Trim())}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) throw new AppException($"Spotify wyszukiwanie: błąd {(int)resp.StatusCode}.");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("tracks").GetProperty("items").EnumerateArray()
            .Where(t => t.ValueKind == JsonValueKind.Object)
            .Select(ToResult).ToList();
    }

    public async Task<SearchResultDto?> ResolveAsync(string input, CancellationToken ct)
    {
        var m = TrackLinkRegex().Match(input);
        if (!m.Success) return null;
        var token = await AppTokenAsync(ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{Api}/tracks/{m.Groups["id"].Value}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode) throw new AppException("Nie znaleziono utworu Spotify.");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return ToResult(doc.RootElement);
    }

    private static SearchResultDto ToResult(JsonElement t)
    {
        var artists = string.Join(", ", t.GetProperty("artists").EnumerateArray().Select(a => a.GetProperty("name").GetString()));
        string? img = null;
        if (t.TryGetProperty("album", out var album) && album.TryGetProperty("images", out var imgs))
        {
            var list = imgs.EnumerateArray().ToList();
            if (list.Count > 0) img = list[Math.Min(1, list.Count - 1)].GetProperty("url").GetString();
        }
        return new SearchResultDto(TrackSource.Spotify, t.GetProperty("uri").GetString()!,
            t.GetProperty("name").GetString() ?? "", artists, img, t.GetProperty("duration_ms").GetInt32());
    }

    public async Task TestAsync(string clientId, string clientSecret, CancellationToken ct)
    {
        _ = await RequestTokenAsync(clientId, clientSecret, new() { ["grant_type"] = "client_credentials" }, ct);
    }

    private async Task<string> AppTokenAsync(CancellationToken ct)
    {
        var (id, secret) = await CredentialsAsync();
        if (_appToken != null && _appTokenClientId == id && _appTokenExpires > DateTimeOffset.UtcNow.AddMinutes(1)) return _appToken;
        var t = await RequestTokenAsync(id, secret, new() { ["grant_type"] = "client_credentials" }, ct);
        _appToken = t.AccessToken;
        _appTokenClientId = id;
        _appTokenExpires = DateTimeOffset.UtcNow.AddSeconds(t.ExpiresIn);
        return _appToken;
    }

    private async Task<(string id, string secret)> CredentialsAsync()
    {
        var id = await settings.GetAsync(SettingsService.SpotifyClientId);
        var secret = await settings.GetAsync(SettingsService.SpotifyClientSecret);
        if (id == null || secret == null) throw new AppException("Spotify nie jest skonfigurowany – dodaj Client ID i Secret w Ustawieniach.");
        return (id, secret);
    }

    private async Task<TokenResponse> RequestTokenAsync(string id, string secret, Dictionary<string, string> form, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://accounts.spotify.com/api/token")
        {
            Content = new FormUrlEncodedContent(form)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{id}:{secret}")));
        using var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            log.LogWarning("Spotify token error {Status}: {Body}", resp.StatusCode, body);
            throw new AppException(body.Contains("invalid_client") ? "Nieprawidłowy Spotify Client ID lub Secret." : $"Spotify: błąd autoryzacji ({(int)resp.StatusCode}).");
        }
        return JsonSerializer.Deserialize<TokenResponse>(body)!;
    }

    // ---------------- logowanie hosta (OAuth) ----------------

    public async Task<string> AuthorizeUrlAsync(Guid sessionId, Guid participantId, HttpRequest req)
    {
        var (id, _) = await CredentialsAsync();
        var state = _state.Protect($"{sessionId}|{participantId}", TimeSpan.FromMinutes(15));
        return "https://accounts.spotify.com/authorize?response_type=code"
               + $"&client_id={Uri.EscapeDataString(id)}&scope={Uri.EscapeDataString(Scopes)}"
               + $"&redirect_uri={Uri.EscapeDataString(await RedirectUriAsync(req))}&state={Uri.EscapeDataString(state)}";
    }

    public (Guid sessionId, Guid participantId)? ReadState(string state)
    {
        try
        {
            var parts = _state.Unprotect(state).Split('|');
            return (Guid.Parse(parts[0]), Guid.Parse(parts[1]));
        }
        catch { return null; }
    }

    public async Task ExchangeCodeAsync(PartySession session, string code, HttpRequest req, CancellationToken ct)
    {
        var (id, secret) = await CredentialsAsync();
        var t = await RequestTokenAsync(id, secret, new()
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = await RedirectUriAsync(req)
        }, ct);
        StoreTokens(session, new UserTokens(t.AccessToken, t.RefreshToken!, DateTimeOffset.UtcNow.AddSeconds(t.ExpiresIn)));
    }

    private void StoreTokens(PartySession s, UserTokens t) =>
        s.SpotifyTokens = _tokens.Protect(JsonSerializer.Serialize(t));

    private async Task<string> UserTokenAsync(PartySession s, CancellationToken ct)
    {
        if (s.SpotifyTokens == null) throw new AppException("Host nie połączył konta Spotify.");
        UserTokens t;
        try { t = JsonSerializer.Deserialize<UserTokens>(_tokens.Unprotect(s.SpotifyTokens))!; }
        catch { s.SpotifyTokens = null; throw new AppException("Połącz ponownie konto Spotify."); }
        if (t.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1)) return t.Access;

        var (id, secret) = await CredentialsAsync();
        var r = await RequestTokenAsync(id, secret, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = t.Refresh }, ct);
        t = new UserTokens(r.AccessToken, r.RefreshToken ?? t.Refresh, DateTimeOffset.UtcNow.AddSeconds(r.ExpiresIn));
        StoreTokens(s, t); // wywołujący zapisuje sesję
        return t.Access;
    }

    // ---------------- sterowanie odtwarzaczem ----------------

    public async Task<List<DeviceDto>> DevicesAsync(PartySession s, CancellationToken ct)
    {
        using var resp = await UserCallAsync(s, HttpMethod.Get, "/me/player/devices", null, ct);
        await EnsureOk(resp, ct);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        return doc.RootElement.GetProperty("devices").EnumerateArray().Select(d => new DeviceDto(
            d.GetProperty("id").GetString() ?? "", d.GetProperty("name").GetString() ?? "",
            d.GetProperty("type").GetString() ?? "", d.GetProperty("is_active").GetBoolean())).ToList();
    }

    public async Task PlayAsync(PartySession s, string uri, CancellationToken ct)
    {
        var q = s.SpotifyDeviceId != null ? $"?device_id={Uri.EscapeDataString(s.SpotifyDeviceId)}" : "";
        using var resp = await UserCallAsync(s, HttpMethod.Put, "/me/player/play" + q, new { uris = new[] { uri } }, ct);
        await EnsureOk(resp, ct);
    }

    public async Task PauseAsync(PartySession s, CancellationToken ct)
    {
        using var resp = await UserCallAsync(s, HttpMethod.Put, "/me/player/pause", null, ct);
        // 403/404 = już zatrzymane / brak urządzenia – ignorujemy
        if (resp.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.NotFound)) await EnsureOk(resp, ct);
    }

    public async Task ResumeAsync(PartySession s, CancellationToken ct)
    {
        var q = s.SpotifyDeviceId != null ? $"?device_id={Uri.EscapeDataString(s.SpotifyDeviceId)}" : "";
        using var resp = await UserCallAsync(s, HttpMethod.Put, "/me/player/play" + q, null, ct);
        await EnsureOk(resp, ct);
    }

    public async Task<PlayerStateDto?> StateAsync(PartySession s, CancellationToken ct)
    {
        using var resp = await UserCallAsync(s, HttpMethod.Get, "/me/player", null, ct);
        if (resp.StatusCode == HttpStatusCode.NoContent) return null;
        await EnsureOk(resp, ct);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var r = doc.RootElement;
        string? uri = null; int? dur = null;
        if (r.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object)
        {
            uri = item.GetProperty("uri").GetString();
            dur = item.GetProperty("duration_ms").GetInt32();
        }
        return new PlayerStateDto(r.GetProperty("is_playing").GetBoolean(),
            r.TryGetProperty("progress_ms", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : 0, uri, dur);
    }

    private async Task<HttpResponseMessage> UserCallAsync(PartySession s, HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var token = await UserTokenAsync(s, ct);
        var req = new HttpRequestMessage(method, Api + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body != null) req.Content = JsonContent.Create(body);
        else if (method == HttpMethod.Put) req.Content = new StringContent("");
        return await http.SendAsync(req, ct);
    }

    private static async Task EnsureOk(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        var body = await resp.Content.ReadAsStringAsync(ct);
        var msg = resp.StatusCode switch
        {
            HttpStatusCode.NotFound => "Spotify: brak aktywnego urządzenia – otwórz aplikację Spotify na telefonie hosta i wybierz urządzenie.",
            HttpStatusCode.Forbidden when body.Contains("PREMIUM") => "Spotify: sterowanie odtwarzaniem wymaga konta Premium.",
            HttpStatusCode.Forbidden => "Spotify: brak uprawnień (czy konto jest dodane w Spotify Dashboard → User Management?).",
            HttpStatusCode.Unauthorized => "Spotify: sesja wygasła – połącz ponownie konto.",
            _ => $"Spotify: błąd {(int)resp.StatusCode}."
        };
        throw new AppException(msg);
    }

    [GeneratedRegex(@"(?:spotify:track:|open\.spotify\.com/(?:intl-[a-z]+/)?track/)(?<id>[A-Za-z0-9]{22})")]
    private static partial Regex TrackLinkRegex();

    private record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int ExpiresIn);

    private record UserTokens(string Access, string Refresh, DateTimeOffset ExpiresAt);
}

public record DeviceDto(string Id, string Name, string Type, bool IsActive);
public record PlayerStateDto(bool IsPlaying, int ProgressMs, string? Uri, int? DurationMs);

