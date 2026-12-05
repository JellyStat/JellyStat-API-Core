namespace Jellystat_API_Core.Data.Schema
{
    /// <summary>
    /// A JSON value a user stored under a key of their choosing. The API never reads the value: callers decide
    /// what it means. Owned by exactly one of a local user (LocalUserId) or a media server user (UserId), and
    /// deleted with them.
    /// </summary>
    public class UserData
    {
        public long Id { get; set; }
        public string? LocalUserId { get; set; }
        public string? UserId { get; set; }
        public required string Key { get; set; }

        /// <summary>Any JSON (jsonb).</summary>
        public required string Value { get; set; }

        /// <summary>UTF-8 size of Value as sent, counted against the owner's quota.</summary>
        public int Size { get; set; }

        /// <summary>Bumped on every write; sent as the ETag.</summary>
        public int Version { get; set; }

        public DateTime UpdatedAt { get; set; }

        public LocalUsers? LocalUser { get; set; }
        public Users? User { get; set; }
    }
}
