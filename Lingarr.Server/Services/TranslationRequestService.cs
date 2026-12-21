using DeepL;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Core.Configuration;
using Lingarr.Server.Hubs;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Jobs;
using Lingarr.Server.Models;
using Lingarr.Server.Models.Api;
using Lingarr.Server.Models.Batch.Response;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services.Subtitle;
using Lingarr.Server.Services.Translation;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services;

public class TranslationRequestService : ITranslationRequestService
{
    private const int RetryFailedRequestsBatchSize = 100;
    private const string ActiveRequestDedupeIndexName = "ux_translation_requests_active_dedupe";

    private enum RetryAttemptOutcome
    {
        Retried,
        StateChanged,
        BlockedByActiveRequest
    }

    private static bool IsActiveStatus(TranslationStatus status) =>
        status == TranslationStatus.Pending ||
        status == TranslationStatus.InProgress ||
        status == TranslationStatus.Paused;

    private void CancelCapturedAttempt(int requestId, CancellationToken expectedToken)
    {
        if (expectedToken == CancellationToken.None)
        {
            return;
        }

        _cancellationService.CancelJob(requestId, expectedToken);
    }

    private CancellationToken GetCapturedAttemptToken(
        int requestId,
        string? expectedOwnershipToken)
    {
        return string.IsNullOrWhiteSpace(expectedOwnershipToken)
            ? _cancellationService.GetToken(requestId)
            : _cancellationService.GetToken(requestId, expectedOwnershipToken);
    }
    
    private readonly LingarrDbContext _dbContext;
    private readonly ITranslationWorkerService _workerService;
    private readonly IHubContext<TranslationRequestsHub> _hubContext;
    private readonly ITranslationServiceFactory _translationServiceFactory;
    private readonly IProgressService _progressService;
    private readonly IStatisticsService _statisticsService;
    private readonly Lazy<IMediaService> _mediaServiceLazy;
    private readonly ISettingService _settingService;
    private readonly IBatchFallbackService _batchFallbackService;
    private readonly ILogger<TranslationRequestService> _logger;
    private readonly ITranslationCancellationService _cancellationService;
    private readonly IMediaStateService _mediaStateService;
    private readonly ICustomMediaStateService _customMediaStateService;
    private readonly ITranslationCheckpointService? _translationCheckpointService;
    static private Dictionary<int, CancellationTokenSource> _asyncTranslationJobs = new Dictionary<int, CancellationTokenSource>();

    internal Func<int, Task>? BeforeFailedRequestDeletionAsync { get; set; }
    internal Func<int, Task>? BeforeFailedRequestRetryAsync { get; set; }

    public TranslationRequestService(
        LingarrDbContext dbContext,
        ITranslationWorkerService workerService,
        IHubContext<TranslationRequestsHub> hubContext,
        ITranslationServiceFactory translationServiceFactory,
        IProgressService progressService,
        IStatisticsService statisticsService,
        Lazy<IMediaService> mediaServiceLazy,
        ISettingService settingService,
        IBatchFallbackService batchFallbackService,
        ILogger<TranslationRequestService> logger,
        ITranslationCancellationService cancellationService,
        IMediaStateService mediaStateService,
        ICustomMediaStateService customMediaStateService,
        ITranslationCheckpointService? translationCheckpointService = null)
    {
        _dbContext = dbContext;
        _hubContext = hubContext;
        _workerService = workerService;
        _translationServiceFactory = translationServiceFactory;
        _progressService = progressService;
        _statisticsService = statisticsService;
        _mediaServiceLazy = mediaServiceLazy;
        _settingService = settingService;
        _batchFallbackService = batchFallbackService;
        _logger = logger;
        _cancellationService = cancellationService;
        _mediaStateService = mediaStateService;
        _customMediaStateService = customMediaStateService;
        _translationCheckpointService = translationCheckpointService;
    }

    /// <inheritdoc />
    public async Task<int> CreateRequest(TranslateAbleSubtitle translateAbleSubtitle, bool forcePriority = false)
    {
        var mediaTitle = await FormatMediaTitle(translateAbleSubtitle);
        var sourceSubtitleFormat = SubtitleOutputModeHelper.NormalizeFormat(
            translateAbleSubtitle.SubtitleFormat ?? Path.GetExtension(translateAbleSubtitle.SubtitlePath));
        var subtitleOutputMode = SubtitleOutputModeHelper.Parse(
            await _settingService.GetSetting(SettingKeys.Translation.SubtitleOutputMode));
        var requiredOutputFormats = SubtitleOutputModeHelper.SerializeFormats(
            SubtitleOutputModeHelper.GetRequiredOutputFormats(sourceSubtitleFormat, subtitleOutputMode));

        var translationRequest = new TranslationRequest
        {
            MediaId = translateAbleSubtitle.MediaId,
            WorkloadKind = translateAbleSubtitle.WorkloadKind,
            CustomMediaItemId = translateAbleSubtitle.CustomMediaItemId,
            UploadBatchFileId = translateAbleSubtitle.UploadBatchFileId,
            Title = mediaTitle,
            SourceLanguage = translateAbleSubtitle.SourceLanguage,
            TargetLanguage = translateAbleSubtitle.TargetLanguage,
            SubtitleToTranslate = translateAbleSubtitle.SubtitlePath,
            SourceSubtitleFormat = sourceSubtitleFormat,
            SubtitleOutputMode = subtitleOutputMode.ToSettingValue(),
            RequiredOutputFormats = requiredOutputFormats,
            MediaType = translateAbleSubtitle.MediaType,
            Status = TranslationStatus.Pending,
            IsActive = true,
            SourceSubtitleType = translateAbleSubtitle.SourceSubtitleType,
            SourceSubtitleEntryCount = translateAbleSubtitle.SourceSubtitleEntryCount,
            SelectedStreamTitle = translateAbleSubtitle.SelectedStreamTitle,
            IsForcedSubtitle = translateAbleSubtitle.IsForcedSubtitle
        };

        if (translateAbleSubtitle.SourceSnapshot != null)
        {
            translationRequest.SourceSnapshotVersion = translateAbleSubtitle.SourceSnapshot.Version;
            translationRequest.SourceSnapshotType = translateAbleSubtitle.SourceSnapshot.SourceType;
            translationRequest.SourceSnapshotIdentity = translateAbleSubtitle.SourceSnapshot.Identity;
            translationRequest.SourceSnapshotFingerprint = translateAbleSubtitle.SourceSnapshot.Fingerprint;
            translationRequest.SourceSnapshotFileSizeBytes = translateAbleSubtitle.SourceSnapshot.FileSizeBytes;
            translationRequest.SourceSnapshotLastWriteUtc = translateAbleSubtitle.SourceSnapshot.LastWriteUtc;
            translationRequest.SourceSnapshotStreamIndex = translateAbleSubtitle.SourceSnapshot.StreamIndex;
        }

        return await CreateRequest(translationRequest, forcePriority);
    }

    /// <inheritdoc />
    public async Task<int> CreateRequest(TranslationRequest translationRequest)
    {
        return await CreateRequest(translationRequest, false);
    }

    public async Task<int> CreateRequest(TranslationRequest translationRequest, bool forcePriority)
    {
        NormalizeWorkloadIdentity(translationRequest);
        PopulateSourceDedupeKey(translationRequest);
        await PopulateOutputMetadataAsync(translationRequest);

        if (!forcePriority)
        {
            var existingId = await FindMatchingActiveRequestIdAsync(translationRequest);

            if (existingId != 0)
            {
                _logger.LogInformation(
                    "Skipping duplicate translation request for workload {WorkloadItemKey} {Source}->{Target} (subtitle={SubtitlePath}). Existing request {RequestId} is still active.",
                    translationRequest.WorkloadItemKey,
                    translationRequest.SourceLanguage,
                    translationRequest.TargetLanguage,
                    translationRequest.SubtitleToTranslate ?? "<embedded>",
                    existingId);
                return existingId;
            }
        }

        var existingUniqueNonSupplementalId =
            await FindMatchingUniqueNonSupplementalRequestIdAsync(translationRequest);
        if (existingUniqueNonSupplementalId != 0)
        {
            if (!forcePriority)
            {
                _logger.LogInformation(
                    "Skipping duplicate non-supplemental translation request for workload {WorkloadItemKey} {Source}->{Target} (subtitle={SubtitlePath}). Existing request {RequestId} already owns this translation slot.",
                    translationRequest.WorkloadItemKey,
                    translationRequest.SourceLanguage,
                    translationRequest.TargetLanguage,
                    translationRequest.SubtitleToTranslate ?? "<embedded>",
                    existingUniqueNonSupplementalId);
                return existingUniqueNonSupplementalId;
            }

            return await RestartExistingUniqueNonSupplementalRequestAsync(
                existingUniqueNonSupplementalId,
                translationRequest);
        }

        // Create a new TranslationRequest to not keep ID and JobID
        // Look up media priority to initialize IsPriority on the request
        var isPriority = forcePriority || await GetMediaPriorityAsync(translationRequest);
        
        var translationRequestCopy = new TranslationRequest
        {
            WorkloadKind = translationRequest.WorkloadKind,
            WorkloadItemKey = translationRequest.WorkloadItemKey,
            MediaId = translationRequest.MediaId,
            CustomMediaItemId = translationRequest.CustomMediaItemId,
            UploadBatchFileId = translationRequest.UploadBatchFileId,
            Title = translationRequest.Title,
            SourceLanguage = translationRequest.SourceLanguage,
            TargetLanguage = translationRequest.TargetLanguage,
            SubtitleToTranslate = translationRequest.SubtitleToTranslate,
            SourceSubtitleFormat = translationRequest.SourceSubtitleFormat,
            SubtitleOutputMode = translationRequest.SubtitleOutputMode,
            RequiredOutputFormats = translationRequest.RequiredOutputFormats,
            GeneratedOutputFormats = translationRequest.GeneratedOutputFormats,
            GeneratedSubtitlePaths = translationRequest.GeneratedSubtitlePaths,
            MediaType = translationRequest.MediaType,
            Status = TranslationStatus.Pending,
            IsActive = true,
            SourceDedupeKey = translationRequest.SourceDedupeKey,
            IsPriority = isPriority,
            SourceSubtitleType = translationRequest.SourceSubtitleType,
            SourceSubtitleEntryCount = translationRequest.SourceSubtitleEntryCount,
            SelectedStreamTitle = translationRequest.SelectedStreamTitle,
            IsForcedSubtitle = translationRequest.IsForcedSubtitle,
            SourceSnapshotVersion = translationRequest.SourceSnapshotVersion,
            SourceSnapshotType = translationRequest.SourceSnapshotType,
            SourceSnapshotIdentity = translationRequest.SourceSnapshotIdentity,
            SourceSnapshotFingerprint = translationRequest.SourceSnapshotFingerprint,
            SourceSnapshotFileSizeBytes = translationRequest.SourceSnapshotFileSizeBytes,
            SourceSnapshotLastWriteUtc = translationRequest.SourceSnapshotLastWriteUtc,
            SourceSnapshotStreamIndex = translationRequest.SourceSnapshotStreamIndex
        };

        _dbContext.TranslationRequests.Add(translationRequestCopy);
        
        try
        {
            await _dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException ex) when (IsDuplicateKeyViolation(ex))
        {
            // Race condition: another process created the same request between our check and insert.
            // This is expected behavior - the dedupe constraint did its job. Return the existing request ID.
            _logger.LogDebug(
                "Race condition avoided: translation request for {Title} ({WorkloadItemKey}) {Source}->{Target} already created by another process.",
                translationRequest.Title,
                translationRequest.WorkloadItemKey,
                translationRequest.SourceLanguage,
                translationRequest.TargetLanguage);
            
            // Detach only the failed insert attempt so other tracked entities keep their state.
            _dbContext.Entry(translationRequestCopy).State = EntityState.Detached;
            
            // Find and return the existing request
            var existingRequest = await FindMatchingActiveRequestIdAsync(translationRequest);
            if (existingRequest == 0)
            {
                existingRequest = await FindMatchingUniqueNonSupplementalRequestIdAsync(translationRequest);
            }
            
            return existingRequest;
        }

        await EnqueueTranslationJobAsync(translationRequestCopy, forcePriority);

        var count = await GetActiveCount();
        await _hubContext.Clients.Group("TranslationRequests").SendAsync("RequestActive", new
        {
            count
        });

        return translationRequestCopy.Id;
    }
    /// <inheritdoc />
    public async Task<bool> HasExistingNonSupplementalRequestAsync(int mediaId, MediaType mediaType, string sourceLanguage, string targetLanguage)
    {
        var workloadItemKey = $"library:{mediaType}:{mediaId}";
        return await _dbContext.TranslationRequests
            .AnyAsync(tr =>
                tr.WorkloadItemKey == workloadItemKey &&
                tr.SourceLanguage == sourceLanguage &&
                tr.TargetLanguage == targetLanguage &&
                tr.SourceDedupeKey == "primary" &&
                tr.SourceSubtitleType != SubtitleLanguageHelper.TypeForced &&
                tr.SourceSubtitleType != SubtitleLanguageHelper.TypeSignsSongs &&
                tr.Status != TranslationStatus.Cancelled &&
                tr.Status != TranslationStatus.Failed &&
                tr.Status != TranslationStatus.Interrupted);
    }

    
    /// <inheritdoc />
    public async Task<int> GetActiveCount()
    {
        return await _dbContext.TranslationRequests.CountAsync(translation =>
            translation.Status != TranslationStatus.Cancelled &&
            translation.Status != TranslationStatus.Failed &&
            translation.Status != TranslationStatus.Completed &&
            translation.Status != TranslationStatus.Interrupted);

    }

