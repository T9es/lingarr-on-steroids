using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Server.Controllers;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Integration;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Sync;
using Lingarr.Server.Models.Api;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services;

/// <summary>
/// Title search has to translate to SQL on both providers. PostgreSQL has <c>ILIKE</c>, SQLite does not,
/// so these run against a real in-memory SQLite database instead of the InMemory provider, which
/// evaluates every predicate in C# and would accept anything.
/// </summary>
public class MediaSearchTests : IDisposable
{
    private readonly SqliteConnection _connection = new("Filename=:memory:");
    private readonly LingarrDbContext _dbContext;

    public MediaSearchTests()
    {
        _connection.Open();
        _dbContext = new LingarrDbContext(new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .UseSnakeCaseNamingConvention()
            .Options);
        _dbContext.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _dbContext.Dispose();
        _connection.Dispose();
    }

    private static Movie MovieTitled(string title, int radarrId, string? fileName = null) => new()
    {
        RadarrId = radarrId,
        Title = title,
        FileName = fileName,
        Path = $"/media/movies/{title}",
        DateAdded = new DateTime(2024, 1, radarrId, 0, 0, 0, DateTimeKind.Utc)
    };

    private static Show ShowTitled(string title, int sonarrId) => new()
    {
        SonarrId = sonarrId,
        Title = title,
        Path = $"/media/shows/{title}",
        DateAdded = new DateTime(2024, 1, sonarrId, 0, 0, 0, DateTimeKind.Utc)
    };

    private MediaService CreateMediaService() => new(
        _dbContext,
        Mock.Of<ISubtitleService>(),
        Mock.Of<ISonarrService>(),
        Mock.Of<IShowSyncService>(),
        Mock.Of<IRadarrService>(),
        Mock.Of<IMovieSyncService>(),
        Mock.Of<IMediaSubtitleProcessor>(),
        Mock.Of<IInstanceConfigService>(),
        NullLogger<MediaService>.Instance);

    private TestTranslationController CreateTestTranslationController()
    {
        var subtitleService = new Mock<ISubtitleService>();
        subtitleService
            .Setup(s => s.GetAllSubtitles(It.IsAny<string>()))
            .ReturnsAsync([new Subtitles { Path = "/sub.en.srt", FileName = "sub.en.srt", Language = "en" }]);

        return new TestTranslationController(
            Mock.Of<ITestTranslationService>(),
            _dbContext,
            subtitleService.Object,
            Mock.Of<ISubtitleExtractionService>(),
            NullLogger<TestTranslationController>.Instance);
    }

    [Theory]
    [InlineData("dark", new[] { "The Dark Knight", "Dark City" })]
    [InlineData("DARK", new[] { "The Dark Knight", "Dark City" })]
    [InlineData("knight", new[] { "The Dark Knight" })]
    [InlineData("zzz", new string[0])]
    public async Task GetMovies_MatchesTitlesIgnoringCase(string searchQuery, string[] expectedTitles)
    {
        _dbContext.Movies.AddRange(
            MovieTitled("The Dark Knight", 1),
            MovieTitled("Dark City", 2),
            MovieTitled("Sunshine", 3));
        await _dbContext.SaveChangesAsync();

        var result = await CreateMediaService().GetMovies(searchQuery, "Title", true, 1, 20);

        Assert.Equal(expectedTitles.OrderBy(t => t), result.Items.Select(m => m.Title));
        Assert.Equal(expectedTitles.Length, result.TotalCount);
    }

    [Theory]
    [InlineData("100%")]
    [InlineData("a_c")]
    public async Task GetMovies_TreatsLikeWildcardsInTheQueryAsText(string searchQuery)
    {
        _dbContext.Movies.AddRange(
            MovieTitled("100% Wolf", 1),
            MovieTitled("100 Girls", 2),
            MovieTitled("a_c", 3),
            MovieTitled("abc", 4));
        await _dbContext.SaveChangesAsync();

        var result = await CreateMediaService().GetMovies(searchQuery, "Title", true, 1, 20);

        var title = Assert.Single(result.Items).Title;
        Assert.Contains(searchQuery, title, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("harbor", new[] { "Harbor Lights", "The Last Harbor" })]
    [InlineData("HARBOR", new[] { "Harbor Lights", "The Last Harbor" })]
    [InlineData("lights", new[] { "Harbor Lights" })]
    [InlineData("zzz", new string[0])]
    public async Task GetShows_MatchesTitlesIgnoringCase(string searchQuery, string[] expectedTitles)
    {
        _dbContext.Shows.AddRange(
            ShowTitled("Harbor Lights", 1),
            ShowTitled("The Last Harbor", 2),
            ShowTitled("Quiet Fields", 3));
        await _dbContext.SaveChangesAsync();

        var result = await CreateMediaService().GetShows(searchQuery, "Title", true, 1, 20);

        Assert.Equal(expectedTitles.OrderBy(t => t), result.Items.Select(s => s.Title));
        Assert.Equal(expectedTitles.Length, result.TotalCount);
    }

    [Fact]
    public async Task GetMoviesAndShows_WithoutASearchQueryReturnEverything()
    {
        _dbContext.Movies.AddRange(MovieTitled("One", 1), MovieTitled("Two", 2));
        _dbContext.Shows.Add(ShowTitled("Three", 3));
        await _dbContext.SaveChangesAsync();
        var mediaService = CreateMediaService();

        Assert.Equal(2, (await mediaService.GetMovies(null, "Title", true, 1, 20)).TotalCount);
        Assert.Equal(1, (await mediaService.GetShows(null, "Title", true, 1, 20)).TotalCount);
    }

    [Fact]
    public async Task SearchHierarchical_FindsMoviesByTitleOrFileNameAndListsPrefixMatchesFirst()
    {
        _dbContext.Movies.AddRange(
            MovieTitled("Into the Dark", 1),
            MovieTitled("Dark Waters", 2),
            MovieTitled("Quiet", 3, fileName: "quiet.dark.mkv"),
            MovieTitled("Sunshine", 4));
        await _dbContext.SaveChangesAsync();

        var response = await CreateTestTranslationController().SearchHierarchical("DARK", 20, CancellationToken.None);

        var result = Assert.IsType<MediaSearchResult>(Assert.IsType<OkObjectResult>(response.Result).Value);
        var titles = result.Movies.Select(m => m.Title).ToList();
        Assert.Equal("Dark Waters", titles[0]);
        Assert.Equivalent(new[] { "Dark Waters", "Into the Dark", "Quiet" }, titles);
    }

    [Fact]
    public async Task SearchHierarchical_FindsShowsByTitleIgnoringCase()
    {
        var show = ShowTitled("Harbor Lights", 1);
        var season = new Season { SeasonNumber = 1, Path = "/media/shows/Harbor Lights/Season 1", Show = show };
        season.Episodes.Add(new Episode
        {
            EpisodeNumber = 1,
            Title = "Pilot",
            SonarrId = 1,
            Path = "/media/shows/Harbor Lights/Season 1/e1.mkv",
            Season = season
        });
        show.Seasons.Add(season);
        _dbContext.Shows.AddRange(show, ShowTitled("Quiet Fields", 2));
        await _dbContext.SaveChangesAsync();

        var response = await CreateTestTranslationController().SearchHierarchical("harbor", 20, CancellationToken.None);

        var result = Assert.IsType<MediaSearchResult>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal("Harbor Lights", Assert.Single(result.Shows).Title);
    }
}
