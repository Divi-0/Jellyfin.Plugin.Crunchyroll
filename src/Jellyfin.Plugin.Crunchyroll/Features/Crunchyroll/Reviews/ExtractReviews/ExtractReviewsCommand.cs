using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using FluentResults;
using FluentResults.Extensions;
using Jellyfin.Plugin.Crunchyroll.Common;
using Jellyfin.Plugin.Crunchyroll.Common.Constants;
using Jellyfin.Plugin.Crunchyroll.Configuration;
using Jellyfin.Plugin.Crunchyroll.Contracts.Reviews;
using Jellyfin.Plugin.Crunchyroll.Domain.Constants;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Avatar.AddAvatar;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.Entities;
using Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.GetReviews;
using Jellyfin.Plugin.Crunchyroll.Features.WaybackMachine.Client;
using Mediator;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace Jellyfin.Plugin.Crunchyroll.Features.Crunchyroll.Reviews.ExtractReviews;

public record ExtractReviewsCommand : IRequest<Result>
{
    public required string TitleId { get; init; }
    public string SlugTitle { get; init; } = string.Empty;
    public required CultureInfo Language { get; init; }
}

public class ExtractReviewsCommandHandler : IRequestHandler<ExtractReviewsCommand, Result>
{
    private readonly IWaybackMachineClient _waybackMachineClient;
    private readonly PluginConfiguration _config;
    private readonly IHtmlReviewsExtractor _htmlReviewsExtractor;
    private readonly IAddReviewsRepistory _addReviewsRepistory;
    private readonly IGetReviewsRepository _getReviewsRepository;
    private readonly ILogger<ExtractReviewsCommandHandler> _logger;
    private readonly IAddAvatarService _addAvatarService;

    private static readonly CultureInfo FallbackLanguage = new CultureInfo("en-US");
    
    public ExtractReviewsCommandHandler(IWaybackMachineClient waybackMachineClient, PluginConfiguration config, 
        IHtmlReviewsExtractor htmlReviewsExtractor, IAddReviewsRepistory addReviewsRepistory, IGetReviewsRepository getReviewsRepository,
        ILogger<ExtractReviewsCommandHandler> logger, IAddAvatarService addAvatarService)
    {
        _waybackMachineClient = waybackMachineClient;
        _config = config;
        _htmlReviewsExtractor = htmlReviewsExtractor;
        _addReviewsRepistory = addReviewsRepistory;
        _getReviewsRepository = getReviewsRepository;
        _logger = logger;
        _addAvatarService = addAvatarService;
    }
    
    public async ValueTask<Result> Handle(ExtractReviewsCommand request, CancellationToken cancellationToken)
    {
        var hasReviewsResult = await HasStoredReviews(request.TitleId, request.Language, cancellationToken);

        if (hasReviewsResult.IsFailed)
        {
            return hasReviewsResult.ToResult();
        }

        if (hasReviewsResult.Value)
        {
            _logger.LogDebug("Reviews of title with id {TitleId} were already searched. Skipping...", request.TitleId);
            return Result.Fail(ExtractReviewsErrorCodes.TitleAlreadyHasReviews);
        }

        var slugTitleResult = await _addReviewsRepistory
            .GetSeriesSlugTitle(request.TitleId, cancellationToken);

        if (slugTitleResult.IsFailed)
        {
            return slugTitleResult.ToResult();
        }

        var slugTitle = slugTitleResult.Value;
        
        //can be empty, but not null
        if (slugTitle is null)
        {
            return Result.Fail(ErrorCodes.NotFound);
        }
        
        var reviewsResult = await GetReviewsFromSnapshotsAsync(request.TitleId, slugTitle, request.Language, cancellationToken);

        if (_config.IsWaybackMachineEnglishFallbackEnabled 
            && reviewsResult is { IsSuccess: true, Value.Count: 0 } 
            && !IsEnglish(request.Language))
        {
            _logger.LogDebug("No reviews found for {Id} in language {Language}. Falling back to the english page", 
                request.TitleId, request.Language.Name);
            
            reviewsResult = await GetReviewsFromSnapshotsAsync(request.TitleId, slugTitle, FallbackLanguage, cancellationToken);
        }

        if (reviewsResult.IsFailed)
        {
            return reviewsResult.ToResult();
        }

        var reviews = reviewsResult.Value;
        
        await StoreAvatarImagesAndRemoveWebArchivePrefixFromImageUrl(reviews, cancellationToken);

        var dbResult = await _addReviewsRepistory.AddReviewsForTitleIdAsync(new TitleReviews
            {
                CrunchyrollSeriesId = request.TitleId,
                Reviews = JsonSerializer.Serialize(reviews),
                Language = request.Language.Name
            }, cancellationToken)
            .Bind(async () => await _addReviewsRepistory.SaveChangesAsync(cancellationToken));

        return dbResult.IsSuccess
            ? Result.Ok() 
            : dbResult;
    }

