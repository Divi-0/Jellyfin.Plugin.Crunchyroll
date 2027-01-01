using System;

namespace Jellyfin.Plugin.Crunchyroll.Common.Constants;

public static class CrunchyrollDates
{
    /// <summary>
    /// Crunchyroll removed all reviews and comments on this day, only older snapshots can contain them
    /// </summary>
    public static readonly DateTime ReviewsAndCommentsRemoved = new DateTime(2024, 07, 10);
}
