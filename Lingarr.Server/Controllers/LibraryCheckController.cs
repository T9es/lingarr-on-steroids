using Hangfire;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Jobs;
using Lingarr.Server.Models;
using Microsoft.AspNetCore.Mvc;

namespace Lingarr.Server.Controllers;

[ApiController]
[Route("api/library-check")]
public class LibraryCheckController : ControllerBase
{
    private readonly ILibraryCheckService _libraryCheckService;
    private readonly IBackgroundJobClient _backgroundJobClient;

    public LibraryCheckController(
        ILibraryCheckService libraryCheckService,
        IBackgroundJobClient backgroundJobClient)
    {
        _libraryCheckService = libraryCheckService;
        _backgroundJobClient = backgroundJobClient;
    }

    /// <summary>Progress of a running check and the result of the last finished one.</summary>
    [HttpGet]
    public async Task<ActionResult<LibraryCheckStatus>> Get(CancellationToken cancellationToken)
    {
        // Progress first: a check that ends in between then still reads as running.
        var progress = LibraryCheckJob.Progress;
        var snapshot = new LibraryCheckProgress
        {
            IsRunning = progress.IsRunning,
            Processed = progress.Processed,
            Total = progress.Total,
            Failed = progress.Failed
        };
        return Ok(new LibraryCheckStatus(
            snapshot,
            await _libraryCheckService.GetResultAsync(cancellationToken)));
    }

    /// <summary>Starts a check unless one is already running.</summary>
    [HttpPost]
    public IActionResult Start()
    {
        if (!LibraryCheckJob.Progress.IsRunning)
        {
            LibraryCheckJob.Progress = new LibraryCheckProgress { IsRunning = true };
            try
            {
                _backgroundJobClient.Enqueue<LibraryCheckJob>(job => job.Execute(CancellationToken.None));
            }
            catch
            {
                // Nothing will run, so the button must not stay disabled.
                LibraryCheckJob.Progress.IsRunning = false;
                throw;
            }
        }

        return Accepted();
    }

    [HttpPost("ignore")]
    public async Task<IActionResult> Ignore([FromBody] LibraryCheckSelection selection)
    {
        await _libraryCheckService.IgnoreAsync(selection.Ids);
        return NoContent();
    }

    [HttpDelete("ignored")]
    public async Task<IActionResult> RestoreIgnored()
    {
        await _libraryCheckService.RestoreIgnoredAsync();
        return NoContent();
    }

    [HttpPost("requeue")]
    public async Task<ActionResult<LibraryCheckRequeueResult>> Requeue(
        [FromBody] LibraryCheckSelection selection,
        CancellationToken cancellationToken)
    {
        return Ok(await _libraryCheckService.RequeueAsync(selection.Ids, cancellationToken));
    }
}
