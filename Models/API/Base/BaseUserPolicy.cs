namespace Jellystat_API_Core.Models.API.Base
{
    /// <summary>The parts of a Jellyfin/Emby user's policy that decide which libraries they can view.</summary>
    public class BaseUserPolicy
    {
        public bool EnableAllFolders { get; set; }
        public List<string>? EnabledFolders { get; set; }

        /// <summary>
        /// Whether the policy lets the user view a library.
        /// </summary>
        public bool CanView(string libraryId)
        {
            return EnableAllFolders || EnabledFolders?.Contains(libraryId) == true;
        }
    }
}
