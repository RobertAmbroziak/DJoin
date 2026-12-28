using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Caching.Memory;

namespace DJoin.Api.Services;

/// <summary>
/// Chroni PIN administratora: limit nieudanych prób z jednego adresu oraz kod instalacyjny
/// (App:SetupCode), bez którego na serwerze produkcyjnym nie da się ustawić pierwszego PIN-u.
/// </summary>
public sealed class PinGuard(IMemoryCache cache, IConfiguration config, IHostEnvironment env)
{
    private const int MaxFailures = 10;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private sealed class Counter { public int Value; }

    public bool SetupCodeRequired => !env.IsDevelopment() || !string.IsNullOrEmpty(config["App:SetupCode"]);

    /// <summary>Wykonuje sprawdzenie i liczy nieudane próby. Próba jest liczona z góry, więc równoległe żądania nie obejdą limitu.</summary>
    public async Task<bool> CheckAsync(HttpContext ctx, Func<Task<bool>> verify)
    {
        var key = "pin:" + ClientKey(ctx);
        Counter counter;
        lock (cache)
            counter = cache.GetOrCreate(key, e => { e.AbsoluteExpirationRelativeToNow = Window; return new Counter(); })!;
        if (Interlocked.Increment(ref counter.Value) > MaxFailures)
            throw new AppException("Za dużo nieudanych prób. Spróbuj ponownie za 15 minut.", 429);
        if (!await verify()) return false;
        Interlocked.Exchange(ref counter.Value, 0);
        return true;
    }

    public bool VerifySetupCode(string? code)
    {
        if (!SetupCodeRequired) return true;
        var expected = config["App:SetupCode"];
        if (string.IsNullOrEmpty(expected))
            throw new AppException("Serwer nie ma ustawionego kodu instalacyjnego (App__SetupCode).", 503);
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)),
            SHA256.HashData(Encoding.UTF8.GetBytes(code?.Trim() ?? "")));
    }

    private string ClientKey(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        // Nagłówkowi wolno ufać tylko wtedy, gdy do API da się wejść wyłącznie przez Cloudflare Tunnel.
        if (config.GetValue<bool>("App:BehindCloudflare")
            && IPAddress.TryParse(ctx.Request.Headers["CF-Connecting-IP"].ToString(), out var cf)) ip = cf;
        if (ip == null) return "?";
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        // Jeden użytkownik IPv6 ma zwykle całą sieć /64.
        return ip.AddressFamily == AddressFamily.InterNetworkV6 ? Convert.ToHexString(ip.GetAddressBytes(), 0, 8) : ip.ToString();
    }
}
