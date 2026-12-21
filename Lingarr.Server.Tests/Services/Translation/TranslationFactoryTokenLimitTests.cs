using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Services.Translation;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

/// <summary>
/// Proves that no token-metered provider can send a request once its daily limit is used up,
/// whichever way the request reaches it (one line at a time or as a batch).
/// </summary>
public class TranslationFactoryTokenLimitTests
{
    public static TheoryData<string> TokenMeteredProviders =>
        new() { "openai", "anthropic", "gemini", "deepseek", "localai", "chutes", "nanogpt" };

    [Theory]
    [MemberData(nameof(TokenMeteredProviders))]
    public async Task TranslateBatchAsync_WhenTokenLimitIsReached_IsRefusedBeforeAnythingIsSent(string serviceType)
    {
        var (service, tokenUsage) = CreateService(serviceType);
        var batchService = Assert.IsAssignableFrom<IBatchTranslationService>(service);

        await Assert.ThrowsAsync<TokenLimitReachedSentinel>(() => batchService.TranslateBatchAsync(
            [new BatchSubtitleItem { Position = 1, Line = "Hello there" }],
            "en",
            "pl",
            null,
            null,
            CancellationToken.None));

        tokenUsage.Verify(
            usage => usage.EnsureTokensAvailableAsync(serviceType, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [MemberData(nameof(TokenMeteredProviders))]
    public async Task TranslateAsync_WhenTokenLimitIsReached_IsRefusedBeforeAnythingIsSent(string serviceType)
    {
        var (service, tokenUsage) = CreateService(serviceType);

        await Assert.ThrowsAsync<TokenLimitReachedSentinel>(() => service.TranslateAsync(
            "Hello there",
            "en",
            "pl",
            null,
            null,
            CancellationToken.None));

        tokenUsage.Verify(
            usage => usage.EnsureTokensAvailableAsync(serviceType, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Theory]
    [InlineData("deepl")]
    [InlineData("libretranslate")]
    public async Task TranslateAsync_ForProvidersWithoutTokens_NeverAsksTheTokenLimit(string serviceType)
    {
        var (service, tokenUsage) = CreateService(serviceType);

        // The provider itself fails (no network, no key); the point is that the limit is never consulted.
        await Assert.ThrowsAnyAsync<Exception>(() => service.TranslateAsync(
            "Hello there",
            "en",
            "pl",
            null,
            null,
            CancellationToken.None));

        tokenUsage.Verify(
            usage => usage.EnsureTokensAvailableAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static (ITranslationService Service, Mock<ITokenUsageService> TokenUsage) CreateService(string serviceType)
    {
        var tokenUsage = new Mock<ITokenUsageService>();
        tokenUsage
            .Setup(usage => usage.EnsureTokensAvailableAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TokenLimitReachedSentinel());

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions()));
        services.AddSingleton(CreateSettings());
        services.AddSingleton(new HttpClient(new NoNetworkHandler()));
        services.AddSingleton(Mock.Of<IChutesUsageService>());
        services.AddSingleton(Mock.Of<INanoGptUsageService>());
        // Any attempt to really call a provider fails here instead of reaching the internet.
        services.AddSingleton<IHttpClientFactory>(
            new StaticHttpClientFactory(new HttpClient(new NoNetworkHandler())));

        var provider = services.BuildServiceProvider();
        var factory = new TranslationFactory(
            provider,
            provider.GetRequiredService<ILogger<TranslationFactory>>(),
            tokenUsage.Object);

        return (factory.CreateTranslationService(serviceType), tokenUsage);
    }

    /// <summary>
    /// A fully configured install: every requested key has a value, so a provider only stops at the
    /// token limit (or, if the limit is not checked, at the blocked network).
    /// </summary>
    private static ISettingService CreateSettings()
    {
        var settings = new Mock<ISettingService>();
        settings
            .Setup(service => service.GetSetting(It.IsAny<string>()))
            .ReturnsAsync((string key) => ValueFor(key));
        settings
            .Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) => keys.Distinct().ToDictionary(key => key, ValueFor));
        return settings.Object;
    }

    private static string ValueFor(string key) =>
        key.Contains("endpoint", StringComparison.OrdinalIgnoreCase) ? "http://localhost:1" : "1";

    private sealed class TokenLimitReachedSentinel : Exception;

    private sealed class StaticHttpClientFactory(HttpClient httpClient) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => httpClient;
    }

    private sealed class NoNetworkHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException($"Test attempted a real request to {request.RequestUri}");
    }
}
