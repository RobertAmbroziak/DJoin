using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using DJoin.Api.Data;

namespace DJoin.Api.Services;

/// <summary>
/// Klucze API i inne ustawienia wpisywane w aplikacji (ekran Ustawienia), nie w kodzie.
/// Wartości są szyfrowane (ASP.NET Data Protection) i trzymane w bazie.
/// </summary>
public sealed class SettingsService(IServiceScopeFactory scopes, IDataProtectionProvider dp, IConfiguration config, ILogger<SettingsService> log)
{
    public const string AdminPinHash = "AdminPinHash";
    public const string YouTubeApiKey = "YouTubeApiKey";
    public const string SpotifyClientId = "SpotifyClientId";
    public const string SpotifyClientSecret = "SpotifyClientSecret";
    public const string PublicBaseUrl = "PublicBaseUrl";
    public const string VapidPublicKey = "VapidPublicKey";
    public const string VapidPrivateKey = "VapidPrivateKey";
    public const string VapidSubject = "VapidSubject";

    private readonly IDataProtector _protector = dp.CreateProtector("DJoin.Settings.v1");
    private readonly SemaphoreSlim _lock = new(1, 1);
    private Dictionary<string, string?>? _cache;

    public async Task<string?> GetAsync(string key)
    {
        var all = await LoadAsync();
        return all.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : null;
    }

    /// <summary>Zapisuje wartości; null w słowniku = usuń ustawienie.</summary>
    public async Task SetAsync(IReadOnlyDictionary<string, string?> values)
    {
        await _lock.WaitAsync();
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            foreach (var (key, value) in values)
            {
                var row = await db.Settings.FindAsync(key);
                if (string.IsNullOrWhiteSpace(value))
                {
                    if (row != null) db.Settings.Remove(row);
                    continue;
                }
                var enc = _protector.Protect(value.Trim());
                if (row == null) db.Settings.Add(new AppSetting { Key = key, Value = enc });
                else row.Value = enc;
            }
            await db.SaveChangesAsync();
            _cache = null; // przeładuj przy następnym odczycie
        }
        finally { _lock.Release(); }
    }

    private async Task<Dictionary<string, string?>> LoadAsync()
    {
        var c = _cache;
        if (c != null) return c;
        await _lock.WaitAsync();
        try
        {
            if (_cache != null) return _cache;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var rows = await db.Settings.AsNoTracking().ToListAsync();
            var dict = new Dictionary<string, string?>();
            foreach (var r in rows)
            {
                try { dict[r.Key] = r.Value == null ? null : _protector.Unprotect(r.Value); }
                catch (CryptographicException)
                {
                    log.LogWarning("Nie można odszyfrować ustawienia {Key} (zmienione klucze Data Protection?) – wpisz je ponownie.", r.Key);
                }
            }
            _cache = dict;
            return dict;
        }
        finally { _lock.Release(); }
    }

    // ---- PIN admina (PBKDF2) ----

    public async Task<bool> IsPinSetAsync() => await GetAsync(AdminPinHash) != null;

    public async Task<bool> VerifyPinAsync(string? pin)
    {
        if (string.IsNullOrEmpty(pin)) return false;
        var stored = await GetAsync(AdminPinHash);
        if (stored == null) return false;
        var parts = stored.Split(':');
        if (parts.Length != 2) return false;
        var salt = Convert.FromBase64String(parts[0]);
        var expected = Convert.FromBase64String(parts[1]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 100_000, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    public Task SetPinAsync(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, 100_000, HashAlgorithmName.SHA256, 32);
        return SetAsync(new Dictionary<string, string?> { [AdminPinHash] = $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}" });
    }

    /// <summary>Publiczny adres API z konfiguracji serwera (App:PublicApiUrl); ma pierwszeństwo przed ekranem Ustawień.</summary>
    public string? ConfiguredApiUrl => config["App:PublicApiUrl"] is { Length: > 0 } u ? u.TrimEnd('/') : null;

    /// <summary>Adres frontendu, gdy działa osobno od API; pusty = ten sam adres.</summary>
    public string FrontendUrl => config["App:FrontendUrl"]?.TrimEnd('/') ?? "";

    /// <summary>Bazowy publiczny adres API (konfiguracja, ustawienie albo adres z bieżącego żądania).</summary>
    public async Task<string> GetBaseUrlAsync(HttpRequest? request)
    {
        if (ConfiguredApiUrl is { } fixedUrl) return fixedUrl;
        var configured = await GetAsync(PublicBaseUrl);
        if (configured != null) return configured.TrimEnd('/');
        if (request != null) return $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
        return "http://127.0.0.1:5080";
    }
}

