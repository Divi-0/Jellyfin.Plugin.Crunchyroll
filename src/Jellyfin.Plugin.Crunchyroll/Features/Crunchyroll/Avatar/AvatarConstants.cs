using Jellyfin.Plugin.Crunchyroll.Common;

namespace Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar;

public static class AvatarConstants
{
    public const string GetAvatarSubRoute = $"crunchyroll/avatar";
    
    /// <summary>
    /// Avatars are downloaded from archive.org, which answers with 429 when it is called too fast
    /// </summary>
    public const int MaxParallelDownloads = 2;
}