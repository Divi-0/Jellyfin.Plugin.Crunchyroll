using System.Globalization;
using System.Text.Json;
using System.Web;
using AutoFixture;
using Bogus;
using FluentAssertions;
using FluentResults;
using Jellyfin.Plugin.Crunchyroll.Configuration;
using Jellyfin.Plugin.Crunchyroll.Contracts.Comments;
using Jellyfin.Plugin.Crunchyroll.Domain;
using Jellyfin.Plugin.Crunchyroll.Domain.Constants;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar.AddAvatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.Entites;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.ExtractComments;
using Jellyfin.Plugin.Crunchyroll.Features.WaybackMachine.Client;
using Jellyfin.Plugin.Crunchyroll.Features.WaybackMachine.Client.Dto;
using Jellyfin.Plugin.Crunchyroll.Tests.Shared.Faker;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Crunchyroll.Tests.Features.Crunchyroll.Comments.ExtractComments;

public class ExtractCommentsCommandHandlerTests
{
    private readonly ExtractCommentsCommandHandler _sut;

    private readonly IHtmlCommentsExtractor _htmlCommentsExtractor;
    private readonly IExtractCommentsRepository _repository;
    private readonly IWaybackMachineClient _waybackMachineClient;
    private readonly IAddAvatarService _addAvatarService;
    private readonly PluginConfiguration _config;
    
    private readonly Fixture _fixture;
    private readonly Faker _faker;
    
    public ExtractCommentsCommandHandlerTests()
    {
        _fixture = new Fixture();
        _faker = new Faker();
        
        _htmlCommentsExtractor = Substitute.For<IHtmlCommentsExtractor>();
        _repository = Substitute.For<IExtractCommentsRepository>();
        _config = new PluginConfiguration();
        _waybackMachineClient = Substitute.For<IWaybackMachineClient>();
        _addAvatarService = Substitute.For<IAddAvatarService>();
        var logger = Substitute.For<ILogger<ExtractCommentsCommandHandler>>();

        _sut = new ExtractCommentsCommandHandler(_htmlCommentsExtractor, _repository, _config, 
            _waybackMachineClient, _addAvatarService, logger);
    }

