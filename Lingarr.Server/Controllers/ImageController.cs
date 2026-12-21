using Lingarr.Server.Interfaces.Providers;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Services.Media;
using Microsoft.AspNetCore.Mvc;

namespace Lingarr.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ImageController : ControllerBase
{
    // The stored image paths carry no version, so a changed poster shows up after a day at most.
    private const string CacheControl = "private, max-age=86400";

    private readonly IInstanceConfigService _instanceConfigService;
    private readonly IImageService _imageService;

    public ImageController(IInstanceConfigService instanceConfigService, IImageService imageService)
    {
        _instanceConfigService = instanceConfigService;
        _imageService = imageService;
    }

    /// <summary>
    /// Retrieves images related to a TV show based on the specified path.
    /// </summary>
    /// <param name="path">The image path as Sonarr reports it, starting at or containing <c>MediaCover</c>.</param>
    /// <param name="instance">The Sonarr instance the show was synced from. Omit it for the default instance.</param>
    /// <param name="width">A poster width (250 or 500) to get the smaller copy when Sonarr made one.</param>
    /// <returns>Returns the image if the request is successful; otherwise, it returns an error response.</returns>
    [HttpGet("show/{*path}")]
    public async Task<IActionResult> ShowImages(string path, string? instance = null, int? width = null)
    {
        var settings = await _instanceConfigService.GetSonarrConfig(NullIfEmpty(instance));
        if (settings == null)
        {
            return BadRequest("Sonarr settings are not configured correctly.");
        }

        return await GetImage(settings, path, width);
    }

    /// <summary>
    /// Retrieves images related to a movie based on the specified path.
    /// </summary>
    /// <param name="path">The image path as Radarr reports it, starting at or containing <c>MediaCover</c>.</param>
    /// <param name="instance">The Radarr instance the movie was synced from. Omit it for the default instance.</param>
    /// <param name="width">A poster width (250 or 500) to get the smaller copy when Radarr made one.</param>
    /// <returns>Returns the image if the request is successful; otherwise, it returns an error response.</returns>
    [HttpGet("movie/{*path}")]
    public async Task<IActionResult> MovieImages(string path, string? instance = null, int? width = null)
    {
        var settings = await _instanceConfigService.GetRadarrConfig(NullIfEmpty(instance));
        if (settings == null)
        {
            return BadRequest("Radarr settings are not configured correctly.");
        }

        return await GetImage(settings, path, width);
    }

    private async Task<IActionResult> GetImage(InstanceConfig settings, string path, int? width)
    {
        if (!MediaCoverPath.TryParse(path, out var mediaCoverPath))
        {
            return BadRequest("Only files under MediaCover can be requested.");
        }

        var resized = width.HasValue ? MediaCoverPath.ResizedPoster(mediaCoverPath, width.Value) : null;
        var result = resized == null ? null : await Fetch(settings, resized);
        result ??= await Fetch(settings, mediaCoverPath);

        // A missing image must not be remembered: Radarr or Sonarr may fetch it a moment later.
        if (result == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = CacheControl;
        return result;
    }

    private async Task<IActionResult?> Fetch(InstanceConfig settings, string mediaCoverPath)
    {
        var url = $"{settings.Url}/api/v3/{mediaCoverPath}?apikey={settings.ApiKey}";
        var result = await _imageService.GetApiResponse(url);
        return result is FileStreamResult ? result : null;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