    /// <inheritdoc />
    public async Task<List<TranslationRequestLog>> GetLogsAsync(int translationRequestId)
    {
        return await _dbContext.TranslationRequestLogs
            .Where(log => log.TranslationRequestId == translationRequestId)
            .OrderBy(log => log.CreatedAt)
            .ToListAsync();
    }

    /// <inheritdoc />
    public async Task<List<TranslationRequest>> GetFailedRequests()
    {
        var requests = await _dbContext.TranslationRequests
            .Where(tr => tr.Status == TranslationStatus.Failed ||
                         tr.Status == TranslationStatus.Interrupted)
            .OrderByDescending(tr => tr.CompletedAt)
            .ToListAsync();

        await PopulateLatestFailureMessagesAsync(requests);
        await PopulatePriorityFlagsAsync(requests);
        return requests;
    }

/// <inheritdoc />
    public async Task<List<TranslationRequest>> GetInProgressRequests()
    {
        var requests = await _dbContext.TranslationRequests
            .Where(tr => tr.Status == TranslationStatus.InProgress || tr.Status == TranslationStatus.Paused)
            .OrderByDescending(tr => tr.CreatedAt)
            .ToListAsync();

        await PopulatePriorityFlagsAsync(requests);
        return requests;
    }

    /// <inheritdoc />
    public async Task<(List<TranslationRequest> Requests, int TotalCount)> GetRecentCompletedRequests(
        int offset = 0,
        int limit = 10)
    {
        offset = Math.Max(0, offset);
        limit = Math.Clamp(limit, 1, 100);

        var query = _dbContext.TranslationRequests
            .Where(tr => tr.Status == TranslationStatus.Completed)
            .OrderByDescending(tr => tr.CompletedAt);

        var totalCount = await query.CountAsync();
        var requests = await query
            .Skip(offset)
            .Take(limit)
            .ToListAsync();

        await PopulatePriorityFlagsAsync(requests);
        return (requests, totalCount);
    }

