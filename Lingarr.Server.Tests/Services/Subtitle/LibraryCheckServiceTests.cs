using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Core.Interfaces;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Subtitle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public sealed class LibraryCheckServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("library-check-").FullName;
    private readonly LingarrDbContext _context;
    private readonly Dictionary<string, string> _settings = new()
    {
        [SettingKeys.Translation.SourceLanguageMode] = "manual",
        [SettingKeys.Translation.SubtitleOutputMode] = "match-source"
    };
    private readonly Mock<IMediaSubtitleProcessor> _processor = new(MockBehavior.Strict);
    private readonly LibraryCheckService _service;

    public LibraryCheckServiceTests()
    {
        _context = new LingarrDbContext(new DbContextOptionsBuilder<LingarrDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var settings = new Mock<ISettingService>();
        settings.Setup(service => service.GetSetting(It.IsAny<string>()))
            .ReturnsAsync((string key) => _settings.GetValueOrDefault(key));
        settings.Setup(service => service.SetSetting(It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync((string key, string value) =>
            {
                _settings[key] = value;
                return true;
            });
        settings.Setup(service => service.GetSettingAsJson<SourceLanguage>(It.IsAny<string>()))
            .ReturnsAsync([new SourceLanguage { Code = "en", Name = "English" }]);
        settings.Setup(service => service.GetSettingAsJson<TargetLanguage>(It.IsAny<string>()))
            .ReturnsAsync([new TargetLanguage { Code = "nl", Name = "Dutch" }]);

        var selection = new Mock<ISubtitleSourceSelectionService>();
        selection.Setup(service => service.SelectPrimaryAsync(
                It.IsAny<IReadOnlyCollection<EmbeddedSubtitle>>(),
                It.IsAny<IReadOnlyList<string>>(),
                It.IsAny<bool>(),
                It.IsAny<IReadOnlyList<string>?>(),
                It.IsAny<CancellationToken>(),
                It.IsAny<double?>()))
            .ReturnsAsync(new SubtitleSourceSelectionResult());

        var subtitles = new SubtitleService(NullLogger<SubtitleService>.Instance);
        _service = new LibraryCheckService(
            _context,
            settings.Object,
            subtitles,
            new SourceSubtitleSnapshotService(
                _context,
                settings.Object,
                subtitles,
                NullLogger<SourceSubtitleSnapshotService>.Instance,
                selection.Object),
            selection.Object,
            Mock.Of<ISubtitleExtractionService>(MockBehavior.Strict),
            new SubtitleQualityValidatorService(subtitles, NullLogger<SubtitleQualityValidatorService>.Instance),
            _processor.Object,
            NullLogger<LibraryCheckService>.Instance);
    }

    public void Dispose()
    {
        _context.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task RunAsync_ReportsProblemsWithoutChangingAnything()
    {
        AddMovie("Short", sourceLines: 60, targetLines: 20);
        AddMovie("Absent", sourceLines: 60, targetLines: null);
        AddMovie("Sparse", sourceLines: 10, targetLines: 10);
        AddMovie("Fine", sourceLines: 60, targetLines: 60);
        var echoed = AddMovie("Echoed", sourceLines: 60, targetLines: null);
        File.Copy(
            Path.Combine(echoed.Path!, "Echoed.en.srt"),
            Path.Combine(echoed.Path!, "Echoed.nl.srt"));
        AddMovie("Waiting", sourceLines: 60, targetLines: null, TranslationState.Pending);
        await _context.SaveChangesAsync();

        var result = await CheckAsync();

        Assert.Equal(5, result.Checked);
        Assert.Equal(
            [
                ("Absent", LibraryCheckGroup.Missing),
                ("Short", LibraryCheckGroup.Incomplete),
                ("Echoed", LibraryCheckGroup.WrongLanguage),
                ("Sparse", LibraryCheckGroup.BadSource)
            ],
            result.Findings.Select(finding => (finding.Title, finding.Group)));
        Assert.Empty(_context.TranslationRequests);
        Assert.All(_context.Movies, movie => Assert.Equal("unchanged", movie.MediaHash));
        _processor.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task IgnoredFindingStaysHiddenAfterTheNextCheck()
    {
        AddMovie("Absent", sourceLines: 60, targetLines: null);
        await _context.SaveChangesAsync();
        var finding = Assert.Single((await CheckAsync()).Findings);

        await _service.IgnoreAsync([finding.Id]);
        var again = await CheckAsync();

        Assert.Empty(again.Findings);
        Assert.Equal(1, again.IgnoredCount);

        await _service.RestoreIgnoredAsync();
        var restored = await _service.GetResultAsync(CancellationToken.None);
        Assert.Equal(finding.Id, Assert.Single(restored!.Findings).Id);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task RequeueAsync_TranslatesOnlyThatLanguageAndReportsWhatWasQueued(int queuedByProcessor)
    {
        AddMovie("Absent", sourceLines: 60, targetLines: null);
        AddMovie("Sparse", sourceLines: 10, targetLines: 10);
        await _context.SaveChangesAsync();
        var findings = (await CheckAsync()).Findings;
        _processor.Setup(processor => processor.ProcessMediaForceTargetAsync(
                It.IsAny<IMedia>(), MediaType.Movie, "nl", true, true, true, true, 1))
            .ReturnsAsync(queuedByProcessor);

        var outcome = await _service.RequeueAsync(
            findings.Select(finding => finding.Id).ToList(), CancellationToken.None);

        // The sparse source is left out: translating it again would change nothing.
        Assert.Equal(queuedByProcessor, outcome.Queued);
        _processor.Verify(processor => processor.ProcessMediaForceTargetAsync(
            It.Is<IMedia>(media => media.Title == "Absent"), MediaType.Movie, "nl", true, true, true, true, 1));
        _processor.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetResultAsync_MarksFindingsWithAnActiveRequestAsQueued()
    {
        var movie = AddMovie("Absent", sourceLines: 60, targetLines: null);
        await _context.SaveChangesAsync();
        Assert.False(Assert.Single((await CheckAsync()).Findings).IsQueued);

        _context.TranslationRequests.Add(new TranslationRequest
        {
            MediaId = movie.Id,
            MediaType = MediaType.Movie,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "nl",
            Status = TranslationStatus.Pending
        });
        await _context.SaveChangesAsync();
        var result = await _service.GetResultAsync(CancellationToken.None);

        Assert.True(Assert.Single(result!.Findings).IsQueued);
    }

    [Fact]
    public async Task RequeueAsync_LeavesAloneWhatWasTranslatedSinceTheCheck()
    {
        var movie = AddMovie("Absent", sourceLines: 60, targetLines: null);
        await _context.SaveChangesAsync();
        var finding = Assert.Single((await CheckAsync()).Findings);
        _context.TranslationRequests.Add(new TranslationRequest
        {
            MediaId = movie.Id,
            MediaType = MediaType.Movie,
            Title = movie.Title,
            SourceLanguage = "en",
            TargetLanguage = "nl",
            Status = TranslationStatus.Completed,
            CompletedAt = DateTime.UtcNow.AddSeconds(1)
        });
        await _context.SaveChangesAsync();

        var outcome = await _service.RequeueAsync([finding.Id], CancellationToken.None);

        Assert.Equal(0, outcome.Queued);
        Assert.True(Assert.Single((await _service.GetResultAsync(CancellationToken.None))!.Findings).TranslatedSince);
        _processor.VerifyNoOtherCalls();
    }

    private async Task<LibraryCheckResult> CheckAsync()
    {
        await _service.RunAsync(new LibraryCheckProgress(), CancellationToken.None);
        return (await _service.GetResultAsync(CancellationToken.None))!;
    }

    private Movie AddMovie(
        string title,
        int sourceLines,
        int? targetLines,
        TranslationState state = TranslationState.Complete)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_root, title)).FullName;
        WriteSrt(Path.Combine(directory, $"{title}.en.srt"), sourceLines, i => $"This is line number {i} of the story.");
        if (targetLines is { } count)
        {
            WriteSrt(Path.Combine(directory, $"{title}.nl.srt"), count, i => $"Dit is regel nummer {i} van het verhaal.");
        }

        var movie = new Movie
        {
            RadarrId = title.GetHashCode(),
            Title = title,
            FileName = title,
            Path = directory,
            DateAdded = DateTime.UtcNow,
            MediaHash = "unchanged",
            TranslationState = state
        };
        _context.Movies.Add(movie);
        return movie;
    }

    private static void WriteSrt(string path, int lines, Func<int, string> text)
    {
        var content = new StringBuilder();
        for (var i = 1; i <= lines; i++)
        {
            var start = TimeSpan.FromSeconds(i * 3);
            content.AppendLine(i.ToString())
                .AppendLine($"{start:hh\\:mm\\:ss},000 --> {start.Add(TimeSpan.FromSeconds(2)):hh\\:mm\\:ss},000")
                .AppendLine(text(i))
                .AppendLine();
        }

        File.WriteAllText(path, content.ToString());
    }
}
