using DJoin.Api.Data;

namespace DJoin.Api;

public record TrackDto(
    Guid Id, TrackSource Source, string ExternalId, string Title, string? Artist, string? ThumbnailUrl,
    int? DurationMs, Guid AddedById, string AddedBy, int Likes, int Hates, int MyVote,
    bool PlayNext, int AdminOffset, int FifoPosition);

public record NowPlayingDto(TrackDto Track, int? PositionMs, DateTimeOffset? PositionAt, bool IsPaused);

public record HistoryDto(Guid Id, TrackSource Source, string Title, string? Artist, string? ThumbnailUrl,
    string AddedBy, int Likes, int Hates, QueueStatus Status, DateTimeOffset? FinishedAt);

public record ParticipantDto(Guid Id, string Nickname, bool IsHost);

public record SessionStateDto(
    string Code, string Name, bool Ended, bool Started, int MaxDrop,
    Guid MeId, string MyNickname, bool IsHost,
    NowPlayingDto? NowPlaying, List<TrackDto> Queue, List<HistoryDto> History,
    List<ParticipantDto> Participants,
    bool SpotifyConnected, string? SpotifyDeviceName,
    bool YouTubeSearchEnabled, bool SpotifyEnabled);

public record SearchResultDto(TrackSource Source, string ExternalId, string Title, string? Artist,
    string? ThumbnailUrl, int? DurationMs);

public record AddTrackRequest(TrackSource Source, string ExternalId, string Title, string? Artist,
    string? ThumbnailUrl, int? DurationMs);

public record CreateSessionRequest(string Name, string Nickname);
public record JoinRequest(string Nickname);
public record JoinResponse(string Code, string Token, Guid ParticipantId);
public record VoteRequest(int Value);
public record MoveRequest(int Delta);
public record ProgressRequest(Guid ItemId, int PositionMs, int? DurationMs, bool IsPlaying);
public record EndedRequest(Guid ItemId, string? Error);
public record SessionSettingsRequest(int MaxDrop);
public record DeviceRequest(string DeviceId, string? Name);
public record PushSubRequest(string Endpoint, PushKeys Keys);
public record PushKeys(string P256dh, string Auth);

public record PinRequest(string Pin, string? CurrentPin, string? SetupCode);
public record SettingsDto(
    bool YouTubeApiKeySet, string? YouTubeApiKeyHint,
    string? SpotifyClientId, bool SpotifyClientSecretSet,
    string? PublicBaseUrl, string SpotifyRedirectUri, string EffectiveBaseUrl, bool BaseUrlFixed);
/// <summary>null = bez zmian, "" = wyczyść.</summary>
public record SettingsUpdate(string? YouTubeApiKey, string? SpotifyClientId, string? SpotifyClientSecret, string? PublicBaseUrl);

public record SummaryTrackDto(string Title, string? Artist, TrackSource Source, string AddedBy, int Likes, int Hates, QueueStatus Status);
public record SummaryPersonDto(string Nickname, int Added, int LikesReceived, int HatesReceived, int VotesGiven);
public record SummaryDto(
    string Name, DateTimeOffset CreatedAt, DateTimeOffset? EndedAt,
    int Participants, int TracksPlayed, int TracksSkipped, int TotalLikes, int TotalHates,
    int YouTubeCount, int SpotifyCount, long PlayedMs,
    List<SummaryTrackDto> TopTracks, List<SummaryTrackDto> MostHated,
    List<SummaryPersonDto> People, List<SummaryTrackDto> AllTracks);

