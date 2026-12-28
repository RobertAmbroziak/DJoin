using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using DJoin.Api.Data;

namespace DJoin.Api.Hubs;

/// <summary>Kanał czasu rzeczywistego: serwer wysyła "stateChanged", "notify", "progress".</summary>
public class PartyHub(AppDb db) : Hub
{
    public static string Group(Guid sessionId) => "s:" + sessionId;

    public async Task Join(string code, string token)
    {
        var p = await db.Participants.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Token == token && x.Session.Code == code.ToUpper());
        if (p == null) throw new HubException("Brak dostępu do sesji.");
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(p.SessionId));
    }
}

public sealed class PartyNotifier(IHubContext<PartyHub> hub)
{
    public Task StateChanged(Guid sessionId) =>
        hub.Clients.Group(PartyHub.Group(sessionId)).SendAsync("stateChanged");

    public Task Notify(Guid sessionId, string message, string kind = "info") =>
        hub.Clients.Group(PartyHub.Group(sessionId)).SendAsync("notify", new { message, kind });

    public Task Progress(Guid sessionId, Guid itemId, int positionMs, int? durationMs, bool isPlaying) =>
        hub.Clients.Group(PartyHub.Group(sessionId)).SendAsync("progress",
            new { itemId, positionMs, durationMs, isPlaying, at = DateTimeOffset.UtcNow });
}

