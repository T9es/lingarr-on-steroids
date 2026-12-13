using System.Diagnostics.CodeAnalysis;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;

namespace Lingarr.Server.Services.Translation;

internal sealed class ContextualBatchSubtitleItem : BatchSubtitleItem
{
    [SetsRequiredMembers]
    public ContextualBatchSubtitleItem(
        BatchSubtitleItem source,
        List<string>? preContext,
        List<string>? postContext)
    {
        Position = source.Position;
        SourceKey = source.SourceKey;
        Line = source.Line;
        PreContext = preContext;
        PostContext = postContext;
    }

    public List<string>? PreContext { get; }

    public List<string>? PostContext { get; }
}

/// <summary>
/// Provides fallback translation with graduated chunk splitting when batch translations fail.
/// </summary>
public class BatchFallbackService : IBatchFallbackService
{
    private readonly ILogger<BatchFallbackService> _logger;

    public BatchFallbackService(ILogger<BatchFallbackService> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Dictionary<int, string>> TranslateWithFallbackAsync(
        List<BatchSubtitleItem> batch,
        IBatchTranslationService batchService,
        string sourceLanguage,
        string targetLanguage,
        int maxSplitAttempts,
        string fileIdentifier,
        int batchNumber,
        int totalBatches,
        CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        // Ensure at least 1 attempt (full batch retry)
        maxSplitAttempts = Math.Max(1, maxSplitAttempts);
        
        var results = new Dictionary<int, string>();
        var failedItems = new List<BatchSubtitleItem>(batch);
        string? lastFailureSummary = null;
        var sawProviderUnavailableFailure = false;
        var sawNonProviderFailure = false;
        
        // Log with batch progress context
        var batchProgress = totalBatches > 1 ? $"[Batch {batchNumber}/{totalBatches}] " : "";

        for (int splitLevel = 1; splitLevel <= maxSplitAttempts; splitLevel++)
        {
            if (failedItems.Count == 0)
            {
                break;
            }

            var chunks = SplitIntoChunks(failedItems, splitLevel);
            var stillFailed = new List<BatchSubtitleItem>();
            var providerUnavailableAbort = false;

            _logger.LogInformation(
                "{BatchProgress}[{FileId}] Split level {Level}/{Max}: processing {ChunkCount} chunk(s), {ItemCount} items",
                batchProgress, fileIdentifier, splitLevel, maxSplitAttempts, chunks.Count, failedItems.Count);

            foreach (var chunk in chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var (preContext, postContext) = GetContextForChunk(chunk);
                    var chunkResults = await batchService.TranslateBatchAsync(
                        chunk, sourceLanguage, targetLanguage, preContext, postContext, cancellationToken);

                    // Record successful translations
                    var chunkPositions = chunk.Select(item => item.Position).ToHashSet();
                    foreach (var kvp in chunkResults)
                    {
                        if (chunkPositions.Contains(kvp.Key))
                        {
                            results[kvp.Key] = kvp.Value;
                        }
                    }

                    // Detect partial failures where some items in the chunk did not receive a translation
                    var missingInChunk = chunk
                        .Where(item =>
                        {
                            // Ignore items that have no meaningful content to translate
                            if (string.IsNullOrWhiteSpace(item.Line))
                            {
                                return false;
                            }

                            if (!chunkResults.TryGetValue(item.Position, out var translated))
                            {
                                return true;
                            }

                            return string.IsNullOrWhiteSpace(translated);
                        })
                        .ToList();

                    if (missingInChunk.Count > 0)
                    {
                        stillFailed.AddRange(missingInChunk);
                        sawNonProviderFailure = true;

                        _logger.LogWarning(
                            "{BatchProgress}[{FileId}] Chunk had {MissingCount}/{ChunkCount} items with missing/empty translations at split level {Level}. These will be retried with smaller chunks if possible.",
                            batchProgress, fileIdentifier, missingInChunk.Count, chunk.Count, splitLevel);
                    }
                    else
                    {
                        _logger.LogDebug(
                            "{BatchProgress}[{FileId}] Chunk succeeded at split level {Level}: {Count} items translated",
                            batchProgress, fileIdentifier, splitLevel, chunkResults.Count);
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (TranslationException ex)
                {
                    if (ex is ProviderPauseException)
                    {
                        throw;
                    }
                    if (TranslationFailureClassifier.IsNonRepairableProviderConfigurationFailure(ex))
                    {
                        _logger.LogError(
                            ex,
                            "{BatchProgress}[{FileId}] Non-repairable provider configuration failure at split level {Level}. Failing fast.",
                            batchProgress,
                            fileIdentifier,
                            splitLevel);
                        throw;
                    }

                    if (TranslationFailureClassifier.IsProviderUnavailable(ex))
                    {
                        sawProviderUnavailableFailure = true;
                        providerUnavailableAbort = true;
                        lastFailureSummary = TranslationFailureClassifier.GetFailureSummary(ex);
                        _logger.LogWarning(ex,
                            "{BatchProgress}[{FileId}] Provider unavailable at split level {Level}: {Count} items. Aborting split retry — provider outage will not be resolved by splitting.",
                            batchProgress, fileIdentifier, splitLevel, chunk.Count);
                        stillFailed.AddRange(chunk);
                        break;
                    }

                    sawNonProviderFailure = true;
                    lastFailureSummary = TranslationFailureClassifier.GetFailureSummary(ex);

                    _logger.LogWarning(ex,
                        "{BatchProgress}[{FileId}] Chunk failed at split level {Level}: {Count} items. Will retry with smaller chunks if available.",
                        batchProgress, fileIdentifier, splitLevel, chunk.Count);
                    stillFailed.AddRange(chunk);
                }
                catch (Exception ex)
                {
                    if (TranslationFailureClassifier.IsNonRepairableProviderConfigurationFailure(ex))
                    {
                        _logger.LogError(
                            ex,
                            "{BatchProgress}[{FileId}] Non-repairable provider configuration failure at split level {Level}. Failing fast.",
                            batchProgress,
                            fileIdentifier,
                            splitLevel);
                        throw;
                    }

                    if (TranslationFailureClassifier.IsProviderUnavailable(ex))
                    {
                        sawProviderUnavailableFailure = true;
                        providerUnavailableAbort = true;
                        lastFailureSummary = TranslationFailureClassifier.GetFailureSummary(ex);
                        _logger.LogWarning(ex,
                            "{BatchProgress}[{FileId}] Provider unavailable at split level {Level}: {Count} items. Aborting split retry — provider outage will not be resolved by splitting.",
                            batchProgress, fileIdentifier, splitLevel, chunk.Count);
                        stillFailed.AddRange(chunk);
                        break;
                    }

                    lastFailureSummary = TranslationFailureClassifier.GetFailureSummary(ex);
                    sawNonProviderFailure = true;

                    _logger.LogWarning(ex,
                        "{BatchProgress}[{FileId}] Unexpected error in chunk at split level {Level}: {Count} items",
                        batchProgress, fileIdentifier, splitLevel, chunk.Count);
                    stillFailed.AddRange(chunk);
                }
            }

            failedItems = stillFailed;

            if (providerUnavailableAbort)
            {
                break;
            }

            if (failedItems.Count > 0 && splitLevel < maxSplitAttempts)
            {
                _logger.LogInformation(
                    "{BatchProgress}[{FileId}] {Count} items still failed, retrying with split level {NextLevel}",
                    batchProgress, fileIdentifier, failedItems.Count, splitLevel + 1);
            }
        }

        // Fail the task if items still remain after all split attempts
        if (failedItems.Count > 0)
        {
            _logger.LogError(
                "{BatchProgress}[{FileId}] Exhausted after {Attempts} split attempts. {Count} items failed permanently.",
                batchProgress, fileIdentifier, maxSplitAttempts, failedItems.Count);

            // Log sample of failed items for diagnosis
            var sampleFailed = string.Join("; ", failedItems.Take(3).Select(i => 
                $"[{i.Position}] {(i.Line.Length > 40 ? i.Line.Substring(0, 40) + "..." : i.Line)}"));
            _logger.LogError(
                "{BatchProgress}[{FileId}] Sample of failed items: {SampleItems}",
                batchProgress, fileIdentifier, sampleFailed);

            var allFailuresWereProviderUnavailable = sawProviderUnavailableFailure && !sawNonProviderFailure;
            var failureMessage = allFailuresWereProviderUnavailable
                ? $"Translation failed after {maxSplitAttempts} fallback attempts because the translation provider was unavailable. {failedItems.Count} items could not be translated."
                : $"Translation failed after {maxSplitAttempts} fallback attempts. {failedItems.Count} items could not be translated.";

            if (!string.IsNullOrWhiteSpace(lastFailureSummary))
            {
                failureMessage += $" Last error: {lastFailureSummary}";
            }

            throw new BatchFallbackExhaustedException(
                failureMessage,
                results
                    .Where(result => !string.IsNullOrWhiteSpace(result.Value))
                    .ToDictionary(result => result.Key, result => result.Value));
        }
        
        _logger.LogInformation("{BatchProgress}[{FileId}] Completed successfully: all {Count} items translated", 
            batchProgress, fileIdentifier, batch.Count);

        return results;
    }

    /// <summary>
    /// Context surrounds the chunk and never overlaps it: the lines before its earliest item and
    /// after its latest item. Taking both sides from a single item put the chunk's own lines into
    /// the "do not translate" block whenever neighbouring lines were translated together.
    /// </summary>
    private static (List<string>? PreContext, List<string>? PostContext) GetContextForChunk(
        IReadOnlyList<BatchSubtitleItem> chunk)
    {
        var contextualItems = chunk.OfType<ContextualBatchSubtitleItem>().ToList();
        if (contextualItems.Count == 0)
        {
            return (null, null);
        }

        var earliestItem = contextualItems.MinBy(item => item.Position)!;
        var latestItem = contextualItems.MaxBy(item => item.Position)!;
        return (earliestItem.PreContext, latestItem.PostContext);
    }

    /// <summary>
    /// Splits a list of items into the specified number of chunks.
    /// Uses ceiling division so earlier chunks may be slightly larger for odd numbers.
    /// </summary>
    /// <param name="items">The items to split</param>
    /// <param name="splitCount">Number of chunks to create (1 = no split, 2 = halves, 3 = thirds)</param>
    /// <returns>List of chunks</returns>
    private static List<List<BatchSubtitleItem>> SplitIntoChunks(
        List<BatchSubtitleItem> items, 
        int splitCount)
    {
        // No split for level 1 - just return the full batch
        if (splitCount <= 1 || items.Count <= 1)
        {
            return new List<List<BatchSubtitleItem>> { items };
        }

        // Calculate chunk size using ceiling to handle odd numbers
        // e.g., 10 items / 3 chunks = ceil(3.33) = 4 items per chunk
        // Result: [4, 4, 2] items
        var chunkSize = (int)Math.Ceiling((double)items.Count / splitCount);
        
        // Ensure at least 1 item per chunk
        chunkSize = Math.Max(1, chunkSize);

        var chunks = new List<List<BatchSubtitleItem>>();
        for (int i = 0; i < items.Count; i += chunkSize)
        {
            var chunk = items.Skip(i).Take(chunkSize).ToList();
            chunks.Add(chunk);
        }

        return chunks;
    }
}
