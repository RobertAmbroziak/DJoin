using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using DJoin.Api.Data;
using WebPush;

namespace DJoin.Api.Services;

/// <summary>Web Push (VAPID). Klucze generowane automatycznie przy pierwszym użyciu – bez zakładania kont.</summary>
public sealed class PushService(SettingsService settings, IServiceScopeFactory scopes, ILogger<PushService> log)
{
    private readonly WebPushClient _client = new();
    private readonly SemaphoreSlim _init = new(1, 1);

    public async Task<VapidDetails> VapidAsync()
    {
        var pub = await settings.GetAsync(SettingsService.VapidPublicKey);
        var priv = await settings.GetAsync(SettingsService.VapidPrivateKey);
        if (pub == null || priv == null)
        {
            await _init.WaitAsync();
            try
            {
                pub = await settings.GetAsync(SettingsService.VapidPublicKey);
                priv = await settings.GetAsync(SettingsService.VapidPrivateKey);
                if (pub == null || priv == null)
                {
                    var keys = VapidHelper.GenerateVapidKeys();
                    pub = keys.PublicKey;
                    priv = keys.PrivateKey;
                    await settings.SetAsync(new Dictionary<string, string?>
                    {
                        [SettingsService.VapidPublicKey] = pub,
                        [SettingsService.VapidPrivateKey] = priv
                    });
                }
            }
            finally { _init.Release(); }
        }
        var subject = await settings.GetAsync(SettingsService.VapidSubject) ?? "mailto:djoin@example.com";
        return new VapidDetails(subject, pub, priv);
    }

    public async Task SendToSessionAsync(Guid sessionId, string title, string body, string url)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDb>();
        var subs = await db.PushSubs.Where(p => p.Participant.SessionId == sessionId).ToListAsync();
        if (subs.Count == 0) return;
        var vapid = await VapidAsync();
        var payload = JsonSerializer.Serialize(new { title, body, url });
        var dead = new List<PushSub>();
        await Task.WhenAll(subs.Select(async s =>
        {
            try
            {
                await _client.SendNotificationAsync(new PushSubscription(s.Endpoint, s.P256dh, s.Auth), payload, vapid);
            }
            catch (WebPushException ex) when (ex.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                lock (dead) dead.Add(s);
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Push nie wysłany");
            }
        }));
        if (dead.Count > 0)
        {
            db.PushSubs.RemoveRange(dead);
            await db.SaveChangesAsync();
        }
    }
}

