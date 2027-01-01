using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Jellyfin.Plugin.Crunchyroll.Common.Persistence;

public static class DbUpdateExceptionExtension
{
    /// <summary>
    /// SQLITE_CONSTRAINT_UNIQUE, see https://www.sqlite.org/rescode.html#constraint_unique
    /// </summary>
    private const int SqliteConstraintUnique = 2067;

    public static bool IsUniqueConstraintViolation(this DbUpdateException exception)
    {
        return exception.InnerException is SqliteException { SqliteExtendedErrorCode: SqliteConstraintUnique };
    }
}