    /// <inheritdoc />
    public async Task<TranslationRequestsOverviewResponse> GetOverview(
        string? searchQuery,
        string? orderBy,
        bool ascending,
        int pageNumber,
        int pageSize,
        int sectionLimit)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 100);
        sectionLimit = Math.Max(1, sectionLimit);

        var pendingQuery = BuildPendingRequestsQuery(searchQuery, orderBy, ascending, asNoTracking: true);
        var pendingTotalCount = await pendingQuery.CountAsync();
        var pendingRequests = await pendingQuery
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var failedQuery = _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(tr => tr.Status == TranslationStatus.Failed ||
                         tr.Status == TranslationStatus.Interrupted)
            .OrderByDescending(tr => tr.CompletedAt);
        var failedTotalCount = await failedQuery.CountAsync();
        // The failed section is the operator's attention queue. Return it in full so
        // TotalCount never describes rows that the panel cannot reach.
        var failedRequests = await failedQuery.ToListAsync();

        var inProgressQuery = _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(tr => tr.Status == TranslationStatus.InProgress || tr.Status == TranslationStatus.Paused)
            .OrderByDescending(tr => tr.CreatedAt);
        var inProgressTotalCount = await inProgressQuery.CountAsync();
        var inProgressRequests = await inProgressQuery
            .Take(sectionLimit)
            .ToListAsync();

        await PopulatePriorityFlagsAsync(pendingRequests);
        await PopulateLatestFailureMessagesAsync(failedRequests);
        await PopulatePriorityFlagsAsync(failedRequests);
        await PopulatePriorityFlagsAsync(inProgressRequests);

        return new TranslationRequestsOverviewResponse
        {
            ActiveCount = await GetActiveCount(),
            Pending = new PagedResult<TranslationRequest>
            {
                Items = pendingRequests,
                TotalCount = pendingTotalCount,
                PageNumber = pageNumber,
                PageSize = pageSize
            },
            Failed = new TranslationRequestSectionResponse
            {
                Items = failedRequests,
                TotalCount = failedTotalCount
            },
            InProgress = new TranslationRequestSectionResponse
            {
                Items = inProgressRequests,
                TotalCount = inProgressTotalCount
            }
        };
    }

    /// <inheritdoc />
    public async Task<int> UpdateActiveCount()
    {
        var count = await GetActiveCount();
        await _hubContext.Clients.Group("TranslationRequests").SendAsync("RequestActive", new
        {
            count
        });
        
        return count;
    }

    /// <inheritdoc />
    public async Task<int> InterruptActiveRequestsForMedia(MediaType mediaType, int mediaId)
    {
        var activeRequests = await _dbContext.TranslationRequests
            .Where(tr => tr.MediaType == mediaType &&
                         tr.WorkloadKind == TranslationWorkloadKind.Library &&
                         tr.MediaId == mediaId &&
                         (tr.Status == TranslationStatus.Pending ||
                          tr.Status == TranslationStatus.InProgress ||
                          tr.Status == TranslationStatus.Paused))
            .ToListAsync();

        if (activeRequests.Count == 0)
        {
            return 0;
        }

        var now = DateTime.UtcNow;
        var interruptedRequests = new List<TranslationRequest>();

        foreach (var request in activeRequests)
        {
            var expectedStatus = request.Status;
            var expectedJobId = request.JobId;
            var capturedCancellationToken = GetCapturedAttemptToken(request.Id, expectedJobId);
            var cleanupOwner = $"interrupt:{Guid.NewGuid():N}";
            var rowsUpdated = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               item.MediaType == mediaType &&
                               item.WorkloadKind == TranslationWorkloadKind.Library &&
                               item.MediaId == mediaId &&
                               item.Status == expectedStatus &&
                               item.JobId == expectedJobId &&
                               (item.Status == TranslationStatus.Pending ||
                                item.Status == TranslationStatus.InProgress ||
                                item.Status == TranslationStatus.Paused))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, TranslationStatus.InProgress)
                    .SetProperty(item => item.JobId, cleanupOwner)
                    .SetProperty(item => item.UpdatedAt, now));

            if (rowsUpdated == 0)
            {
                continue;
            }

            await _dbContext.Entry(request).ReloadAsync();
            CancelCapturedAttempt(request.Id, capturedCancellationToken);

            if (_asyncTranslationJobs.ContainsKey(request.Id))
            {
                await _asyncTranslationJobs[request.Id].CancelAsync();
            }

            if (_translationCheckpointService != null)
            {
                try
                {
                    await _translationCheckpointService.DeleteAsync(request.Id, CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Failed to delete the translation checkpoint for interrupted request {RequestId} before releasing attempt ownership",
                        request.Id);
                }
            }

            var finalized = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               item.Status == TranslationStatus.InProgress &&
                               item.JobId == cleanupOwner)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.CompletedAt, now)
                    .SetProperty(item => item.Status, TranslationStatus.Interrupted)
                    .SetProperty(item => item.IsActive, (bool?)null)
                    .SetProperty(item => item.JobId, (string?)null)
                    .SetProperty(item => item.StartedAt, (DateTime?)null)
                    .SetProperty(item => item.PausedAt, (DateTime?)null)
                    .SetProperty(item => item.PauseReason, (string?)null)
                    .SetProperty(item => item.PausedProvider, (string?)null)
                    .SetProperty(item => item.NextRetryAt, (DateTime?)null)
                    .SetProperty(item => item.UpdatedAt, now));

            if (finalized == 0)
            {
                continue;
            }

            await _dbContext.Entry(request).ReloadAsync();
            interruptedRequests.Add(request);
            await ClearMediaHash(request);
            await _progressService.Emit(request, 0);
        }

        if (interruptedRequests.Count == 0)
        {
            return 0;
        }

        await UpdateActiveCount();
        await UpdateMediaState(interruptedRequests[0]);

        _logger.LogInformation(
            "Interrupted {Count} active translation request(s) for {MediaType} {MediaId}",
            interruptedRequests.Count,
            mediaType,
            mediaId);

        return interruptedRequests.Count;
    }
    
    /// <inheritdoc />
    public async Task<string?> CancelTranslationRequest(TranslationRequest cancelRequest)
    {
        var translationRequest = await _dbContext.TranslationRequests.FirstOrDefaultAsync(
            translationRequest => translationRequest.Id == cancelRequest.Id);
        if (translationRequest == null)
        {
            return null;
        }

        var expectedStatus = translationRequest.Status;
        var expectedJobId = translationRequest.JobId;
        var cancellationToken = GetCapturedAttemptToken(translationRequest.Id, expectedJobId);
        var now = DateTime.UtcNow;
        var rowsUpdated = await _dbContext.TranslationRequests
            .Where(item => item.Id == translationRequest.Id &&
                           item.Status == expectedStatus &&
                           item.JobId == expectedJobId &&
                           (item.Status == TranslationStatus.Pending ||
                            item.Status == TranslationStatus.InProgress ||
                            item.Status == TranslationStatus.Paused))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.CompletedAt, now)
                .SetProperty(item => item.Status, TranslationStatus.Cancelled)
                .SetProperty(item => item.IsActive, (bool?)null)
                .SetProperty(item => item.JobId, (string?)null)
                .SetProperty(item => item.StartedAt, (DateTime?)null)
                .SetProperty(item => item.PausedAt, (DateTime?)null)
                .SetProperty(item => item.PauseReason, (string?)null)
                .SetProperty(item => item.PausedProvider, (string?)null)
                .SetProperty(item => item.NextRetryAt, (DateTime?)null)
                .SetProperty(item => item.UpdatedAt, now));

        if (rowsUpdated == 0)
        {
            return $"Translation request with id {cancelRequest.Id} has been cancelled";
        }

        await _dbContext.Entry(translationRequest).ReloadAsync();

        // Trigger cooperative cancellation for running jobs after the compare-and-set succeeds.
        CancelCapturedAttempt(translationRequest.Id, cancellationToken);

        // Also cancel any async translation jobs
        if (_asyncTranslationJobs.ContainsKey(translationRequest.Id))
        {
            await _asyncTranslationJobs[translationRequest.Id].CancelAsync();
        }

        await ClearMediaHash(translationRequest);
        await UpdateActiveCount();
        await UpdateMediaState(translationRequest);
        await _progressService.Emit(translationRequest, 0);
        if (_translationCheckpointService != null)
        {
            await _translationCheckpointService.DeleteAsync(translationRequest.Id, CancellationToken.None);
        }

        return $"Translation request with id {cancelRequest.Id} has been cancelled";
    }
    
    /// <inheritdoc />
    public async Task<string?> RemoveTranslationRequest(TranslationRequest cancelRequest)
    {
        var translationRequest = await _dbContext.TranslationRequests.FirstOrDefaultAsync(
            translationRequest => translationRequest.Id == cancelRequest.Id);
        if (translationRequest == null)
        {
            return null;
        }

        var cancellationToken = GetCapturedAttemptToken(translationRequest.Id, translationRequest.JobId);
        if (!await TryDeleteTranslationRequestAsync(translationRequest))
        {
            return $"Translation request with id {cancelRequest.Id} was not removed because its state changed";
        }

        CancelCapturedAttempt(translationRequest.Id, cancellationToken);
        if (_asyncTranslationJobs.ContainsKey(translationRequest.Id))
        {
            await _asyncTranslationJobs[translationRequest.Id].CancelAsync();
        }

        if (_translationCheckpointService != null)
        {
            await _translationCheckpointService.DeleteAsync(translationRequest.Id, CancellationToken.None);
        }
        await UpdateActiveCount();
        await UpdateMediaState(translationRequest);
        
        return $"Translation request with id {cancelRequest.Id} has been removed";
    }

    /// <inheritdoc />
    public async Task<RetryFailedRequestsResponse> RetryAllFailedRequests()
    {
        return await RetryFailedRequests(ignoreBackoff: true);
    }

    /// <inheritdoc />
    public async Task<RetryFailedRequestsResponse> RetryEligibleFailedRequests()
    {
        return await RetryFailedRequests(ignoreBackoff: false);
    }

    private async Task<RetryFailedRequestsResponse> RetryFailedRequests(bool ignoreBackoff)
    {
        var maxRequestRetries = int.TryParse(
            await _settingService.GetSetting(SettingKeys.Translation.MaxRequestRetries),
            out var parsedRetries)
            ? parsedRetries
            : 10;

        var now = DateTime.UtcNow;
        var failedQuery = _dbContext.TranslationRequests
            .Where(tr => tr.Status == TranslationStatus.Failed ||
                         tr.Status == TranslationStatus.Interrupted);

        if (!ignoreBackoff)
        {
            // The scheduled retry is automation, and automation leaves excluded media alone.
            failedQuery = failedQuery
                .Where(tr => tr.NextRetryAt == null || tr.NextRetryAt <= now)
                .Where(tr => tr.WorkloadKind != TranslationWorkloadKind.Library ||
                             (!_dbContext.Movies.Any(movie =>
                                  tr.MediaType == MediaType.Movie &&
                                  movie.Id == tr.MediaId &&
                                  movie.ExcludeFromTranslation) &&
                              !_dbContext.Episodes.Any(episode =>
                                  tr.MediaType == MediaType.Episode &&
                                  episode.Id == tr.MediaId &&
                                  (episode.ExcludeFromTranslation ||
                                   episode.Season.ExcludeFromTranslation ||
                                   episode.Season.Show.ExcludeFromTranslation))));
        }

        var totalFailed = await failedQuery.CountAsync();
        if (totalFailed == 0)
        {
            return new RetryFailedRequestsResponse
            {
                TotalFailed = 0,
                Retried = 0,
                BlockedByActiveRequest = 0,
                RemainingFailed = await _dbContext.TranslationRequests.CountAsync(
                    tr => tr.Status == TranslationStatus.Failed ||
                          tr.Status == TranslationStatus.Interrupted),
                Message = ignoreBackoff
                    ? "No failed translation requests were found."
                    : "No failed translation requests were eligible for retry."
            };
        }

        var activeDuplicateKeys = await GetActiveDuplicateKeysAsync();
        var retriedCount = 0;
        var blockedByActiveRequest = 0;
        var permanentlyResolved = 0;
        var lastProcessedId = 0;
        var retriedBatch = new List<TranslationRequest>(RetryFailedRequestsBatchSize);

        while (true)
        {
            var failedBatch = await failedQuery
                .Where(tr => tr.Id > lastProcessedId)
                .OrderBy(tr => tr.Id)
                .Take(RetryFailedRequestsBatchSize)
                .ToListAsync();

            if (failedBatch.Count == 0)
            {
                break;
            }

            retriedBatch.Clear();
            foreach (var failedRequest in failedBatch)
            {
                lastProcessedId = failedRequest.Id;
                var expectedStatus = failedRequest.Status;
                var duplicateKey = BuildRetryDuplicateKey(failedRequest);
                if (string.IsNullOrWhiteSpace(duplicateKey))
                {
                    blockedByActiveRequest++;
                    continue;
                }

                if (activeDuplicateKeys.Contains(duplicateKey))
                {
                    blockedByActiveRequest++;
                    continue;
                }

                if (maxRequestRetries > 0 && failedRequest.RetryCount >= maxRequestRetries)
                {
                    _logger.LogInformation(
                        "Permanently resolving failed request {RequestId} for {Title}: exceeded max request retries ({RetryCount}/{Max})",
                        failedRequest.Id, failedRequest.Title, failedRequest.RetryCount, maxRequestRetries);
                    var resolvedRequest = await ResolvePermanentlyFailedRequestAsync(failedRequest);
                    if (resolvedRequest != null)
                    {
                        permanentlyResolved++;
                    }
                    continue;
                }

                if (BeforeFailedRequestRetryAsync != null)
                {
                    await BeforeFailedRequestRetryAsync(failedRequest.Id);
                }

                NormalizeWorkloadIdentity(failedRequest);
                await PopulateOutputMetadataAsync(failedRequest);
                PopulateMissingSourceDedupeKey(failedRequest);

                var retryOutcome = await TryRetryFailedRequestAsync(failedRequest, expectedStatus);
                if (retryOutcome == RetryAttemptOutcome.BlockedByActiveRequest)
                {
                    blockedByActiveRequest++;
                    activeDuplicateKeys.Add(duplicateKey);
                    continue;
                }

                if (retryOutcome == RetryAttemptOutcome.StateChanged)
                {
                    if (IsActiveStatus(failedRequest.Status))
                    {
                        activeDuplicateKeys.Add(duplicateKey);
                    }

                    continue;
                }

                retriedBatch.Add(failedRequest);
                activeDuplicateKeys.Add(duplicateKey);
            }

            if (retriedBatch.Count == 0)
            {
                continue;
            }

            retriedCount += retriedBatch.Count;
            foreach (var retriedRequest in retriedBatch)
            {
                await UpdateMediaState(retriedRequest);
            }
        }

        if (retriedCount > 0)
        {
            _workerService.Signal();
            await UpdateActiveCount();
        }

        var remainingFailed = await _dbContext.TranslationRequests.CountAsync(
            tr => tr.Status == TranslationStatus.Failed ||
                  tr.Status == TranslationStatus.Interrupted);

        var response = new RetryFailedRequestsResponse
        {
            TotalFailed = totalFailed,
            Retried = retriedCount,
            BlockedByActiveRequest = blockedByActiveRequest,
            RemainingFailed = remainingFailed,
            Message =
                $"Retried {retriedCount} failed request(s). Blocked {blockedByActiveRequest} due to active duplicates. Permanently resolved {permanentlyResolved} exceeded max retries."
        };

        _logger.LogInformation(
            "Failed retry completed. IgnoreBackoff={IgnoreBackoff}, TotalFailed={TotalFailed}, Retried={Retried}, Blocked={BlockedByActiveRequest}, PermanentlyResolved={PermanentlyResolved}, RemainingFailed={RemainingFailed}",
            ignoreBackoff,
            response.TotalFailed,
            response.Retried,
            response.BlockedByActiveRequest,
            permanentlyResolved,
            response.RemainingFailed);

        return response;
    }

    private async Task<RetryAttemptOutcome> TryRetryFailedRequestAsync(
        TranslationRequest request,
        TranslationStatus expectedStatus)
    {
        if (expectedStatus != TranslationStatus.Failed &&
            expectedStatus != TranslationStatus.Interrupted)
        {
            return RetryAttemptOutcome.StateChanged;
        }

        var now = DateTime.UtcNow;
        var workloadKind = request.WorkloadKind;
        var workloadItemKey = request.WorkloadItemKey;
        var sourceSubtitleFormat = request.SourceSubtitleFormat;
        var subtitleOutputMode = request.SubtitleOutputMode;
        var requiredOutputFormats = request.RequiredOutputFormats;
        var sourceDedupeKey = request.SourceDedupeKey;
        int rowsUpdated;

        try
        {
            rowsUpdated = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id && item.Status == expectedStatus)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.WorkloadKind, workloadKind)
                    .SetProperty(item => item.WorkloadItemKey, workloadItemKey)
                    .SetProperty(item => item.SourceSubtitleFormat, sourceSubtitleFormat)
                    .SetProperty(item => item.SubtitleOutputMode, subtitleOutputMode)
                    .SetProperty(item => item.RequiredOutputFormats, requiredOutputFormats)
                    .SetProperty(item => item.Status, TranslationStatus.Pending)
                    .SetProperty(item => item.IsActive, (bool?)true)
                    .SetProperty(item => item.SourceDedupeKey, sourceDedupeKey)
                    .SetProperty(item => item.IsPriority, true)
                    .SetProperty(item => item.JobId, (string?)null)
                    .SetProperty(item => item.CompletedAt, (DateTime?)null)
                    .SetProperty(item => item.NextRetryAt, (DateTime?)null)
                    .SetProperty(item => item.UpdatedAt, now));
        }
        catch (Exception ex) when (IsActiveDedupeUniqueViolation(ex))
        {
            await _dbContext.Entry(request).ReloadAsync();
            return RetryAttemptOutcome.BlockedByActiveRequest;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            await _dbContext.Entry(request).ReloadAsync();
            if (request.Status != expectedStatus)
            {
                return RetryAttemptOutcome.StateChanged;
            }

            request.WorkloadKind = workloadKind;
            request.WorkloadItemKey = workloadItemKey;
            request.SourceSubtitleFormat = sourceSubtitleFormat;
            request.SubtitleOutputMode = subtitleOutputMode;
            request.RequiredOutputFormats = requiredOutputFormats;
            request.Status = TranslationStatus.Pending;
            request.IsActive = true;
            request.SourceDedupeKey = sourceDedupeKey;
            request.IsPriority = true;
            request.JobId = null;
            request.CompletedAt = null;
            request.NextRetryAt = null;
            request.UpdatedAt = now;
            try
            {
                await _dbContext.SaveChangesAsync();
            }
            catch (Exception saveException) when (IsActiveDedupeUniqueViolation(saveException))
            {
                await _dbContext.Entry(request).ReloadAsync();
                return RetryAttemptOutcome.BlockedByActiveRequest;
            }

            return RetryAttemptOutcome.Retried;
        }

        if (rowsUpdated == 0)
        {
            await _dbContext.Entry(request).ReloadAsync();
            return RetryAttemptOutcome.StateChanged;
        }

        await _dbContext.Entry(request).ReloadAsync();
        return RetryAttemptOutcome.Retried;
    }

    private async Task<TranslationRequest?> ResolvePermanentlyFailedRequestAsync(TranslationRequest failedRequest)
    {
        try
        {
            if (!await TryDeleteFailedRequestAsync(
                    failedRequest.Id,
                    failedRequest.Status,
                    failedRequest.JobId))
            {
                return null;
            }

            if (_translationCheckpointService != null)
            {
                await _translationCheckpointService.DeleteAsync(failedRequest.Id, CancellationToken.None);
            }

            await UpdateMediaState(failedRequest);

            _logger.LogInformation(
                "Permanently resolved failed request {RequestId} for {Title} after {RetryCount} retries",
                failedRequest.Id, failedRequest.Title, failedRequest.RetryCount);

            return failedRequest;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to resolve permanently failed request {RequestId}",
                failedRequest.Id);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<int> RemoveAllFailedRequests()
    {
        var failedRequests = await _dbContext.TranslationRequests
            .Where(tr => tr.Status == TranslationStatus.Failed ||
                         tr.Status == TranslationStatus.Interrupted)
            .Select(tr => new
            {
                tr.Id,
                tr.Status,
                tr.JobId,
                tr.WorkloadKind,
                tr.MediaId,
                tr.MediaType,
                tr.CustomMediaItemId,
                tr.UploadBatchFileId
            })
            .ToListAsync();

        if (!failedRequests.Any()) return 0;

        const int batchSize = 50;
        var totalRemoved = 0;
        var workloadsToUpdate = new List<(TranslationWorkloadKind WorkloadKind, int? MediaId, MediaType MediaType, int? CustomMediaItemId, int? UploadBatchFileId)>();

        foreach (var batch in failedRequests.Chunk(batchSize))
        {
            foreach (var failedRequest in batch)
            {
                if (BeforeFailedRequestDeletionAsync != null)
                {
                    await BeforeFailedRequestDeletionAsync(failedRequest.Id);
                }

                if (!await TryDeleteFailedRequestAsync(
                        failedRequest.Id,
                        failedRequest.Status,
                        failedRequest.JobId))
                {
                    continue;
                }

                totalRemoved++;
                workloadsToUpdate.Add((
                    failedRequest.WorkloadKind,
                    failedRequest.MediaId,
                    failedRequest.MediaType,
                    failedRequest.CustomMediaItemId,
                    failedRequest.UploadBatchFileId));

                if (_translationCheckpointService != null)
                {
                    await _translationCheckpointService.DeleteAsync(failedRequest.Id, CancellationToken.None);
                }
            }

            await Task.Delay(50);
        }

        await UpdateActiveCount();

        foreach (var (workloadKind, mediaId, mediaType, customMediaItemId, uploadBatchFileId) in workloadsToUpdate.Distinct())
        {
            var tempRequest = new TranslationRequest
            {
                WorkloadKind = workloadKind,
                MediaId = mediaId,
                MediaType = mediaType,
                CustomMediaItemId = customMediaItemId,
                UploadBatchFileId = uploadBatchFileId,
                Title = string.Empty,
                SourceLanguage = string.Empty,
                TargetLanguage = string.Empty,
                Status = TranslationStatus.Failed
            };
            await UpdateMediaState(tempRequest);
        }

        _logger.LogInformation("Removed {Count} failed translation requests", totalRemoved);

        return totalRemoved;
    }

    private async Task<bool> TryDeleteTranslationRequestAsync(TranslationRequest request)
    {
        var expectedStatus = request.Status;
        var expectedJobId = request.JobId;

        try
        {
            var rowsDeleted = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               item.Status == expectedStatus &&
                               item.JobId == expectedJobId)
                .ExecuteDeleteAsync();

            if (rowsDeleted == 0)
            {
                return false;
            }

            _dbContext.Entry(request).State = EntityState.Detached;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            await _dbContext.Entry(request).ReloadAsync();
            if (request.Status != expectedStatus ||
                !string.Equals(request.JobId, expectedJobId, StringComparison.Ordinal))
            {
                return false;
            }

            _dbContext.TranslationRequests.Remove(request);
            await _dbContext.SaveChangesAsync();
            return true;
        }
    }

    private async Task<bool> TryDeleteFailedRequestAsync(
        int requestId,
        TranslationStatus expectedStatus,
        string? expectedJobId)
    {
        try
        {
            var rowsDeleted = await _dbContext.TranslationRequests
                .Where(request => request.Id == requestId &&
                                  request.Status == expectedStatus &&
                                  request.JobId == expectedJobId &&
                                  (request.Status == TranslationStatus.Failed ||
                                   request.Status == TranslationStatus.Interrupted))
                .ExecuteDeleteAsync();

            return rowsDeleted > 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            var trackedRequest = _dbContext.TranslationRequests.Local
                .FirstOrDefault(item => item.Id == requestId);
            TranslationRequest? request = trackedRequest;
            if (request != null)
            {
                await _dbContext.Entry(request).ReloadAsync();
            }
            else
            {
                request = await _dbContext.TranslationRequests
                    .AsNoTracking()
                    .FirstOrDefaultAsync(item => item.Id == requestId);
            }

            if (request == null ||
                request.Status != expectedStatus ||
                !string.Equals(request.JobId, expectedJobId, StringComparison.Ordinal) ||
                (request.Status != TranslationStatus.Failed &&
                 request.Status != TranslationStatus.Interrupted))
            {
                return false;
            }

            _dbContext.TranslationRequests.Remove(request);
            await _dbContext.SaveChangesAsync();
            return true;
        }
    }

    /// <inheritdoc />
    public async Task<RetryTranslationRequestResponse?> RetryTranslationRequest(TranslationRequest retryRequest)
    {
        var translationRequest = await _dbContext.TranslationRequests.FirstOrDefaultAsync(
            translationRequest => translationRequest.Id == retryRequest.Id);
        if (translationRequest == null)
        {
            return null;
        }

        var expectedStatus = translationRequest.Status;
        var duplicateKey = BuildRetryDuplicateKey(translationRequest);
        if (!string.IsNullOrWhiteSpace(duplicateKey))
        {
            var activeDuplicateKeys = await GetActiveDuplicateKeysAsync(translationRequest.Id);
            if (activeDuplicateKeys.Contains(duplicateKey))
            {
                return new RetryTranslationRequestResponse
                {
                    RequestId = translationRequest.Id,
                    Retried = false,
                    BlockedByActiveRequest = true,
                    Message = $"Translation request for {translationRequest.Title} is already active or pending."
                };
            }
        }

        if (BeforeFailedRequestRetryAsync != null)
        {
            await BeforeFailedRequestRetryAsync(translationRequest.Id);
        }

        NormalizeWorkloadIdentity(translationRequest);
        await PopulateOutputMetadataAsync(translationRequest);
        PopulateMissingSourceDedupeKey(translationRequest);

        var retryOutcome = await TryRetryFailedRequestAsync(translationRequest, expectedStatus);
        if (retryOutcome == RetryAttemptOutcome.BlockedByActiveRequest)
        {
            return new RetryTranslationRequestResponse
            {
                RequestId = retryRequest.Id,
                Retried = false,
                BlockedByActiveRequest = true,
                Message = $"Translation request for {translationRequest.Title} is already active or pending."
            };
        }

        if (retryOutcome == RetryAttemptOutcome.StateChanged)
        {
            return new RetryTranslationRequestResponse
            {
                RequestId = retryRequest.Id,
                Retried = false,
                BlockedByActiveRequest = false,
                Message = $"Translation request with id {retryRequest.Id} was not restarted because its state changed to {translationRequest.Status}."
            };
        }

        _workerService.Signal();
        await UpdateMediaState(translationRequest);
        await UpdateActiveCount();

        return new RetryTranslationRequestResponse
        {
            RequestId = retryRequest.Id,
            Retried = true,
            BlockedByActiveRequest = false,
            Message = $"Translation request with id {retryRequest.Id} has been restarted"
        };
    }

    private async Task<HashSet<string>> GetActiveDuplicateKeysAsync(int? excludedRequestId = null)
    {
        var activeRequestsQuery = _dbContext.TranslationRequests
            .Where(tr =>
                tr.Status == TranslationStatus.Pending ||
                tr.Status == TranslationStatus.InProgress ||
                tr.Status == TranslationStatus.Paused);

        if (excludedRequestId.HasValue)
        {
            activeRequestsQuery = activeRequestsQuery.Where(tr => tr.Id != excludedRequestId.Value);
        }

        var activeRequests = await activeRequestsQuery
            .ToListAsync();

        var activeKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var activeRequest in activeRequests)
        {
            var key = BuildRetryDuplicateKey(activeRequest);
            if (!string.IsNullOrWhiteSpace(key))
            {
                activeKeys.Add(key);
            }
        }

        return activeKeys;
    }

    private string? BuildRetryDuplicateKey(TranslationRequest request)
    {
        var effectiveWorkloadKind = GetEffectiveWorkloadKind(request);
        var remappedFromLegacyLibrary =
            request.WorkloadKind == TranslationWorkloadKind.Library &&
            effectiveWorkloadKind != TranslationWorkloadKind.Library;

        string? workloadItemKey = !string.IsNullOrWhiteSpace(request.WorkloadItemKey) && !remappedFromLegacyLibrary
            ? request.WorkloadItemKey
            : effectiveWorkloadKind switch
            {
                TranslationWorkloadKind.CustomSource when request.CustomMediaItemId.HasValue =>
                    $"custom:{request.CustomMediaItemId.Value}",
                TranslationWorkloadKind.Upload when request.UploadBatchFileId.HasValue =>
                    $"upload:{request.UploadBatchFileId.Value}",
                _ => request.MediaId.HasValue
                    ? $"library:{request.MediaType}:{request.MediaId.Value}"
                    : null
            };

        if (string.IsNullOrWhiteSpace(workloadItemKey) ||
            string.IsNullOrWhiteSpace(request.SourceLanguage) ||
            string.IsNullOrWhiteSpace(request.TargetLanguage))
        {
            return null;
        }

        return $"{workloadItemKey}|{request.SourceLanguage}|{request.TargetLanguage}|{GetEffectiveSourceDedupeKey(request)}";
    }

    private async Task<int> FindMatchingActiveRequestIdAsync(TranslationRequest translationRequest)
    {
        var isSupplemental =
            SubtitleLanguageHelper.IsSupplementalSubtitleType(translationRequest.SourceSubtitleType);
        var hasSourceType = !string.IsNullOrWhiteSpace(translationRequest.SourceSubtitleType);
        var hasSourceIdentity = !string.IsNullOrWhiteSpace(translationRequest.SourceSnapshotIdentity);

        var query = _dbContext.TranslationRequests
            .Where(tr =>
                (tr.WorkloadItemKey == translationRequest.WorkloadItemKey ||
                 ((tr.WorkloadItemKey == string.Empty || tr.WorkloadItemKey == null) &&
                    (
                       (translationRequest.WorkloadKind == TranslationWorkloadKind.Library &&
                        tr.WorkloadKind == TranslationWorkloadKind.Library &&
                        tr.MediaId == translationRequest.MediaId &&
                        tr.MediaType == translationRequest.MediaType) ||
                       (translationRequest.WorkloadKind == TranslationWorkloadKind.CustomSource &&
                        tr.WorkloadKind == TranslationWorkloadKind.CustomSource &&
                        tr.CustomMediaItemId == translationRequest.CustomMediaItemId) ||
                       (translationRequest.WorkloadKind == TranslationWorkloadKind.Upload &&
                        tr.WorkloadKind == TranslationWorkloadKind.Upload &&
                        tr.UploadBatchFileId == translationRequest.UploadBatchFileId)))) &&
                tr.SourceLanguage == translationRequest.SourceLanguage &&
                tr.TargetLanguage == translationRequest.TargetLanguage &&
                tr.SourceDedupeKey == translationRequest.SourceDedupeKey &&
(tr.IsActive == true || tr.Status == TranslationStatus.Failed));

        query = isSupplemental
            ? query.Where(tr =>
                (tr.SourceSubtitleType == SubtitleLanguageHelper.TypeForced ||
                 tr.SourceSubtitleType == SubtitleLanguageHelper.TypeSignsSongs) &&
                (!hasSourceType ||
                 tr.SourceSubtitleType == translationRequest.SourceSubtitleType) &&
                (!translationRequest.SourceSnapshotStreamIndex.HasValue ||
                 tr.SourceSnapshotStreamIndex == translationRequest.SourceSnapshotStreamIndex) &&
                (!hasSourceIdentity ||
                 tr.SourceSnapshotIdentity == translationRequest.SourceSnapshotIdentity))
            : query.Where(tr =>
                tr.SourceSubtitleType != SubtitleLanguageHelper.TypeForced &&
                tr.SourceSubtitleType != SubtitleLanguageHelper.TypeSignsSongs);

        var activeRequestIds = await query
            .Select(tr => tr.Id)
            .ToListAsync();

        return activeRequestIds.FirstOrDefault();
    }

    private async Task<int> FindMatchingUniqueNonSupplementalRequestIdAsync(
        TranslationRequest translationRequest)
    {
        if (string.IsNullOrWhiteSpace(translationRequest.WorkloadItemKey) ||
            string.IsNullOrWhiteSpace(translationRequest.SourceLanguage) ||
            string.IsNullOrWhiteSpace(translationRequest.TargetLanguage) ||
            string.IsNullOrWhiteSpace(translationRequest.SourceDedupeKey) ||
            SubtitleLanguageHelper.IsSupplementalSubtitleType(translationRequest.SourceSubtitleType))
        {
            return 0;
        }

        return await _dbContext.TranslationRequests
            .Where(tr =>
                tr.WorkloadItemKey == translationRequest.WorkloadItemKey &&
                tr.SourceLanguage == translationRequest.SourceLanguage &&
                tr.TargetLanguage == translationRequest.TargetLanguage &&
                tr.SourceDedupeKey == translationRequest.SourceDedupeKey &&
                tr.Status != TranslationStatus.Cancelled &&
                tr.Status != TranslationStatus.Failed &&
                tr.Status != TranslationStatus.Interrupted &&
                (tr.SourceSubtitleType == null ||
                 (tr.SourceSubtitleType != SubtitleLanguageHelper.TypeForced &&
                  tr.SourceSubtitleType != SubtitleLanguageHelper.TypeSignsSongs)))
            .OrderByDescending(tr => tr.Id)
            .Select(tr => tr.Id)
            .FirstOrDefaultAsync();
    }

    private async Task<int> RestartExistingUniqueNonSupplementalRequestAsync(
        int requestId,
        TranslationRequest source)
    {
        var existing = await _dbContext.TranslationRequests
            .FirstAsync(tr => tr.Id == requestId);

        if (existing.Status == TranslationStatus.InProgress)
        {
            existing.IsPriority = true;
            await _dbContext.SaveChangesAsync();

            _logger.LogInformation(
                "Reusing in-progress non-supplemental translation request {RequestId} for workload {WorkloadItemKey} {Source}->{Target} instead of creating a duplicate row.",
                existing.Id,
                existing.WorkloadItemKey,
                existing.SourceLanguage,
                existing.TargetLanguage);

            return existing.Id;
        }

        existing.WorkloadKind = source.WorkloadKind;
        existing.WorkloadItemKey = source.WorkloadItemKey;
        existing.MediaId = source.MediaId;
        existing.CustomMediaItemId = source.CustomMediaItemId;
        existing.UploadBatchFileId = source.UploadBatchFileId;
        existing.Title = source.Title;
        existing.SourceLanguage = source.SourceLanguage;
        existing.TargetLanguage = source.TargetLanguage;
        existing.SubtitleToTranslate = source.SubtitleToTranslate;
        existing.TranslatedSubtitle = null;
        existing.SourceSubtitleFormat = source.SourceSubtitleFormat;
        existing.SubtitleOutputMode = source.SubtitleOutputMode;
        existing.RequiredOutputFormats = source.RequiredOutputFormats;
        existing.GeneratedOutputFormats = null;
        existing.MediaType = source.MediaType;
        existing.Status = TranslationStatus.Pending;
        existing.IsActive = true;
        existing.SourceDedupeKey = source.SourceDedupeKey;
        existing.CompletedAt = null;
        existing.Progress = 0;
        existing.IsPriority = true;
        existing.SourceSubtitleType = source.SourceSubtitleType;
        existing.SourceSubtitleEntryCount = source.SourceSubtitleEntryCount;
        existing.SelectedStreamTitle = source.SelectedStreamTitle;
        existing.IsForcedSubtitle = source.IsForcedSubtitle;
        existing.StartedAt = null;
        existing.SourceSnapshotVersion = source.SourceSnapshotVersion;
        existing.SourceSnapshotType = source.SourceSnapshotType;
        existing.SourceSnapshotIdentity = source.SourceSnapshotIdentity;
        existing.SourceSnapshotFingerprint = source.SourceSnapshotFingerprint;
        existing.SourceSnapshotFileSizeBytes = source.SourceSnapshotFileSizeBytes;
        existing.SourceSnapshotLastWriteUtc = source.SourceSnapshotLastWriteUtc;
        existing.SourceSnapshotStreamIndex = source.SourceSnapshotStreamIndex;
        existing.NextRetryAt = null;
        existing.PausedAt = null;
        existing.PauseReason = null;
        existing.PausedProvider = null;

        await EnqueueTranslationJobAsync(existing, true);
        await UpdateMediaState(existing);
        await UpdateActiveCount();

        _logger.LogInformation(
            "Restarted existing non-supplemental translation request {RequestId} for workload {WorkloadItemKey} {Source}->{Target} instead of creating a duplicate row.",
            existing.Id,
            existing.WorkloadItemKey,
            existing.SourceLanguage,
            existing.TargetLanguage);

        return existing.Id;
    }
    
    /// <inheritdoc />
    public async Task<TranslationRequest> UpdateTranslationRequest(TranslationRequest translationRequest,
        TranslationStatus status, string? jobId = null)
    {
        var request = await _dbContext.TranslationRequests.FindAsync(translationRequest.Id);
        if (request == null)
        {
            throw new NotFoundException($"TranslationRequest with ID {translationRequest.Id} not found.");
        }

        if (status == TranslationStatus.InProgress)
        {
            var query = _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               (item.Status == TranslationStatus.Pending ||
                                item.Status == TranslationStatus.InProgress));
            var now = DateTime.UtcNow;
            int rowsUpdated;
            try
            {
                if (jobId != null)
                {
                    rowsUpdated = await query.ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.Status, TranslationStatus.InProgress)
                        .SetProperty(item => item.IsActive, (bool?)true)
                        .SetProperty(item => item.JobId, jobId)
                        .SetProperty(item => item.UpdatedAt, now));
                }
                else
                {
                    rowsUpdated = await query.ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.Status, TranslationStatus.InProgress)
                        .SetProperty(item => item.IsActive, (bool?)true)
                        .SetProperty(item => item.UpdatedAt, now));
                }
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains(
                "not supported by the current database provider",
                StringComparison.OrdinalIgnoreCase))
            {
                await _dbContext.Entry(request).ReloadAsync();
                if (request.Status != TranslationStatus.Pending &&
                    request.Status != TranslationStatus.InProgress)
                {
                    throw new TaskCanceledException(
                        $"Request {request.Id} is already in state {request.Status}, aborting update to {status}",
                        ex);
                }

                request.Status = TranslationStatus.InProgress;
                request.IsActive = true;
                request.UpdatedAt = now;
                if (jobId != null)
                {
                    request.JobId = jobId;
                }

                await _dbContext.SaveChangesAsync();
                rowsUpdated = 1;
            }

            if (rowsUpdated == 0)
            {
                await _dbContext.Entry(request).ReloadAsync();
                throw new TaskCanceledException(
                    $"Request {request.Id} is already in state {request.Status}, aborting update to {status}");
            }

            await _dbContext.Entry(request).ReloadAsync();
            await UpdateActiveCount();
            return request;
        }

        if (status == TranslationStatus.Failed)
        {
            var rowsUpdated = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id && item.Status == TranslationStatus.InProgress)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, TranslationStatus.Failed)
                    .SetProperty(item => item.IsActive, (bool?)null)
                    .SetProperty(item => item.RetryCount, translationRequest.RetryCount)
                    .SetProperty(item => item.FailedAt, translationRequest.FailedAt)
                    .SetProperty(item => item.NextRetryAt, translationRequest.NextRetryAt)
                    .SetProperty(item => item.CompletedAt, (DateTime?)null)
                    .SetProperty(item => item.UpdatedAt, DateTime.UtcNow));

            await _dbContext.Entry(request).ReloadAsync();
            await UpdateActiveCount();
            return request;
        }

        throw new InvalidOperationException($"Unsupported translation request state transition to {status}.");
    }
    
    /// <inheritdoc />
    public async Task ResumeTranslationRequests()
    {
        // NOTE: InProgress→Pending recovery is now handled by TranslationWorkerService.RecoverInterruptedJobsAsync()
        // on startup. We only need to signal the worker that work may be available.
        // Previously this method also reset InProgress jobs, but that caused a race condition:
        // the worker would claim jobs (setting them to InProgress) and then this method
        // would reset them back to Pending, causing the UI to show "Pending" while jobs were running.
        
        // Signal worker service that work may be available
        _workerService.Signal();
    }

    /// <inheritdoc />
    public async Task<(int Reenqueued, int SkippedProcessing)> ReenqueueQueuedRequests(bool includeInProgress = false)
    {
        var statuses = includeInProgress
            ? new[] { TranslationStatus.Pending, TranslationStatus.InProgress, TranslationStatus.Paused }
            : new[] { TranslationStatus.Pending, TranslationStatus.Paused };

        var requests = await _dbContext.TranslationRequests
            .Where(tr => statuses.Contains(tr.Status))
            .ToListAsync();

        var reenqueued = 0;
        var skippedProcessing = 0;

        foreach (var request in requests)
        {
            // Skip InProgress jobs - they're being actively processed by worker
            if (request.Status == TranslationStatus.InProgress)
            {
                skippedProcessing++;
                continue;
            }

            if (await TryReenqueueQueuedRequestAsync(request))
            {
                reenqueued++;
            }
            else if (await GetCurrentTranslationStatusAsync(request.Id) == TranslationStatus.InProgress)
            {
                skippedProcessing++;
            }
        }

        // Signal worker service that work is available
        _workerService.Signal();

        _logger.LogInformation(
            "Re-enqueued {ReenqueuedCount} translation request(s). Skipped {SkippedProcessingCount} currently processing job(s).",
            reenqueued,
            skippedProcessing);

        return (reenqueued, skippedProcessing);
    }

    private async Task<bool> TryReenqueueQueuedRequestAsync(TranslationRequest request)
    {
        var expectedStatus = request.Status;
        if (expectedStatus != TranslationStatus.Pending &&
            expectedStatus != TranslationStatus.Paused)
        {
            return false;
        }

        var expectedJobId = request.JobId;
        var cancellationToken = GetCapturedAttemptToken(request.Id, expectedJobId);
        var maintenanceOwner = $"maintenance:{Guid.NewGuid():N}";
        var rowsUpdated = 0;
        try
        {
            rowsUpdated = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               item.Status == expectedStatus &&
                               item.JobId == expectedJobId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, TranslationStatus.InProgress)
                    .SetProperty(item => item.IsActive, (bool?)true)
                    .SetProperty(item => item.JobId, maintenanceOwner)
                    .SetProperty(item => item.StartedAt, (DateTime?)null)
                    .SetProperty(item => item.PausedAt, (DateTime?)null)
                    .SetProperty(item => item.PauseReason, (string?)null)
                    .SetProperty(item => item.PausedProvider, (string?)null)
                    .SetProperty(item => item.NextRetryAt, (DateTime?)null));
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            await _dbContext.Entry(request).ReloadAsync();
            if (request.Status != expectedStatus ||
                !string.Equals(request.JobId, expectedJobId, StringComparison.Ordinal))
            {
                return false;
            }

            request.Status = TranslationStatus.InProgress;
            request.IsActive = true;
            request.JobId = maintenanceOwner;
            request.StartedAt = null;
            request.PausedAt = null;
            request.PauseReason = null;
            request.PausedProvider = null;
            request.NextRetryAt = null;
            await _dbContext.SaveChangesAsync();
            rowsUpdated = 1;
        }

        if (rowsUpdated == 0)
        {
            return false;
        }

        await _dbContext.Entry(request).ReloadAsync();

        // The request is parked under a private maintenance owner before cancellation.
        // This prevents a replacement worker from claiming it during this handoff.
        CancelCapturedAttempt(request.Id, cancellationToken);

        var now = DateTime.UtcNow;
        try
        {
            rowsUpdated = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               item.Status == TranslationStatus.InProgress &&
                               item.JobId == maintenanceOwner)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(item => item.Status, TranslationStatus.Pending)
                    .SetProperty(item => item.IsActive, (bool?)true)
                    .SetProperty(item => item.JobId, (string?)null)
                    .SetProperty(item => item.StartedAt, (DateTime?)null)
                    .SetProperty(item => item.PausedAt, (DateTime?)null)
                    .SetProperty(item => item.PauseReason, (string?)null)
                    .SetProperty(item => item.PausedProvider, (string?)null)
                    .SetProperty(item => item.NextRetryAt, (DateTime?)null)
                    .SetProperty(item => item.UpdatedAt, now));
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            await _dbContext.Entry(request).ReloadAsync();
            if (request.Status != TranslationStatus.InProgress ||
                !string.Equals(request.JobId, maintenanceOwner, StringComparison.Ordinal))
            {
                return false;
            }

            request.Status = TranslationStatus.Pending;
            request.IsActive = true;
            request.JobId = null;
            request.StartedAt = null;
            request.PausedAt = null;
            request.PauseReason = null;
            request.PausedProvider = null;
            request.NextRetryAt = null;
            request.UpdatedAt = now;
            await _dbContext.SaveChangesAsync();
            return true;
        }

        if (rowsUpdated == 0)
        {
            await _dbContext.Entry(request).ReloadAsync();
            return false;
        }

        await _dbContext.Entry(request).ReloadAsync();
        return true;
    }

    /// <inheritdoc />
    public async Task<(int RemovedDuplicates, int SkippedProcessing)> DedupeQueuedRequests(bool includeInProgress = false)
    {
        var statuses = includeInProgress
            ? new[] { TranslationStatus.Pending, TranslationStatus.InProgress, TranslationStatus.Paused }
            : new[] { TranslationStatus.Pending, TranslationStatus.Paused };

        var requests = await _dbContext.TranslationRequests
            .Where(tr => statuses.Contains(tr.Status))
            .OrderBy(tr => tr.CreatedAt)
            .ThenBy(tr => tr.Id)
            .ToListAsync();

        var keysNormalized = false;
        foreach (var request in requests)
        {
            var originalKey = request.WorkloadItemKey;
            NormalizeWorkloadIdentity(request);
            if (!string.Equals(originalKey, request.WorkloadItemKey, StringComparison.Ordinal))
            {
                keysNormalized = true;
            }

            var originalFormats = request.RequiredOutputFormats;
            var normalizedFormats = GetEffectiveRequiredOutputFormats(request);
            if (!string.Equals(originalFormats, normalizedFormats, StringComparison.Ordinal))
            {
                request.RequiredOutputFormats = normalizedFormats;
                keysNormalized = true;
            }
        }

        if (keysNormalized)
        {
            await _dbContext.SaveChangesAsync();
        }

        var duplicatesToRemove = new List<TranslationRequest>();
        var skippedProcessing = 0;

        foreach (var group in requests.GroupBy(tr => new
                 {
                     WorkloadItemKey = GetEffectiveWorkloadItemKey(tr),
                     tr.SourceLanguage,
                     tr.TargetLanguage,
                     SourceRole = SubtitleLanguageHelper.IsSupplementalSubtitleType(tr.SourceSubtitleType)
                         ? tr.SourceSubtitleType
                         : "Primary",
                     SourceIdentity = SubtitleLanguageHelper.IsSupplementalSubtitleType(tr.SourceSubtitleType)
                         ? tr.SourceSnapshotIdentity ?? tr.SourceSnapshotStreamIndex?.ToString() ?? string.Empty
                         : string.Empty
                 }))
        {
            if (group.Count() <= 1)
            {
                continue;
            }

            var orderedGroup = group
                .OrderBy(tr => tr.CreatedAt)
                .ThenBy(tr => tr.Id)
                .ToList();

            TranslationRequest? canonical = null;
            
            // Find the canonical request - prefer InProgress, then oldest
            foreach (var candidate in orderedGroup)
            {
                if (candidate.Status == TranslationStatus.InProgress)
                {
                    canonical = candidate;
                    break;
                }
            }

            canonical ??= orderedGroup.First();

            foreach (var duplicate in orderedGroup)
            {
                if (duplicate.Id == canonical.Id)
                {
                    continue;
                }

                // Skip InProgress duplicates - they're being actively processed
                if (duplicate.Status == TranslationStatus.InProgress)
                {
                    skippedProcessing++;
                    continue;
                }

                duplicatesToRemove.Add(duplicate);
            }
        }

        var removedDuplicates = 0;
        if (duplicatesToRemove.Count > 0)
        {
            var removedDuplicateIds = new List<int>();
            foreach (var duplicate in duplicatesToRemove)
            {
                var cancellationToken = GetCapturedAttemptToken(duplicate.Id, duplicate.JobId);

                if (await TryDeleteQueuedRequestAsync(duplicate, statuses))
                {
                    CancelCapturedAttempt(duplicate.Id, cancellationToken);
                    removedDuplicates++;
                    removedDuplicateIds.Add(duplicate.Id);
                    continue;
                }

                if (await GetCurrentTranslationStatusAsync(duplicate.Id) == TranslationStatus.InProgress)
                {
                    skippedProcessing++;
                }
            }

            if (_translationCheckpointService != null)
            {
                foreach (var requestId in removedDuplicateIds)
                {
                    await _translationCheckpointService.DeleteAsync(requestId, CancellationToken.None);
                }
            }
            await UpdateActiveCount();
        }

        _logger.LogInformation(
            "Removed {RemovedCount} duplicate translation request(s). Skipped {SkippedCount} processing duplicate(s).",
            removedDuplicates,
            skippedProcessing);

        return (removedDuplicates, skippedProcessing);
    }

    private async Task<bool> TryDeleteQueuedRequestAsync(
        TranslationRequest request,
        TranslationStatus[] allowedStatuses)
    {
        var expectedStatus = request.Status;
        var expectedJobId = request.JobId;
        try
        {
            var rowsDeleted = await _dbContext.TranslationRequests
                .Where(item => item.Id == request.Id &&
                               item.Status == expectedStatus &&
                               item.JobId == expectedJobId &&
                               allowedStatuses.Contains(item.Status))
                .ExecuteDeleteAsync();

            if (rowsDeleted == 0)
            {
                return false;
            }

            _dbContext.Entry(request).State = EntityState.Detached;
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
        {
            await _dbContext.Entry(request).ReloadAsync();
            if (request.Status != expectedStatus ||
                !string.Equals(request.JobId, expectedJobId, StringComparison.Ordinal) ||
                !allowedStatuses.Contains(request.Status))
            {
                return false;
            }

            _dbContext.TranslationRequests.Remove(request);
            await _dbContext.SaveChangesAsync();
            return true;
        }
    }

    private Task<TranslationStatus?> GetCurrentTranslationStatusAsync(int requestId)
    {
        return _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => (TranslationStatus?)request.Status)
            .FirstOrDefaultAsync();
    }

    /// <inheritdoc />
    public async Task<(int Cancelled, int SkippedProcessing)> CancelAllQueuedRequests(bool includeInProgress = false)
    {
        var statuses = includeInProgress
            ? new[] { TranslationStatus.Pending, TranslationStatus.InProgress, TranslationStatus.Paused }
            : new[] { TranslationStatus.Pending, TranslationStatus.Paused };

        var requests = await _dbContext.TranslationRequests
            .Where(tr => statuses.Contains(tr.Status))
            .ToListAsync();

        var cancelledRequests = new List<TranslationRequest>();
        var skippedProcessing = 0;

        foreach (var request in requests)
        {
            var expectedStatus = request.Status;
            var expectedJobId = request.JobId;
            var cancellationToken = GetCapturedAttemptToken(request.Id, expectedJobId);
            var isProcessing = request.Status == TranslationStatus.InProgress;

            var now = DateTime.UtcNow;
            var rowsUpdated = 0;
            try
            {
                rowsUpdated = await _dbContext.TranslationRequests
                    .Where(item => item.Id == request.Id &&
                                   item.Status == expectedStatus &&
                                   item.JobId == expectedJobId &&
                                   statuses.Contains(item.Status))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(item => item.Status, TranslationStatus.Cancelled)
                        .SetProperty(item => item.IsActive, (bool?)null)
                        .SetProperty(item => item.JobId, (string?)null)
                        .SetProperty(item => item.StartedAt, (DateTime?)null)
                        .SetProperty(item => item.CompletedAt, now)
                        .SetProperty(item => item.PausedAt, (DateTime?)null)
                        .SetProperty(item => item.PauseReason, (string?)null)
                        .SetProperty(item => item.PausedProvider, (string?)null)
                        .SetProperty(item => item.NextRetryAt, (DateTime?)null)
                        .SetProperty(item => item.UpdatedAt, now));
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                await _dbContext.Entry(request).ReloadAsync();
                if (request.Status == expectedStatus &&
                    string.Equals(request.JobId, expectedJobId, StringComparison.Ordinal) &&
                    statuses.Contains(request.Status))
                {
                    request.Status = TranslationStatus.Cancelled;
                    request.IsActive = null;
                    request.JobId = null;
                    request.StartedAt = null;
                    request.CompletedAt = now;
                    request.PausedAt = null;
                    request.PauseReason = null;
                    request.PausedProvider = null;
                    request.NextRetryAt = null;
                    request.UpdatedAt = now;
                    await _dbContext.SaveChangesAsync();
                    rowsUpdated = 1;
                }
            }

            if (rowsUpdated == 0)
            {
                if (await GetCurrentTranslationStatusAsync(request.Id) == TranslationStatus.InProgress)
                {
                    skippedProcessing++;
                }

                continue;
            }

            // The terminal CAS makes the request non-claimable before cancellation is signaled.
            CancelCapturedAttempt(request.Id, cancellationToken);

            request.Status = TranslationStatus.Cancelled;
            request.IsActive = null;
            request.JobId = null;
            request.StartedAt = null;
            request.CompletedAt = now;
            cancelledRequests.Add(request);
            if (isProcessing)
            {
                skippedProcessing++;
            }
        }

        var cancelled = cancelledRequests.Count;
        if (cancelledRequests.Count > 0)
        {
            var requestIds = cancelledRequests.Select(r => r.Id).ToList();

            // Bulk clear media hashes
            var movieIds = cancelledRequests
                .Where(r => r.WorkloadKind == TranslationWorkloadKind.Library && r.MediaType == MediaType.Movie && r.MediaId.HasValue)
                .Select(r => (int)r.MediaId!)
                .Distinct()
                .ToList();
                
            if (movieIds.Count > 0)
            {
                await _dbContext.Movies
                    .Where(m => movieIds.Contains(m.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(m => m.MediaHash, string.Empty));
            }
            
            var episodeIds = cancelledRequests
                .Where(r => r.WorkloadKind == TranslationWorkloadKind.Library && r.MediaType == MediaType.Episode && r.MediaId.HasValue)
                .Select(r => (int)r.MediaId!)
                .Distinct()
                .ToList();
                
            if (episodeIds.Count > 0)
            {
                await _dbContext.Episodes
                    .Where(e => episodeIds.Contains(e.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.MediaHash, string.Empty));
            }

            var customItemIds = cancelledRequests
                .Where(r => r.WorkloadKind == TranslationWorkloadKind.CustomSource && r.CustomMediaItemId.HasValue)
                .Select(r => r.CustomMediaItemId!.Value)
                .Distinct()
                .ToList();

            if (customItemIds.Count > 0)
            {
                await _dbContext.CustomMediaItems
                    .Where(item => customItemIds.Contains(item.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(item => item.MediaHash, string.Empty));
            }
            
            await UpdateActiveCount();
            if (_translationCheckpointService != null)
            {
                foreach (var requestId in requestIds)
                {
                    await _translationCheckpointService.DeleteAsync(requestId, CancellationToken.None);
                }
            }

            // Emit throttled progress signals
            await _progressService.EmitBatch(cancelledRequests, 0);
        }

        _logger.LogInformation(
            "Cancelled {CancelledCount} translation request(s). {ProcessingCount} were actively processing (cancellation signal sent).",
            cancelled,
            skippedProcessing);

        return (cancelled, skippedProcessing);
    }

    /// <inheritdoc />
    public async Task<int> RefreshPriorityForMedia(MediaType mediaType, int mediaId)
    {
        // Update the persisted IsPriority column on pending translation requests for this media.
        // This ensures priority ordering is applied correctly when the worker picks up jobs.
        bool isPriority;
        IQueryable<TranslationRequest> requestsToUpdate = _dbContext.TranslationRequests
            .Where(tr => tr.WorkloadKind == TranslationWorkloadKind.Library &&
                         tr.Status == TranslationStatus.Pending);

        switch (mediaType)
        {
            case MediaType.Movie:
                isPriority = await _dbContext.Movies
                    .Where(m => m.Id == mediaId)
                    .Select(m => m.IsPriority)
                    .FirstOrDefaultAsync();
                requestsToUpdate = requestsToUpdate
                    .Where(tr => tr.MediaId == mediaId && tr.MediaType == MediaType.Movie);
                break;

            case MediaType.Show:
                isPriority = await _dbContext.Shows
                    .Where(s => s.Id == mediaId)
                    .Select(s => s.IsPriority)
                    .FirstOrDefaultAsync();
                requestsToUpdate = requestsToUpdate
                    .Where(tr => tr.MediaType == MediaType.Episode &&
                                 tr.MediaId.HasValue &&
                                 _dbContext.Episodes.Any(e =>
                                     e.Id == tr.MediaId.Value &&
                                     e.Season.ShowId == mediaId));
                break;

            case MediaType.Episode:
                isPriority = await _dbContext.Episodes
                    .Where(e => e.Id == mediaId)
                    .Select(e => e.Season.Show.IsPriority)
                    .FirstOrDefaultAsync();
                requestsToUpdate = requestsToUpdate
                    .Where(tr => tr.MediaId == mediaId && tr.MediaType == MediaType.Episode);
                break;

            default:
                _logger.LogWarning(
                    "Unsupported media type for priority refresh: {MediaType}",
                    mediaType);
                return 0;
        }

        var updated = await requestsToUpdate
            .ExecuteUpdateAsync(s => s.SetProperty(tr => tr.IsPriority, isPriority));
        
        _logger.LogInformation(
            "Priority changed for {MediaType} {MediaId} - updated {Count} pending request(s) to IsPriority={IsPriority}",
            mediaType, mediaId, updated, isPriority);
        
        // Signal the worker service that priority has changed (optional optimization)
        _workerService.Signal();
        
        return updated;
    }


    

    private async Task<List<TranslationRequest>> OrderRequestsForPriorityProcessingAsync(List<TranslationRequest> requests)
    {
        if (requests.Count == 0)
        {
            return requests;
        }

        // Priority is now persisted on the TranslationRequest, no need to populate
        return requests
            .OrderByDescending(r => r.IsPriority)
            .ThenBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .ToList();
    }

    /// <inheritdoc />
    public async Task<PagedResult<TranslationRequest>> GetTranslationRequests(
        string? searchQuery,
        string? orderBy,
        bool ascending,
        int pageNumber,
        int pageSize)
    {
        var query = BuildPendingRequestsQuery(searchQuery, orderBy, ascending);

        var totalCount = await query.CountAsync();
        var requests = await query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        await PopulatePriorityFlagsAsync(requests);

        return new PagedResult<TranslationRequest>
        {
            Items = requests,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    private IQueryable<TranslationRequest> BuildPendingRequestsQuery(
        string? searchQuery,
        string? orderBy,
        bool ascending,
        bool asNoTracking = false)
    {
        var query = _dbContext.TranslationRequests
            .AsSplitQuery()
            .Where(tr => tr.Status == TranslationStatus.Pending)
            .AsQueryable();

        if (asNoTracking)
        {
            query = query.AsNoTracking();
        }

        if (!string.IsNullOrEmpty(searchQuery))
        {
            var normalizedSearchQuery = searchQuery.ToLower();
            query = query.Where(translationRequest =>
                translationRequest.Title.ToLower().Contains(normalizedSearchQuery));
        }

        if (string.IsNullOrWhiteSpace(orderBy) ||
            orderBy.Equals(TranslationRequestQueueOrdering.QueueSort, StringComparison.OrdinalIgnoreCase))
        {
            return query.OrderByEffectiveQueuePriority(_dbContext);
        }

        return orderBy switch
        {
            "Title" => ascending
                ? query.OrderBy(m => m.Title)
                : query.OrderByDescending(m => m.Title),
            "CreatedAt" => ascending
                ? query.OrderByDescending(tr => tr.CreatedAt)
                : query.OrderBy(tr => tr.CreatedAt),
            "CompletedAt" => ascending
                ? query.OrderByDescending(tr => tr.CompletedAt)
                : query.OrderBy(tr => tr.CompletedAt),
            _ => ascending
                ? query.OrderByDescending(tr => tr.CreatedAt)
                : query.OrderBy(tr => tr.CreatedAt)
        };
    }
    
    /// <inheritdoc />
    public async Task ClearMediaHash(TranslationRequest translationRequest)
    {
        try
        {
            if (translationRequest.WorkloadKind == TranslationWorkloadKind.CustomSource)
            {
                if (!translationRequest.CustomMediaItemId.HasValue)
                {
                    return;
                }

                var customItem = await _dbContext.CustomMediaItems
                    .FirstOrDefaultAsync(item => item.Id == translationRequest.CustomMediaItemId.Value);
                if (customItem != null)
                {
                    customItem.MediaHash = string.Empty;
                }

                await _dbContext.SaveChangesAsync();
                return;
            }

            if (translationRequest.WorkloadKind == TranslationWorkloadKind.Upload)
            {
                return;
            }

            if (!translationRequest.MediaId.HasValue)
            {
                return;
            }

            switch (translationRequest.MediaType)
            {
                case MediaType.Movie:
                    var movie = await _dbContext.Movies.FirstOrDefaultAsync(m => m.Id == translationRequest.MediaId.Value);
                    if (movie != null)
                    {
                        movie.MediaHash = string.Empty;
                    }
                    break;
                
                case MediaType.Episode:
                    var episode = await _dbContext.Episodes.FirstOrDefaultAsync(e => e.Id == translationRequest.MediaId.Value);
                    if (episode != null)
                    {
                        episode.MediaHash = string.Empty;
                    }
                    break;
            }
            await _dbContext.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Ignore concurrency exceptions here - if another process updated the media,
            // the hash is likely already cleared or we can't safely clear it anyway without reloading.
            // Since this is just a cache invalidation optimization, it's safe to skip if we hit a race.
            _logger.LogDebug("Concurrency exception while clearing media hash for {MediaType} {MediaId} - skipping", 
                translationRequest.MediaType, translationRequest.MediaId);
        }
    }

    private async Task PopulatePriorityFlagsAsync(List<TranslationRequest> requests)
    {
        if (!requests.Any())
        {
            return;
        }

        var movieIds = requests
            .Where(r => r.WorkloadKind == TranslationWorkloadKind.Library && r.MediaType == MediaType.Movie && r.MediaId.HasValue)
            .Select(r => r.MediaId!.Value)
            .Distinct()
            .ToList();

        var episodeIds = requests
            .Where(r => r.WorkloadKind == TranslationWorkloadKind.Library && r.MediaType == MediaType.Episode && r.MediaId.HasValue)
            .Select(r => r.MediaId!.Value)
            .Distinct()
            .ToList();

        var customItemIds = requests
            .Where(r => r.WorkloadKind == TranslationWorkloadKind.CustomSource && r.CustomMediaItemId.HasValue)
            .Select(r => r.CustomMediaItemId!.Value)
            .Distinct()
            .ToList();

        // Optimization: Use projection to fetch only the IsPriority flag.
        // This avoids fetching the entire Movie entity and tracking it.
        var moviePriorityMap = movieIds.Count == 0
            ? new Dictionary<int, bool>()
            : await _dbContext.Movies
                .Where(m => movieIds.Contains(m.Id))
                .Select(m => new { m.Id, m.IsPriority })
                .ToDictionaryAsync(m => m.Id, m => m.IsPriority);

        // Optimization: Use projection to fetch only the Show's IsPriority flag.
        // This avoids joining and fetching full Episode, Season, and Show entities.
        var episodePriorityMap = episodeIds.Count == 0
            ? new Dictionary<int, bool>()
            : await _dbContext.Episodes
                .Where(e => episodeIds.Contains(e.Id))
                .Select(e => new { e.Id, Priority = e.Season.Show.IsPriority })
                .ToDictionaryAsync(e => e.Id, e => e.Priority);

        var customPriorityMap = customItemIds.Count == 0
            ? new Dictionary<int, bool>()
            : await _dbContext.CustomMediaItems
                .Where(item => customItemIds.Contains(item.Id))
                .Select(item => new { item.Id, item.IsPriority })
                .ToDictionaryAsync(item => item.Id, item => item.IsPriority);

        foreach (var request in requests)
        {
            request.IsPriority = false;

            if (request.WorkloadKind == TranslationWorkloadKind.CustomSource)
            {
                if (request.CustomMediaItemId.HasValue &&
                    customPriorityMap.TryGetValue(request.CustomMediaItemId.Value, out var customPriority) &&
                    customPriority)
                {
                    request.IsPriority = true;
                }

                continue;
            }

            if (request.WorkloadKind == TranslationWorkloadKind.Upload)
            {
                continue;
            }

            if (!request.MediaId.HasValue)
            {
                continue;
            }

            switch (request.MediaType)
            {
                case MediaType.Movie:
                    if (moviePriorityMap.TryGetValue(request.MediaId.Value, out var moviePriority) && moviePriority)
                    {
                        request.IsPriority = true;
                    }
                    break;

                case MediaType.Episode:
                    if (episodePriorityMap.TryGetValue(request.MediaId.Value, out var episodePriority) && episodePriority)
                    {
                        request.IsPriority = true;
                    }
                    break;
            }
        }
    }

    private async Task PopulateLatestFailureMessagesAsync(List<TranslationRequest> requests)
    {
        var failureRequestIds = requests
            .Where(request => request.Status == TranslationStatus.Failed ||
                              request.Status == TranslationStatus.Interrupted)
            .Select(request => request.Id)
            .ToList();

        if (failureRequestIds.Count == 0)
        {
            return;
        }

        var failureLogs = await _dbContext.TranslationRequestLogs
            .AsNoTracking()
            .Where(log => failureRequestIds.Contains(log.TranslationRequestId) &&
                         (log.Level == "Error" || log.Level == "Warning"))
            .OrderByDescending(log => log.CreatedAt)
            .ThenByDescending(log => log.Id)
            .Select(log => new
            {
                log.TranslationRequestId,
                log.Message,
                log.Details
            })
            .ToListAsync();

        var latestLogsByRequestId = failureLogs
            .GroupBy(log => log.TranslationRequestId)
            .ToDictionary(group => group.Key, group => group.First());

        foreach (var request in requests)
        {
            if (latestLogsByRequestId.TryGetValue(request.Id, out var latestLog))
            {
                request.LatestFailureMessage = string.IsNullOrWhiteSpace(latestLog.Details)
                    ? latestLog.Message
                    : latestLog.Details;
            }
        }
    }

    /// <summary>
    /// Looks up the priority status of the media entity (Movie or Show).
    /// </summary>
    /// <param name="mediaId">The ID of the media entity</param>
    /// <param name="mediaType">The type of media (Movie or Episode)</param>
    /// <returns>True if the media is marked as priority, false otherwise</returns>
    private async Task<bool> GetMediaPriorityAsync(TranslationRequest translationRequest)
    {
        if (translationRequest.WorkloadKind == TranslationWorkloadKind.CustomSource)
        {
            if (!translationRequest.CustomMediaItemId.HasValue)
            {
                return false;
            }

            return await _dbContext.CustomMediaItems
                .Where(item => item.Id == translationRequest.CustomMediaItemId.Value)
                .Select(item => item.IsPriority)
                .FirstOrDefaultAsync();
        }

        if (translationRequest.WorkloadKind == TranslationWorkloadKind.Upload)
        {
            return false;
        }

        if (!translationRequest.MediaId.HasValue)
        {
            return false;
        }

        if (translationRequest.MediaType == MediaType.Movie)
        {
            return await _dbContext.Movies
                .Where(m => m.Id == translationRequest.MediaId.Value)
                .Select(m => m.IsPriority)
                .FirstOrDefaultAsync();
        }
        else if (translationRequest.MediaType == MediaType.Episode)
        {
            return await _dbContext.Episodes
                .Where(e => e.Id == translationRequest.MediaId.Value)
                .Select(e => e.Season.Show.IsPriority)
                .FirstOrDefaultAsync();
        }
        return false;
    }

    private async Task EnqueueTranslationJobAsync(TranslationRequest translationRequest, bool forcePriority)
    {
        // Simply set status to Pending - TranslationWorkerService will pick it up
        // Priority ordering is handled by the worker service using the IsPriority column
        translationRequest.Status = TranslationStatus.Pending;
        translationRequest.JobId = null; // No longer using Hangfire job IDs
        await _dbContext.SaveChangesAsync();
        
        _logger.LogInformation(
            "Translation request {RequestId} enqueued for processing (Priority: {IsPriority})",
            translationRequest.Id,
            translationRequest.IsPriority);
        
        // Signal the worker service that new work is available
        _workerService.Signal();
    }

    /// <inheritdoc />
    public async Task<BatchTranslatedLine[]> TranslateContentAsync(
        TranslateAbleSubtitleContent translateAbleContent,
        CancellationToken parentCancellationToken)
    {
        // Prepare TranslationRequest Object
        var translationRequest = new TranslationRequest
        {
            MediaId = await GetMediaId(translateAbleContent.ArrMediaId, translateAbleContent.MediaType),
            WorkloadKind = translateAbleContent.WorkloadKind,
            CustomMediaItemId = translateAbleContent.CustomMediaItemId,
            UploadBatchFileId = translateAbleContent.UploadBatchFileId,
            Title = translateAbleContent.Title,
            SourceLanguage = translateAbleContent.SourceLanguage,
            TargetLanguage = translateAbleContent.TargetLanguage,
            MediaType = translateAbleContent.MediaType,
            Status = TranslationStatus.InProgress,
            IsActive = true
        };
        NormalizeWorkloadIdentity(translationRequest);

        // Link cancel token with new source to be able to cancel the async translation
        var asyncTranslationCancellationTokenSource = new CancellationTokenSource();
        var cancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(parentCancellationToken, asyncTranslationCancellationTokenSource.Token);
        var cancellationToken = cancellationTokenSource.Token;

        try
        {
            BatchTranslatedLine[]? results;
            // Get Translation Settings
            var settings = await _settingService.GetSettings([
                SettingKeys.Translation.UseBatchTranslation,
                SettingKeys.Translation.ServiceType,
                SettingKeys.Translation.MaxBatchSize,
                SettingKeys.Translation.StripSubtitleFormatting,
                SettingKeys.Translation.EnableBatchFallback,
                SettingKeys.Translation.MaxBatchSplitAttempts
            ]);
            var serviceType = settings[SettingKeys.Translation.ServiceType];
            var translationService = _translationServiceFactory.CreateTranslationService(
                serviceType
            );

            // Add TranslationRequest
            _dbContext.TranslationRequests.Add(translationRequest);
            await _dbContext.SaveChangesAsync();
            await UpdateActiveCount();

            // Add translation as a async translation request with cancellation source
            _asyncTranslationJobs.Add(translationRequest.Id, cancellationTokenSource);


            // Process Translation
            if (settings[SettingKeys.Translation.UseBatchTranslation] == "true"
                && translateAbleContent.Lines.Count > 1
                && translationService is IBatchTranslationService batchService)
            {
                _logger.LogInformation("Processing batch translation request with {lineCount} lines from {sourceLanguage} to {targetLanguage}",
                    translateAbleContent.Lines.Count, translateAbleContent.SourceLanguage, translateAbleContent.TargetLanguage);

                var subtitleTranslator = new SubtitleTranslationService(translationService, _logger, null, _batchFallbackService);
                var totalSize = translateAbleContent.Lines.Count;
                var maxBatchSize = settings[SettingKeys.Translation.MaxBatchSize];
                var stripSubtitleFormatting = settings[SettingKeys.Translation.StripSubtitleFormatting] == "true";
                var enableBatchFallback = settings[SettingKeys.Translation.EnableBatchFallback] == "true";
                var maxBatchSplitAttempts = int.TryParse(settings[SettingKeys.Translation.MaxBatchSplitAttempts], out var splitAttempts)
                    ? splitAttempts
                    : 3;
                var maxSize = int.TryParse(maxBatchSize,
                    out var batchSize)
                    ? batchSize
                    : 10000;

                _logger.LogDebug("Batch translation configuration: maxSize={maxSize}, stripFormatting={stripFormatting}, totalLines={totalLines}, fallback={fallback}",
                    maxSize, stripSubtitleFormatting, totalSize, enableBatchFallback);

                if (maxSize != 0 && totalSize > maxSize)
                {
                    _logger.LogWarning(
                        "Batch size ({Size}) exceeds configured maximum ({Max}). Processing in smaller batches.",
                        totalSize, maxSize);
                    results = await ChunkLargeBatch(
                        translateAbleContent,
                        translationService,
                        batchService,
                        translationRequest,
                        maxSize,
                        stripSubtitleFormatting,
                        cancellationToken);

                    // Handle completion now since we early exit here
                    await HandleAsyncTranslationCompletion(translationRequest, serviceType, results, cancellationToken);
                    return results; 
                }

                _logger.LogInformation("Processing batch translation within size limits. Converting {lineCount} lines to subtitle items",
                    translateAbleContent.Lines.Count);

                // Convert translateAbleContent items to SubtitleItems for ProcessSubtitleBatch
                var subtitleItems = translateAbleContent.Lines.Select(item => new SubtitleItem
                {
                    Position = item.Position,
                    Lines = new List<string> { item.Line },
                    PlaintextLines = new List<string> { item.Line }
                }).ToList();

                _logger.LogDebug("Starting batch subtitle processing with {itemCount} subtitle items", subtitleItems.Count);

                await subtitleTranslator.ProcessSubtitleBatch(
                    subtitleItems,
                    batchService,
                    translateAbleContent.SourceLanguage,
                    translateAbleContent.TargetLanguage,
                    stripSubtitleFormatting,
                    enableFallback: enableBatchFallback,
                    maxSplitAttempts: maxBatchSplitAttempts,
                    fileIdentifier: translateAbleContent.Title ?? "API",
                    cancellationToken: cancellationToken);

                results = subtitleItems.Select(subtitle => new BatchTranslatedLine
                {
                    Position = subtitle.Position,
                    Line = string.Join(" ", subtitle.TranslatedLines)
                }).ToArray();

                _logger.LogInformation("Batch translation completed successfully. Processed {resultCount} translated lines", results.Length);
            }
            else
            {
                _logger.LogInformation("Using individual line translation for {lineCount} lines from {sourceLanguage} to {targetLanguage}",
                    translateAbleContent.Lines.Count,
                    translateAbleContent.SourceLanguage,
                    translateAbleContent.TargetLanguage);

                var subtitleTranslator = new SubtitleTranslationService(translationService, _logger);
                var tempResults = new List<BatchTranslatedLine>();

                int iteration = 1;
                int total = translateAbleContent.Lines.Count();
                foreach (var item in translateAbleContent.Lines)
                {
                    var translateLine = new TranslateAbleSubtitleLine
                    {
                        SubtitleLine = item.Line,
                        SourceLanguage = translateAbleContent.SourceLanguage,
                        TargetLanguage = translateAbleContent.TargetLanguage
                    };

                    var translatedText = await subtitleTranslator.TranslateSubtitleLine(
                        translateLine,
                        cancellationToken);

                    tempResults.Add(new BatchTranslatedLine
                    {
                        Position = item.Position,
                        Line = translatedText
                    });

                    int progress = (int)Math.Round((double)iteration * 100 / total);
                    await _progressService.Emit(translationRequest, progress);
                    iteration++;
                }

                _logger.LogInformation("Individual line translation completed. Processed {resultCount} lines", tempResults.Count);
                results = tempResults.ToArray();
            }

            await HandleAsyncTranslationCompletion(translationRequest, serviceType, results, cancellationToken);
            return results;
        }
        catch (TaskCanceledException)
        {
            translationRequest.CompletedAt = DateTime.UtcNow;
            translationRequest.Status = TranslationStatus.Cancelled;
            translationRequest.IsActive = null;
            await _dbContext.SaveChangesAsync();
            await UpdateActiveCount();
            await _progressService.Emit(translationRequest, 0);
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error translating subtitle content");
            translationRequest.CompletedAt = DateTime.UtcNow;
            translationRequest.Status = TranslationStatus.Failed;
            translationRequest.IsActive = null;
            await _dbContext.SaveChangesAsync();
            await UpdateActiveCount();
            await _progressService.Emit(translationRequest, 0);
            throw;
        }
        finally
        {
            // Remove async translation from async translation jobs
            _asyncTranslationJobs.Remove(translationRequest.Id);
        }
    }

    /// <summary>
    /// Get the Lingarr's media id for the Episode or the Show
    /// </summary>
    private async Task<int> GetMediaId(int arrMediaId, MediaType mediaType)
    {
        switch (mediaType)
        {
            case MediaType.Episode:
                return await _mediaServiceLazy.Value.GetEpisodeIdOrSyncFromSonarrEpisodeId(arrMediaId);
            case MediaType.Movie:
                return await _mediaServiceLazy.Value.GetMovieIdOrSyncFromRadarrMovieId(arrMediaId);
            default:
                _logger.LogWarning("Unsupported media type: {MediaType} for translate content async", mediaType);
                return 0;
        }
    }

    /// <summary>
    /// Handles a successful async translation job
    /// </summary>
    private async Task HandleAsyncTranslationCompletion(
        TranslationRequest translationRequest,
        string serviceType,
        BatchTranslatedLine[] results,
        CancellationToken cancellationToken)
    {
        await _statisticsService.UpdateTranslationStatisticsFromLines(translationRequest, serviceType, results);

        translationRequest.CompletedAt = DateTime.UtcNow;
        translationRequest.Status = TranslationStatus.Completed;
        translationRequest.IsActive = null;
        await _dbContext.SaveChangesAsync(cancellationToken);
        await UpdateActiveCount();
        await _progressService.Emit(translationRequest, 100); // Tells the frontend to update translation request to a finished state
    }

    /// <summary>
    /// Processes a large batch by breaking it into smaller batches
    /// </summary>
    private async Task<BatchTranslatedLine[]> ChunkLargeBatch(
        TranslateAbleSubtitleContent translateAbleSubtitleContent,
        ITranslationService translationService,
        IBatchTranslationService batchService,
        TranslationRequest translationRequest,
        int maxBatchSize,
        bool stripSubtitleFormatting,
        CancellationToken cancellationToken)
    {
        var results = new List<BatchTranslatedLine>();
        var currentBatch = new List<SubtitleItem>();
        var subtitleTranslator = new SubtitleTranslationService(translationService, _logger);

        var totalLines = translateAbleSubtitleContent.Lines.Count;
        var totalBatches = (int)Math.Ceiling((double)totalLines / maxBatchSize);
        var processedBatches = 0;

        foreach (var item in translateAbleSubtitleContent.Lines)
        {
            if (currentBatch.Count >= maxBatchSize)
            {
                await ProcessBatch(currentBatch, subtitleTranslator, batchService,
                    translateAbleSubtitleContent.SourceLanguage, translateAbleSubtitleContent.TargetLanguage,
                    stripSubtitleFormatting, results, cancellationToken);
                currentBatch.Clear();

                processedBatches++;
                int progress = (int)Math.Round((double)processedBatches * 100 / totalBatches);
                await _progressService.Emit(translationRequest, progress);
            }

            currentBatch.Add(new SubtitleItem
            {
                Position = item.Position,
                Lines =
                [
                    item.Line
                ],
                PlaintextLines =
                [
                    item.Line
                ]
            });
        }

        if (currentBatch.Count > 0)
        {
            await ProcessBatch(currentBatch, subtitleTranslator, batchService,
                translateAbleSubtitleContent.SourceLanguage, translateAbleSubtitleContent.TargetLanguage,
                stripSubtitleFormatting, results, cancellationToken);
        }

        return results.ToArray();
    }

    /// <summary>
    /// Processes a single batch and adds results to the results collection
    /// </summary>
    private async Task ProcessBatch(
        List<SubtitleItem> batch,
        SubtitleTranslationService subtitleTranslator,
        IBatchTranslationService batchService,
        string sourceLanguage,
        string targetLanguage,
        bool stripSubtitleFormatting,
        List<BatchTranslatedLine> results,
        CancellationToken cancellationToken)
    {
        await subtitleTranslator.ProcessSubtitleBatch(
            batch,
            batchService,
            sourceLanguage,
            targetLanguage,
            stripSubtitleFormatting,
            enableFallback: false, // Fallback disabled for chunked batches (already chunking)
            maxSplitAttempts: 3,
            fileIdentifier: "API-chunked",
            cancellationToken: cancellationToken);

        results.AddRange(batch.Select(subtitle => new BatchTranslatedLine
        {
            Position = subtitle.Position,
            Line = string.Join(" ", subtitle.TranslatedLines ?? subtitle.Lines)
        }));
    }

    private async Task PopulateOutputMetadataAsync(TranslationRequest translationRequest)
    {
        var sourceSubtitleFormat = SubtitleOutputModeHelper.NormalizeFormat(
            translationRequest.SourceSubtitleFormat ?? Path.GetExtension(translationRequest.SubtitleToTranslate));
        var subtitleOutputMode = !string.IsNullOrWhiteSpace(translationRequest.SubtitleOutputMode)
            ? SubtitleOutputModeHelper.Parse(translationRequest.SubtitleOutputMode)
            : SubtitleOutputModeHelper.Parse(await _settingService.GetSetting(SettingKeys.Translation.SubtitleOutputMode));

        translationRequest.SourceSubtitleFormat = sourceSubtitleFormat;
        translationRequest.SubtitleOutputMode = subtitleOutputMode.ToSettingValue();
        translationRequest.RequiredOutputFormats = SubtitleOutputModeHelper.SerializeFormats(
            !string.IsNullOrWhiteSpace(translationRequest.RequiredOutputFormats)
                ? SubtitleOutputModeHelper.DeserializeFormats(translationRequest.RequiredOutputFormats)
                : SubtitleOutputModeHelper.GetRequiredOutputFormats(sourceSubtitleFormat, subtitleOutputMode));
    }
    
    /// <summary>
    /// Formats the media title based on the media type and ID.
    /// </summary>
    /// <param name="translateAbleSubtitle">The subtitle information containing media type and ID</param>
    private async Task<string> FormatMediaTitle(TranslateAbleSubtitle translateAbleSubtitle)
    {
        if (translateAbleSubtitle.WorkloadKind == TranslationWorkloadKind.CustomSource &&
            translateAbleSubtitle.CustomMediaItemId.HasValue)
        {
            var customTitle = await _dbContext.CustomMediaItems
                .Where(item => item.Id == translateAbleSubtitle.CustomMediaItemId.Value)
                .Select(item => item.Title)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(customTitle))
            {
                return customTitle;
            }
        }

        if (translateAbleSubtitle.WorkloadKind == TranslationWorkloadKind.Upload &&
            translateAbleSubtitle.UploadBatchFileId.HasValue)
        {
            var uploadFileName = await _dbContext.UploadBatchFiles
                .Where(item => item.Id == translateAbleSubtitle.UploadBatchFileId.Value)
                .Select(item => item.OriginalFileName)
                .FirstOrDefaultAsync();

            if (!string.IsNullOrWhiteSpace(uploadFileName))
            {
                return uploadFileName;
            }
        }

        switch (translateAbleSubtitle.MediaType)
        {
            case MediaType.Movie:
                var movieTitle = await _dbContext.Movies
                    .Where(m => m.Id == translateAbleSubtitle.MediaId)
                    .Select(m => m.Title)
                    .FirstOrDefaultAsync();
                return movieTitle ?? "Unknown Movie";

            case MediaType.Episode:
                var episodeInfo = await _dbContext.Episodes
                    .Where(e => e.Id == translateAbleSubtitle.MediaId)
                    .Select(e => new
                    {
                        EpisodeTitle = e.Title,
                        EpisodeNumber = e.EpisodeNumber,
                        SeasonNumber = e.Season.SeasonNumber,
                        ShowTitle = e.Season.Show.Title
                    })
                    .FirstOrDefaultAsync();

                if (episodeInfo == null)
                    return "Unknown Episode";

                // Format: "Show Title - S01E02 - Episode Title"
                return $"{episodeInfo.ShowTitle} - " +
                       $"S{episodeInfo.SeasonNumber:D2}E{episodeInfo.EpisodeNumber:D2} - " +
                       $"{episodeInfo.EpisodeTitle}";

            default:
            throw new ArgumentException($"Unsupported media type: {translateAbleSubtitle.MediaType}");
        }
    }
    
    /// <summary>
    /// Checks if the given exception is a duplicate key violation.
    /// </summary>
    /// <param name="ex">The exception to check</param>
    /// <returns>True if this is a duplicate key violation, false otherwise</returns>
    private static bool IsDuplicateKeyViolation(DbUpdateException ex)
    {
        // PostgreSQL error code 23505 = unique_violation
        // SQLite error code 19 = UNIQUE constraint failed
        if (ex.InnerException is Npgsql.PostgresException pgEx)
        {
            if (pgEx.SqlState == "23505")
            {
                return true;
            }
        }
        
        // Fallback: Check message string for common duplicate key error messages
        // This handles cases where the error code might not be propagated correctly or for other DB providers
        var message = ex.InnerException?.Message ?? ex.Message;
        
        if (message.Contains("duplicate key", StringComparison.OrdinalIgnoreCase) || 
            message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) || 
            message.Contains("23505") ||
            message.Contains("duplicate entry", StringComparison.OrdinalIgnoreCase)) // MySQL standard error
        {
            return true;
        }
        
        return false;
    }

    private void NormalizeWorkloadIdentity(TranslationRequest translationRequest)
    {
        var originalWorkloadKind = translationRequest.WorkloadKind;
        var effectiveWorkloadKind = GetEffectiveWorkloadKind(translationRequest);
        translationRequest.WorkloadKind = effectiveWorkloadKind;

        if (string.IsNullOrWhiteSpace(translationRequest.WorkloadItemKey) ||
            (originalWorkloadKind == TranslationWorkloadKind.Library &&
             effectiveWorkloadKind != TranslationWorkloadKind.Library))
        {
            translationRequest.WorkloadItemKey = BuildWorkloadItemKey(translationRequest);
        }
    }

    private static void PopulateSourceDedupeKey(TranslationRequest translationRequest)
    {
        translationRequest.SourceDedupeKey = BuildSourceDedupeKey(translationRequest);
    }

    private static void PopulateMissingSourceDedupeKey(TranslationRequest translationRequest)
    {
        if (string.IsNullOrWhiteSpace(translationRequest.SourceDedupeKey))
        {
            PopulateSourceDedupeKey(translationRequest);
        }
    }

    private static bool IsActiveDedupeUniqueViolation(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            if (current is Npgsql.PostgresException postgresException &&
                postgresException.SqlState == Npgsql.PostgresErrorCodes.UniqueViolation &&
                string.Equals(
                    postgresException.ConstraintName,
                    ActiveRequestDedupeIndexName,
                    StringComparison.Ordinal))
            {
                return true;
            }

            if (current is Microsoft.Data.Sqlite.SqliteException sqliteException &&
                sqliteException.SqliteExtendedErrorCode == 2067 &&
                sqliteException.Message.Contains(
                    "UNIQUE constraint failed: translation_requests.workload_item_key, " +
                    "translation_requests.source_language, translation_requests.target_language, " +
                    "translation_requests.source_dedupe_key, translation_requests.is_active",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static string BuildSourceDedupeKey(TranslationRequest translationRequest)
    {
        return BuildSourceDedupeKey(
            translationRequest.SourceSubtitleType,
            translationRequest.IsForcedSubtitle,
            translationRequest.SourceSnapshotIdentity,
            translationRequest.SourceSnapshotStreamIndex,
            translationRequest.SubtitleToTranslate);
    }

    internal static string BuildSourceDedupeKey(
        string? sourceSubtitleType,
        bool isForcedSubtitle,
        string? sourceSnapshotIdentity,
        int? sourceSnapshotStreamIndex,
        string? subtitlePath)
    {
        var isForcedDialogue =
            SubtitleLanguageHelper.IsForcedDialogueType(sourceSubtitleType);
        var isSupplemental =
            SubtitleLanguageHelper.IsSupplementalSubtitleType(sourceSubtitleType) ||
            (isForcedSubtitle && !isForcedDialogue);
        if (!isSupplemental)
        {
            return "primary";
        }

        var role = SubtitleLanguageHelper.IsSupplementalSubtitleType(sourceSubtitleType)
            ? sourceSubtitleType!
            : SubtitleLanguageHelper.TypeForced;
        var identity = !string.IsNullOrWhiteSpace(sourceSnapshotIdentity)
            ? sourceSnapshotIdentity
            : sourceSnapshotStreamIndex.HasValue
                ? $"stream:{sourceSnapshotStreamIndex.Value}"
                : !string.IsNullOrWhiteSpace(subtitlePath)
                    ? subtitlePath
                    : "unknown";
        var key = $"supplemental:{role.Trim().ToLowerInvariant()}:{identity}";
        return key.Length <= 512 ? key : key[..512];
    }

    private static string GetEffectiveSourceDedupeKey(TranslationRequest translationRequest)
    {
        return !string.IsNullOrWhiteSpace(translationRequest.SourceDedupeKey)
            ? translationRequest.SourceDedupeKey
            : BuildSourceDedupeKey(translationRequest);
    }

    private static TranslationWorkloadKind GetEffectiveWorkloadKind(TranslationRequest translationRequest)
    {
        if (translationRequest.WorkloadKind == TranslationWorkloadKind.Library && !translationRequest.MediaId.HasValue)
        {
            if (translationRequest.CustomMediaItemId.HasValue)
            {
                return TranslationWorkloadKind.CustomSource;
            }

            if (translationRequest.UploadBatchFileId.HasValue)
            {
                return TranslationWorkloadKind.Upload;
            }
        }

        return translationRequest.WorkloadKind;
    }

    private static string BuildWorkloadItemKey(TranslationRequest translationRequest)
    {
        return translationRequest.WorkloadKind switch
        {
            TranslationWorkloadKind.CustomSource => translationRequest.CustomMediaItemId.HasValue
                ? $"custom:{translationRequest.CustomMediaItemId.Value}"
                : throw new ArgumentException("Custom-source translation requests require CustomMediaItemId."),
            TranslationWorkloadKind.Upload => translationRequest.UploadBatchFileId.HasValue
                ? $"upload:{translationRequest.UploadBatchFileId.Value}"
                : throw new ArgumentException("Upload translation requests require UploadBatchFileId."),
            _ => $"library:{translationRequest.MediaType}:{translationRequest.MediaId ?? 0}"
        };
    }

    private static string GetEffectiveWorkloadItemKey(TranslationRequest translationRequest)
    {
        return string.IsNullOrWhiteSpace(translationRequest.WorkloadItemKey)
            ? BuildWorkloadItemKey(translationRequest)
            : translationRequest.WorkloadItemKey;
    }

    private static string GetEffectiveRequiredOutputFormats(TranslationRequest translationRequest)
    {
        return NormalizeRequiredOutputFormats(
            translationRequest.RequiredOutputFormats,
            translationRequest.SourceSubtitleFormat,
            translationRequest.SubtitleOutputMode);
    }

    private static string NormalizeRequiredOutputFormats(
        string? requiredOutputFormats,
        string? sourceSubtitleFormat,
        string? subtitleOutputMode = null)
    {
        if (!string.IsNullOrWhiteSpace(requiredOutputFormats))
        {
            var normalized = SubtitleOutputModeHelper.SerializeFormats(
                SubtitleOutputModeHelper.DeserializeFormats(requiredOutputFormats));
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                return normalized;
            }
        }

        return SubtitleOutputModeHelper.SerializeFormats(
            SubtitleOutputModeHelper.GetRequiredOutputFormats(
                sourceSubtitleFormat,
                SubtitleOutputModeHelper.Parse(subtitleOutputMode)));
    }

    private async Task UpdateMediaState(TranslationRequest request)
    {
        if (request.WorkloadKind == TranslationWorkloadKind.CustomSource)
        {
            if (!request.CustomMediaItemId.HasValue)
            {
                return;
            }

            try
            {
                var item = await _dbContext.CustomMediaItems
                    .FirstOrDefaultAsync(customItem => customItem.Id == request.CustomMediaItemId.Value);
                if (item != null)
                {
                    await _customMediaStateService.UpdateStateAsync(item);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to update custom media state for item {CustomMediaItemId}", request.CustomMediaItemId);
            }

            return;
        }

        if (request.WorkloadKind == TranslationWorkloadKind.Upload)
        {
            return;
        }

        if (!request.MediaId.HasValue) return;

        try
        {
            if (request.MediaType == MediaType.Movie)
            {
                var movie = await _dbContext.Movies.FindAsync(request.MediaId.Value);
                if (movie != null)
                {
                    await _mediaStateService.UpdateStateAsync(movie, MediaType.Movie);
                }
            }
            else if (request.MediaType == MediaType.Episode)
            {
                var episode = await _dbContext.Episodes
                    .Include(e => e.Season)
                    .ThenInclude(s => s.Show)
                    .FirstOrDefaultAsync(e => e.Id == request.MediaId.Value);
                if (episode != null)
                {
                    await _mediaStateService.UpdateStateAsync(episode, MediaType.Episode);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to update media state for {MediaType} {MediaId}", request.MediaType, request.MediaId);
        }
    }
}
