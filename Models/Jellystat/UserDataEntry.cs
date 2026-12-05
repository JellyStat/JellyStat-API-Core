using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellystat_API_Core.Models.Jellystat
{
    public class UserDataEntry
    {
        public string Key { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
        public int Size { get; set; }

        /// <summary>Same as the ETag header, without quotes.</summary>
        public int Version { get; set; }

        /// <summary>Only sent when the list is asked for values.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public JsonElement? Value { get; set; }
    }
}
