using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models;
using Lingarr.Server.Models.Batch;

namespace Lingarr.Server.Services.Translation;

/// <summary>
/// Puts a provider's daily token limit in front of it. Every request, one line at a time or in a batch,
/// is checked before it is sent, so a provider cannot forget to ask and a new send path cannot slip past.
/// </summary>
internal class TokenLimitedTranslationService : ITranslationService
{
    private readonly string _serviceName;
    private readonly ITranslationService _provider;
    private readonly ITokenUsageService _tokenUsage;

    protected TokenLimitedTranslationService(
        string serviceName,
        ITranslationService provider,
        ITokenUsageService tokenUsage)
    {
        _serviceName = serviceName;
        _provider = provider;
        _tokenUsage = tokenUsage;
    }

    /// <summary>
    /// Wraps the provider so that it keeps the batch capability it has: the pipeline picks batch or
    /// single-line translation by asking whether the service is an <see cref="IBatchTranslationService"/>.
    /// </summary>
    public static ITranslationService Wrap(
        string serviceName,
        ITranslationService provider,
        ITokenUsageService tokenUsage)
    {
        return provider is IBatchTranslationService batchProvider
            ? new TokenLimitedBatchTranslationService(serviceName, provider, batchProvider, tokenUsage)
            : new TokenLimitedTranslationService(serviceName, provider, tokenUsage);
    }

    public async Task<string> TranslateAsync(
        string text,
        string sourceLanguage,
        string targetLanguage,
        List<string>? contextLinesBefore,
        List<string>? contextLinesAfter,
        CancellationToken cancellationToken)
    {
        await EnsureTokensAvailableAsync(cancellationToken);
        return await _provider.TranslateAsync(
            text,
            sourceLanguage,
            targetLanguage,
            contextLinesBefore,
            contextLinesAfter,
            cancellationToken);
    }

    public Task<List<SourceLanguage>> GetLanguages() => _provider.GetLanguages();

    public Task<ModelsResponse> GetModels() => _provider.GetModels();

    protected Task EnsureTokensAvailableAsync(CancellationToken cancellationToken)
    {
        return _tokenUsage.EnsureTokensAvailableAsync(_serviceName, cancellationToken);
    }
}

internal sealed class TokenLimitedBatchTranslationService : TokenLimitedTranslationService, IBatchTranslationService
{
    private readonly IBatchTranslationService _batchProvider;

    public TokenLimitedBatchTranslationService(
        string serviceName,
        ITranslationService provider,
        IBatchTranslationService batchProvider,
        ITokenUsageService tokenUsage)
        : base(serviceName, provider, tokenUsage)
    {
        _batchProvider = batchProvider;
    }

    public async Task<Dictionary<int, string>> TranslateBatchAsync(
        List<BatchSubtitleItem> subtitleBatch,
        string sourceLanguage,
        string targetLanguage,
        List<string>? preContext,
        List<string>? postContext,
        CancellationToken cancellationToken)
    {
        await EnsureTokensAvailableAsync(cancellationToken);
        return await _batchProvider.TranslateBatchAsync(
            subtitleBatch,
            sourceLanguage,
            targetLanguage,
            preContext,
            postContext,
            cancellationToken);
    }
}
