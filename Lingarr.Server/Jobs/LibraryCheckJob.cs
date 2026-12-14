using Hangfire;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models;

namespace Lingarr.Server.Jobs;

/// <summary>Runs the read-only library check in the background.</summary>
public class LibraryCheckJob
{
    private readonly ILibraryCheckService _libraryCheckService;
    private readonly ILogger<LibraryCheckJob> _logger;

    public LibraryCheckJob(ILibraryCheckService libraryCheckService, ILogger<LibraryCheckJob> logger)
    {
        _libraryCheckService = libraryCheckService;
        _logger = logger;
    }

    /// <summary>Progress of the current or last run, for the status endpoint.</summary>
    public static LibraryCheckProgress Progress { get; set; } = new();

    [DisableConcurrentExecution(timeoutInSeconds: 120 * 60)]
    [AutomaticRetry(Attempts = 0)]
    [Queue("system")]
    public async Task Execute(CancellationToken cancellationToken)
    {
        Progress = new LibraryCheckProgress { IsRunning = true };
        try
        {
            await _libraryCheckService.RunAsync(Progress, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Library check failed");
            Progress.Failed = true;
            throw;
        }
        finally
        {
            Progress.IsRunning = false;
        }
    }
}
