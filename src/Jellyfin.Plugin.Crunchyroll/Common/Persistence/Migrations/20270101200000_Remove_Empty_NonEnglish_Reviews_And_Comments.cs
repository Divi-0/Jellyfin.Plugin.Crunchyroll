using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jellyfin.Plugin.Crunchyroll.Common.Persistence.Migrations
{
    /// <summary>
    /// Older versions searched portuguese pages with a wrong url and had no english fallback, so the stored empty
    /// results can be wrong. Without the row, the item is searched one more time. English results are not affected.
    /// </summary>
    public partial class Remove_Empty_NonEnglish_Reviews_And_Comments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DELETE FROM \"Comments\" WHERE \"Comments\" = '[]' AND \"Language\" NOT LIKE 'en%';");
            migrationBuilder.Sql("DELETE FROM \"Reviews\" WHERE \"Reviews\" = '[]' AND \"Language\" NOT LIKE 'en%';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            //removed rows only contained empty results, they are created again with the next search
        }
    }
}
