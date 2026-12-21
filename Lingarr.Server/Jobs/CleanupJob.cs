using Hangfire;
using Lingarr.Core.Data;
using Lingarr.Core.Enum;
using Lingarr.Server.Filters;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Extensions;

namespace Lingarr.Server.Jobs;

/// <summary>
/// Daily maintenance: removes translation requests that finished over a week ago, expired
/// translation diagnostics, and checkpoints whose request no longer exists.
/// </summary>
public class CleanupJob
{
    private readonly LingarrDbContext _dbContext;
    private readonly ILogger<CleanupJob> _logger;
    private readonly IScheduleService _scheduleService;
    private readonly ITranslationDiagnosticsService _translationDiagnosticsService;
    private readonly ITranslationCheckpointService _translationCheckpointService;

    public CleanupJob(
        LingarrDbContext dbContext,
        IScheduleService scheduleService,
        ILogger<CleanupJob> logger,
        ITranslationDiagnosticsService translationDiagnosticsService,
        ITranslationCheckpointService translationCheckpointService)
    {
        _dbContext = dbContext;
        _logger = logger;
        _scheduleService = scheduleService;
        _translationDiagnosticsService = translationDiagnosticsService;
        _translationCheckpointService = translationCheckpointService;
    }

    [AutomaticRetry(Attempts = 0)]
    [Queue("system")]
    public async Task Execute()
    {
        var jobName = JobContextFilter.GetCurrentJobTypeName();
        await _scheduleService.UpdateJobState(jobName, JobStatus.Processing.GetDisplayName());
        try
        {
            // Only requests that finished over a week ago are removed. Failed requests stay until
            // they are retried or removed, so a retry can still resume from their checkpoints;
            // interrupted, paused and queued requests stay too. One statement decides and deletes,
            // so a request that is queued again meanwhile is not removed.
            var oneWeekAgo = DateTime.UtcNow.AddDays(-7);
            var removedRequestCount = await _dbContext.TranslationRequests
                .Where(request => (request.Status == TranslationStatus.Completed ||
                                   request.Status == TranslationStatus.Cancelled) &&
                                  (request.CompletedAt ?? request.CreatedAt) < oneWeekAgo)
                .ExecuteDeleteAsync();

            var removedDiagnosticCount = await _translationDiagnosticsService.CleanupExpiredAsync(CancellationToken.None);
            var removedCheckpointCount = await _translationCheckpointService.DeleteOrphanedAsync(CancellationToken.None);
            await _scheduleService.UpdateJobState(jobName, JobStatus.Succeeded.GetDisplayName());
            _logger.LogInformation(
                "Removed {RequestCount} translation request(s) that finished over a week ago, {CheckpointCount} checkpoint(s) whose request no longer exists, and {DiagnosticCount} translation diagnostics.",
                removedRequestCount,
                removedCheckpointCount,
                removedDiagnosticCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cleanup of old translation requests failed");
            await _scheduleService.UpdateJobState(jobName, JobStatus.Failed.GetDisplayName());
            throw;
        }
    }
}
