using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Jellyfin.Plugin.Crunchyroll.Common.Persistence.Migrations
{
    /// <summary>
    /// Older versions stored the same reviews/comments several times, which would violate the unique indexes.
    /// Only one row per id and language is kept: the oldest one with content or else the oldest empty one.
    /// </summary>
    public partial class Unique_Reviews_And_Comments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DELETE FROM "Reviews" WHERE "Id" IN (
                    SELECT "Id" FROM (
                        SELECT "Id", ROW_NUMBER() OVER (
                            PARTITION BY "CrunchyrollSeriesId", "Language"
                            ORDER BY "Reviews" = '[]', rowid) AS "RowNumber"
                        FROM "Reviews")
                    WHERE "RowNumber" > 1);
                """);

            migrationBuilder.Sql(
                """
                DELETE FROM "Comments" WHERE "Id" IN (
                    SELECT "Id" FROM (
                        SELECT "Id", ROW_NUMBER() OVER (
                            PARTITION BY "CrunchyrollEpisodeId", "Language"
                            ORDER BY "Comments" = '[]', rowid) AS "RowNumber"
                        FROM "Comments")
                    WHERE "RowNumber" > 1);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_CrunchyrollSeriesId_Language",
                table: "Reviews",
                columns: new[] { "CrunchyrollSeriesId", "Language" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Comments_CrunchyrollEpisodeId_Language",
                table: "Comments",
                columns: new[] { "CrunchyrollEpisodeId", "Language" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Reviews_CrunchyrollSeriesId_Language",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Comments_CrunchyrollEpisodeId_Language",
                table: "Comments");
        }
    }
}
