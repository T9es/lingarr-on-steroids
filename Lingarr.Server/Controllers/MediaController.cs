using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Models;
using Lingarr.Server.Models.Api;
using Microsoft.AspNetCore.Mvc;

namespace Lingarr.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
public class MediaController : ControllerBase
{
    // A library page never asks for more than a grid of posters; the cap keeps a stray request cheap.
    private const int MaximumPageSize = 100;

    private readonly IMediaService _mediaService;
    private readonly ITranslationRequestService _translationRequestService;

    public MediaController(IMediaService mediaService, ITranslationRequestService translationRequestService)
    {
        _mediaService = mediaService;
        _translationRequestService = translationRequestService;
    }
    
    /// <summary>
    /// Retrieves a paginated list of movies based on optional search criteria and sorting parameters.
    /// </summary>
    /// <param name="searchQuery">An optional search query to filter movies by title or other attributes.</param>
    /// <param name="orderBy">An optional parameter specifying the field to sort by (e.g., "Title", "DateAdded").</param>
    /// <param name="ascending">A boolean indicating whether to sort in ascending order (default is true).</param>
    /// <param name="pageSize">The number of movies to return per page (default is 20).</param>
    /// <param name="pageNumber">The page number to retrieve (default is 1).</param>
    /// <param name="filter">The group of movies to narrow the list to (default is all of them).</param>
    /// <returns>Returns an HTTP 200 OK response with a paginated list of movies.</returns>
    [HttpGet("movies")]
    public async Task<ActionResult<PagedResult<MovieResponse>>> GetMovies(
        string? searchQuery,
        string? orderBy,
        bool ascending = true,
        int pageSize = 20,
        int pageNumber = 1,
        LibraryFilter filter = LibraryFilter.All)
    {
        var value = await _mediaService.GetMovies(
            searchQuery,
            orderBy,
            ascending,
            Math.Max(pageNumber, 1),
            Math.Clamp(pageSize, 1, MaximumPageSize),
            filter);

        return Ok(value);
    }

    /// <summary>
    /// Retrieves one movie, as the list shows it.
    /// </summary>
    /// <param name="id">The unique identifier of the movie.</param>
    /// <returns>Returns an HTTP 200 OK response with the movie if found, or 404 Not Found.</returns>
    [HttpGet("movies/{id:int}")]
    public async Task<ActionResult<MovieResponse>> GetMovie(int id)
    {
        var value = await _mediaService.GetMovie(id);
        return value == null ? NotFound() : Ok(value);
    }

    /// <summary>
    /// Counts the movies in each library filter group.
    /// </summary>
    /// <returns>Returns an HTTP 200 OK response with the size of every group.</returns>
    [HttpGet("movies/counts")]
    public async Task<ActionResult<LibraryCounts>> GetMovieCounts()
    {
        return Ok(await _mediaService.GetMovieCounts());
    }
    
    /// <summary>
    /// Retrieves a paginated list of shows based on optional search criteria and sorting parameters.
    /// </summary>
    /// <param name="searchQuery">An optional search query to filter shows by title or other attributes.</param>
    /// <param name="orderBy">An optional parameter specifying the field to sort by (e.g., "Title", "DateAdded").</param>
    /// <param name="ascending">A boolean indicating whether to sort in ascending order (default is true).</param>
    /// <param name="pageSize">The number of shows to return per page (default is 20, at most 100).</param>
    /// <param name="pageNumber">The page number to retrieve (default is 1).</param>
    /// <param name="filter">The group of shows to narrow the list to (default is all of them).</param>
    /// <returns>Returns an HTTP 200 OK response with a paginated list of shows.</returns>
    [HttpGet("shows")]
    public async Task<ActionResult<PagedResult<ShowResponse>>> GetShows(
        string? searchQuery,
        string? orderBy,
        bool ascending = true,
        int pageSize = 20,
        int pageNumber = 1,
        LibraryFilter filter = LibraryFilter.All)
    {
        var value = await _mediaService.GetShows(
            searchQuery,
            orderBy,
            ascending,
            Math.Max(pageNumber, 1),
            Math.Clamp(pageSize, 1, MaximumPageSize),
            filter);
        return Ok(value);
    }

    /// <summary>
    /// Counts the shows in each library filter group.
    /// </summary>
    /// <returns>Returns an HTTP 200 OK response with the size of every group.</returns>
    [HttpGet("shows/counts")]
    public async Task<ActionResult<LibraryCounts>> GetShowCounts()
    {
        return Ok(await _mediaService.GetShowCounts());
    }

    /// <summary>
    /// Retrieves a specific show by its ID, including its seasons and episodes.
    /// </summary>
    /// <param name="id">The unique identifier of the show.</param>
    /// <returns>Returns an HTTP 200 OK response with the show if found, or 404 Not Found.</returns>
    [HttpGet("shows/{id:int}")]
    public async Task<ActionResult<ShowDetailResponse>> GetShow(int id)
    {
        var value = await _mediaService.GetShow(id);
        if (value == null)
        {
            return NotFound();
        }
        return Ok(value);
    }
    
    /// <summary>
    /// Toggles the exclusion status of a specified media item from translation.
    /// </summary>
    /// <param name="request">The request object containing the media type and id.</param>
    [HttpPost("exclude")]
    public async Task<ActionResult<PagedResult<Show>>> Exclude([FromBody] ExcludeRequest request)
    {
        var value = await _mediaService.Exclude(request.MediaType, request.Id);
        return Ok(value);
    }
    
    /// <summary>
    /// Sets the amount of hours a media file needs to exist before translation is initiated.
    /// </summary>
    /// <param name="request">The request object containing the media type, id, and amount of hours to be set.</param>
    [HttpPost("threshold")]
    public async Task<ActionResult<PagedResult<Show>>> Threshold([FromBody] ThresholdRequest request)
    {
        var value = await _mediaService.Threshold(request.MediaType, request.Id, request.Hours);
        return Ok(value);
    }

    /// <summary>
    /// Toggles the priority status of a specified media item.
    /// </summary>
    /// <param name="request">The request object containing the media type and id.</param>
    [HttpPost("priority")]
    public async Task<ActionResult<bool>> Priority([FromBody] ExcludeRequest request)
    {
        var value = await _mediaService.TogglePriority(request.MediaType, request.Id);
        if (value)
        {
            await _translationRequestService.RefreshPriorityForMedia(request.MediaType, request.Id);
        }
        return Ok(value);
    }

    /// <summary>
    /// Reports whether the folders of synced movies and episodes can be read and written.
    /// </summary>
    [HttpGet("access")]
    public async Task<ActionResult<MediaAccessResult>> CheckAccess(
        [FromServices] IMediaAccessService mediaAccessService,
        CancellationToken cancellationToken)
    {
        return Ok(await mediaAccessService.CheckAsync(cancellationToken));
    }

    /// <summary>
    /// Triggers an integrity check for the specified media item.
    /// </summary>
    /// <param name="request">The request object containing the media type and id.</param>
    [HttpPost("integrity-check")]
    public async Task<ActionResult<int>> IntegrityCheck([FromBody] ExcludeRequest request)
    {
        var queuedCount = await _mediaService.IntegrityCheck(request.MediaType, request.Id);
        return Ok(queuedCount);
    }
}