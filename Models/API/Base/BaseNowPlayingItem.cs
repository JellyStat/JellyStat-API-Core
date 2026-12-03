using Jellystat_API_Core.Attributes;
using Jellystat_API_Core.Enums;
using Newtonsoft.Json;

namespace Jellystat_API_Core.Models.API.Base
{
    public class BaseNowPlayingItem
    {
        //On a series, this is the episode id
        public virtual required string Id { get; set; }
        public virtual required string Name { get; set; }
        public virtual string? Container { get; set; }
        public virtual IList<string> Genres { get; set; } = new List<string>();
        public virtual bool? IsHD { get; set; }
        public virtual bool? IsFolder { get; set; }
        public virtual string? ParentId { get; set; }
        public virtual IList<BaseMediaStream> MediaStreams { get; set; } = new List<BaseMediaStream>();
        public virtual string ImageTag { get; set; } = "";
        public virtual string ImageHash { get; set; } = "";
        public virtual string? LocationType { get; set; }
        public virtual string? MediaType { get; set; }
        public virtual int? Width { get; set; }
        public virtual int? Height { get; set; }

        [JsonDefault(ItemTypes.Unknown)]
        public virtual ItemTypes Type { get; set; }
        public virtual IList<string> Providers { get; set; } = new List<string>();
        public virtual string? SeriesName { get; set; }
        public virtual string? SeriesId { get; set; }
        public virtual string? SeasonId { get; set; }
        public virtual BaseProgram? CurrentProgram { get; set; }

        // Live TV channels have no runtime of their own; the airing programme carries it
        private long _runtimeTicks = 0;
        public virtual long RuntimeTicks
        {
            get => _runtimeTicks == 0 && Type == ItemTypes.TvChannel ? CurrentProgram?.RunTimeTicks ?? 0 : _runtimeTicks;
            set => _runtimeTicks = value;
        }

        // Live TV: activity is tracked per programme, so the airing programme is the played item
        [JsonIgnore]
        public string ActivityItemId => Type == ItemTypes.TvChannel && !string.IsNullOrEmpty(CurrentProgram?.Id) ? CurrentProgram.Id : Id;

        // Live TV: how far into the airing programme it is, so position reads against RuntimeTicks like any other item
        [JsonIgnore]
        public long? LiveTvPositionTicks => Type == ItemTypes.TvChannel && CurrentProgram?.StartDate is DateTime start
            ? Math.Clamp((DateTime.UtcNow - start.ToUniversalTime()).Ticks, 0, RuntimeTicks)
            : null;
        public virtual int? ParentIndexNumber { get; set; }
        public virtual int? IndexNumber { get; set; }
    }
}
