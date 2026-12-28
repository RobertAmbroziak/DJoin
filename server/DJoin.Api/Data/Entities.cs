using System.ComponentModel.DataAnnotations;

namespace DJoin.Api.Data;

public enum TrackSource { YouTube = 0, Spotify = 1 }

public enum QueueStatus { Queued = 0, Playing = 1, Played = 2, Skipped = 3, Removed = 4 }

/// <summary>Ustawienia aplikacji (klucze API itp.) – wartości zaszyfrowane Data Protection.</summary>
public class AppSetting
{
    [Key, MaxLength(100)] public string Key { get; set; } = "";
    public string? Value { get; set; }
}

public class PartySession
{
    public Guid Id { get; set; }
    [MaxLength(12)] public string Code { get; set; } = "";
    [MaxLength(200)] public string Name { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>O ile maksymalnie pozycji utwór może spaść względem kolejności dodania.</summary>
    public int MaxDrop { get; set; } = 3;

    /// <summary>Host wcisnął Start – kolejne utwory lecą automatycznie.</summary>
    public bool Started { get; set; }
    public bool IsPaused { get; set; }

    public Guid? NowPlayingId { get; set; }
    public int? PositionMs { get; set; }
    public DateTimeOffset? PositionAt { get; set; }
    public bool EndingNotified { get; set; }

    /// <summary>Tokeny Spotify hosta (JSON, zaszyfrowany).</summary>
    public string? SpotifyTokens { get; set; }
    [MaxLength(200)] public string? SpotifyDeviceId { get; set; }
    [MaxLength(200)] public string? SpotifyDeviceName { get; set; }

    public List<Participant> Participants { get; set; } = [];
    public List<QueueItem> Items { get; set; } = [];
}

public class Participant
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public PartySession Session { get; set; } = null!;
    [MaxLength(40)] public string Nickname { get; set; } = "";
    [MaxLength(64)] public string Token { get; set; } = "";
    public bool IsHost { get; set; }
    public DateTimeOffset JoinedAt { get; set; }
}

public class QueueItem
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public PartySession Session { get; set; } = null!;
    public TrackSource Source { get; set; }
    [MaxLength(200)] public string ExternalId { get; set; } = "";
    [MaxLength(300)] public string Title { get; set; } = "";
    [MaxLength(300)] public string? Artist { get; set; }
    [MaxLength(500)] public string? ThumbnailUrl { get; set; }
    public int? DurationMs { get; set; }

    public Guid AddedById { get; set; }
    public Participant AddedBy { get; set; } = null!;
    public DateTimeOffset AddedAt { get; set; }
    /// <summary>Numer kolejny dodania w sesji (kolejność FIFO).</summary>
    public long Seq { get; set; }

    public QueueStatus Status { get; set; }
    /// <summary>Ręczne przesunięcie przez admina (ujemne = wyżej).</summary>
    public int AdminOffset { get; set; }
    public bool PlayNext { get; set; }
    public DateTimeOffset? PlayNextAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    public List<Vote> Votes { get; set; } = [];
}

public class Vote
{
    public Guid Id { get; set; }
    public Guid QueueItemId { get; set; }
    public QueueItem QueueItem { get; set; } = null!;
    public Guid ParticipantId { get; set; }
    public Participant Participant { get; set; } = null!;
    /// <summary>+1 like, -1 hate.</summary>
    public short Value { get; set; }
    public DateTimeOffset At { get; set; }
}

public class PushSub
{
    public Guid Id { get; set; }
    public Guid ParticipantId { get; set; }
    public Participant Participant { get; set; } = null!;
    [MaxLength(1000)] public string Endpoint { get; set; } = "";
    [MaxLength(200)] public string P256dh { get; set; } = "";
    [MaxLength(200)] public string Auth { get; set; } = "";
}

