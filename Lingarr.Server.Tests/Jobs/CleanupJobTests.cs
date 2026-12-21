using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Jobs;
using Lingarr.Server.Services.Translation;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.OpenApi.Extensions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Jobs;

public class CleanupJobTests : IAsyncLifetime
{
    private const int RequestRemovedEarlierId = 999_999;

    private readonly SqliteConnection _connection = new("Filename=:memory:");
    private readonly string _checkpointRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Mock<IScheduleService> _scheduleService = new();
    private readonly Mock<ITranslationDiagnosticsService> _diagnosticsService = new();
    private LingarrDbContext _dbContext = null!;

    public async Task InitializeAsync()
    {
        await _connection.OpenAsync();
        _dbContext = new LingarrDbContext(new DbContextOptionsBuilder<LingarrDbContext>()
            .UseSqlite(_connection)
            .Options);
        await _dbContext.Database.EnsureCreatedAsync();
        Directory.CreateDirectory(_checkpointRoot);
    }

    public async Task DisposeAsync()
    {
        await _dbContext.DisposeAsync();
        await _connection.DisposeAsync();
        if (Directory.Exists(_checkpointRoot))
        {
            Directory.Delete(_checkpointRoot, recursive: true);
        }
    }

    [Fact]
    public async Task Execute_RemovesOnlyOldFinishedRequestsAndCheckpointsWithoutARequest()
    {
        var oldCompleted = await AddRequestAsync(TranslationStatus.Completed, createdDaysAgo: 8);
        var oldCancelled = await AddRequestAsync(TranslationStatus.Cancelled, createdDaysAgo: 8);
        var oldFailed = await AddRequestAsync(TranslationStatus.Failed, createdDaysAgo: 8);
        var oldInterrupted = await AddRequestAsync(TranslationStatus.Interrupted, createdDaysAgo: 8);
        var oldPaused = await AddRequestAsync(TranslationStatus.Paused, createdDaysAgo: 8);
        var oldPending = await AddRequestAsync(TranslationStatus.Pending, createdDaysAgo: 8);
        var oldInProgress = await AddRequestAsync(TranslationStatus.InProgress, createdDaysAgo: 8);
        var recentCompleted = await AddRequestAsync(TranslationStatus.Completed, createdDaysAgo: 1);
        var keptRequests = new[] { oldFailed, oldInterrupted, oldPaused, oldPending, oldInProgress, recentCompleted };
        foreach (var requestId in keptRequests.Append(oldCompleted).Append(oldCancelled).Append(RequestRemovedEarlierId))
        {
            WriteCheckpoint(requestId);
        }

        var otherFiles = new[]
        {
            Path.Combine(_checkpointRoot, "notes.json"),
            Path.Combine(_checkpointRoot, $"{RequestRemovedEarlierId}.json.0123456789abcdef.tmp")
        };
        foreach (var otherFile in otherFiles)
        {
            await File.WriteAllTextAsync(otherFile, "{}");
        }

        await CreateJob().Execute();

        Assert.Equal(keptRequests.Order(), await RemainingRequestIdsAsync());
        Assert.Equal(keptRequests.Order(), CheckpointRequestIds());
        Assert.All(otherFiles, otherFile => Assert.True(File.Exists(otherFile)));
        VerifyJobState(JobStatus.Succeeded, Times.Once());
    }

    [Fact]
    public async Task Execute_AgesFinishedRequestsByWhenTheyFinished()
    {
        await AddRequestAsync(TranslationStatus.Completed, createdDaysAgo: 12, finishedDaysAgo: 8);
        var finishedYesterday = await AddRequestAsync(TranslationStatus.Completed, createdDaysAgo: 12, finishedDaysAgo: 1);
        var cancelledYesterday = await AddRequestAsync(TranslationStatus.Cancelled, createdDaysAgo: 12, finishedDaysAgo: 1);

        await CreateJob().Execute();

        Assert.Equal(new[] { finishedYesterday, cancelledYesterday }.Order(), await RemainingRequestIdsAsync());
    }

    [Fact]
    public async Task Execute_WhenNoCheckpointWasEverWritten_StillSucceeds()
    {
        Directory.Delete(_checkpointRoot);
        await AddRequestAsync(TranslationStatus.Completed, createdDaysAgo: 8);

        await CreateJob().Execute();

        Assert.Empty(await RemainingRequestIdsAsync());
        VerifyJobState(JobStatus.Succeeded, Times.Once());
    }

    [Fact]
    public async Task Execute_WhenTheCheckpointSweepFails_MarksTheJobFailedAndRethrows()
    {
        var checkpointService = new Mock<ITranslationCheckpointService>();
        checkpointService
            .Setup(service => service.DeleteOrphanedAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("checkpoint folder unavailable"));
        await Assert.ThrowsAsync<IOException>(CreateJob(checkpointService.Object).Execute);

        _diagnosticsService.Verify(
            service => service.CleanupExpiredAsync(It.IsAny<CancellationToken>()),
            Times.Once);
        VerifyJobState(JobStatus.Failed, Times.Once());
        VerifyJobState(JobStatus.Succeeded, Times.Never());
    }

    private CleanupJob CreateJob(ITranslationCheckpointService? checkpointService = null)
    {
        return new CleanupJob(
            _dbContext,
            _scheduleService.Object,
            NullLogger<CleanupJob>.Instance,
            _diagnosticsService.Object,
            checkpointService ?? new TranslationCheckpointService(
                NullLogger<TranslationCheckpointService>.Instance,
                _checkpointRoot,
                null,
                _dbContext));
    }

    private void VerifyJobState(JobStatus status, Times times)
    {
        _scheduleService.Verify(
            service => service.UpdateJobState(It.IsAny<string>(), status.GetDisplayName()),
            times);
    }

    private async Task<int> AddRequestAsync(
        TranslationStatus status,
        int createdDaysAgo,
        int? finishedDaysAgo = null)
    {
        var request = new TranslationRequest
        {
            Title = $"{status} request",
            SourceLanguage = "en",
            TargetLanguage = "pl",
            MediaType = MediaType.Movie,
            Status = status
        };
        _dbContext.TranslationRequests.Add(request);
        await _dbContext.SaveChangesAsync();
        DateTime? completedAt = finishedDaysAgo.HasValue ? DateTime.UtcNow.AddDays(-finishedDaysAgo.Value) : null;
        await _dbContext.TranslationRequests
            .Where(item => item.Id == request.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.CreatedAt, DateTime.UtcNow.AddDays(-createdDaysAgo))
                .SetProperty(item => item.CompletedAt, completedAt));
        _dbContext.ChangeTracker.Clear();
        return request.Id;
    }

    private async Task<int[]> RemainingRequestIdsAsync()
    {
        return (await _dbContext.TranslationRequests
                .Select(request => request.Id)
                .ToListAsync())
            .Order()
            .ToArray();
    }

    private void WriteCheckpoint(int requestId)
    {
        File.WriteAllText(
            Path.Combine(_checkpointRoot, $"{requestId}.json"),
            $"{{\"translationRequestId\":{requestId},\"sourceFingerprint\":\"source\",\"translations\":{{}}}}");
    }

    private int[] CheckpointRequestIds()
    {
        return Directory.EnumerateFiles(_checkpointRoot, "*.json")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => int.TryParse(name, out _))
            .Select(name => int.Parse(name!))
            .Order()
            .ToArray();
    }
}