    /// <returns>
    /// failed, when archive.org could not be reached or returned an error and no reviews were found;
    /// empty, when there is no snapshot, no snapshot contains a usable page or the page has no reviews
    /// </returns>
    private async Task<Result<IReadOnlyList<ReviewItem>>> GetReviewsFromSnapshotsAsync(string titleId, string slugTitle, 
        CultureInfo pageLanguage, CancellationToken cancellationToken)
    {
        var crunchyrollUrl = GetCrunchyrollUrl(titleId, slugTitle, pageLanguage);
        var searchResult = await _waybackMachineClient.SearchAsync(HttpUtility.UrlEncode(crunchyrollUrl), 
            CrunchyrollDates.ReviewsAndCommentsRemoved, cancellationToken);

        if (searchResult.IsFailed)
        {
            return searchResult.ToResult();
        }

        IReadOnlyList<ReviewItem> reviews = [];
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

            var reviewsResult = await _htmlReviewsExtractor.GetReviewsAsync(snapshotUrl, pageLanguage, cancellationToken);

            if (reviewsResult.IsSuccess)
            {
                reviews = reviewsResult.Value;
                break;
            }

            hasFailedRequest |= reviewsResult.HasError(x => x.Message == ExtractReviewsErrorCodes.HtmlUrlRequestFailed);
        }

        if (reviews.Count == 0 && hasFailedRequest)
        {
            //a failed request (e.g. timeout or 429) does not mean that there are no reviews;
            //nothing is stored, so the title is searched again with the next scan
            _logger.LogWarning("No reviews found for title with id {Id}, but at least one snapshot request failed. " +
                               "Retrying with the next scan", titleId);
            return Result.Fail(ExtractReviewsErrorCodes.HtmlUrlRequestFailed);
        }

        return Result.Ok(reviews);
    }

    private string GetCrunchyrollUrl(string titleId, string slugTitle, CultureInfo language)
    {
        return Path.Combine(
                _config.CrunchyrollUrl.Contains("www") ? _config.CrunchyrollUrl.Split("www.")[1] : _config.CrunchyrollUrl.Split("//")[1], 
                language.GetCrunchyrollUrlLanguage(),
                "series",
                titleId, 
                slugTitle)
            .Replace('\\', '/');
    }

    private static bool IsEnglish(CultureInfo language) => language.TwoLetterISOLanguageName == "en";

    private async Task StoreAvatarImagesAndRemoveWebArchivePrefixFromImageUrl(IReadOnlyList<ReviewItem> reviews, 
        CancellationToken cancellationToken)
    {
        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = AvatarConstants.MaxParallelDownloads,
            CancellationToken = cancellationToken
        };

        //many authors have the same avatar (e.g. the default avatar), it is requested only once per page
        var authorsByAvatar = reviews
            .Select(x => x.Author)
            .Where(x => !string.IsNullOrWhiteSpace(x.AvatarUri))
            .GroupBy(x => x.AvatarUri);

        await Parallel.ForEachAsync(authorsByAvatar, parallelOptions, async (authorsWithAvatar, token) =>
        {
            var addAvatarResult = await _addAvatarService.AddAvatarIfNotExists(authorsWithAvatar.Key, token);
            if (addAvatarResult.IsFailed)
            {
                return;
            }

            foreach (var author in authorsWithAvatar)
            {
                author.AvatarUri = addAvatarResult.Value;
            }
        });
    }

    /// <summary>
    /// Stored empty reviews count too: the title was already searched and has no reviews, so it is not searched again
    /// </summary>
    private async ValueTask<Result<bool>> HasStoredReviews(string titleId, CultureInfo language, CancellationToken cancellationToken)
    {
        var result = await _getReviewsRepository.GetReviewsForTitleIdAsync(titleId, language, cancellationToken);

        if (result.IsFailed)
        {
            return result.ToResult();
        }

        return result.Value is not null;
    }
}