    [Fact]
    public async Task StoresExtractedComments_WhenCommandSent_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        var comments = Enumerable.Range(0, 10).Select(_ => CommentItemFaker.Generate()).ToList();
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);

        EpisodeComments actualEpisodeComments = null!;
        _repository
            .AddCommentsAsync(Arg.Do<EpisodeComments>(x => actualEpisodeComments = x), 
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        var newAvatarUris = new List<string>();
        var oldAvatarUris = new List<string>();
        foreach (var comment in comments)
        {
            var archivedUri = _faker.Internet.UrlWithPath(fileExt: "png");
            newAvatarUris.Add(archivedUri);
            comment.AvatarIconUri = $"{comment.AvatarIconUri}/{archivedUri}";
            oldAvatarUris.Add((string)comment.AvatarIconUri.Clone());
            _addAvatarService
                .AddAvatarIfNotExists(comment.AvatarIconUri!, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(archivedUri));
        }
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _repository
            .Received(1)
            .GetEpisodeSlugTitleAsync(episodeId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/watch/{episodeId}/{episodeSlugTitle}"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .Received(1)
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains($"/watch/{episodeId}/{episodeSlugTitle}")),
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        await _repository
            .Received(1)
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
        
        actualEpisodeComments.CrunchyrollEpisodeId.Should().Be(episodeId);
        var actualComments = JsonSerializer.Deserialize<CommentItem[]>(actualEpisodeComments.Comments);
        actualComments.Should().BeEquivalentTo(comments, opt => opt
            .Excluding(x => x.AvatarIconUri));
        
        actualComments.Should().AllSatisfy(x =>
        {
            x.AvatarIconUri.Should().BeOneOf(newAvatarUris);
        });
        
        foreach (var oldAvatarUri in oldAvatarUris)
        {
            await _addAvatarService
                .Received()
                .AddAvatarIfNotExists(Arg.Is<string>(x => x == oldAvatarUri), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task StoresCommentsEntityWithZeroComments_WhenSearchResultIsEmpty_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);
        
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([]));

        EpisodeComments actualEpisodeComments = null!;
        _repository
            .AddCommentsAsync(Arg.Do<EpisodeComments>(x => actualEpisodeComments = x), 
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _repository
            .Received(1)
            .GetEpisodeSlugTitleAsync(episodeId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/watch/{episodeId}/{episodeSlugTitle}"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .DidNotReceive()
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains($"/watch/{episodeId}/{episodeSlugTitle}")), 
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        await _repository
            .Received(1)
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
        
        actualEpisodeComments.CrunchyrollEpisodeId.Should().Be(episodeId);
        actualEpisodeComments.Comments.Should().Be(JsonSerializer.Serialize(Array.Empty<CommentItem>()));
    }
    
    [Fact]
    public async Task CrunchyrollUrlIsWithoutLanguagePath_WhenTwoLetterIsoLanguageNameEn_GivenTitleIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);
        
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<SearchResponse>>("error"));

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        _ = await _sut.Handle(command, CancellationToken.None);

        //Assert
        //just check if the crunchyroll url has not "en" in path

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => !x.Contains(HttpUtility.UrlEncode("/en/"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task IgnoresAvatarUri_WhenUriIsEmpty_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        var comments = Enumerable.Range(0, 10).Select(_ => new CommentItem
        {
            Author = "Author",
            Message = "Message",
            AvatarIconUri = string.Empty
        }).ToList();
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(),  Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        await _addAvatarService
            .DidNotReceive()
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task IgnoresAvatarUri_WhenAddAvatarImageFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        var comments = Enumerable.Range(0, 10).Select(_ => CommentItemFaker.Generate()).ToList();
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);
        
        var newAvatarUris = new List<string>();
        foreach (var comment in comments)
        {
            var archivedUri = _faker.Internet.UrlWithPath(fileExt: "png");
            newAvatarUris.Add(archivedUri);
            comment.AvatarIconUri = $"{comment.AvatarIconUri}/{archivedUri}";
            _addAvatarService
                .AddAvatarIfNotExists(comment.AvatarIconUri!, Arg.Any<CancellationToken>())
                .Returns(Result.Fail("error"));
        }

        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        comments.Should().AllSatisfy(x =>
        {
            var isOneOf = newAvatarUris.Contains(x.AvatarIconUri!);
            isOneOf.Should().BeFalse();
        });

        foreach (var comment in comments)
        {
            await _addAvatarService
                .Received(1)
                .AddAvatarIfNotExists(comment.AvatarIconUri!, Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task ReturnsFailed_WhenWaybackMachineFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);
        
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .DidNotReceive()
            .GetCommentsAsync(Arg.Any<string>(), 
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StoresEmptyCommentsList_WhenExtractorFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);
        
        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail("error"));
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());
        
        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .Received(3)
            .GetCommentsAsync(Arg.Any<string>(), 
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        await _repository
            .Received(1)
            .AddCommentsAsync(Arg.Is<EpisodeComments>(x => x.Comments == JsonSerializer.Serialize(Array.Empty<CommentItem>(), new JsonSerializerOptions())), 
                Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReturnsSuccessAndIgnoresExtraction_WhenCommentsAlreadyExist_GivenEpisodeIdAndSlugTitleAndExistingComments()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(true);

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        
        await _repository
            .Received(1)
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>());

        await _waybackMachineClient
            .DidNotReceive()
            .SearchAsync(Arg.Any<string>(),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .DidNotReceive()
            .GetCommentsAsync(Arg.Any<string>(), 
                Arg.Any<CultureInfo>(),
                Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task TriesAllTimestampsAndStoresNothing_WhenEveryHtmlRequestFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlUrlRequestFailed));
        
        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractCommentsErrorCodes.HtmlUrlRequestFailed);

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/watch/{episodeId}/{episodeSlugTitle}"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());

        foreach (var searchResponse in searchResponses)
        {
            //Should call all searchResponses, because every request fails
            await _htmlCommentsExtractor
                .Received(1)
                .GetCommentsAsync(Arg.Is<string>(x => 
                        x.Contains($"/watch/{episodeId}/{episodeSlugTitle}") && 
                        x.Contains(searchResponse.Timestamp.ToString("yyyyMMddHHmmss"))), 
                    new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        }
        
        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task RetriesNextTimestamp_WhenHtmlIsInvalid_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlExtractorInvalidCrunchyrollCommentsPage));
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/watch/{episodeId}/{episodeSlugTitle}"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());

        foreach (var searchResponse in searchResponses)
        {
            //Should call all searchResponses, because every request fails
            await _htmlCommentsExtractor
                .Received(1)
                .GetCommentsAsync(Arg.Is<string>(x => 
                        x.Contains($"/watch/{episodeId}/{episodeSlugTitle}") && 
                        x.Contains(searchResponse.Timestamp.ToString("yyyyMMddHHmmss"))), 
                    new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        }
        
        await _repository
            .Received(1)
            .AddCommentsAsync(Arg.Is<EpisodeComments>(x => x.Comments == JsonSerializer.Serialize(Array.Empty<CommentItem>(), new JsonSerializerOptions())), 
                Arg.Any<CancellationToken>());
        
        await _repository
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenCommentsExistsFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();

        var error = Guid.NewGuid().ToString();
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(Result.Fail(error));

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(error);
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenRepositoryAddCommentsFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        var comments = Enumerable.Range(0, 10).Select(_ => CommentItemFaker.Generate()).ToList();
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);

        var error = Guid.NewGuid().ToString();
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail(error));
        
        foreach (var comment in comments)
        {
            var archivedUri = _faker.Internet.UrlWithPath(fileExt: "png");
            comment.AvatarIconUri = $"{comment.AvatarIconUri}/{archivedUri}";
            _addAvatarService
                .AddAvatarIfNotExists(comment.AvatarIconUri!, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(archivedUri));
        }

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(error);

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/watch/{episodeId}/{episodeSlugTitle}"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .Received(1)
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains($"/watch/{episodeId}/{episodeSlugTitle}")),
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        await _repository
            .Received(1)
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenRepositorySaveChangesFails_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        var searchResponses = _fixture.CreateMany<SearchResponse>().ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>())
            .Returns(searchResponses);
        
        var comments = Enumerable.Range(0, 10).Select(_ => CommentItemFaker.Generate()).ToList();
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        var error = Guid.NewGuid().ToString();
        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Fail(error));
        
        foreach (var comment in comments)
        {
            var archivedUri = _faker.Internet.UrlWithPath(fileExt: "png");
            comment.AvatarIconUri = $"{comment.AvatarIconUri}/{archivedUri}";
            _addAvatarService
                .AddAvatarIfNotExists(comment.AvatarIconUri!, Arg.Any<CancellationToken>())
                .Returns(Result.Ok(archivedUri));
        }

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(error);

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/watch/{episodeId}/{episodeSlugTitle}"))),
                new DateTime(2024, 07, 10),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .Received(1)
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains($"/watch/{episodeId}/{episodeSlugTitle}")),
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        await _repository
            .Received(1)
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());

        await _repository
            .Received(1)
            .SaveChangesAsync(Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenGetEpisodeSlugTitleFailed_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        var error = Guid.NewGuid().ToString();
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail(error));

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(error);

        await _repository
            .Received(1)
            .GetEpisodeSlugTitleAsync(episodeId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .DidNotReceive()
            .SearchAsync(Arg.Any<string>(),
                Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .DidNotReceive()
            .GetCommentsAsync(Arg.Any<string>(),
                Arg.Any<CultureInfo>(),
                Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailed_WhenGetEpisodeSlugTitleReturnedNull_GivenEpisodeIdAndSlugTitle()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);
        
        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<string?>(null));

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();
        result.Errors.First().Message.Should().Be(ErrorCodes.NotFound);

        await _repository
            .Received(1)
            .GetEpisodeSlugTitleAsync(episodeId, Arg.Any<CancellationToken>());
        
        await _waybackMachineClient
            .DidNotReceive()
            .SearchAsync(Arg.Any<string>(),
                Arg.Any<DateTime>(),
                Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .DidNotReceive()
            .GetCommentsAsync(Arg.Any<string>(),
                Arg.Any<CultureInfo>(),
                Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallsBackToEnglishPage_WhenLocalizedUrlHasNoSnapshot_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        var localizedUrl = HttpUtility.UrlEncode($"crunchyroll.com/pt-br/watch/{episodeId}/{episodeSlugTitle}");
        var englishUrl = HttpUtility.UrlEncode($"crunchyroll.com/watch/{episodeId}/{episodeSlugTitle}");
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        _waybackMachineClient
            .SearchAsync(localizedUrl, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([]));
        
        var searchResponse = _fixture.Create<SearchResponse>();
        _waybackMachineClient
            .SearchAsync(englishUrl, Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([searchResponse]));

        var comments = new List<CommentItem>
        {
            new() { Author = "Author", Message = "Message", AvatarIconUri = string.Empty }
        };
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);

        EpisodeComments actualEpisodeComments = null!;
        _repository
            .AddCommentsAsync(Arg.Do<EpisodeComments>(x => actualEpisodeComments = x), 
                Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        //the fallback page is english, so it has to be parsed as english
        await _htmlCommentsExtractor
            .Received(1)
            .GetCommentsAsync(
                Arg.Is<string>(x => x.EndsWith(
                    $"/web/{searchResponse.Timestamp:yyyyMMddHHmmss}/crunchyroll.com/watch/{episodeId}/{episodeSlugTitle}")),
                new CultureInfo("en-US"),
                Arg.Any<CancellationToken>());

        //stored with the requested language, otherwise the comments are not found for the item
        actualEpisodeComments.Language.Should().Be("pt-BR");
        JsonSerializer.Deserialize<CommentItem[]>(actualEpisodeComments.Comments)
            .Should().BeEquivalentTo(comments);
    }
    
    [Fact]
    public async Task DoesNotFallBackToEnglishPage_WhenFallbackIsDisabled_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = false;
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([]));

        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Is<string>(x => x.Contains(HttpUtility.UrlEncode($"/pt-br/watch/{episodeId}/{episodeSlugTitle}"))), 
                Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task DoesNotFallBackToEnglishPage_WhenLocalizedPageHasComments_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([_fixture.Create<SearchResponse>()]));

        var items = new List<CommentItem>
        {
            new() { Author = "Author", Message = "Message", AvatarIconUri = string.Empty }
        };
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<CommentItem>>(items));

        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        
        await _htmlCommentsExtractor
            .Received(1)
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains($"/pt-br/watch/{episodeId}/{episodeSlugTitle}")),
                new CultureInfo("pt-BR"),
                Arg.Any<CancellationToken>());
    }
    
    [Fact]
    public async Task ReturnsFailedAndStoresNothing_WhenFallbackSearchFails_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var episodeId = CrunchyrollIdFaker.Generate();
        var episodeSlugTitle = CrunchyrollSlugFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(episodeSlugTitle);

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Ok<IReadOnlyList<SearchResponse>>([]), 
                Result.Fail<IReadOnlyList<SearchResponse>>("error"));

        //Act
        var command = new ExtractCommentsCommand(episodeId, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsFailed.Should().BeTrue();

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallsBackToEnglishPage_WhenLocalizedSnapshotsAreNotUsable_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = CrunchyrollIdFaker.Generate();
        var slugTitle = CrunchyrollSlugFaker.Generate();

        _repository
            .CommentsForEpisodeExistsAsync(id, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        //wayback machine returns the oldest snapshot first
        var snapshots = Enumerable.Range(1, 3)
            .Select(day => _fixture.Create<SearchResponse>() with { Timestamp = new DateTime(2024, 6, day) })
            .ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(snapshots));

        //only loading screens were archived
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains("/pt-br/watch/")), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlExtractorInvalidCrunchyrollCommentsPage));

        var items = new List<CommentItem>
        {
            new() { Author = "Author", Message = "Message", AvatarIconUri = string.Empty }
        };
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains("crunchyroll.com/watch/")), new CultureInfo("en-US"), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<CommentItem>>(items));

        EpisodeComments actual = null!;
        _repository
            .AddCommentsAsync(Arg.Do<EpisodeComments>(x => actual = x), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(id, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        actual.Language.Should().Be("pt-BR");
        JsonSerializer.Deserialize<CommentItem[]>(actual.Comments).Should().BeEquivalentTo(items);

        //all localized snapshots are tried from newest to oldest, after that the newest english snapshot
        Received.InOrder(() =>
        {
            _htmlCommentsExtractor.GetCommentsAsync(Arg.Is<string>(x => x.Contains("/20240603000000/crunchyroll.com/pt-br/watch/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
            _htmlCommentsExtractor.GetCommentsAsync(Arg.Is<string>(x => x.Contains("/20240602000000/crunchyroll.com/pt-br/watch/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
            _htmlCommentsExtractor.GetCommentsAsync(Arg.Is<string>(x => x.Contains("/20240601000000/crunchyroll.com/pt-br/watch/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
            _htmlCommentsExtractor.GetCommentsAsync(Arg.Is<string>(x => x.Contains("/20240603000000/crunchyroll.com/watch/")), new CultureInfo("en-US"), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task UsesOlderLocalizedSnapshot_WhenNewestIsNotUsable_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = CrunchyrollIdFaker.Generate();
        var slugTitle = CrunchyrollSlugFaker.Generate();

        _repository
            .CommentsForEpisodeExistsAsync(id, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(slugTitle);

        //wayback machine returns the oldest snapshot first
        var snapshots = Enumerable.Range(1, 3)
            .Select(day => _fixture.Create<SearchResponse>() with { Timestamp = new DateTime(2024, 6, day) })
            .ToList();
        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(snapshots));

        var items = new List<CommentItem>
        {
            new() { Author = "Author", Message = "Message", AvatarIconUri = string.Empty }
        };
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlExtractorInvalidCrunchyrollCommentsPage),
                Result.Ok<IReadOnlyList<CommentItem>>(items));

        EpisodeComments actual = null!;
        _repository
            .AddCommentsAsync(Arg.Do<EpisodeComments>(x => actual = x), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(id, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        JsonSerializer.Deserialize<CommentItem[]>(actual.Comments).Should().BeEquivalentTo(items);

        await _htmlCommentsExtractor
            .Received(2)
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains("/pt-br/watch/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());

        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReturnsFailedAndStoresNothing_WhenNewestSnapshotRequestFailsAndNothingWasFound_GivenId(bool isOlderPageEmpty)
    {
        //Arrange
        var id = CrunchyrollIdFaker.Generate();

        _repository
            .CommentsForEpisodeExistsAsync(id, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(CrunchyrollSlugFaker.Generate());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>(2).ToList()));

        //older page: has a section without entries, or only the loading screen was archived
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlUrlRequestFailed),
                isOlderPageEmpty
                    ? Result.Ok<IReadOnlyList<CommentItem>>([])
                    : Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlExtractorInvalidCrunchyrollCommentsPage));

        //Act
        var command = new ExtractCommentsCommand(id, new CultureInfo("en-US"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractCommentsErrorCodes.HtmlUrlRequestFailed);

        await _htmlCommentsExtractor
            .Received(2)
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DoesNotFallBackToEnglishPageAndStoresNothing_WhenLocalizedSnapshotRequestFails_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = CrunchyrollIdFaker.Generate();

        _repository
            .CommentsForEpisodeExistsAsync(id, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(CrunchyrollSlugFaker.Generate());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>(_fixture.CreateMany<SearchResponse>(3).ToList()));

        //loading screen, failed download, loading screen
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>())
            .Returns(
                Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlExtractorInvalidCrunchyrollCommentsPage),
                Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlUrlRequestFailed),
                Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlExtractorInvalidCrunchyrollCommentsPage));

        //Act
        var command = new ExtractCommentsCommand(id, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractCommentsErrorCodes.HtmlUrlRequestFailed);

        //only the localized page is searched and all of its snapshots are tried
        await _waybackMachineClient
            .Received(1)
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>());
        await _htmlCommentsExtractor
            .Received(3)
            .GetCommentsAsync(Arg.Is<string>(x => x.Contains("/pt-br/watch/")), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>());
        await _htmlCommentsExtractor
            .DidNotReceive()
            .GetCommentsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>());

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReturnsFailedAndStoresNothing_WhenFallbackSnapshotRequestFails_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = CrunchyrollIdFaker.Generate();

        _repository
            .CommentsForEpisodeExistsAsync(id, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(CrunchyrollSlugFaker.Generate());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(
                Result.Ok<IReadOnlyList<SearchResponse>>([]),
                Result.Ok<IReadOnlyList<SearchResponse>>([_fixture.Create<SearchResponse>()]));

        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>())
            .Returns(Result.Fail<IReadOnlyList<CommentItem>>(ExtractCommentsErrorCodes.HtmlUrlRequestFailed));

        //Act
        var command = new ExtractCommentsCommand(id, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.Errors.Should().Contain(x => x.Message == ExtractCommentsErrorCodes.HtmlUrlRequestFailed);

        await _repository
            .DidNotReceive()
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FallsBackToEnglishPage_WhenLocalizedPageHasNoComments_GivenNonEnglishLanguage()
    {
        //Arrange
        _config.IsWaybackMachineEnglishFallbackEnabled = true;
        var id = CrunchyrollIdFaker.Generate();

        _repository
            .CommentsForEpisodeExistsAsync(id, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(CrunchyrollSlugFaker.Generate());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<SearchResponse>>([_fixture.Create<SearchResponse>()]));

        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), new CultureInfo("pt-BR"), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<CommentItem>>([]));

        var items = new List<CommentItem>
        {
            new() { Author = "Author", Message = "Message", AvatarIconUri = string.Empty }
        };

        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), new CultureInfo("en-US"), Arg.Any<CancellationToken>())
            .Returns(Result.Ok<IReadOnlyList<CommentItem>>(items));

        EpisodeComments actual = null!;
        _repository
            .AddCommentsAsync(Arg.Do<EpisodeComments>(x => actual = x), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var command = new ExtractCommentsCommand(id, new CultureInfo("pt-BR"));
        var result = await _sut.Handle(command, CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        actual.Language.Should().Be("pt-BR");
        JsonSerializer.Deserialize<CommentItem[]>(actual.Comments).Should().BeEquivalentTo(items);
    }

    [Fact]
    public async Task LimitsParallelAvatarDownloads_WhenManyCommentsFound_GivenEpisodeId()
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(CrunchyrollSlugFaker.Generate());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.CreateMany<SearchResponse>().ToList());
        
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(Enumerable.Range(0, 20).Select(_ => CommentItemFaker.Generate()).ToList());
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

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
        var result = await _sut.Handle(new ExtractCommentsCommand(episodeId, new CultureInfo("en-US")), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        maxRunningDownloads.Should().BeInRange(1, AvatarConstants.MaxParallelDownloads);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestsSameAvatarOnlyOnce_WhenMultipleCommentsHaveTheSameAvatar_GivenEpisodeId(bool isDownloadSuccessful)
    {
        //Arrange
        var episodeId = CrunchyrollIdFaker.Generate();
        const string avatarUri = "http://web.archive.org/web/20240205003102im_/https://static.crunchyroll.com/default.png";
        const string archivedUri = "https://static.crunchyroll.com/default.png";
        
        _repository
            .CommentsForEpisodeExistsAsync(episodeId, Arg.Any<CancellationToken>())
            .Returns(false);

        _repository
            .GetEpisodeSlugTitleAsync(Arg.Any<CrunchyrollId>(), Arg.Any<CancellationToken>())
            .Returns(CrunchyrollSlugFaker.Generate());

        _waybackMachineClient
            .SearchAsync(Arg.Any<string>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
            .Returns(_fixture.CreateMany<SearchResponse>().ToList());

        var comments = Enumerable.Range(0, 5)
            .Select(_ => CommentItemFaker.Generate() with { AvatarIconUri = avatarUri })
            .ToList();
        _htmlCommentsExtractor
            .GetCommentsAsync(Arg.Any<string>(), Arg.Any<CultureInfo>(), Arg.Any<CancellationToken>())
            .Returns(comments);

        _addAvatarService
            .AddAvatarIfNotExists(avatarUri, Arg.Any<CancellationToken>())
            .Returns(isDownloadSuccessful ? Result.Ok(archivedUri) : Result.Fail<string>("error"));
        
        _repository
            .AddCommentsAsync(Arg.Any<EpisodeComments>(), Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        _repository
            .SaveChangesAsync(Arg.Any<CancellationToken>())
            .Returns(Result.Ok());

        //Act
        var result = await _sut.Handle(new ExtractCommentsCommand(episodeId, new CultureInfo("en-US")), CancellationToken.None);

        //Assert
        result.IsSuccess.Should().BeTrue();
        comments.Should().AllSatisfy(x => x.AvatarIconUri.Should().Be(isDownloadSuccessful ? archivedUri : avatarUri));

        await _addAvatarService
            .Received(1)
            .AddAvatarIfNotExists(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}