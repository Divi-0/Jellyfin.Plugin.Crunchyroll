using Jellyfin.Plugin.Crunchyroll.Common.Persistence;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.Entites;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.ExtractComments;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.Entities;
using Jellyfin.Plugin.Crunchyroll.Tests.Shared.Faker;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Integration.Tests.Crunchyroll;

[Collection(CollectionNames.Plugin)]
public class DuplicateRowsTests
{
    private const string PreviousMigration = "20270101200000_Remove_Empty_NonEnglish_Reviews_And_Comments";

    [Fact]
    public async Task KeepsOneRowPerLanguage_WhenDatabaseIsMigrated_GivenDuplicateRowsOfOlderVersion()
    {
        //Arrange
        string id = CrunchyrollIdFaker.Generate();
        string otherId = CrunchyrollIdFaker.Generate();

        await using (var dbContext = new CrunchyrollDbContext())
        {
            await dbContext.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        //one insert per row, to have a defined order
        foreach (var (rowId, language, json) in new[]
                 {
                     (id, "en-US", "[]"), (id, "en-US", "[]"), (id, "en-US", "[]"),
                     (id, "pt-BR", "[]"), (id, "pt-BR", "[1]"), (id, "pt-BR", "[2]"),
                     (id, "de-DE", "[3]"),
                     (otherId, "en-US", "[4]")
                 })
        {
            await InsertAsync(CreateComments(rowId, language, json), CreateReviews(rowId, language, json));
        }

        //Act
        await using (var dbContext = new CrunchyrollDbContext())
        {
            await dbContext.Database.MigrateAsync();
        }

        //Assert
        (string, string)[] expectedRows = [("en-US", "[]"), ("pt-BR", "[1]"), ("de-DE", "[3]")];
        (await GetCommentsAsync(id)).Should().BeEquivalentTo(expectedRows);
        (await GetReviewsAsync(id)).Should().BeEquivalentTo(expectedRows);
        (await GetCommentsAsync(otherId)).Should().BeEquivalentTo([("en-US", "[4]")]);
        (await GetReviewsAsync(otherId)).Should().BeEquivalentTo([("en-US", "[4]")]);
    }

    [Fact]
    public async Task StoresCommentsOnce_WhenRefreshedInParallel_GivenSameEpisodeIdAndLanguage()
    {
        //Arrange
        string episodeId = CrunchyrollIdFaker.Generate();

        await using var firstDbContext = new CrunchyrollDbContext();
        await using var secondDbContext = new CrunchyrollDbContext();
        var first = new ExtractCommentsRepository(firstDbContext, NullLogger<ExtractCommentsRepository>.Instance);
        var second = new ExtractCommentsRepository(secondDbContext, NullLogger<ExtractCommentsRepository>.Instance);

        await first.AddCommentsAsync(CreateComments(episodeId, "en-US", "[1]"), CancellationToken.None);
        await second.AddCommentsAsync(CreateComments(episodeId, "en-US", "[2]"), CancellationToken.None);

        //Act
        var firstResult = await first.SaveChangesAsync(CancellationToken.None);
        var secondResult = await second.SaveChangesAsync(CancellationToken.None);

        //Assert
        firstResult.IsSuccess.Should().BeTrue();
        secondResult.IsSuccess.Should().BeTrue();
        (await GetCommentsAsync(episodeId)).Should().BeEquivalentTo([("en-US", "[1]")]);
    }

    [Fact]
    public async Task StoresReviewsOnce_WhenRefreshedInParallel_GivenSameSeriesIdAndLanguage()
    {
        //Arrange
        string seriesId = CrunchyrollIdFaker.Generate();

        await using var firstDbContext = new CrunchyrollDbContext();
        await using var secondDbContext = new CrunchyrollDbContext();
        var first = new ReviewsRepistory(firstDbContext, NullLogger<ReviewsRepistory>.Instance);
        var second = new ReviewsRepistory(secondDbContext, NullLogger<ReviewsRepistory>.Instance);

        await first.AddReviewsForTitleIdAsync(CreateReviews(seriesId, "en-US", "[1]"), CancellationToken.None);
        await second.AddReviewsForTitleIdAsync(CreateReviews(seriesId, "en-US", "[2]"), CancellationToken.None);

        //Act
        var firstResult = await first.SaveChangesAsync(CancellationToken.None);
        var secondResult = await second.SaveChangesAsync(CancellationToken.None);

        //Assert
        firstResult.IsSuccess.Should().BeTrue();
        secondResult.IsSuccess.Should().BeTrue();
        (await GetReviewsAsync(seriesId)).Should().BeEquivalentTo([("en-US", "[1]")]);
    }

    private static EpisodeComments CreateComments(string episodeId, string language, string json) => new()
    {
        CrunchyrollEpisodeId = episodeId,
        Comments = json,
        Language = language
    };

    private static TitleReviews CreateReviews(string seriesId, string language, string json) => new()
    {
        CrunchyrollSeriesId = seriesId,
        Reviews = json,
        Language = language
    };

    private static async Task<List<(string, string)>> GetCommentsAsync(string episodeId)
    {
        await using var dbContext = new CrunchyrollDbContext();
        var rows = await dbContext.Comments.Where(x => x.CrunchyrollEpisodeId == episodeId).ToListAsync();
        return rows.Select(x => (x.Language, x.Comments)).ToList();
    }

    private static async Task<List<(string, string)>> GetReviewsAsync(string seriesId)
    {
        await using var dbContext = new CrunchyrollDbContext();
        var rows = await dbContext.Reviews.Where(x => x.CrunchyrollSeriesId == seriesId).ToListAsync();
        return rows.Select(x => (x.Language, x.Reviews)).ToList();
    }

    private static async Task InsertAsync(params object[] entities)
    {
        await using var dbContext = new CrunchyrollDbContext();
        await dbContext.AddRangeAsync(entities);
        await dbContext.SaveChangesAsync();
    }
}
