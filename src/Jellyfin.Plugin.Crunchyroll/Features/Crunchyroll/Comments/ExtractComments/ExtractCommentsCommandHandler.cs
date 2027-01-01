using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using FluentResults;
using FluentResults.Extensions;
using Jellyfin.Plugin.Crunchyroll.Common;
using Jellyfin.Plugin.Crunchyroll.Common.Constants;
using Jellyfin.Plugin.Crunchyroll.Configuration;
using Jellyfin.Plugin.Crunchyroll.Contracts.Comments;
using Jellyfin.Plugin.Crunchyroll.Domain.Constants;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar.AddAvatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.Entites;
using Jellyfin.Plugin.Crunchyroll.Features.WaybackMachine.Client;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Comments.ExtractComments;

public record ExtractCommentsCommand(string EpisodeId, CultureInfo Language) : IRequest<Result>;

public class ExtractCommentsCommandHandler : IRequestHandler<ExtractCommentsCommand, Result>
{
    private readonly IHtmlCommentsExtractor _extractor;
    private readonly IExtractCommentsRepository _repository;
    private readonly PluginConfiguration _config;
    private readonly IWaybackMachineClient _waybackMachineClient;
    private readonly IAddAvatarService _addAvatarService;
    private readonly ILogger<ExtractCommentsCommandHandler> _logger;

    private static readonly CultureInfo FallbackLanguage = new CultureInfo("en-US");

    public ExtractCommentsCommandHandler(IHtmlCommentsExtractor extractor, IExtractCommentsRepository repository,
        PluginConfiguration config, IWaybackMachineClient waybackMachineClient, IAddAvatarService addAvatarService,
        ILogger<ExtractCommentsCommandHandler> logger)
    {
        _extractor = extractor;
        _repository = repository;
        _config = config;
        _waybackMachineClient = waybackMachineClient;
        _addAvatarService = addAvatarService;
        _logger = logger;
    }
    
    public async ValueTask<Result> Handle(ExtractCommentsCommand request, CancellationToken cancellationToken)
    {
        var commentsExistsResult = await _repository.CommentsForEpisodeExistsAsync(request.EpisodeId, cancellationToken);

        if (commentsExistsResult.IsFailed)
        {
            return commentsExistsResult.ToResult();
        }
        
        if (commentsExistsResult.Value)
        {
            _logger.LogDebug("Comments already exist for episode with id {EpisodeId}. Skipping...", request.EpisodeId);
            return Result.Ok();
        }

        var slugTitleResult = await _repository.GetEpisodeSlugTitleAsync(request.EpisodeId, cancellationToken);

        if (slugTitleResult.IsFailed)
        {
            return slugTitleResult.ToResult();
        }

        //can be empty, but not null
        if (slugTitleResult.Value is null)
        {
            _logger.LogError("Failed to get slug title for episode with id {EpisodeId}", request.EpisodeId);
            return Result.Fail(ErrorCodes.NotFound);
        }
        
        var commentsResult = await GetCommentsFromSnapshotsAsync(request.EpisodeId, slugTitleResult.Value, request.Language, cancellationToken);

        if (_config.IsWaybackMachineEnglishFallbackEnabled 
            && commentsResult is { IsSuccess: true, Value.Count: 0 } 
            && !IsEnglish(request.Language))
        {
            _logger.LogDebug("No comments found for {Id} in language {Language}. Falling back to the english page", 
                request.EpisodeId, request.Language.Name);
            
            commentsResult = await GetCommentsFromSnapshotsAsync(request.EpisodeId, slugTitleResult.Value, FallbackLanguage, cancellationToken);
        }

        if (commentsResult.IsFailed)
        {
            return commentsResult.ToResult();
        }

        var comments = commentsResult.Value;
        
        await HandleAvatarUris(comments, cancellationToken);

        var dbResult = await _repository.AddCommentsAsync(new EpisodeComments()
        {
            CrunchyrollEpisodeId = request.EpisodeId,
            Comments = JsonSerializer.Serialize(comments.ToArray()),
            Language = request.Language.Name
        }, cancellationToken)
        .Bind(async () => await _repository.SaveChangesAsync(cancellationToken));

        return dbResult.IsFailed 
            ? dbResult 
            : Result.Ok();
    }

