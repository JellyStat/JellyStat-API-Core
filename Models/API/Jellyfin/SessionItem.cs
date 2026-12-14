using Jellystat_API_Core.Models.API.Base;
using Newtonsoft.Json;
using System.Runtime.Serialization;

namespace Jellystat_API_Core.Models.API.Jellyfin
{
    public class SessionItem : BaseSessionItem
    {

        [JsonProperty("NowPlayingItem")]
        public NowPlayingItem? NowPlayingItemInternal { private get; set; }

        [JsonProperty("TranscodingInfo")]
        public TranscodingInfo? TranscodingInfoInternal { private get; set; }


        [JsonIgnore]
        public override BaseNowPlayingItem? NowPlayingItem
        {
            get => NowPlayingItemInternal;
            set => NowPlayingItemInternal = value as NowPlayingItem;
        }

        [JsonIgnore]
        public override BaseTranscodingInfo? TranscodingInfo
        {
            get => TranscodingInfoInternal;
            set => TranscodingInfoInternal = value as TranscodingInfo;

        }

        public PlayState? PlayState { get; set; }

        public override bool Paused
        {
            get => PlayState?.IsPaused ?? false;
            set
            {
                PlayState ??= new PlayState();
                PlayState.IsPaused = value;
            }
        }

        public override bool IsDirectPlay
        {
            get
            {
                if (TranscodingInfo == null) return PlayMethod != "Transcode";

                // Audio-only items have no video codec
                bool videoCopied = TranscodingInfo.IsVideoDirect || string.IsNullOrEmpty(TranscodingInfo.VideoCodec);
                return videoCopied && TranscodingInfo.IsAudioDirect;
            }
            set
            {
                PlayState ??= new PlayState();
                PlayState.PlayMethod = value ? "DirectPlay" : "Transcode";
            }
        }
        public override string PlayMethod
        {
            get => PlayState?.PlayMethod ?? (PlayState?.PlayMethod == "DirectPlay" ? "DirectPlay" : "Transcode");
        }

        public string? RemoteEndPoint { private get; set; }

        public override string IPAddress { get => RemoteEndPoint ?? ""; set => RemoteEndPoint = value; }

        public string? UserPrimaryImageTag { private get; set; }

        public override string? UserImageTag { get => UserPrimaryImageTag; set => UserPrimaryImageTag = value; }
        public SessionCapabilities? Capabilities { set => DeviceIconUrl = value?.IconUrl; }

        // Live TV reports position since tune-in; use the position within the airing programme instead
        [OnDeserialized]
        private void ApplyLiveTvPosition(StreamingContext _)
        {
            if (NowPlayingItem?.LiveTvPositionTicks is not long position) return;
            PlayState ??= new PlayState();
            PlayState.PositionTicks = position;
        }


    }
}
