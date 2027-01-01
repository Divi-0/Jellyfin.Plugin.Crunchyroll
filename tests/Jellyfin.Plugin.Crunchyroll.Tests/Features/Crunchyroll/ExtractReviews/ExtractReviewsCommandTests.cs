using System.Globalization;
using System.Text.Json;
using System.Web;
using AutoFixture;
using Bogus;
using FluentAssertions;
using FluentResults;
using Jellyfin.Plugin.Crunchyroll.Configuration;
using Jellyfin.Plugin.Crunchyroll.Contracts.Reviews;
using Jellyfin.Plugin.Crunchyroll.Domain;
using Jellyfin.Plugin.Crunchyroll.Domain.Constants;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar.AddAvatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.Entities;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.ExtractReviews;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.GetReviews;
using Jellyfin.Plugin.Crunchyroll.Features.WaybackMachine.Client;
using Jellyfin.Plugin.Crunchyroll.Features.WaybackMachine.Client.Dto;
using Jellyfin.Plugin.Crunchyroll.Tests.Shared.Fixture;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Features.Crunchyroll.ExtractReviews;

public class ExtractReviewsCommandTests
{
    private readonly IFixture _fixture;
    
    private readonly ExtractReviewsCommandHandler _sut;
    private readonly IWaybackMachineClient _waybackMachineClient;
    private readonly PluginConfiguration _config;
    private readonly IHtmlReviewsExtractor _htmlReviewsExtractor;
    private readonly IAddReviewsRepistory _repistory;
    private readonly IGetReviewsRepository _repository;
    private readonly IAddAvatarService _addAvatarService;
    
    public ExtractReviewsCommandTests()
    {
        _fixture = new Fixture()
            .Customize(new WaybackMachineSearchResponseCustomization());
        
        _waybackMachineClient = Substitute.For<IWaybackMachineClient>();
        _config = new PluginConfiguration();
        _htmlReviewsExtractor = Substitute.For<IHtmlReviewsExtractor>();
        _repistory = Substitute.For<IAddReviewsRepistory>();
        _repository = Substitute.For<IGetReviewsRepository>();
        var logger = Substitute.For<ILogger<ExtractReviewsCommandHandler>>();
        _addAvatarService = Substitute.For<IAddAvatarService>();
        _sut = new ExtractReviewsCommandHandler(_waybackMachineClient, _config, _htmlReviewsExtractor, 
            _repistory, _repository, logger, _addAvatarService);
    }

