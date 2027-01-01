using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.Crunchyroll.Common.Persistence;
using Jellyfin.Plugin.Crunchyroll.Contracts.Reviews;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.Entites;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.ExtractComments;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.Entities;
using Jellyfin.Plugin.Crunchyroll.Tests.Integration.Shared;
using Jellyfin.Plugin.Crunchyroll.Tests.Shared.Faker;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Integration.Tests.Crunchyroll;

[Collection(CollectionNames.Plugin)]
public class EmptyRowsTests
{
    private const string PreviousMigration = "20250308154736_BaseEntity_For_CrunchyrollEntities";
    private static readonly CultureInfo Language = new("pt-BR");

    [Fact]
    public async Task RemovesOnlyEmptyNonEnglishRowsOnce_WhenDatabaseIsMigrated_GivenRowsOfOlderVersion()
    {
        //Arrange
        string id = CrunchyrollIdFaker.Generate();
        var reviews = CreateReviewsJson();
        const string comments = """[{"Author":"Author","Message":"Message"}]""";

        await using (var dbContext = new CrunchyrollDbContext())
        {
            await dbContext.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        }

        await InsertAsync(
            CreateComments(id, "pt-BR", "[]"), CreateComments(id, "pt-BR", "[]"), CreateComments(id, "de-DE", "[]"),
            CreateComments(id, "en-US", "[]"), CreateComments(id, "fr-FR", comments),
            CreateReviews(id, "pt-BR", "[]"), CreateReviews(id, "pt-BR", "[]"), CreateReviews(id, "de-DE", "[]"),
            CreateReviews(id, "en-US", "[]"), CreateReviews(id, "fr-FR", reviews));

        //Act
        await MigrateAsync();

        //Assert
        (await GetCommentsAsync(id)).Should().BeEquivalentTo([("en-US", "[]"), ("fr-FR", comments)]);
        (await GetReviewsAsync(id)).Should().BeEquivalentTo([("en-US", "[]"), ("fr-FR", reviews)]);

        //empty results of the new version are kept with the next start
        await InsertAsync(CreateComments(id, "pt-BR", "[]"), CreateReviews(id, "pt-BR", "[]"));
        await MigrateAsync();
        (await GetCommentsAsync(id)).Should().Contain(("pt-BR", "[]"));
        (await GetReviewsAsync(id)).Should().Contain(("pt-BR", "[]"));
    }

    [Fact]
    public async Task CommentsExist_WhenOnlyEmptyRowIsStored_GivenEpisodeId()
    {
        //Arrange
        string episodeId = CrunchyrollIdFaker.Generate();
        await InsertAsync(CreateComments(episodeId, "pt-BR", "[]"));

        //Act
        await using var dbContext = new CrunchyrollDbContext();
        var sut = new ExtractCommentsRepository(dbContext, NullLogger<ExtractCommentsRepository>.Instance);
        var result = await sut.CommentsForEpisodeExistsAsync(episodeId, CancellationToken.None);

        //Assert
        result.Value.Should().BeTrue();
    }

    [Fact]
    public async Task ReturnsReviews_WhenEmptyRowWasStoredFirst_GivenSeriesId()
    {
        //Arrange
        string seriesId = CrunchyrollIdFaker.Generate();
        await InsertAsync(CreateReviews(seriesId, "pt-BR", "[]"));
        await InsertAsync(CreateReviews(seriesId, "pt-BR", CreateReviewsJson()));

        //Act
        await using var dbContext = new CrunchyrollDbContext();
        var sut = new ReviewsRepistory(dbContext, NullLogger<ReviewsRepistory>.Instance);
        var result = await sut.GetReviewsForTitleIdAsync(seriesId, Language, CancellationToken.None);

        //Assert
        result.Value.Should().ContainSingle(x => x.Title == "Title");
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

    private static string CreateReviewsJson() => JsonSerializer.Serialize(new[]
    {
        new ReviewItem
        {
            Author = new ReviewItemAuthor { Username = "Author", AvatarUri = string.Empty },
            AuthorRating = 5,
            Title = "Title",
            Body = "Body",
            Rating = "1 out of 1",
            CreatedAt = new DateTime(2024, 1, 1)
        }
    });

    private static async Task MigrateAsync()
    {
        await using var dbContext = new CrunchyrollDbContext();
        await dbContext.Database.MigrateAsync();
    }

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
