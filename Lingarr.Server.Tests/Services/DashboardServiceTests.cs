using System;
using System.Linq;
using System.Threading.Tasks;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Services;
using Microsoft.EntityFrameworkCore;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services;

public class DashboardServiceTests : IDisposable
{
    // Early in the UTC day, so that a rolling 168 hours would reach into an eighth date.
    private static readonly DateTime Now = new(2026, 3, 15, 1, 0, 0, DateTimeKind.Utc);

    private readonly LingarrDbContext _dbContext;
    private readonly DashboardService _service;

    public DashboardServiceTests()
    {
        _dbContext = new LingarrDbContext(new DbContextOptionsBuilder<LingarrDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);
        _service = new DashboardService(
            Mock.Of<IStatisticsService>(),
            Mock.Of<ITranslationRequestService>(),
            _dbContext,
            Mock.Of<ITokenUsageService>(),
            new StubTimeProvider(Now));
    }

    public void Dispose() => _dbContext.Dispose();

    [Fact]
    public async Task GetApiUsage_ReturnsSevenDaysEndingToday_WithEmptyDaysAsZero()
    {
        await LogCalls(("openai", Now, true, 100, 10));

        var usage = await _service.GetApiUsage();

        Assert.Equal(
            Enumerable.Range(9, 7).Select(day => new DateOnly(2026, 3, day)),
            usage.Days.Select(day => day.Date));
        Assert.Equal(new[] { 0, 0, 0, 0, 0, 0, 1 }, usage.Days.Select(day => day.CallCount));
    }

    [Fact]
    public async Task GetApiUsage_CountsTheSameWindowInTotalsDaysAndProviders()
    {
        await LogCalls(
            ("openai", Now, true, 100, 10),
            ("openai", Now.AddDays(-1), false, 300, null),
            ("gemini", new DateTime(2026, 3, 9, 0, 0, 0, DateTimeKind.Utc), false, 200, 5),
            // The day before the window, though less than 168 hours ago
            ("gemini", new DateTime(2026, 3, 8, 23, 0, 0, DateTimeKind.Utc), true, 900, 1000));

        var usage = await _service.GetApiUsage();

        Assert.Equal(3, usage.Total.TotalCalls);
        Assert.Equal(2, usage.Total.FailedCount);
        Assert.Equal(15, usage.Total.TotalTokens);
        Assert.Equal(200, usage.Total.AverageResponseTime);
        Assert.Equal(usage.Total.TotalCalls, usage.Days.Sum(day => day.CallCount));
        Assert.Equal(new[] { 1, 0, 0, 0, 0, 1, 0 }, usage.Days.Select(day => day.FailedCount));
        Assert.Equal(2, usage.ByService["openai"].TotalCalls);
        Assert.Equal(1, usage.ByService["openai"].FailedCount);
        Assert.Equal(1, usage.ByService["gemini"].TotalCalls);
        Assert.Equal(5, usage.ByService["gemini"].TotalTokens);
    }

    [Fact]
    public async Task GetApiUsage_WithNoCalls_ReturnsZeroTotalsAndNoProviders()
    {
        var usage = await _service.GetApiUsage();

        Assert.Equal(0, usage.Total.TotalCalls);
        Assert.Equal(0, usage.Total.AverageResponseTime);
        Assert.Equal(7, usage.Days.Count);
        Assert.Empty(usage.ByService);
    }

    private async Task LogCalls(
        params (string Service, DateTime At, bool Success, long Ms, int? Tokens)[] calls)
    {
        _dbContext.ApiUsageLogs.AddRange(calls.Select(call => new ApiUsageLog
        {
            Service = call.Service,
            Timestamp = call.At,
            Success = call.Success,
            ResponseTimeMs = call.Ms,
            TokensUsed = call.Tokens
        }));
        await _dbContext.SaveChangesAsync();
    }

    private sealed class StubTimeProvider(DateTime nowUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(nowUtc);
    }
}
