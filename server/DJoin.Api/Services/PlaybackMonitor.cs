using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using DJoin.Api.Data;
using DJoin.Api.Hubs;

namespace DJoin.Api.Services;

/// <summary>
/// Co ~3 s:
/// - dla utworów Spotify odpytuje stan odtwarzacza hosta i przełącza na następny utwór po końcu,
/// - wysyła powiadomienie "kończy się muzyka", gdy kolejka jest pusta, a do końca utworu zostało &lt; 60 s.
/// </summary>
public sealed class PlaybackMonitor(IServiceScopeFactory scopes, SessionLocks locks, ILogger<PlaybackMonitor> log) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);
    private const int EndingThresholdMs = 60_000;

    /// <summary>Utwory Spotify, które faktycznie zaczęły grać (chroni przed pomijaniem, gdy start się nie udał).</summary>
    private readonly ConcurrentDictionary<Guid, bool> _confirmed = new();

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stop))
        {
            try { await TickAsync(stop); }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log.LogError(ex, "PlaybackMonitor"); }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        List<Guid> ids;
        using (var scope = scopes.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            ids = await db.Sessions.Where(s => s.EndedAt == null && s.NowPlayingId != null && !s.IsPaused)
                .Select(s => s.Id).ToListAsync(ct);
        }
        foreach (var id in ids)
        {
            try { await CheckSessionAsync(id, ct); }
            catch (Exception ex) { log.LogWarning(ex, "Monitor sesji {Id}", id); }
        }
    }

    private async Task CheckSessionAsync(Guid sessionId, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<AppDb>();
        var party = sp.GetRequiredService<PartyService>();
        var spotify = sp.GetRequiredService<SpotifyService>();
        var notifier = sp.GetRequiredService<PartyNotifier>();
        var push = sp.GetRequiredService<PushService>();

        bool stateChanged = false;
        (Guid item, int pos, int? dur)? progress = null;
        bool sendEnding = false;
        string sessionName = "", code = "";

        using (await locks.AcquireAsync(sessionId, ct))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == sessionId, ct);
            if (s.EndedAt != null || s.NowPlayingId == null || s.IsPaused) return;
            var item = await db.QueueItems.FirstAsync(i => i.Id == s.NowPlayingId, ct);
            sessionName = s.Name; code = s.Code;

            if (item.Source == TrackSource.Spotify && s.SpotifyTokens != null)
            {
                PlayerStateDto? st;
                try { st = await spotify.StateAsync(s, ct); }
                catch (AppException) { st = null; }

                var age = DateTimeOffset.UtcNow - (item.StartedAt ?? DateTimeOffset.UtcNow);
                var ours = st?.Uri == item.ExternalId;
                if (ours && st!.IsPlaying) _confirmed[item.Id] = true;
                var confirmed = _confirmed.ContainsKey(item.Id);

                var ended =
                    confirmed && (
                        (ours && st!.DurationMs is { } d && d - st.ProgressMs < 1500) ||   // tuż przed końcem
                        (ours && !st!.IsPlaying && st.ProgressMs == 0) ||                  // zatrzymał się na początku = koniec
                        (!ours && age > TimeSpan.FromSeconds(8)));                         // Spotify przeszedł na inny utwór (autoplay)

                if (ended)
                {
                    _confirmed.TryRemove(item.Id, out _);
                    await party.AdvanceAsync(s, QueueStatus.Played);
                    stateChanged = true;
                }
                else if (ours)
                {
                    s.PositionMs = st!.ProgressMs;
                    s.PositionAt = DateTimeOffset.UtcNow;
                    if (item.DurationMs == null && st.DurationMs != null) { item.DurationMs = st.DurationMs; stateChanged = true; }
                    progress = (item.Id, st.ProgressMs, st.DurationMs);
                    await db.SaveChangesAsync(ct);
                }
            }

            if (!stateChanged && !s.EndingNotified && item.DurationMs is { } total)
            {
                var remaining = total - PartyService.EstimatePosition(s);
                if (remaining is > 0 and < EndingThresholdMs)
                {
                    var queued = await db.QueueItems.CountAsync(i => i.SessionId == s.Id && i.Status == QueueStatus.Queued, ct);
                    if (queued == 0)
                    {
                        s.EndingNotified = true;
                        await db.SaveChangesAsync(ct);
                        sendEnding = true;
                    }
                }
            }
        }

        if (stateChanged) await notifier.StateChanged(sessionId);
        if (progress is { } p) await notifier.Progress(sessionId, p.item, p.pos, p.dur, true);
        if (sendEnding)
        {
            await notifier.Notify(sessionId, "Ostatni utwór w kolejce się kończy – dodajcie coś! ⏳", "warn");
            await push.SendToSessionAsync(sessionId, sessionName, "Kolejka się kończy – dodaj swój utwór! ⏳", $"/p/{code}");
        }
    }
}

