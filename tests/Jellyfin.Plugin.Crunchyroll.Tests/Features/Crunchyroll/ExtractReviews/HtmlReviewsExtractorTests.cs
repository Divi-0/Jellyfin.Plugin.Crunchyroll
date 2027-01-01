using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using AutoFixture;
using FluentAssertions;
using Jellyfin.Plugin.Crunchyroll.Configuration;
using Jellyfin.Plugin.Crunchyroll.Contracts.Reviews;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.ExtractReviews;
using Jellyfin.Plugin.Crunchyroll.Tests.Features.Crunchyroll.ExtractReviews.MockHelper;
using Microsoft.Extensions.Logging;
using RichardSzalay.MockHttp;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Features.Crunchyroll.ExtractReviews;

public class HtmlReviewsExtractorTests
{
    private readonly Fixture _fixture;
    
    private readonly HtmlReviewsExtractor _sut;
    private readonly MockHttpMessageHandler _mockHttpMessageHandler;

    public HtmlReviewsExtractorTests()
    {
        _fixture = new Fixture();
        
        _mockHttpMessageHandler = new MockHttpMessageHandler();
        var logger = Substitute.For<ILogger<HtmlReviewsExtractor>>();
        var config = new PluginConfiguration
        {
            WaybackMachineWaitTimeoutInSeconds = 1
        };
        _sut = new HtmlReviewsExtractor(_mockHttpMessageHandler.ToHttpClient(), logger, config);
    }

    [Fact]
    public async Task ReturnsListOfReviews_WhenExtractHtmlFromGivenHtmlResponse_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlReviewsResponse(url);
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNullOrEmpty();
        result.Value.Should().AllSatisfy(x =>
        {
            var textContainsAtLeastTwoUniqueNumbersRegex = new Regex(@"(\D*\d){2,}");
            var match = textContainsAtLeastTwoUniqueNumbersRegex.Match(x.Rating);
            match.Success.Should().BeTrue();
        });

        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().BePositive();
    }

    [Fact]
    public async Task ReturnsZeroReviews_WhenAllHaveSpoilers_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlReviewsResponseWithSpoiler(url);
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEmpty();
        
        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().BePositive();
    }

    [Fact]
    public async Task ReturnsFailed_WhenUrlRequestIsNotSuccessfull_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlReviewsResponseFails(url, HttpStatusCode.BadRequest);
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.HtmlUrlRequestFailed);

        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().BePositive();
    }

    [Fact]
    public async Task ReturnsFailed_WhenHttpClientThrowsException_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlReviewsResponseThrows(url, new TimeoutException());
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.HtmlUrlRequestFailed);

        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().BePositive();
    }

    [Fact]
    public async Task ReturnsFailed_WhenCrunchyrollHtmlIsInvalid_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlReviewsResponseInvalidHtml(url, new TimeoutException());
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().Contain(x => x.Message == ExtractReviewsErrorCodes.HtmlExtractorInvalidCrunchyrollReviewsPage);

        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().BePositive();
    }

    [Fact]
    public async Task ReturnsEmptyCreatedAt_WhenDateCanNotBeParsed_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlReviewsResponseInvalidDate(url);
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNullOrEmpty();
        result.Value.Should().Contain(x => 
            x.CreatedAt.Day == 1 && 
            x.CreatedAt.Month == 1 && 
            x.CreatedAt.Year == 0001, 
            "a date cannot be parsed");

        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().BePositive();
    }
    
    [Fact]
    public async Task RetriesAndReturnsListOfReviews_WhenRequestReturnedConnectionRefused_GivenUrl()
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;
        
        var canellationTokenSource = new CancellationTokenSource();
        
        var mockedRequest = _mockHttpMessageHandler
            .When(url)
            .Respond(_ =>
            {
                if (canellationTokenSource.IsCancellationRequested)
                {
                    return new HttpResponseMessage()
                    {
                        StatusCode = HttpStatusCode.OK,
                        Content = new StringContent(Properties.Resources.WaybackHtmlCrunchyrollReviews, 
                            Encoding.UTF8, 
                            "text/html")
                    };
                }
                
                canellationTokenSource.Cancel();
                throw new HttpRequestException("error", new SocketException());
            });
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().NotBeNullOrEmpty();

        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().Be(2);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<div class='review__meta--a'></div><div class='star-rating-controls--a'></div><div class='review-votings__votes-section--a'></div>")]
    [InlineData("<div class='star-rating-controls--a'><svg></svg></div>")]
    public async Task ReturnsReviewWithDefaults_WhenOptionalElementsAreMissing_GivenUrl(string optionalElements)
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        _mockHttpMessageHandler
            .When(url)
            .Respond("text/html", CreateReviewsPage($"<h5>author</h5><p>text</p>{optionalElements}"));
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEquivalentTo([new ReviewItem
        {
            Author = new ReviewItemAuthor { Username = "author", AvatarUri = string.Empty },
            AuthorRating = 0,
            Title = string.Empty,
            Body = "text",
            Rating = string.Empty,
            CreatedAt = default
        }]);
    }

    [Theory]
    [InlineData("<h5>author</h5>")]
    [InlineData("<p>text</p>")]
    [InlineData("")]
    public async Task IgnoresOnlyUnreadableReview_WhenAuthorOrTextIsMissing_GivenUrl(string unreadableReview)
    {
        //Arrange
        var url = _fixture.Create<Uri>().AbsoluteUri;

        _mockHttpMessageHandler
            .When(url)
            .Respond("text/html", CreateReviewsPage(unreadableReview, "<h5>author</h5><p>text</p>"));
        
        //Act
        var result = await _sut.GetReviewsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle().Which.Author.Username.Should().Be("author");
    }

    private static string CreateReviewsPage(params string[] reviews)
    {
        var reviewElements = reviews.Select(x => $"<div class='review--ejEdl'>{x}</div>");
        return $"<html><body><div class='erc-reviews'>{string.Concat(reviewElements)}</div></body></html>";
    }
}