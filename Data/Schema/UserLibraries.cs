namespace Jellystat_API_Core.Data.Schema
{
    /// <summary>A library the user may view, as set in Jellyfin/Emby. Kept up to date by SyncTask.</summary>
    public class UserLibraries
    {
        public required string UserId { get; set; }
        public required string ServerId { get; set; }
        public required string LibraryId { get; set; }

        public Users? User { get; set; }
        public Libraries? Library { get; set; }
    }
}
