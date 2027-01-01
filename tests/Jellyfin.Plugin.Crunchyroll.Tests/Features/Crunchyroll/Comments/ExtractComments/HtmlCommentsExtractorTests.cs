using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Bogus;
using FluentAssertions;
using Jellyfin.Plugin.Crunchyroll.Configuration;
using Jellyfin.Plugin.Crunchyroll.Contracts.Comments;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.ExtractComments;
using Jellyfin.Plugin.Crunchyroll.Tests.Features.Crunchyroll.ExtractReviews.MockHelper;
using Microsoft.Extensions.Logging;
using RichardSzalay.MockHttp;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Features.Crunchyroll.Comments.ExtractComments;

public class HtmlCommentsExtractorTests
{
    private readonly HtmlCommentsExtractor _sut;
    private readonly MockHttpMessageHandler _mockHttpMessageHandler;
    private readonly PluginConfiguration _config;
    
    public HtmlCommentsExtractorTests()
    {
        _mockHttpMessageHandler = new MockHttpMessageHandler();
        var logger = Substitute.For<ILogger<HtmlCommentsExtractor>>();
        _config = new PluginConfiguration
        {
            WaybackMachineWaitTimeoutInSeconds = 1
        };

        _sut = new HtmlCommentsExtractor(_mockHttpMessageHandler.ToHttpClient(), logger, _config);
    }

    [Fact]
    public async Task ReturnsComments_WhenSuccessful_GivenValidUrl()
    {
        //Arrange
        var url = new Faker().Internet.Url();

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlCommentsResponse(url);
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        var comments = result.Value;
        comments.Should().NotBeEmpty();

        comments.Should().AllSatisfy(comment =>
        {
            comment.RepliesCount.Should().Be(0, "Replies are not readable in wayback machine");
        });
        
        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().Be(1);
    }

    [Fact]
    public async Task DeletedCommentsHaveZeroLikes_WhenSuccessful_GivenValidUrl()
    {
        //Arrange
        var url = new Faker().Internet.Url();

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlCommentsResponse(url);
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        var comments = result.Value;
        comments.Should().NotBeEmpty();

        comments.Where(x => x.Message == "[Kommentar gelöscht]").Should().AllSatisfy(comment =>
        {
            comment.Likes.Should().Be(0);
        });
        
        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().Be(1);
    }

    //Because text is not inside the html DOM
    [Fact]
    public async Task CommentsWithSpoilersAreIgnored_WhenSuccessful_GivenValidUrl()
    {
        //Arrange
        var url = new Faker().Internet.Url();

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlCommentsResponse(url);
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        var comments = result.Value;
        comments.Should().NotBeEmpty();

        comments.Should().AllSatisfy(comment =>
        {
            comment.Author.Should().NotBe("dinomarusic");
        });
        
        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().Be(1);
    }

    [Theory]
    [InlineData("71k", 71000, "en-US")]
    [InlineData("5k+", 5000, "en-US")]
    [InlineData("13.4k", 13400, "en-US")]
    [InlineData("Like", 0, "en-US")]
    [InlineData("Curtir", 0, "pt-BR")]
    [InlineData("1.2k", 1200, "pt-BR")]
    [InlineData("1,2 mil", 1200, "pt-BR")]
    [InlineData("1.234", 1234, "pt-BR")]
    [InlineData("1,234", 1234, "en-US")]
    [InlineData("1.5M", 1500000, "en-US")]
    [InlineData("3 xyz", 0, "en-US")]
    public async Task LikesTextIsConvertedToNumber_WhenSuccessful_GivenValidUrl(string likesAsString, 
        int likesAsNumber, string language)
    {
        //Arrange
        var url = new Faker().Internet.Url();

        var mockedRequest = _mockHttpMessageHandler.MockWaybackMachineUrlHtmlCommentsResponse(url, 
            "325</button>", $"{likesAsString}</button>");
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo(language), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        var comments = result.Value;

        comments.First(x => x.Author == "abc543").Likes.Should().Be(likesAsNumber);
        
        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().Be(1);
    }
    
    [Fact]
    public async Task RetriesAndReturnsComments_WhenRequestReturnedConnectionRefused_GivenValidUrl()
    {
        //Arrange
        var url = new Faker().Internet.Url();
        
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
                        Content = new StringContent(Properties.Resources.WaybackHtmlCrunchyrollComments, 
                            Encoding.UTF8, 
                            "text/html")
                    };
                }
                
                canellationTokenSource.Cancel();
                throw new HttpRequestException("error", new SocketException());
            });
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        var comments = result.Value;
        comments.Should().NotBeEmpty();

        comments.Should().AllSatisfy(comment =>
        {
            comment.RepliesCount.Should().Be(0, "Replies are not readable in wayback machine");
        });
        
        _mockHttpMessageHandler.GetMatchCount(mockedRequest).Should().Be(2);
    }

    [Fact]
    public async Task ReturnsEmptyList_WhenCommentsSectionHasNoComments_GivenValidUrl()
    {
        //Arrange
        var url = new Faker().Internet.Url();

        _mockHttpMessageHandler
            .When(url)
            .Respond("text/html", "<html><body><div class='erc-comments'></div></body></html>");
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("pt-BR"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEmpty();
    }

    [Fact]
    public async Task ReturnsCommentWithDefaults_WhenOptionalElementsAreMissing_GivenValidUrl()
    {
        //Arrange
        var url = new Faker().Internet.Url();

        _mockHttpMessageHandler
            .When(url)
            .Respond("text/html", CreateCommentsPage("<h5>author</h5><p>text</p>"));
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeEquivalentTo([new CommentItem
        {
            Author = "author",
            Message = "text",
            AvatarIconUri = string.Empty,
            Likes = 0,
            RepliesCount = 0
        }]);
    }

    [Theory]
    [InlineData("<h5>author</h5>")]
    [InlineData("<p>text</p>")]
    [InlineData("")]
    public async Task IgnoresOnlyUnreadableComment_WhenAuthorOrTextIsMissing_GivenValidUrl(string unreadableComment)
    {
        //Arrange
        var url = new Faker().Internet.Url();

        _mockHttpMessageHandler
            .When(url)
            .Respond("text/html", CreateCommentsPage(unreadableComment, "<h5>author</h5><p>text</p>"));
        
        //Act
        var result = await _sut.GetCommentsAsync(url, new CultureInfo("en-US"), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().ContainSingle().Which.Author.Should().Be("author");
    }

    private static string CreateCommentsPage(params string[] comments)
    {
        var commentElements = comments.Select(x => $"<div class='comment--p2rGy'>{x}</div>");
        return $"<html><body><div class='erc-comments'>{string.Concat(commentElements)}</div></body></html>";
    }
}