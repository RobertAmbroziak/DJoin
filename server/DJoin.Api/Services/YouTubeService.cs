using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Microsoft.Extensions.Caching.Memory;
using DJoin.Api.Data;

namespace DJoin.Api.Services;

/// <summary>
/// Wyszukiwanie przez YouTube Data API v3 (klucz z ustawień). Limit darmowy: 10 000 jedn./dzień,
/// search = 100 jedn., więc wyniki są cache'owane. Linki działają też bez klucza (oEmbed).
/// </summary>
public sealed partial class YouTubeService(HttpClient http, SettingsService settings, IMemoryCache cache)
{
    public async Task<bool> IsSearchEnabledAsync() => await settings.GetAsync(SettingsService.YouTubeApiKey) != null;

    public async Task<List<SearchResultDto>> SearchAsync(string query, CancellationToken ct, string? keyOverride = null)
    {
        var key = keyOverride ?? await settings.GetAsync(SettingsService.YouTubeApiKey)
            ?? throw new AppException("Brak klucza YouTube API – dodaj go w Ustawieniach albo wklej link do utworu.");
        query = query.Trim();
        var cacheKey = "yt:" + query.ToLowerInvariant();
        if (keyOverride == null && cache.TryGetValue(cacheKey, out List<SearchResultDto>? hit) && hit != null) return hit;

        var url = "https://www.googleapis.com/youtube/v3/search?part=snippet&type=video&videoEmbeddable=true&maxResults=10"
                  + $"&q={Uri.EscapeDataString(query)}&key={Uri.EscapeDataString(key)}";
        using var doc = await GetJsonAsync(url, ct);
        var ids = new List<string>();
        var results = new List<SearchResultDto>();
        foreach (var it in doc.RootElement.GetProperty("items").EnumerateArray())
        {
            var id = it.GetProperty("id").GetProperty("videoId").GetString()!;
            var sn = it.GetProperty("snippet");
            ids.Add(id);
            results.Add(new SearchResultDto(TrackSource.YouTube, id,
                WebUtility.HtmlDecode(sn.GetProperty("title").GetString() ?? ""),
                WebUtility.HtmlDecode(sn.GetProperty("channelTitle").GetString() ?? ""),
                Thumb(sn), null));
        }

        if (ids.Count > 0)
        {
            var durations = await GetDurationsAsync(ids, key, ct); // 1 jednostka
            results = results.Select(r => r with { DurationMs = durations.GetValueOrDefault(r.ExternalId) }).ToList();
        }

        cache.Set(cacheKey, results, TimeSpan.FromHours(12));
        return results;
    }

    /// <summary>Utwór z linku (youtube.com/watch?v=, youtu.be/, shorts, music.youtube.com).</summary>
    public async Task<SearchResultDto?> ResolveAsync(string url, CancellationToken ct)
    {
        var id = ParseVideoId(url);
        if (id == null) return null;
        var key = await settings.GetAsync(SettingsService.YouTubeApiKey);
        if (key != null)
        {
            using var doc = await GetJsonAsync(
                $"https://www.googleapis.com/youtube/v3/videos?part=snippet,contentDetails&id={id}&key={Uri.EscapeDataString(key)}", ct);
            var item = doc.RootElement.GetProperty("items").EnumerateArray().FirstOrDefault();
            if (item.ValueKind == JsonValueKind.Undefined) throw new AppException("Nie znaleziono filmu.");
            var sn = item.GetProperty("snippet");
            return new SearchResultDto(TrackSource.YouTube, id, sn.GetProperty("title").GetString() ?? id,
                sn.GetProperty("channelTitle").GetString(), Thumb(sn),
                ParseDuration(item.GetProperty("contentDetails").GetProperty("duration").GetString()));
        }

        // bez klucza – oEmbed (bez długości utworu; poda ją odtwarzacz)
        using var resp = await http.GetAsync(
            $"https://www.youtube.com/oembed?format=json&url={Uri.EscapeDataString("https://www.youtube.com/watch?v=" + id)}", ct);
        if (!resp.IsSuccessStatusCode) throw new AppException("Nie znaleziono filmu (lub nie można go osadzić).");
        using var o = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return new SearchResultDto(TrackSource.YouTube, id,
            o.RootElement.GetProperty("title").GetString() ?? id,
            o.RootElement.TryGetProperty("author_name", out var a) ? a.GetString() : null,
            $"https://i.ytimg.com/vi/{id}/mqdefault.jpg", null);
    }

    private async Task<Dictionary<string, int?>> GetDurationsAsync(List<string> ids, string key, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(
            $"https://www.googleapis.com/youtube/v3/videos?part=contentDetails&id={string.Join(',', ids)}&key={Uri.EscapeDataString(key)}", ct);
        return doc.RootElement.GetProperty("items").EnumerateArray().ToDictionary(
            i => i.GetProperty("id").GetString()!,
            i => ParseDuration(i.GetProperty("contentDetails").GetProperty("duration").GetString()));
    }

    private async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct)
    {
        using var resp = await http.GetAsync(url, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            var msg = body.Contains("quotaExceeded") ? "Wyczerpany dzienny limit YouTube API – wklejaj linki zamiast wyszukiwać."
                : body.Contains("API_KEY_INVALID") || body.Contains("keyInvalid") ? "Nieprawidłowy klucz YouTube API."
                : $"YouTube API zwróciło błąd {(int)resp.StatusCode}.";
            throw new AppException(msg);
        }
        return JsonDocument.Parse(body);
    }

    private static string? Thumb(JsonElement snippet) =>
        snippet.TryGetProperty("thumbnails", out var t) && t.TryGetProperty("medium", out var m)
            ? m.GetProperty("url").GetString() : null;

    private static int? ParseDuration(string? iso)
    {
        if (string.IsNullOrEmpty(iso)) return null;
        try { return (int)XmlConvert.ToTimeSpan(iso).TotalMilliseconds; } catch { return null; }
    }

    public static string? ParseVideoId(string input)
    {
        input = input.Trim();
        if (VideoIdRegex().IsMatch(input)) return input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri)) return null;
        var host = uri.Host.ToLowerInvariant();
        string? id = null;
        if (host.EndsWith("youtu.be")) id = uri.AbsolutePath.Trim('/').Split('/')[0];
        else if (host.Contains("youtube.com"))
        {
            var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
            id = q["v"];
            if (id == null)
            {
                var seg = uri.AbsolutePath.Trim('/').Split('/');
                if (seg.Length >= 2 && seg[0] is "shorts" or "embed" or "live") id = seg[1];
            }
        }
        return id != null && VideoIdRegex().IsMatch(id) ? id : null;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{11}$")]
    private static partial Regex VideoIdRegex();
}

/// <summary>Błąd biznesowy – komunikat trafia do użytkownika (HTTP 400).</summary>
public class AppException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
}

