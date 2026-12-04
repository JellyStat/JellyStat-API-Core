namespace Jellystat_API_Core.Data.Schema
{
    /// <summary>A library's total size on one (UTC) day, written at the end of each full sync.</summary>
    public class LibrarySizeHistory
    {
        public required string ServerId { get; set; }
        public required string LibraryId { get; set; }
        public required DateOnly Date { get; set; }
        public long Size { get; set; }
        public int ItemCount { get; set; }

        public Libraries? Library { get; set; }
    }
}
