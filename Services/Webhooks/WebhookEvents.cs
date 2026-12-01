namespace Jellystat_API_Core.Services.Webhooks
{
    public static class WebhookEvents
    {
        public const string PlaybackStarted = "playback.started";
        public const string PlaybackEnded = "playback.ended";
        /// <summary>A playback ended without passing MINIMUM_SECONDS_TO_INCLUDE_PLAYBACK, so it wasn't recorded as activity.</summary>
        public const string PlaybackBelowThreshold = "playback.below_threshold";
        public const string MediaAdded = "media.added";
        public const string SyncCompleted = "sync.completed";
        /// <summary>Sent by the Test button only; webhooks can't subscribe to it.</summary>
        public const string Test = "webhook.test";

        public static readonly string[] All = [PlaybackStarted, PlaybackEnded, PlaybackBelowThreshold, MediaAdded, SyncCompleted];
    }

    public static class WebhookTypes
    {
        /// <summary>application/json: the standard payload, or the webhook's own template.</summary>
        public const string Generic = "generic";
        /// <summary>Discord webhook: an embed per event (a template replaces it).</summary>
        public const string Discord = "discord";

        /// <summary>Gotify server: a title and message per event (a template replaces them). The secret is the application token.</summary>
        public const string Gotify = "gotify";

        /// <summary>ntfy topic URL: a title and message per event (a template replaces them). The secret is the access token.</summary>
        public const string Ntfy = "ntfy";

        public static readonly string[] All = [Generic, Discord, Gotify, Ntfy];
    }

    /// <summary>One occurrence of an event; Data is one of the Webhook*Data records below.</summary>
    public record WebhookEvent(string Event, string? ServerId, string? ServerName, object Data)
    {
        public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    }

    public record WebhookUser(string Id, string Name);

    /// <summary>ImageId is the item whose Primary image represents it, as the web UI's session cards pick it: the series, else the item.</summary>
    public record WebhookPlaybackItem(string Id, string Name, string Type, string? SeriesId, string? SeriesName, string? SeasonId,
        int? SeasonNumber, int? EpisodeNumber, long RuntimeSeconds, string ImageId)
    {
        public static string PosterId(string id, string? seriesId) => seriesId ?? id;
    }

    /// <summary>playback.started, playback.ended and playback.below_threshold; WatchedSeconds is only set when playback ends.</summary>
    public record WebhookPlaybackData(WebhookUser User, WebhookPlaybackItem Item, string? Client, string? Device, string? DeviceId,
        string? PlayMethod, long? WatchedSeconds);

    public record WebhookMediaItem(string Id, string Name, string Type, string LibraryId, string? LibraryName, string? ParentId, string? SeriesName)
    {
        /// <summary>"Series - Episode" for an episode, otherwise the item's name.</summary>
        public string Title => SeriesName != null ? $"{SeriesName} - {Name}" : Name;
    }

    /// <summary>media.added: Items holds the first MaxItems of Count.</summary>
    public record WebhookMediaAddedData(int Count, bool Truncated, IReadOnlyList<WebhookMediaItem> Items)
    {
        public const int MaxItems = 50;
    }

    public record WebhookSyncLibrary(string Id, string Name, string Type);

    /// <summary>sync.completed: a successful full sync, with the libraries it synced and the item counts it logged.</summary>
    public record WebhookSyncCompletedData(string SyncType, IReadOnlyList<WebhookSyncLibrary> Libraries, int Added, int Updated, int Archived, long DurationSeconds);

    public record WebhookTestData(string Message);

    public record WebhookDeliveryResult(bool Success, int? StatusCode, string? Error, long ElapsedMs);

    public static class WebhookSamples
    {
        private static readonly WebhookPlaybackItem SampleEpisode = new("sample-item-id", "Pilot", "Episode", "sample-series-id", "Sample Series", "sample-season-id", 1, 1, 2700, "sample-series-id");

        /// <summary>A realistic payload for each event, for tests and the token reference in the UI.</summary>
        public static WebhookEvent For(string eventKey, string? serverId, string? serverName) => eventKey switch
        {
            WebhookEvents.PlaybackStarted => new(eventKey, serverId, serverName,
                new WebhookPlaybackData(new("sample-user-id", "Sample User"), SampleEpisode, "Jellyfin Web", "Firefox", "sample-device-id", "DirectPlay", null)),
            WebhookEvents.PlaybackEnded => new(eventKey, serverId, serverName,
                new WebhookPlaybackData(new("sample-user-id", "Sample User"), SampleEpisode, "Jellyfin Web", "Firefox", "sample-device-id", "DirectPlay", 1520)),
            WebhookEvents.PlaybackBelowThreshold => new(eventKey, serverId, serverName,
                new WebhookPlaybackData(new("sample-user-id", "Sample User"), SampleEpisode, "Jellyfin Web", "Firefox", "sample-device-id", "DirectPlay", 12)),
            WebhookEvents.MediaAdded => new(eventKey, serverId, serverName,
                new WebhookMediaAddedData(2, false, [
                    new("sample-movie-id", "Sample Movie", "Movie", "sample-movies-id", "Movies", null, null),
                    new("sample-episode-id", "Pilot", "Episode", "sample-shows-id", "Shows", "sample-season-id", "Sample Series")
                ])),
            WebhookEvents.SyncCompleted => new(eventKey, serverId, serverName,
                new WebhookSyncCompletedData("full", [
                    new("sample-library-id", "Movies", "Movies"),
                    new("sample-library-id-2", "Shows", "Series")
                ], 12, 4810, 3, 95)),
            _ => new(WebhookEvents.Test, serverId, serverName, new WebhookTestData("Test notification from Jellystat"))
        };
    }
}
