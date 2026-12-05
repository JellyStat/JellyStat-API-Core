namespace Jellystat_API_Core.Data.BackupsSchema
{
    public class BackupUserData
    {
        public long Id { get; set; }
        public string? LocalUserId { get; set; }
        public string? UserId { get; set; }
        public required string Key { get; set; }
        public required string Value { get; set; }
        public int Size { get; set; }
        public int Version { get; set; }
        public DateTime UpdatedAt { get; set; }
    }
}