    /// <returns>
    /// failed, when archive.org could not be reached or returned an error and no comments were found;
    /// empty, when there is no snapshot, no snapshot contains a usable page or the page has no comments
    /// </returns>
    private async Task<Result<IReadOnlyList<CommentItem>>> GetCommentsFromSnapshotsAsync(string episodeId, string slugTitle, 
        CultureInfo pageLanguage, CancellationToken cancellationToken)
    {
        var crunchyrollUrl = GetCrunchyrollUrl(episodeId, slugTitle, pageLanguage);
        var searchResult = await _waybackMachineClient.SearchAsync(HttpUtility.UrlEncode(crunchyrollUrl), 
            CrunchyrollDates.ReviewsAndCommentsRemoved, cancellationToken);

        if (searchResult.IsFailed)
        {
            return searchResult.ToResult();
        }

        IReadOnlyList<CommentItem> comments = [];
        var hasFailedRequest = false;

        //not usable, e.g. only the loading screen was archived: retry with next timestamp; from last to first
        for (var index = searchResult.Value.Count - 1; index >= 0; index--)
        {
            var searchResponse = searchResult.Value[index];
            var snapshotUrl = Path.Combine(
                    _config.ArchiveOrgUrl,
                    "web",
                    searchResponse.Timestamp.ToString("yyyyMMddHHmmss"),
                    crunchyrollUrl)
                .Replace('\\', '/');

            var commentsResult = await _extractor.GetCommentsAsync(snapshotUrl, pageLanguage, cancellationToken);

            if (commentsResult.IsSuccess)
            {
                comments = commentsResult.Value;
                break;
            }

            hasFailedRequest |= commentsResult.HasError(x => x.Message == ExtractCommentsErrorCodes.HtmlUrlRequestFailed);
        }

        if (comments.Count == 0 && hasFailedRequest)
        {
            //a failed request (e.g. timeout or 429) does not mean that there are no comments;
            //nothing is stored, so the episode is searched again with the next scan
            _logger.LogWarning("No comments found for episode with id {Id}, but at least one snapshot request failed. " +
                               "Retrying with the next scan", episodeId);
            return Result.Fail(ExtractCommentsErrorCodes.HtmlUrlRequestFailed);
        }

        return Result.Ok(comments);
    }

    private string GetCrunchyrollUrl(string episodeId, string slugTitle, CultureInfo language)
    {
        return Path.Combine(
                _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1], 
                language.GetCrunchyrollUrlLanguage(),
                "watch",
                episodeId,
                slugTitle)
            .Replace('\\', '/');
    }

    private static bool IsEnglish(CultureInfo language) => language.TwoLetterISOLanguageName == "en";

    private async ValueTask HandleAvatarUris(IReadOnlyCollection<CommentItem> comments, CancellationToken cancellationToken)
    {
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = AvatarConstants.MaxParallelDownloads,
            CancellationToken = cancellationToken
        };
        
        //many comments have the same avatar (e.g. the default avatar), it is requested only once per page
        var commentsByAvatar = comments
            .Where(x => !string.IsNullOrWhiteSpace(x.AvatarIconUri))
            .GroupBy(x => x.AvatarIconUri!);
        
        await Parallel.ForEachAsync(commentsByAvatar, parallelOptions, async (commentsWithAvatar, token) =>
        {
            var addAvatarResult = await _addAvatarService.AddAvatarIfNotExists(commentsWithAvatar.Key, token);
            if (addAvatarResult.IsFailed)
            {
                return;
            }

            foreach (var comment in commentsWithAvatar)
            {
                comment.AvatarIconUri = addAvatarResult.Value;
            }
        });
    }
}