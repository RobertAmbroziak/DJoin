using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using DJoin.Api.Data;
using DJoin.Api.Hubs;

namespace DJoin.Api.Services;

public sealed class PartyService(
    AppDb db, SessionLocks locks, PartyNotifier notifier, SpotifyService spotify,
    YouTubeService youtube, PushService push, ILogger<PartyService> log)
{
    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    // ---------------- sesja / uczestnicy ----------------

    public async Task<JoinResponse> CreateAsync(CreateSessionRequest req)
    {
        var name = Clean(req.Name, 200) ?? "Impreza";
        var nick = Clean(req.Nickname, 40) ?? "DJ";
        string code;
        do { code = NewCode(); } while (await db.Sessions.AnyAsync(s => s.Code == code));

        var s = new PartySession { Id = Guid.NewGuid(), Code = code, Name = name, CreatedAt = Now };
        var host = new Participant { Id = Guid.NewGuid(), SessionId = s.Id, Nickname = nick, IsHost = true, Token = NewToken(), JoinedAt = Now };
        db.Sessions.Add(s);
        db.Participants.Add(host);
        await db.SaveChangesAsync();
        return new JoinResponse(code, host.Token, host.Id);
    }

    public async Task<JoinResponse> JoinAsync(string code, JoinRequest req)
    {
        var s = await db.Sessions.FirstOrDefaultAsync(x => x.Code == code.ToUpper())
                ?? throw new AppException("Nie ma takiej imprezy.", 404);
        if (s.EndedAt != null) throw new AppException("Ta impreza już się skończyła.");
        var nick = Clean(req.Nickname, 40) ?? throw new AppException("Podaj ksywkę.");
        var p = new Participant { Id = Guid.NewGuid(), SessionId = s.Id, Nickname = nick, Token = NewToken(), JoinedAt = Now };
        db.Participants.Add(p);
        await db.SaveChangesAsync();
        await notifier.StateChanged(s.Id);
        await notifier.Notify(s.Id, $"{nick} dołączył(a) do imprezy 🎉");
        return new JoinResponse(s.Code, p.Token, p.Id);
    }

    public async Task<Participant> AuthAsync(string code, string? token, bool hostOnly = false)
    {
        if (string.IsNullOrEmpty(token)) throw new AppException("Brak tokenu uczestnika.", 401);
        var p = await db.Participants.AsNoTracking().Include(x => x.Session)
                    .FirstOrDefaultAsync(x => x.Token == token && x.Session.Code == code.ToUpper())
                ?? throw new AppException("Nie należysz do tej imprezy.", 401);
        if (hostOnly && !p.IsHost) throw new AppException("Tylko host może to zrobić.", 403);
        return p;
    }

    // ---------------- stan ----------------

    public async Task<SessionStateDto> StateAsync(Participant me)
    {
        var s = await db.Sessions.AsNoTracking().Include(x => x.Participants).FirstAsync(x => x.Id == me.SessionId);
        var active = await db.QueueItems.AsNoTracking()
            .Include(i => i.Votes).Include(i => i.AddedBy)
            .Where(i => i.SessionId == s.Id && (i.Status == QueueStatus.Queued || i.Status == QueueStatus.Playing))
            .ToListAsync();
        var history = await db.QueueItems.AsNoTracking()
            .Include(i => i.Votes).Include(i => i.AddedBy)
            .Where(i => i.SessionId == s.Id && (i.Status == QueueStatus.Played || i.Status == QueueStatus.Skipped))
            .OrderByDescending(i => i.FinishedAt).Take(30)
            .ToListAsync();

        var queued = active.Where(i => i.Status == QueueStatus.Queued).ToList();
        var fifo = queued.Where(i => !i.PlayNext).OrderBy(i => i.Seq).Select((i, idx) => (i.Id, idx)).ToDictionary(x => x.Id, x => x.idx);
        var ranked = QueueRanker.Rank(queued, s.MaxDrop);
        var playing = active.FirstOrDefault(i => i.Id == s.NowPlayingId);

        TrackDto Map(QueueItem i) => new(i.Id, i.Source, i.ExternalId, i.Title, i.Artist, i.ThumbnailUrl, i.DurationMs,
            i.AddedById, i.AddedBy.Nickname,
            i.Votes.Count(v => v.Value > 0), i.Votes.Count(v => v.Value < 0),
            i.Votes.FirstOrDefault(v => v.ParticipantId == me.Id)?.Value ?? 0,
            i.PlayNext, i.AdminOffset, fifo.GetValueOrDefault(i.Id, -1));

        return new SessionStateDto(
            s.Code, s.Name, s.EndedAt != null, s.Started, s.MaxDrop,
            me.Id, me.Nickname, me.IsHost,
            playing == null ? null : new NowPlayingDto(Map(playing), s.PositionMs, s.PositionAt, s.IsPaused),
            ranked.Select(Map).ToList(),
            history.Select(i => new HistoryDto(i.Id, i.Source, i.Title, i.Artist, i.ThumbnailUrl, i.AddedBy.Nickname,
                i.Votes.Count(v => v.Value > 0), i.Votes.Count(v => v.Value < 0), i.Status, i.FinishedAt)).ToList(),
            s.Participants.OrderBy(x => x.JoinedAt).Select(x => new ParticipantDto(x.Id, x.Nickname, x.IsHost)).ToList(),
            s.SpotifyTokens != null, s.SpotifyDeviceName,
            await youtube.IsSearchEnabledAsync(), await spotify.IsConfiguredAsync());
    }

    // ---------------- kolejka ----------------

    public async Task AddAsync(Participant me, AddTrackRequest req)
    {
        var externalId = Clean(req.ExternalId, 200) ?? throw new AppException("Brak identyfikatora utworu.");
        if (req.Source == TrackSource.Spotify && !externalId.StartsWith("spotify:track:"))
            throw new AppException("Nieprawidłowy utwór Spotify.");
        if (req.Source == TrackSource.YouTube && YouTubeService.ParseVideoId(externalId) != externalId)
            throw new AppException("Nieprawidłowy film YouTube.");

        string title;
        using (await locks.AcquireAsync(me.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == me.SessionId);
            if (s.EndedAt != null) throw new AppException("Impreza się skończyła.");
            var dup = await db.QueueItems.AnyAsync(i => i.SessionId == s.Id && i.Source == req.Source && i.ExternalId == externalId
                                                        && (i.Status == QueueStatus.Queued || i.Status == QueueStatus.Playing));
            if (dup) throw new AppException("Ten utwór już jest w kolejce.", 409);

            var seq = (await db.QueueItems.Where(i => i.SessionId == s.Id).MaxAsync(i => (long?)i.Seq) ?? 0) + 1;
            var item = new QueueItem
            {
                Id = Guid.NewGuid(), SessionId = s.Id, Source = req.Source, ExternalId = externalId,
                Title = Clean(req.Title, 300) ?? externalId, Artist = Clean(req.Artist, 300),
                ThumbnailUrl = Clean(req.ThumbnailUrl, 500), DurationMs = req.DurationMs,
                AddedById = me.Id, AddedAt = Now, Seq = seq, Status = QueueStatus.Queued
            };
            title = item.Title;
            db.QueueItems.Add(item);
            await db.SaveChangesAsync();

            if (s.Started && s.NowPlayingId == null && !s.IsPaused)
                await AdvanceAsync(s, QueueStatus.Played);
        }
        await notifier.StateChanged(me.SessionId);
        await notifier.Notify(me.SessionId, $"{me.Nickname} dodał(a): {title}");
    }

    public async Task VoteAsync(Participant me, Guid itemId, int value)
    {
        value = Math.Sign(value);
        using (await locks.AcquireAsync(me.SessionId))
        {
            var item = await db.QueueItems.FirstOrDefaultAsync(i => i.Id == itemId && i.SessionId == me.SessionId)
                       ?? throw new AppException("Nie ma takiego utworu.", 404);
            if (item.Status is not (QueueStatus.Queued or QueueStatus.Playing))
                throw new AppException("Na ten utwór nie można już głosować.");
            var vote = await db.Votes.FirstOrDefaultAsync(v => v.QueueItemId == itemId && v.ParticipantId == me.Id);
            if (value == 0) { if (vote != null) db.Votes.Remove(vote); }
            else if (vote == null) db.Votes.Add(new Vote { Id = Guid.NewGuid(), QueueItemId = itemId, ParticipantId = me.Id, Value = (short)value, At = Now });
            else { vote.Value = (short)value; vote.At = Now; }
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(me.SessionId);
    }

    public async Task RemoveAsync(Participant me, Guid itemId)
    {
        using (await locks.AcquireAsync(me.SessionId))
        {
            var item = await db.QueueItems.FirstOrDefaultAsync(i => i.Id == itemId && i.SessionId == me.SessionId)
                       ?? throw new AppException("Nie ma takiego utworu.", 404);
            if (item.Status != QueueStatus.Queued) throw new AppException("Można usuwać tylko utwory czekające w kolejce.");
            if (!me.IsHost && item.AddedById != me.Id) throw new AppException("Możesz usuwać tylko swoje utwory.", 403);
            item.Status = QueueStatus.Removed;
            item.FinishedAt = Now;
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(me.SessionId);
    }

    /// <summary>Admin: przesuń o jedną pozycję w górę (-1) lub w dół (+1).</summary>
    public async Task MoveAsync(Participant host, Guid itemId, int delta)
    {
        delta = Math.Sign(delta);
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            var queued = await db.QueueItems.Include(i => i.Votes)
                .Where(i => i.SessionId == s.Id && i.Status == QueueStatus.Queued).ToListAsync();
            var item = queued.FirstOrDefault(i => i.Id == itemId) ?? throw new AppException("Nie ma takiego utworu w kolejce.", 404);
            if (item.PlayNext)
            {
                if (delta > 0) { item.PlayNext = false; item.PlayNextAt = null; }
            }
            else
            {
                var regular = QueueRanker.Rank(queued, s.MaxDrop).Where(i => !i.PlayNext).ToList();
                var idx = regular.IndexOf(item);
                if (idx + delta >= 0 && idx + delta < regular.Count)
                {
                    // zamień się miejscami z sąsiadem
                    var other = regular[idx + delta];
                    item.AdminOffset += delta;
                    other.AdminOffset -= delta;
                }
                else if (delta < 0 && idx == 0)
                {
                    item.PlayNext = true; item.PlayNextAt = Now;
                }
            }
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
    }

    public async Task PlayNextAsync(Participant host, Guid itemId)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var item = await db.QueueItems.FirstOrDefaultAsync(i => i.Id == itemId && i.SessionId == host.SessionId && i.Status == QueueStatus.Queued)
                       ?? throw new AppException("Nie ma takiego utworu w kolejce.", 404);
            item.PlayNext = true;
            item.PlayNextAt = Now;
            item.AdminOffset = 0;
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
    }

    // ---------------- odtwarzanie ----------------

    public async Task StartAsync(Participant host)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            s.Started = true;
            if (s.NowPlayingId == null) await AdvanceAsync(s, QueueStatus.Played);
            else if (s.IsPaused) await ResumeInternalAsync(s);
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
    }

    public async Task PauseAsync(Participant host)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            if (s.NowPlayingId == null || s.IsPaused) return;
            var item = await db.QueueItems.FirstAsync(i => i.Id == s.NowPlayingId);
            s.PositionMs = EstimatePosition(s);
            s.PositionAt = Now;
            s.IsPaused = true;
            if (item.Source == TrackSource.Spotify) await TrySpotify(s, ct => spotify.PauseAsync(s, ct));
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
    }

    public async Task ResumeAsync(Participant host)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            await ResumeInternalAsync(s);
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
    }

    private async Task ResumeInternalAsync(PartySession s)
    {
        if (s.NowPlayingId == null || !s.IsPaused) return;
        var item = await db.QueueItems.FirstAsync(i => i.Id == s.NowPlayingId);
        s.IsPaused = false;
        s.PositionAt = Now;
        if (item.Source == TrackSource.Spotify) await TrySpotify(s, ct => spotify.ResumeAsync(s, ct));
    }

    public async Task SkipAsync(Participant host)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            s.Started = true;
            await AdvanceAsync(s, QueueStatus.Skipped);
        }
        await notifier.StateChanged(host.SessionId);
    }

    /// <summary>Odtwarzacz (telefon hosta) zgłasza koniec utworu YouTube.</summary>
    public async Task EndedAsync(Participant host, EndedRequest req)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            if (s.NowPlayingId != req.ItemId) return; // już obsłużone
            if (req.Error != null) await notifier.Notify(s.Id, $"Nie da się odtworzyć utworu ({req.Error}) – pomijam.", "error");
            await AdvanceAsync(s, req.Error == null ? QueueStatus.Played : QueueStatus.Skipped);
        }
        await notifier.StateChanged(host.SessionId);
    }

    public async Task ProgressAsync(Participant host, ProgressRequest req)
    {
        bool changed = false;
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            if (s.NowPlayingId != req.ItemId) return;
            s.PositionMs = req.PositionMs;
            s.PositionAt = Now;
            if (req.DurationMs is > 0)
            {
                var item = await db.QueueItems.FirstAsync(i => i.Id == req.ItemId);
                if (item.DurationMs == null || Math.Abs(item.DurationMs.Value - req.DurationMs.Value) > 2000)
                {
                    item.DurationMs = req.DurationMs;
                    changed = true;
                }
            }
            await db.SaveChangesAsync();
        }
        await notifier.Progress(host.SessionId, req.ItemId, req.PositionMs, req.DurationMs, req.IsPlaying);
        if (changed) await notifier.StateChanged(host.SessionId);
    }

    /// <summary>
    /// Kończy bieżący utwór i uruchamia następny wg rankingu. Wołać pod blokadą sesji;
    /// zapisuje zmiany i wysyła powiadomienia (poza StateChanged – to robi wołający).
    /// </summary>
    public async Task AdvanceAsync(PartySession s, QueueStatus finishedAs)
    {
        var current = s.NowPlayingId == null ? null : await db.QueueItems.FirstOrDefaultAsync(i => i.Id == s.NowPlayingId);
        var wasSpotify = current?.Source == TrackSource.Spotify;
        if (current is { Status: QueueStatus.Playing })
        {
            current.Status = finishedAs;
            current.FinishedAt = Now;
        }

        var queued = await db.QueueItems.Include(i => i.Votes)
            .Where(i => i.SessionId == s.Id && i.Status == QueueStatus.Queued).ToListAsync();
        var next = QueueRanker.Rank(queued, s.MaxDrop).FirstOrDefault();

        s.NowPlayingId = next?.Id;
        s.PositionMs = 0;
        s.PositionAt = Now;
        s.IsPaused = false;
        s.EndingNotified = false;

        if (next != null)
        {
            next.Status = QueueStatus.Playing;
            next.StartedAt = Now;
            next.PlayNext = false;
            next.AdminOffset = 0;
            if (next.Source == TrackSource.Spotify) await TrySpotify(s, ct => spotify.PlayAsync(s, next.ExternalId, ct));
            else if (wasSpotify) await TrySpotify(s, ct => spotify.PauseAsync(s, ct), quiet: true);
        }
        else if (wasSpotify) await TrySpotify(s, ct => spotify.PauseAsync(s, ct), quiet: true);

        await db.SaveChangesAsync();

        if (next == null && s.Started && s.EndedAt == null)
        {
            await notifier.Notify(s.Id, "Kolejka jest pusta – dodajcie coś! 🎶", "warn");
            _ = push.SendToSessionAsync(s.Id, s.Name, "Muzyka się skończyła – dodaj utwór do kolejki! 🎶", $"/p/{s.Code}");
        }
    }

    private async Task TrySpotify(PartySession s, Func<CancellationToken, Task> action, bool quiet = false)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await action(cts.Token);
        }
        catch (Exception ex) when (ex is AppException or HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("Spotify: {Msg}", ex.Message);
            if (!quiet) await notifier.Notify(s.Id, ex is AppException ? ex.Message : "Spotify nie odpowiada.", "error");
        }
    }

    public static int EstimatePosition(PartySession s)
    {
        var pos = s.PositionMs ?? 0;
        if (!s.IsPaused && s.PositionAt != null) pos += (int)(DateTimeOffset.UtcNow - s.PositionAt.Value).TotalMilliseconds;
        return pos;
    }

    // ---------------- ustawienia sesji / koniec ----------------

    public async Task SetMaxDropAsync(Participant host, int maxDrop)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            s.MaxDrop = Math.Clamp(maxDrop, 0, 20);
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
    }

    public async Task EndAsync(Participant host)
    {
        using (await locks.AcquireAsync(host.SessionId))
        {
            var s = await db.Sessions.FirstAsync(x => x.Id == host.SessionId);
            if (s.EndedAt != null) return;
            var current = s.NowPlayingId == null ? null : await db.QueueItems.FirstOrDefaultAsync(i => i.Id == s.NowPlayingId);
            if (current != null)
            {
                current.Status = QueueStatus.Played;
                current.FinishedAt = Now;
                if (current.Source == TrackSource.Spotify) await TrySpotify(s, ct => spotify.PauseAsync(s, ct), quiet: true);
            }
            s.NowPlayingId = null;
            s.Started = false;
            s.EndedAt = Now;
            await db.SaveChangesAsync();
        }
        await notifier.StateChanged(host.SessionId);
        await notifier.Notify(host.SessionId, "Impreza zakończona – zobacz podsumowanie! 🏆");
    }

    // ---------------- podsumowanie ----------------

    public async Task<SummaryDto> SummaryAsync(Participant me)
    {
        var s = await db.Sessions.AsNoTracking().Include(x => x.Participants).FirstAsync(x => x.Id == me.SessionId);
        var items = await db.QueueItems.AsNoTracking().Include(i => i.Votes).Include(i => i.AddedBy)
            .Where(i => i.SessionId == s.Id && i.Status != QueueStatus.Removed)
            .OrderBy(i => i.StartedAt ?? DateTimeOffset.MaxValue).ThenBy(i => i.Seq)
            .ToListAsync();
        var votes = items.SelectMany(i => i.Votes).ToList();

        SummaryTrackDto T(QueueItem i) => new(i.Title, i.Artist, i.Source, i.AddedBy.Nickname,
            i.Votes.Count(v => v.Value > 0), i.Votes.Count(v => v.Value < 0), i.Status);

        var played = items.Where(i => i.Status == QueueStatus.Played).ToList();
        var people = s.Participants.Select(p =>
        {
            var mine = items.Where(i => i.AddedById == p.Id).ToList();
            return new SummaryPersonDto(p.Nickname, mine.Count,
                mine.Sum(i => i.Votes.Count(v => v.Value > 0)), mine.Sum(i => i.Votes.Count(v => v.Value < 0)),
                votes.Count(v => v.ParticipantId == p.Id));
        }).OrderByDescending(p => p.LikesReceived - p.HatesReceived).ThenByDescending(p => p.Added).ToList();

        return new SummaryDto(s.Name, s.CreatedAt, s.EndedAt, s.Participants.Count,
            played.Count, items.Count(i => i.Status == QueueStatus.Skipped),
            votes.Count(v => v.Value > 0), votes.Count(v => v.Value < 0),
            items.Count(i => i.Source == TrackSource.YouTube), items.Count(i => i.Source == TrackSource.Spotify),
            played.Sum(i => (long)(i.DurationMs ?? 0)),
            items.Where(i => i.Votes.Any(v => v.Value > 0)).OrderByDescending(i => i.Votes.Sum(v => v.Value)).Take(5).Select(T).ToList(),
            items.Where(i => i.Votes.Any(v => v.Value < 0)).OrderBy(i => i.Votes.Sum(v => v.Value)).Take(3).Select(T).ToList(),
            people,
            items.Select(T).ToList());
    }

    // ---------------- pomocnicze ----------------

    private static string? Clean(string? v, int max)
    {
        if (string.IsNullOrWhiteSpace(v)) return null;
        v = v.Trim();
        return v.Length > max ? v[..max] : v;
    }

    private static string NewCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return string.Create(6, 0, (span, _) =>
        {
            for (var i = 0; i < span.Length; i++) span[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        });
    }

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
}

