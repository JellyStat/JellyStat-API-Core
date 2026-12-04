namespace Jellystat_API_Core.Data.BackupsSchema
{
    public class BackupLibrarySizeHistory
    {
        public required string ServerId { get; set; }
        public required string LibraryId { get; set; }
        public required DateOnly Date { get; set; }
        public long Size { get; set; }
        public int ItemCount { get; set; }
    }
}