    [Fact]
    public async Task ReturnsSuccess_WhenSnapshotFound_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        var webArchiveOrgUri = new UriBuilder(Uri.UriSchemeHttp, "web.archive.org").ToString();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(searchResponses)));

        var reviews = _fixture.CreateMany<ReviewItem>().ToList();

        var archivedImageUrls = new Dictionary<ReviewItem, string>();
        foreach (var review in reviews)
        {
            var archivedImageUrl = new Faker().Internet.UrlWithPath(fileExt: "png");
            var uri = $"{webArchiveOrgUri}im_/{archivedImageUrl}";
            
            review.Author.AvatarUri = uri;
            archivedImageUrls[review] = archivedImageUrl;
        }

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);
        
        var url = Path.Combine(
            _config.ArchiveOrgUrl, 
            "web", 
            searchResponses.Last().Timestamp.ToString("yyyyMMddHHmmss"),
            _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
            "series",
            titleId,
            slugTitle)
            .Replace('\\', '/');
        
        _htmlReviewsExtractor
            .GetReviewsAsync(url,  Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>(reviews)));

        TitleReviews? actualTitleReviews = null;
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Do<TitleReviews>(x => actualTitleReviews = x),
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        foreach (var review in reviews)
        {
            _addAvatarService
                .AddAvatarIfNotExists(review.Author.AvatarUri, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(archivedImageUrls[review]));
        }
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _repistory
            .Received(1)
            .GetSeriesSlugTitle(titleId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(
                Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/{titleId}/{slugTitle}"))),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
        
        await _htmlReviewsExtractor
            .Received(1)
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        
        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());

        actualTitleReviews.Should().NotBeNull();
        var actualReviews = JsonSerializer.Deserialize<ReviewItem[]>(actualTitleReviews!.Reviews);
        actualReviews!.Should().AllSatisfy(x =>
        {
            x.Author.AvatarUri.Should().NotContain(webArchiveOrgUri);
        });
    }

    [Fact]
    public async Task StoresReviewsEntityWithZeroReviews_WhenSearchResultIsEmpty_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);
        
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>([])));

        TitleReviews? actualTitleReviews = null;
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Do<TitleReviews>(x => actualTitleReviews = x),
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(
                Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/{titleId}/{slugTitle}"))),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
        
        await _htmlReviewsExtractor
            .DidNotReceive()
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        
        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());

        actualTitleReviews.Should().NotBeNull();
        actualTitleReviews!.Reviews.Should().Be(JsonSerializer.Serialize(Array.Empty<ReviewItem>()));
    }
    
    [Fact]
    public async Task CrunchyrollUrlIsWithoutLanguagePath_WhenTwoLetterIsoLanguageNameEn_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Fail<IReadOnlyList<SearchResponse>>("error")));
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        _ = await _sut.Handle(command, CancellationToken.None);

        //Assert
        //just check if the crunchyroll url has not "en" in path
        
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(
                Arg.Is<string>(x => !x.Contains(HttpUtility.UrlEncode("/en/"))),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StoresAvatarImages_WhenSnapshotFound_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(searchResponses)));

        var reviews = _fixture.CreateMany<ReviewItem>().ToList();
        var url = Path.Combine(
            _config.ArchiveOrgUrl, 
            "web", 
            searchResponses.Last().Timestamp.ToString("yyyyMMddHHmmss"),
            _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
            "series",
            titleId,
            slugTitle)
            .Replace('\\', '/');
        
        _htmlReviewsExtractor
            .GetReviewsAsync(url, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>(reviews)));
        
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

         _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        foreach (var review in reviews)
        {
            _addAvatarService
                .AddAvatarIfNotExists(review.Author.AvatarUri, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(review.Author.AvatarUri));
        }
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        reviews.Should().AllSatisfy(x =>
        {
            _addAvatarService
                .Received(1)
                .AddAvatarIfNotExists(x.Author.AvatarUri, Arg.Any<CancellationToken>());
        });
        
        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReturnsFailed_WhenSearchFails_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);
        
        var error = "error";
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Fail<IReadOnlyList<SearchResponse>>(error)));
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(x => x.Message == error);

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StoresEmptyReviews_WhenExtractReviewsFails_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);
        
        var searchResponse = _fixture.CreateMany<SearchResponse>(1).ToList();
        
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(searchResponse)));

        var url = Path.Combine(
                _config.ArchiveOrgUrl, 
                "web", 
                searchResponse.Last().Timestamp.ToString("yyyyMMddHHmmss"),
                _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
                "series",
                titleId,
                slugTitle)
            .Replace('\\', '/');
        
        var error = "error123";
        _htmlReviewsExtractor
            .GetReviewsAsync(url, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Fail<IReadOnlyList<ReviewItem>>(error)));

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
        
        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(
                Arg.Is<TitleReviews>(x => JsonSerializer.Deserialize<ReviewItem[]>(x.Reviews, new JsonSerializerOptions())!.Length == 0),
                Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReturnsAlreadyHasReviews_WhenTitleHasAlreadyReviews_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())!
            .Returns(Result.Ok(_fixture.Create<IReadOnlyList<ReviewItem>>()));
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.TitleAlreadyHasReviews);

        await _repository
            .Received(1)
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetriesNextTimestamp_WhenHtmlHadInvalidFormat_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(searchResponses)));

        var htmlUrls = new List<string>();
        
        for (var i = searchResponses.Count - 1; i > 0; i--)
        {
            var failedUrl = Path.Combine(
                    _config.ArchiveOrgUrl, 
                    "web", 
                    searchResponses[i].Timestamp.ToString("yyyyMMddHHmmss"),
                    _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
                    "series",
                    titleId,
                    slugTitle)
                .Replace('\\', '/');
            
            htmlUrls.Add(failedUrl);
        
            _htmlReviewsExtractor
                .GetReviewsAsync(failedUrl, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage)));
        }
        
        var reviews = _fixture.CreateMany<ReviewItem>().ToList();
        var url = Path.Combine(
                _config.ArchiveOrgUrl, 
                "web", 
                searchResponses.First().Timestamp.ToString("yyyyMMddHHmmss"),
                _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
                "series",
                titleId,
                slugTitle)
            .Replace('\\', '/');
        
        htmlUrls.Add(url);
        
        _htmlReviewsExtractor
            .GetReviewsAsync(url, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>(reviews)));
        
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        foreach (var review in reviews)
        {
            _addAvatarService
                .AddAvatarIfNotExists(review.Author.AvatarUri, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(review.Author.AvatarUri));
        }
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        foreach (var expectedUrl in htmlUrls)
        {
            await _htmlReviewsExtractor
                .Received(1)
                .GetReviewsAsync(expectedUrl, new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        }
        
        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetriesNextTimestamp_WhenHtmlRequestFailed_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        
        _waybackMachineClient.SearchAsync(
                Arg.Any<string>(),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(searchResponses)));

        var htmlUrls = new List<string>();
        
        for (var i = searchResponses.Count - 1; i > 0; i--)
        {
            var failedUrl = Path.Combine(
                    _config.ArchiveOrgUrl, 
                    "web", 
                    searchResponses[i].Timestamp.ToString("yyyyMMddHHmmss"),
                    _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
                    "series",
                    titleId,
                    slugTitle)
                .Replace('\\', '/');
            
            htmlUrls.Add(failedUrl);
        
            _htmlReviewsExtractor
                .GetReviewsAsync(failedUrl, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlUrlRequestFailed)));
        }
        
        var reviews = _fixture.CreateMany<ReviewItem>().ToList();
        var url = Path.Combine(
                _config.ArchiveOrgUrl, 
                "web", 
                searchResponses.First().Timestamp.ToString("yyyyMMddHHmmss"),
                _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1],
                "series",
                titleId,
                slugTitle)
            .Replace('\\', '/');
        
        htmlUrls.Add(url);
        
        _htmlReviewsExtractor
            .GetReviewsAsync(url, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>(reviews)));
        
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        foreach (var review in reviews)
        {
            _addAvatarService
                .AddAvatarIfNotExists(review.Author.AvatarUri, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(review.Author.AvatarUri));
        }
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        htmlUrls.Should().AllSatisfy(expectedUrl =>
        {
            _htmlReviewsExtractor
                .Received(1)
                .GetReviewsAsync(expectedUrl, new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        });
        
        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenRepositoryGetSlugTitleFailed_GivenTitleId()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        

        var error = Guid.NewGuid().ToString();
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail(error));
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(error);

        await _repistory
            .Received(1)
            .GetSeriesSlugTitle(titleId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .DidNotReceive()
            .SearchAsync(
                Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/{titleId}/{slugTitle}"))),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
        
        await _htmlReviewsExtractor
            .DidNotReceive()
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        
        await _repistory
            .DidNotReceive()
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .DidNotReceive()
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenRepositoryGetSlugTitleReturnedNull_GivenTitleId()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<string?>(null));
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("en-US")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(ErrorCodes.NotFound);

        await _repistory
            .Received(1)
            .GetSeriesSlugTitle(titleId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .DidNotReceive()
            .SearchAsync(
                Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/{titleId}/{slugTitle}"))),
                Arg.Is<DateTime>(x => x.Year == 2024 && x.Month == 7 && x.Day == 10),
                Arg.Any<CancellationToken>());
        
        await _htmlReviewsExtractor
            .DidNotReceive()
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        
        await _repistory
            .DidNotReceive()
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());

        await _repistory
            .DidNotReceive()
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallsBackToEnglishPage_WhenLocalizedUrlHasNoSnapshot_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        var localizedUrl = HttpUtility.UrlEncode($"crunchyroll.com/pt-br/series/{titleId}/{slugTitle}");
        var englishUrl = HttpUtility.UrlEncode($"crunchyroll.com/series/{titleId}/{slugTitle}");
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _waybackMachineClient
            .SearchAsync(localizedUrl, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([]));

        var searchResponse = _fixture.Create<SearchResponse>();
        _waybackMachineClient
            .SearchAsync(englishUrl, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([searchResponse]));

        var reviews = _fixture.CreateMany<ReviewItem>().ToList();
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>>(reviews));

        _addAvatarService
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));

        TitleReviews? actualTitleReviews = null;
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Do<TitleReviews>(x => actualTitleReviews = x),
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("pt-BR")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        //the fallback page is english, so it has to be parsed as english
        await _htmlReviewsExtractor
            .Received(1)
            .GetReviewsAsync(
                Arg.Is<string>(x => x.EndsWith(
                    $"/web/{searchResponse.Timestamp:yyyyMMddHHmmss}/crunchyroll.com/series/{titleId}/{slugTitle}")),
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        //stored with the requested language, otherwise the reviews are not found for the item
        actualTitleReviews.Should().NotBeNull();
        actualTitleReviews!.Language.Should().Be("pt-BR");
        JsonSerializer.Deserialize<ReviewItem[]>(actualTitleReviews.Reviews)
            .Should().BeEquivalentTo(reviews);
    }
    
    [Fact]
    public async Task DoesNotFallBackToEnglishPage_WhenFallbackIsDisabled_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = false;
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([]));

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("pt-BR")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/pt-br/series/{titleId}/{slugTitle}"))), 
                Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task DoesNotFallBackToEnglishPage_WhenLocalizedPageHasReviews_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([_fixture.Create<SearchResponse>()]));

        _addAvatarService
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));

        var items = _fixture.CreateMany<ReviewItem>().ToList();
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>>(items));

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("pt-BR")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        
        await _htmlReviewsExtractor
            .Received(1)
            .GetReviewsAsync(Arg.Is<string>(x => x.Contains($"/pt-br/series/{titleId}/{slugTitle}")),
                new CultureInfo("pt-BR"),
                Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailedAndStoresNothing_WhenFallbackSearchFails_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var titleId = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));
        
        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Ok<IReadOnlyList<SearchResponse>>([]), 
                Result.Fail<IReadOnlyList<SearchResponse>>("error"));
        
        //Act
        var command = new ExtractReviewsCommand()
        {
            TitleId = titleId,
            SlugTitle = slugTitle,
            Language = new CultureInfo("pt-BR")
        };

        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();

        await _repistory
            .DidNotReceive()
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallsBackToEnglishPage_WhenLocalizedSnapshotsAreNotUsable_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _addAvatarService
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));

        //wayback machine returns the oldest snapshot first
        var snapshots = Enumerable.Range(1, 3)
            .Select(day => _fixture.Create<SearchResponse>() with { Timestamp = new DateTime(2024, 6, day) })
            .ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(snapshots));

        //only loading screens were archived
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Is<string>(x => x.Contains("/pt-br/series/")), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage));

        var items = _fixture.CreateMany<ReviewItem>().ToList();
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Is<string>(x => x.Contains("crunchyroll.com/series/")), new CultureInfo("en-US"), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>>(items));

        TitleReviews actual = null!;
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Do<TitleReviews>(x => actual = x), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("pt-BR") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        actual.Language.Should().Be("pt-BR");
        JsonSerializer.Deserialize<ReviewItem[]>(actual.Reviews).Should().BeEquivalentTo(items);

        //all localized snapshots are tried from newest to oldest, after that the newest english snapshot
        Received.InOrder(() =>
        {
            _htmlReviewsExtractor.GetReviewsAsync(Arg.Is<string>(x => x.Contains("/20240603000000/crunchyroll.com/pt-br/series/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
            _htmlReviewsExtractor.GetReviewsAsync(Arg.Is<string>(x => x.Contains("/20240602000000/crunchyroll.com/pt-br/series/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
            _htmlReviewsExtractor.GetReviewsAsync(Arg.Is<string>(x => x.Contains("/20240601000000/crunchyroll.com/pt-br/series/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
            _htmlReviewsExtractor.GetReviewsAsync(Arg.Is<string>(x => x.Contains("/20240603000000/crunchyroll.com/series/")), new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task UsesOlderLocalizedSnapshot_WhenNewestIsNotUsable_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = _fixture.Create<string>();
        var slugTitle = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        _addAvatarService
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));

        //wayback machine returns the oldest snapshot first
        var snapshots = Enumerable.Range(1, 3)
            .Select(day => _fixture.Create<SearchResponse>() with { Timestamp = new DateTime(2024, 6, day) })
            .ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(snapshots));

        var items = _fixture.CreateMany<ReviewItem>().ToList();
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage),
                Result.Ok<IReadOnlyList<ReviewItem>>(items));

        TitleReviews actual = null!;
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Do<TitleReviews>(x => actual = x), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("pt-BR") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        JsonSerializer.Deserialize<ReviewItem[]>(actual.Reviews).Should().BeEquivalentTo(items);

        await _htmlReviewsExtractor
            .Received(2)
            .GetReviewsAsync(Arg.Is<string>(x => x.Contains("/pt-br/series/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DoesNotSearchAgain_WhenEmptyReviewsAreStored_GivenTitleId()
    {
        //Arrange
        var titleId = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>([]));

        //Act
        var command = new ExtractReviewsCommand { TitleId = titleId, Language = new CultureInfo("pt-BR") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.TitleAlreadyHasReviews);

        await _waybackMachineClient
            .DidNotReceive()
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnsFailedAndStoresNothing_WhenNewestSnapshotRequestFailsAndNothingWasFound_GivenId(bool isOlderPageEmpty)
    {
        //Arrange
        var id = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>(2).ToList()));

        //older page: has a section without entries, or only the loading screen was archived
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlUrlRequestFailed),
                isOlderPageEmpty
                    ? Result.Ok<IReadOnlyList<ReviewItem>>([])
                    : Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage));

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("en-US") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.HtmlUrlRequestFailed);

        await _htmlReviewsExtractor
            .Received(2)
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>());

        await _repistory
            .DidNotReceive()
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DoesNotFallBackToEnglishPageAndStoresNothing_WhenLocalizedSnapshotRequestFails_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>(3).ToList()));

        //loading screen, failed download, loading screen
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>())
            .Returns(
                Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage),
                Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlUrlRequestFailed),
                Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage));

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("pt-BR") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.HtmlUrlRequestFailed);

        //only the localized page is searched and all of its snapshots are tried
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _htmlReviewsExtractor
            .Received(3)
            .GetReviewsAsync(Arg.Is<string>(x => x.Contains("/pt-br/series/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
        await _htmlReviewsExtractor
            .DidNotReceive()
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>());

        await _repistory
            .DidNotReceive()
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReturnsFailedAndStoresNothing_WhenFallbackSnapshotRequestFails_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Ok<IReadOnlyList<SearchResponse>>([]),
                Result.Ok<IReadOnlyList<SearchResponse>>([_fixture.Create<SearchResponse>()]));

        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlUrlRequestFailed));

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("pt-BR") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.HtmlUrlRequestFailed);

        await _repistory
            .DidNotReceive()
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallsBackToEnglishPage_WhenLocalizedPageHasNoReviews_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _addAvatarService
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([_fixture.Create<SearchResponse>()]));

        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>>([]));

        var items = _fixture.CreateMany<ReviewItem>().ToList();

        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>>(items));

        TitleReviews actual = null!;
        _repistory
            .AddReviewsForTitleIdAsync(Arg.Do<TitleReviews>(x => actual = x), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("pt-BR") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        actual.Language.Should().Be("pt-BR");
        JsonSerializer.Deserialize<ReviewItem[]>(actual.Reviews).Should().BeEquivalentTo(items);
    }

    [Fact]
    public async Task StoresEmptyReviews_WhenNoSnapshotContainsReviewsPage_GivenTitleId()
    {
        //Arrange
        var id = _fixture.Create<string>();

        _repository
            .GetReviewsForTitleIdAsync(id, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>(2).ToList()));

        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<ReviewItem>>(ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage));

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractReviewsCommand { TitleId = id, Language = new CultureInfo("en-US") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Is<TitleReviews>(x => x.Reviews == TitleReviews.EmptyReviews), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LimitsParallelAvatarDownloads_WhenManyReviewsFound_GivenTitleId()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>().ToList())));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>(_fixture.CreateMany<ReviewItem>(20).ToList())));

        var runningDownloads = 0;
        var maxRunningDownloads = 0;
        var downloadsLock = new Lock();
        _addAvatarService
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(callInfo => new ValueTask<Result<string>>(DownloadAsync(callInfo.ArgAt<string>(0))));

        async Task<Result<string>> DownloadAsync(string uri)
        {
            lock (downloadsLock)
            {
                maxRunningDownloads = Math.Max(maxRunningDownloads, ++runningDownloads);
            }

            await Task.Delay(20);

            lock (downloadsLock)
            {
                runningDownloads--;
            }

            return Result.Ok(uri);
        }

        //Act
        var command = new ExtractReviewsCommand { TitleId = titleId, Language = new CultureInfo("en-US") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        maxRunningDownloads.Should().BeInRange(1, AvatarConstants.MaxParallelDownloads);
    }

    [Fact]
    public async Task StoresReviewWithoutAvatarDownload_WhenReviewHasNoAvatar_GivenTitleId()
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>().ToList())));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        var review = _fixture.Create<ReviewItem>();
        review.Author.AvatarUri = string.Empty;
        
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>([review])));

        //Act
        var command = new ExtractReviewsCommand { TitleId = titleId, Language = new CultureInfo("en-US") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _addAvatarService
            .DidNotReceive()
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>());

        await _repistory
            .Received(1)
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestsSameAvatarOnlyOnce_WhenMultipleReviewsHaveTheSameAvatar_GivenTitleId(bool isDownloadSuccessful)
    {
        //Arrange
        var titleId = _fixture.Create<string>();
        const string avatarUri = "http://web.archive.org/web/20240205003102im_/https://static.crunchyroll.com/default.png";
        const string archivedUri = "https://static.crunchyroll.com/default.png";
        
        _repository
            .GetReviewsForTitleIdAsync(titleId, Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<ReviewItem>?>(null));

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>().ToList())));

        _repistory
            .GetSeriesSlugTitle(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.Create<string>());

        _repistory
            .AddReviewsForTitleIdAsync(Arg.Any<TitleReviews>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repistory
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        var reviews = _fixture.CreateMany<ReviewItem>(5).ToList();
        reviews.ForEach(x => x.Author.AvatarUri = avatarUri);
        _htmlReviewsExtractor
            .GetReviewsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result.Ok<IReadOnlyList<ReviewItem>>(reviews)));

        _addAvatarService
            .AddAvatarIfNotExists(avatarUri, Arg.Any<CancellationToken>())
            .Returns(isDownloadSuccessful ? Result.Ok(archivedUri) : Result.Fail<string>("error"));

        //Act
        var command = new ExtractReviewsCommand { TitleId = titleId, Language = new CultureInfo("en-US") };
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        reviews.Should().AllSatisfy(x => x.Author.AvatarUri.Should().Be(isDownloadSuccessful ? archivedUri : avatarUri));

        await _addAvatarService
            .Received(1)
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}