using Hangfire;
using Lingarr.Core.Enum;
using Lingarr.Server.Filters;
using Lingarr.Server.Interfaces.Services;
using Microsoft.OpenApi.Extensions;

namespace Lingarr.Server.Jobs;

public class CustomSourceScanJob
{
    private const string ScanLock = "custom-source-scan";

    private readonly ICustomSourceService _customSourceService;
    private readonly ICustomSourceScannerService _scannerService;
    private readonly IScheduleService _scheduleService;
    private readonly ILogger<CustomSourceScanJob> _logger;

    public CustomSourceScanJob(
        ICustomSourceService customSourceService,
        ICustomSourceScannerService scannerService,
        IScheduleService scheduleService,
        ILogger<CustomSourceScanJob> logger)
    {
        _customSourceService = customSourceService;
        _scannerService = scannerService;
        _scheduleService = scheduleService;
        _logger = logger;
    }

    [DisableConcurrentExecution(ScanLock, 30 * 60)]
    [AutomaticRetry(Attempts = 0)]
    [Queue("system")]
    public async Task Execute()
    {
        var jobName = JobContextFilter.GetCurrentJobTypeName();
        await _scheduleService.UpdateJobState(jobName, JobStatus.Processing.GetDisplayName());

        try
        {
            var scanned = await _customSourceService.RescanEnabledSourcesAsync();
            _logger.LogInformation("CustomSourceScanJob completed. Scanned {Count} enabled custom source(s).", scanned);
            await _scheduleService.UpdateJobState(jobName, JobStatus.Succeeded.GetDisplayName());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "CustomSourceScanJob failed");
            await _scheduleService.UpdateJobState(jobName, JobStatus.Failed.GetDisplayName());
            throw;
        }
    }

    /// <summary>
    /// Scans one source on request, after it was saved or from its "Scan now" button.
    /// </summary>
    [DisableConcurrentExecution(ScanLock, 30 * 60)]
    [AutomaticRetry(Attempts = 0)]
    [Queue("system")]
    public Task ScanSource(int sourceId)
    {
        return _scannerService.ScanSourceAsync(sourceId, evaluateAll: true);
    }
}
