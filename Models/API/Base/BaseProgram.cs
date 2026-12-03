namespace Jellystat_API_Core.Models.API.Base
{
    // The guide programme airing on a Live TV channel (NowPlayingItem.CurrentProgram)
    public class BaseProgram
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public long? RunTimeTicks { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
    }
}
