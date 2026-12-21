using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Microsoft.AspNetCore.Mvc;

namespace Lingarr.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DiagnosticsController : ControllerBase
{
    private readonly ITranslationDiagnosticsService _diagnosticsService;

    public DiagnosticsController(
        ITranslationDiagnosticsService diagnosticsService)
    {
        _diagnosticsService = diagnosticsService;
    }

    [HttpGet("events")]
    public async Task<ActionResult> GetEvents(
        [FromQuery] int pageSize = 100,
        [FromQuery] int pageNumber = 1,
        CancellationToken cancellationToken = default)
    {
        var events = await _diagnosticsService.GetEventsAsync(
            pageSize,
            pageNumber,
            cancellationToken);
        return Ok(events);
    }

    [HttpGet("media/{mediaType}/{mediaId:int}")]
    public async Task<ActionResult> GetMediaEvents(
        MediaType mediaType,
        int mediaId,
        CancellationToken cancellationToken = default)
    {
        var events = await _diagnosticsService.GetForMediaAsync(
            mediaType,
            mediaId,
            cancellationToken);
        return Ok(events);
    }

    [HttpGet("requests/{requestId:int}")]
    public async Task<ActionResult> GetRequestEvents(
        int requestId,
        CancellationToken cancellationToken = default)
    {
        var events = await _diagnosticsService.GetForRequestAsync(
            requestId,
            cancellationToken);
        return Ok(events);
    }
}
