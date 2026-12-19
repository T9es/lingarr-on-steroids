using Lingarr.Core.Entities;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Models.Translation;
using Lingarr.Server.Services.Subtitle;
using Lingarr.Server.Services.Translation;
using Lingarr.Server.Services.Translation.Streaming;

namespace Lingarr.Server.Services;

public class SubtitleTranslationService
{
    private const int ProviderVisibleCharBudgetPerBatch = 20_000;
    private const int MaxBatchContextLines = 10;
    private const double ResidualEchoToleranceRatio = 0.02;
    private const int ResidualEchoToleranceCap = 25;
    private const int ShortArtifactToleranceLength = 12;
    private int _lastProgression = -1;

    /// <summary>Streamed updates go out this far apart, just past the window in which progress updates are dropped.</summary>
    private static readonly TimeSpan StreamedProgressSpacing =
        ProgressService.EmitThrottleWindow + TimeSpan.FromMilliseconds(25);
    private readonly ITranslationService _translationService;
    private readonly IProgressService? _progressService;
    private const int MixedAlphabetRetryBatchSize = 25;

    /// <summary>More lines than this point at a model problem that a retry does not solve.</summary>
    private const int MaximumMixedAlphabetRetries = 100;

    private readonly IBatchFallbackService? _batchFallbackService;
    private readonly IDeferredRepairService? _deferredRepairService;
    private readonly ITranslationCheckpointService? _checkpointService;
    private readonly ILogger _logger;

    public SubtitleTranslationService(
        ITranslationService translationService,
        ILogger logger,
        IProgressService? progressService = null,
        IBatchFallbackService? batchFallbackService = null,
        IDeferredRepairService? deferredRepairService = null,
        ITranslationCheckpointService? checkpointService = null)
    {
        _translationService = translationService;
        _progressService = progressService;
        _batchFallbackService = batchFallbackService;
        _deferredRepairService = deferredRepairService;
        _checkpointService = checkpointService;
        _logger = logger;
    }

    public async Task<List<SubtitleItem>> TranslateSubtitles(
        List<SubtitleItem> subtitles,
        TranslationRequest translationRequest,
        bool stripSubtitleFormatting,
        int contextBefore,
        int contextAfter,
        bool preserveAssFormatting,
        CancellationToken cancellationToken)
    {
        if (_progressService == null)
        {
            throw new TranslationException("Subtitle translator could not be initialized, progress service is null.");
        }

        var structureEntries = BuildStructureEntries(subtitles, stripSubtitleFormatting, preserveAssFormatting);
        var sourceFingerprint = await GetCheckpointFingerprintAsync(
            translationRequest,
            cancellationToken);
        var checkpoint = _checkpointService == null
            ? null
            : await _checkpointService.LoadAsync(
                translationRequest.Id,
                sourceFingerprint,
                cancellationToken);
        checkpoint = EnsureCheckpointMatchesSource(
            checkpoint,
            translationRequest.Id,
            sourceFingerprint);
        var checkpointTranslations = checkpoint?.Translations ?? new Dictionary<int, string>();
        var sourcePreservedPositions = checkpoint?.SourcePreservedPositions ?? [];
        await ValidateAndCleanNonBatchCheckpointAsync(
            structureEntries,
            checkpoint,
            checkpointTranslations,
            sourcePreservedPositions,
            translationRequest,
            cancellationToken);
        var semanticEntriesByPosition = structureEntries.ToDictionary(
            entry => entry.Subtitle.Position,
            entry => entry);
        var deduplication = ProviderTextDeduper.Deduplicate(
            structureEntries
                .Where(entry => entry.IsTranslatable)
                .Select(entry => new ProviderTextItem(
                    entry.Subtitle.Position,
                    entry.ProviderText,
                    entry.SemanticKind))
                .ToList());
        var representativeProviderTranslations = new Dictionary<int, string>();
        await HydrateCheckpointTranslationsAsync(
            translationRequest,
            deduplication,
            checkpoint,
            checkpointTranslations,
            representativeProviderTranslations,
            semanticEntriesByPosition,
            sourcePreservedPositions,
            translationRequest.SourceLanguage,
            translationRequest.TargetLanguage,
            translationRequest.Title,
            cancellationToken);
        var iteration = 0;
        var totalSubtitles = subtitles.Count;

        for (var index = 0; index < structureEntries.Count; index++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _lastProgression = -1;
                break;
            }

            var entry = structureEntries[index];
            var translated = entry.ProviderText;
            var representativePosition = entry.IsTranslatable
                ? deduplication.GetRepresentativePosition(entry.Subtitle.Position)
                : (int?)null;
            if (representativePosition.HasValue &&
                representativeProviderTranslations.TryGetValue(representativePosition.Value, out var representativeTranslation))
            {
                translated = representativeTranslation;
            }
            else if (representativePosition == entry.Subtitle.Position)
            {
                var contextLinesBefore = BuildContext(structureEntries, index, contextBefore, true);
                var contextLinesAfter = BuildContext(structureEntries, index, contextAfter, false);
                try
                {
                    translated = await TranslateSubtitleLine(
                        new TranslateAbleSubtitleLine
                        {
                            SubtitleLine = entry.ProviderText,
                            SourceLanguage = translationRequest.SourceLanguage,
                            TargetLanguage = translationRequest.TargetLanguage,
                            ContextLinesBefore = contextLinesBefore.Count > 0 ? contextLinesBefore : null,
                            ContextLinesAfter = contextLinesAfter.Count > 0 ? contextLinesAfter : null
                        },
                        cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (ProviderPauseException)
                {
                    throw;
                }
                catch (MissingTranslationException)
                {
                    throw;
                }
                catch (Exception ex) when (!TranslationFailureClassifier.IsProviderUnavailable(ex))
                {
                    throw CreateNonBatchMissingTranslationException(
                        structureEntries,
                        deduplication,
                        entry.Subtitle.Position,
                        ex);
                }

                translated = ValidateFreshProviderTranslation(
                    entry.Subtitle.Position,
                    entry.ProviderText,
                    translated,
                    translationRequest.SourceLanguage,
                    translationRequest.TargetLanguage,
                    entry);
                if (MixedAlphabetText.IsIntroducedBy(entry.ProviderText, translated))
                {
                    var retried = await RetryMixedAlphabetLinesAsync(
                        [new BatchSubtitleItem { Position = entry.Subtitle.Position, Line = entry.ProviderText }],
                        translationRequest,
                        cancellationToken);
                    translated = retried.GetValueOrDefault(entry.Subtitle.Position, translated);
                }

                representativeProviderTranslations[entry.Subtitle.Position] = translated;

                await SaveTranslationCheckpointAsync(
                    translationRequest,
                    sourceFingerprint,
                    entry.Subtitle.Position,
                    translated,
                    cancellationToken);
            }

            translated = SubtitleTextStructure.NormalizeProviderTranslationText(translated);
            if (entry.Structure.VisibleLineCount > 1 &&
                !entry.Structure.IsProviderTranslationCompatible(translated))
            {
                _logger.LogWarning(
                    "Single-line translation output line mismatch at position {Position}. Expected {Expected} visible lines.",
                    entry.Subtitle.Position,
                    entry.Structure.VisibleLineCount);
            }

            ApplyTranslationToNode(entry, translated);

            iteration++;
            await EmitProgress(translationRequest, iteration, totalSubtitles);
        }

        _lastProgression = -1;
        return subtitles;
    }

    public async Task<string> TranslateSubtitleLine(
        TranslateAbleSubtitleLine translateAbleSubtitle,
        CancellationToken cancellationToken)
    {
        try
        {
            return await _translationService.TranslateAsync(
                translateAbleSubtitle.SubtitleLine,
                translateAbleSubtitle.SourceLanguage,
                translateAbleSubtitle.TargetLanguage,
                translateAbleSubtitle.ContextLinesBefore,
                translateAbleSubtitle.ContextLinesAfter,
                cancellationToken);
        }
        catch (TranslationException ex)
        {
            if (ex is ProviderPauseException)
            {
                throw;
            }

            _logger.LogError(
                ex,
                "Translation failed for subtitle line: {SubtitleLine} from {SourceLang} to {TargetLang}",
                translateAbleSubtitle.SubtitleLine,
                translateAbleSubtitle.SourceLanguage,
                translateAbleSubtitle.TargetLanguage);
            throw new TranslationException("Translation failed for subtitle line", ex);
        }
    }

    public async Task<List<SubtitleItem>> TranslateSubtitlesBatch(
        List<SubtitleItem> subtitles,
        TranslationRequest translationRequest,
        bool stripSubtitleFormatting,
        bool preserveAssFormatting = false,
        int batchSize = 0,
        string batchRetryMode = "deferred",
        int maxSplitAttempts = 3,
        int repairContextRadius = 10,
        int repairMaxRetries = 1,
        bool batchContextEnabled = false,
        int batchContextBefore = 3,
        int batchContextAfter = 3,
        string fileIdentifier = "",
        CancellationToken cancellationToken = default)
    {
        if (_progressService == null)
        {
            throw new TranslationException("Subtitle translator could not be initialized, progress service is null.");
        }

        if (_translationService is not IBatchTranslationService batchTranslationService)
        {
            throw new TranslationException("The configured translation service does not support batch translation.");
        }

        var effectiveBatchSize = batchSize <= 0 ? subtitles.Count : batchSize;
        var structureEntries = BuildStructureEntries(subtitles, stripSubtitleFormatting, preserveAssFormatting);
        // Repeated identical text across the file is a chant or refrain: the provider may
        // legitimately omit it, so such cues are preserved from source instead of failing.
        var repeatedProviderTexts = ProviderTextDeduper.BuildRepeatedTexts(
            structureEntries
                .Where(entry => entry.IsTranslatable)
                .Select(entry => entry.ProviderText));
        var sourceFingerprint = await GetCheckpointFingerprintAsync(
            translationRequest,
            cancellationToken);
        var checkpoint = _checkpointService == null
            ? null
            : await _checkpointService.LoadAsync(
                translationRequest.Id,
                sourceFingerprint,
                cancellationToken);
        checkpoint = EnsureCheckpointMatchesSource(
            checkpoint,
            translationRequest.Id,
            sourceFingerprint);
        var checkpointTranslations = checkpoint?.Translations ?? new Dictionary<int, string>();
        var sourcePreservedPositions = checkpoint?.SourcePreservedPositions ?? [];
        var providerTextByPosition = structureEntries.ToDictionary(entry => entry.Subtitle.Position, entry => entry.ProviderText);
        var analysisEntries = structureEntries
            .Select(entry => AssSubtitleSourceAnalyzer.CreateEntry(
                entry.Subtitle,
                entry.Structure,
                entry.ProviderText,
                entry.IsTranslatable,
                entry.RawSourceCharCount))
            .ToList();
        var analysis = AssSubtitleSourceAnalyzer.Analyze(analysisEntries);
        var globalDeduplication = ProviderTextDeduper.Deduplicate(
            structureEntries
                .Where(entry => entry.IsTranslatable)
                .Select(entry => new ProviderTextItem(
                    entry.Subtitle.Position,
                    entry.ProviderText,
                    entry.SemanticKind))
                .ToList());
        var semanticEntriesByPosition = structureEntries.ToDictionary(
            entry => entry.Subtitle.Position,
            entry => entry);
        var representativeProviderTranslations = new Dictionary<int, string>();
        await HydrateCheckpointTranslationsAsync(
            translationRequest,
            globalDeduplication,
            checkpoint,
            checkpointTranslations,
            representativeProviderTranslations,
            semanticEntriesByPosition,
            sourcePreservedPositions,
            translationRequest.SourceLanguage,
            translationRequest.TargetLanguage,
            fileIdentifier,
            cancellationToken);

        var representativeEntries = structureEntries
            .Where(entry =>
                entry.IsTranslatable &&
                globalDeduplication.IsRepresentative(entry.Subtitle.Position) &&
                !representativeProviderTranslations.ContainsKey(entry.Subtitle.Position))
            .ToList();
        var representativeEntriesByPosition = representativeEntries.ToDictionary(
            entry => entry.Subtitle.Position,
            entry => entry);
        var includeRecoveryContext = checkpoint != null && representativeEntries.Count > 0;
        var batches = BuildBatches(representativeEntries, effectiveBatchSize, ProviderVisibleCharBudgetPerBatch);
        var translatableCueCount = structureEntries.Count(entry => entry.IsTranslatable);
        var skippedCueCount = structureEntries.Count - translatableCueCount;
        var rawSourceChars = structureEntries.Sum(entry => entry.RawSourceCharCount);
        var providerChars = structureEntries.Sum(entry => entry.Structure.ProviderVisibleCharCount);
        var representativeProviderChars = representativeEntries.Sum(entry => entry.Structure.ProviderVisibleCharCount);

        LogBatchPreparation(
            fileIdentifier,
            subtitles.Count,
            translatableCueCount,
            skippedCueCount,
            rawSourceChars,
            providerChars,
            representativeProviderChars,
            globalDeduplication,
            analysis,
            batches.Count);

        var processedRepresentatives = 0;
        var useDeferredRepair = batchRetryMode.Equals("deferred", StringComparison.OrdinalIgnoreCase) &&
                                _deferredRepairService != null;
        var useImmediateFallback = batchRetryMode.Equals("immediate", StringComparison.OrdinalIgnoreCase);
        var globalFailures = new List<RepairItem>();
        var deferredRepairEchoedPositions = new HashSet<int>();
        // Provider translations rejected by the echo/language guards are kept per run so the
        // failed cues can persist what was rejected and a user can later accept it explicitly.
        var rejectedProviderTranslations = new Dictionary<int, RejectedProviderTranslation>();

        for (var batchIndex = 0; batchIndex < batches.Count; batchIndex++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _lastProgression = -1;
                break;
            }

            var batch = batches[batchIndex];
            var currentBatch = batch.Entries.Select(entry => entry.Subtitle).ToList();
            var structureLookup = batch.Entries.ToDictionary(entry => entry.Subtitle.Position, entry => entry.Structure);

            List<string>? preContext = null;
            List<string>? postContext = null;
            if (batchContextEnabled || includeRecoveryContext)
            {
                preContext = BuildBatchContext(
                    structureEntries,
                    batch.StartIndex,
                    ClampBatchContextCount(batchContextBefore),
                    true);
                postContext = BuildBatchContext(
                    structureEntries,
                    batch.EndIndex,
                    ClampBatchContextCount(batchContextAfter),
                    false);
            }

            // While the provider streams this batch's answer, lines arriving move the bar. The publisher
            // keeps those updates ordered; it is stopped below, before the batch's authoritative update.
            await using var streamedProgress = new StreamedProgressPublisher(
                percent => EmitStreamedProgress(translationRequest, percent),
                StreamedProgressSpacing);
            var linesFinishedBefore = processedRepresentatives;
            var batchProgress = new InlineProgress<double>(batchFraction => streamedProgress.Report(
                StreamedProgressMapper.ToPercent(
                    linesFinishedBefore,
                    batchFraction,
                    currentBatch.Count,
                    representativeEntries.Count,
                    useDeferredRepair)));

            BatchProcessingResult batchResult;
            try
            {
                batchResult = await ProcessSubtitleBatchInternal(
                    currentBatch,
                    batchTranslationService,
                    translationRequest.SourceLanguage,
                    translationRequest.TargetLanguage,
                    stripSubtitleFormatting,
                    useImmediateFallback,
                    maxSplitAttempts,
                    useDeferredRepair,
                    preContext,
                    postContext,
                    fileIdentifier,
                    batchIndex + 1,
                    batches.Count,
                    preserveAssFormatting,
                    cancellationToken,
                    structureLookup,
                    repeatedProviderTexts,
                    batchProgress);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ProviderPauseException)
            {
                throw;
            }
            catch (MissingTranslationException)
            {
                throw;
            }
            catch (Exception ex) when (
                !TranslationFailureClassifier.IsProviderUnavailable(ex) &&
                !TranslationFailureClassifier.IsNonRepairableProviderConfigurationFailure(ex))
            {
                throw CreateRepairMissingTranslationException(
                    structureEntries,
                    batch.Entries
                        .Select(entry => new RepairItem
                        {
                            Position = entry.Subtitle.Position,
                            OriginalLine = entry.ProviderText,
                            OriginalBatchIndex = batchIndex + 1
                        })
                        .ToList(),
                    missingCues: null,
                    ex,
                    rejectedProviderTranslations);
            }

            // Stop streamed updates and let any in flight land first, so the authoritative update
            // below is always the last word on this batch.
            await streamedProgress.DisposeAsync();

            // Batch validation rejections belong to this run even when the cues are queued for
            // deferred repair, so keep them available for the final exception (and repair-path
            // exceptions) instead of dropping them with the local batch result.
            foreach (var rejectedTranslation in batchResult.RejectedProviderTranslations)
            {
                rejectedProviderTranslations[rejectedTranslation.Key] = rejectedTranslation.Value;
            }

            foreach (var translation in batchResult.ProviderTranslations)
            {
                representativeProviderTranslations[translation.Key] = translation.Value;
                await SaveTranslationCheckpointAsync(
                    translationRequest,
                    sourceFingerprint,
                    translation.Key,
                    translation.Value,
                    cancellationToken);
            }

            if (useDeferredRepair && batchResult.Failures.Count > 0)
            {
                foreach (var failure in batchResult.Failures)
                {
                    globalFailures.Add(
                        new RepairItem
                        {
                            Position = failure.Position,
                            OriginalLine = failure.Line,
                            OriginalBatchIndex = batchIndex + 1
                    });
                }
            }

            processedRepresentatives += currentBatch.Count;
            var progressBase = representativeEntries.Count == 0
                ? 1.0
                : (double)processedRepresentatives / representativeEntries.Count;
            var progressPercent = useDeferredRepair
                ? progressBase * StreamedProgressMapper.DeferredRepairProgressShare
                : progressBase;
            await EmitProgressDirect(translationRequest, progressPercent);
        }

        if (useDeferredRepair && globalFailures.Count > 0 && _deferredRepairService != null)
        {
            var repairDeduplication = ProviderTextDeduper.Deduplicate(
                globalFailures
                    .Select(failure =>
                    {
                        if (!representativeEntriesByPosition.TryGetValue(failure.Position, out var representativeEntry))
                        {
                            return null;
                        }

                        return new ProviderTextItem(
                            failure.Position,
                            representativeEntry.ProviderText,
                            representativeEntry.SemanticKind);
                    })
                    .Where(item => item != null)
                    .Cast<ProviderTextItem>()
                    .ToList());
            var representativeFailures = globalFailures
                .Where(failure => repairDeduplication.IsRepresentative(failure.Position))
                .ToList();

            _logger.LogInformation(
                "[{FileId}] Deferred repair: {FailedCount} items collected from {BatchCount} batches, deduped to {RepresentativeCount} provider requests. Starting repair with context radius {Radius}.",
                fileIdentifier,
                globalFailures.Count,
                batches.Count,
                representativeFailures.Count,
                repairContextRadius);

            var repairBatch = _deferredRepairService.BuildContextualRepairBatch(
                representativeFailures,
                subtitles,
                repairContextRadius,
                providerTextByPosition);

            // The repair service writes each repaired line here as soon as its chunk returns, so
            // lines repaired before a give-up, pause or provider outage still pass through the
            // validation below and into the checkpoint instead of being paid for again.
            var repairResults = new Dictionary<int, string>();
            ExceptionDispatchInfo? repairInterruption = null;
            try
            {
                await _deferredRepairService.ExecuteRepairAsync(
                    repairBatch,
                    batchTranslationService,
                    _batchFallbackService ?? throw new TranslationException("Batch fallback service is required for repair."),
                    translationRequest.SourceLanguage,
                    translationRequest.TargetLanguage,
                    effectiveBatchSize,
                    repairMaxRetries,
                    fileIdentifier,
                    repairResults,
                    cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                repairInterruption = ExceptionDispatchInfo.Capture(ex);
            }

            var repairSourceItems = representativeFailures
                .Where(failure =>
                    repairResults.ContainsKey(failure.Position) &&
                    representativeEntriesByPosition.ContainsKey(failure.Position))
                .Select(failure => new BatchSubtitleItem
                {
                    Position = failure.Position,
                    Line = representativeEntriesByPosition[failure.Position].ProviderText
                })
                .ToList();
            var repairValidation = AnalyzeProviderTranslations(
                repairSourceItems,
                repairResults,
                translationRequest.SourceLanguage,
                translationRequest.TargetLanguage,
                semanticEntriesByPosition,
                sourcePreservedPositions);
            var invalidRepairPositions = repairValidation.InvalidPositions;
            deferredRepairEchoedPositions.UnionWith(repairValidation.EchoedPositions);
            RecordRejectedProviderTranslations(
                rejectedProviderTranslations,
                repairResults,
                invalidRepairPositions,
                repairValidation.EchoedPositions,
                repairValidation.MismatchedPositions);
            if (invalidRepairPositions.Count > 0)
            {
                _logger.LogWarning(
                    "[{FileId}] Deferred repair rejected {Count} source-echo or wrong-language result(s) at positions [{Positions}] before applying or checkpoint persistence.",
                    fileIdentifier,
                    invalidRepairPositions.Count,
                    string.Join(", ", invalidRepairPositions.OrderBy(position => position)));
            }

            var acceptedRepairCount = 0;
            foreach (var repairResult in repairResults)
            {
                if (invalidRepairPositions.Contains(repairResult.Key))
                {
                    continue;
                }

                representativeProviderTranslations[repairResult.Key] =
                    SubtitleTextStructure.NormalizeProviderTranslationText(repairResult.Value);
                try
                {
                    await SaveTranslationCheckpointAsync(
                        translationRequest,
                        sourceFingerprint,
                        repairResult.Key,
                        repairResult.Value,
                        cancellationToken);
                }
                catch (Exception saveFailure) when (
                    repairInterruption != null && saveFailure is not OperationCanceledException)
                {
                    // The checkpoint only spares the next run from paying again. A failed write
                    // must not replace the repair failure, which decides whether the request
                    // pauses or fails.
                    _logger.LogWarning(
                        saveFailure,
                        "[{FileId}] Could not checkpoint the rest of the repaired lines after the repair stopped early; the repair failure still applies.",
                        fileIdentifier);
                    break;
                }

                acceptedRepairCount++;
            }

            if (repairInterruption != null)
            {
                var repairFailure = repairInterruption.SourceException;
                _logger.LogWarning(
                    "[{FileId}] Deferred repair stopped early ({FailureType}): kept {AcceptedCount} repaired line(s) in the checkpoint, rejected {RejectedCount}.",
                    fileIdentifier,
                    repairFailure.GetType().Name,
                    acceptedRepairCount,
                    invalidRepairPositions.Count);

                if (repairFailure is MissingTranslationException missingRepair)
                {
                    throw CreateRepairMissingTranslationException(
                        structureEntries,
                        representativeFailures,
                        IncludeRejectedRepairs(
                            missingRepair.MissingCues,
                            invalidRepairPositions,
                            representativeEntriesByPosition),
                        missingRepair,
                        rejectedProviderTranslations);
                }

                if (repairFailure is not ProviderPauseException &&
                    !TranslationFailureClassifier.IsProviderUnavailable(repairFailure))
                {
                    throw CreateRepairMissingTranslationException(
                        structureEntries,
                        representativeFailures,
                        missingCues: null,
                        repairFailure,
                        rejectedProviderTranslations);
                }

                // Provider pauses and outages keep their own exception so the job pauses the request.
                repairInterruption.Throw();
            }

            _logger.LogInformation(
                "[{FileId}] Deferred repair completed: {AcceptedCount} repaired line(s) accepted, {RejectedCount} rejected.",
                fileIdentifier,
                acceptedRepairCount,
                invalidRepairPositions.Count);

            await EmitProgressDirect(translationRequest, 1.0);
        }

        var echoedRepresentativePositions = GetMostlyEchoedPositions(
            globalDeduplication.Representatives
                .Select(item => new BatchSubtitleItem
                {
                    Position = item.Position,
                    Line = item.ProviderText
                })
                .ToList(),
            representativeProviderTranslations,
            translationRequest.SourceLanguage,
            translationRequest.TargetLanguage,
            fileIdentifier,
            "final",
            semanticEntriesByPosition,
            sourcePreservedPositions);
        echoedRepresentativePositions.UnionWith(deferredRepairEchoedPositions);
        foreach (var position in echoedRepresentativePositions)
        {
            RecordRejectedProviderTranslation(
                rejectedProviderTranslations,
                representativeProviderTranslations,
                position,
                ProviderRejectionReason.SourceEcho);
            representativeProviderTranslations.Remove(position);
        }
        var wrongLanguageRepresentativePositions = GetWrongTargetLanguagePositions(
            globalDeduplication.Representatives
                .Select(item => new BatchSubtitleItem
                {
                    Position = item.Position,
                    Line = item.ProviderText
                })
                .ToList(),
            representativeProviderTranslations,
            translationRequest.TargetLanguage,
            fileIdentifier,
            "final",
            semanticEntriesByPosition,
            sourcePreservedPositions);
        foreach (var position in wrongLanguageRepresentativePositions)
        {
            RecordRejectedProviderTranslation(
                rejectedProviderTranslations,
                representativeProviderTranslations,
                position,
                ProviderRejectionReason.WrongTargetLanguage);
            representativeProviderTranslations.Remove(position);
        }

        var mixedAlphabetLines = globalDeduplication.Representatives
            .Where(item => representativeProviderTranslations.TryGetValue(item.Position, out var translation) &&
                           MixedAlphabetText.IsIntroducedBy(item.ProviderText, translation))
            .Select(item => new BatchSubtitleItem { Position = item.Position, Line = item.ProviderText })
            .ToList();
        if (mixedAlphabetLines.Count > 0)
        {
            var retried = await RetryMixedAlphabetLinesAsync(mixedAlphabetLines, translationRequest, cancellationToken);
            foreach (var (position, translation) in retried)
            {
                representativeProviderTranslations[position] = translation;
            }
        }

        ApplyRepresentativeTranslations(
            structureEntries,
            representativeProviderTranslations,
            globalDeduplication,
            fileIdentifier,
            "batch");

        ApplyMissingProviderFallbacks(
            structureEntries,
            representativeProviderTranslations,
            globalDeduplication,
            fileIdentifier);

        var unresolvedEntries = BuildUnresolvedEntries(
            structureEntries,
            representativeProviderTranslations,
            globalDeduplication);
        var unresolvedBeforeEchoTolerance = unresolvedEntries.Count;
        unresolvedEntries = ApplyResidualEchoTolerance(
            structureEntries,
            unresolvedEntries,
            globalDeduplication,
            echoedRepresentativePositions,
            translatableCueCount,
            fileIdentifier);
        var echoToleranceCount = unresolvedBeforeEchoTolerance - unresolvedEntries.Count;
        unresolvedEntries = ApplyShortArtifactTolerance(
            structureEntries,
            unresolvedEntries,
            translatableCueCount,
            echoToleranceCount,
            fileIdentifier);
        if (unresolvedEntries.Count > 0)
        {
            ThrowMissingTranslationException(
                unresolvedEntries,
                item => echoedRepresentativePositions.Contains(
                    globalDeduplication.GetRepresentativePosition(item.Position)),
                rejectedProviderTranslations: ExpandRejectedProviderTranslations(
                    rejectedProviderTranslations,
                    globalDeduplication));
        }

        if (representativeEntries.Count == 0 || _lastProgression < 100)
        {
            await EmitProgressDirect(translationRequest, 1.0);
        }

        _lastProgression = -1;
        return subtitles;
    }

    public async Task<List<BatchSubtitleItem>> ProcessSubtitleBatch(
        List<SubtitleItem> currentBatch,
        IBatchTranslationService batchTranslationService,
        string sourceLanguage,
        string targetLanguage,
        bool stripSubtitleFormatting,
        bool enableFallback = false,
        int maxSplitAttempts = 3,
        bool collectFailures = false,
        List<string>? preContext = null,
        List<string>? postContext = null,
        string fileIdentifier = "",
        int batchNumber = 1,
        int totalBatches = 1,
        bool preserveAssFormatting = false,
        CancellationToken cancellationToken = default)
    {
        var result = await ProcessSubtitleBatchInternal(
            currentBatch,
            batchTranslationService,
            sourceLanguage,
            targetLanguage,
            stripSubtitleFormatting,
            enableFallback,
            maxSplitAttempts,
            collectFailures,
            preContext,
            postContext,
            fileIdentifier,
            batchNumber,
            totalBatches,
            preserveAssFormatting,
            cancellationToken,
            null);
        return result.Failures;
    }

    private async Task<BatchProcessingResult> ProcessSubtitleBatchInternal(
        List<SubtitleItem> currentBatch,
        IBatchTranslationService batchTranslationService,
        string sourceLanguage,
        string targetLanguage,
        bool stripSubtitleFormatting,
        bool enableFallback,
        int maxSplitAttempts,
        bool collectFailures,
        List<string>? preContext,
        List<string>? postContext,
        string fileIdentifier,
        int batchNumber,
        int totalBatches,
        bool preserveAssFormatting,
        CancellationToken cancellationToken,
        IReadOnlyDictionary<int, SubtitleTextStructure>? subtitleStructures,
        IReadOnlySet<string>? repeatedProviderTexts = null,
        IProgress<double>? batchProgress = null)
    {
        // Repeated identical text across a file is a chant or refrain: the provider may
        // legitimately omit it, so such cues are preserved from source instead of failing.
        repeatedProviderTexts ??= ProviderTextDeduper.BuildRepeatedTexts(
            currentBatch
                .Select(subtitle => subtitleStructures != null && subtitleStructures.TryGetValue(subtitle.Position, out var preBuilt)
                    ? preBuilt.ProviderVisibleText
                    : SubtitleTextStructureFactory.Create(subtitle, stripSubtitleFormatting, preserveAssFormatting).ProviderVisibleText));

        var structureEntries = currentBatch
            .Select((subtitle, index) =>
            {
                var structure = subtitleStructures != null && subtitleStructures.TryGetValue(subtitle.Position, out var preBuilt)
                    ? preBuilt
                    : SubtitleTextStructureFactory.Create(subtitle, stripSubtitleFormatting, preserveAssFormatting);
                var providerText = structure.ProviderVisibleText;
                var semanticClassification = SubtitleSemanticClassifier.Classify(
                    subtitle,
                    providerText,
                    subtitle.SsaDialogue?.Style,
                    repeatedProviderTexts);
                var isTranslatable = semanticClassification.ShouldRequestProvider;

                return new SubtitleTranslationNode(
                    index,
                    subtitle,
                    structure,
                    providerText,
                    isTranslatable,
                    0,
                    SubtitleTranslationNodeKind.Representative,
                    isTranslatable ? subtitle.Position : null,
                    semanticClassification.Kind,
                    semanticClassification.CanPreserveSourceWhenProviderMissing,
                    isTranslatable ? null : semanticClassification.Reason);
            })
            .ToList();

        var translatableItems = structureEntries
            .Where(entry => entry.IsTranslatable)
            .Select(entry => new ProviderTextItem(
                entry.Subtitle.Position,
                entry.ProviderText,
                entry.SemanticKind))
            .ToList();
        var deduplication = ProviderTextDeduper.Deduplicate(translatableItems);
        var batchItems = deduplication.Representatives
            .Select(item => new BatchSubtitleItem
            {
                Position = item.Position,
                Line = item.ProviderText
            })
            .ToList();

        if (batchItems.Count == 0)
        {
            foreach (var entry in structureEntries)
            {
                ApplyTranslationToNode(entry, entry.ProviderText);
            }

            return new BatchProcessingResult(new Dictionary<int, string>(), [], []);
        }

        // Lines the provider streams back while answering this batch report as batch progress. The scope
        // ends as soon as the provider call returns so later repair calls can never move the bar.
        using var streamReports = StreamingProgress.Begin(
            batchProgress == null
                ? null
                : new InlineProgress<int>(linesReceived => batchProgress.Report(
                    StreamedProgressMapper.ToBatchFraction(linesReceived, batchItems.Count))));

        Dictionary<int, string> batchResults;
        if (enableFallback && _batchFallbackService != null)
        {
            _logger.LogDebug(
                "[{FileId}] Using batch fallback service with max {MaxSplitAttempts} split attempts",
                fileIdentifier,
                maxSplitAttempts);
            var fallbackBatchItems = preContext == null && postContext == null
                ? batchItems
                : batchItems
                    .Select(item => (BatchSubtitleItem)new ContextualBatchSubtitleItem(
                        item,
                        preContext,
                        postContext))
                    .ToList();
            batchResults = await _batchFallbackService.TranslateWithFallbackAsync(
                fallbackBatchItems,
                batchTranslationService,
                sourceLanguage,
                targetLanguage,
                maxSplitAttempts,
                fileIdentifier,
                batchNumber,
                totalBatches,
                cancellationToken);
        }
        else
        {
            try
            {
                batchResults = await batchTranslationService.TranslateBatchAsync(
                    batchItems,
                    sourceLanguage,
                    targetLanguage,
                    preContext,
                    postContext,
                    cancellationToken);
            }
            catch (Exception ex)
            {
                if (ex is ProviderPauseException)
                {
                    throw;
                }

                if (TranslationFailureClassifier.IsNonRepairableProviderConfigurationFailure(ex))
                {
                    var failureSummary = TranslationFailureClassifier.GetFailureSummary(ex);

                    _logger.LogError(
                        ex,
                        "[{FileId}] Batch {BatchNum} failed due to non-repairable provider configuration failure. Summary: {FailureSummary}",
                        fileIdentifier,
                        batchNumber,
                        failureSummary);

                    throw;
                }

                if (collectFailures)
                {
                    var failureType = TranslationFailureClassifier.IsProviderUnavailable(ex)
                        ? "translation provider unavailability"
                        : "batch translation/parsing failure";
                    var failureSummary = TranslationFailureClassifier.GetFailureSummary(ex);

                    _logger.LogError(
                        ex,
                        "[{FileId}] Batch {BatchNum} failed completely due to {FailureType}. Marking all {Count} items for deferred repair. Summary: {FailureSummary}",
                        fileIdentifier,
                        batchNumber,
                        failureType,
                        batchItems.Count,
                        failureSummary);

                    return new BatchProcessingResult(
                        new Dictionary<int, string>(),
                        ExpandFailures(structureEntries, batchItems),
                        []);
                }

                throw;
            }
        }

        streamReports.Dispose();

        var providerValidation = AnalyzeProviderTranslations(
            batchItems,
            batchResults,
            sourceLanguage,
            targetLanguage,
            structureEntries.ToDictionary(entry => entry.Subtitle.Position, entry => entry));
        var echoedPositions = GetMostlyEchoedPositions(
            batchItems,
            batchResults,
            sourceLanguage,
            targetLanguage,
            fileIdentifier,
            $"batch {batchNumber}/{totalBatches}",
            structureEntries.ToDictionary(entry => entry.Subtitle.Position, entry => entry));
        var wrongLanguagePositions = GetWrongTargetLanguagePositions(
            batchItems,
            batchResults,
            targetLanguage,
            fileIdentifier,
            $"batch {batchNumber}/{totalBatches}",
            structureEntries.ToDictionary(entry => entry.Subtitle.Position, entry => entry));
        var invalidProviderPositions = providerValidation.InvalidPositions.ToHashSet();
        invalidProviderPositions.UnionWith(echoedPositions);
        invalidProviderPositions.UnionWith(wrongLanguagePositions);
        var rejectedBatchTranslations = new Dictionary<int, RejectedProviderTranslation>();
        RecordRejectedProviderTranslations(
            rejectedBatchTranslations,
            batchResults,
            invalidProviderPositions,
            echoedPositions,
            wrongLanguagePositions);
        if (providerValidation.MismatchedPositions.Count > 0 && wrongLanguagePositions.Count == 0)
        {
            _logger.LogWarning(
                "[{FileId}] Batch {BatchNum}/{TotalBatches}: rejected {Count} individual result(s) using the wrong target language at positions [{Positions}] before application or checkpoint persistence.",
                fileIdentifier,
                batchNumber,
                totalBatches,
                providerValidation.MismatchedPositions.Count,
                string.Join(", ", providerValidation.MismatchedPositions.OrderBy(position => position)));
        }
        var resolvedProviderTranslations = new Dictionary<int, string>();
        foreach (var entry in structureEntries.Where(entry => entry.IsTranslatable))
        {
            var representativePosition = deduplication.GetRepresentativePosition(entry.Subtitle.Position);
            if (invalidProviderPositions.Contains(representativePosition))
            {
                continue;
            }

            if (!batchResults.TryGetValue(representativePosition, out var translated) ||
                string.IsNullOrWhiteSpace(translated))
            {
                continue;
            }

            translated = SubtitleTextStructure.NormalizeProviderTranslationText(translated);
            resolvedProviderTranslations[entry.Subtitle.Position] = translated;
            if (entry.Structure.VisibleLineCount > 1 && !entry.Structure.IsProviderTranslationCompatible(translated))
            {
                _logger.LogInformation(
                    "[{FileId}] Batch {BatchNum}/{TotalBatches}: translated subtitle {Position} was rewrapped by provider. Reflowing into {Expected} visible lines locally.",
                    fileIdentifier,
                    batchNumber,
                    totalBatches,
                    entry.Subtitle.Position,
                    entry.Structure.VisibleLineCount);
            }

            ApplyTranslationToNode(entry, translated);
        }

        var missingEntries = structureEntries
            .Where(entry =>
            {
                if (!entry.IsTranslatable)
                {
                    return false;
                }

                if (!resolvedProviderTranslations.TryGetValue(entry.Subtitle.Position, out var translated) ||
                    string.IsNullOrWhiteSpace(translated))
                {
                    if (!collectFailures && entry.CanPreserveSourceWhenProviderMissing)
                    {
                        ApplyTranslationToNode(entry, entry.ProviderText);
                        return false;
                    }

                    return true;
                }

                var translatedLinesMissing = entry.Subtitle.TranslatedLines == null ||
                                             entry.Subtitle.TranslatedLines.Count == 0 ||
                                             entry.Subtitle.TranslatedLines.All(string.IsNullOrWhiteSpace);
                if (!translatedLinesMissing)
                {
                    return false;
                }

                if (!collectFailures && entry.CanPreserveSourceWhenProviderMissing)
                {
                    ApplyTranslationToNode(entry, entry.ProviderText);
                    return false;
                }

                return true;
            })
            .Select(entry => new BatchSubtitleItem
            {
                Position = entry.Subtitle.Position,
                Line = entry.ProviderText
            })
            .ToList();

        if (missingEntries.Count == 0)
        {
            return new BatchProcessingResult(
                resolvedProviderTranslations,
                [],
                ExpandRejectedProviderTranslations(rejectedBatchTranslations, deduplication));
        }

        if (collectFailures)
        {
            _logger.LogWarning(
                "[{FileId}] Batch {BatchNum}/{TotalBatches}: {Count} item(s) failed, collecting for deferred repair",
                fileIdentifier,
                batchNumber,
                totalBatches,
                missingEntries.Count);
            return new BatchProcessingResult(
                resolvedProviderTranslations,
                missingEntries,
                ExpandRejectedProviderTranslations(rejectedBatchTranslations, deduplication));
        }

        ThrowMissingTranslationException(
            missingEntries,
            item => echoedPositions.Contains(deduplication.GetRepresentativePosition(item.Position)),
            rejectedProviderTranslations: ExpandRejectedProviderTranslations(
                rejectedBatchTranslations,
                deduplication));
        return new BatchProcessingResult(resolvedProviderTranslations, [], []);
    }

    private async Task HydrateCheckpointTranslationsAsync(
        TranslationRequest translationRequest,
        ProviderTextDeduplicationResult deduplication,
        TranslationCheckpoint? checkpoint,
        Dictionary<int, string> checkpointTranslations,
        Dictionary<int, string> representativeProviderTranslations,
        IReadOnlyDictionary<int, SubtitleTranslationNode> semanticEntriesByPosition,
        HashSet<int> sourcePreservedPositions,
        string? sourceLanguage,
        string? targetLanguage,
        string fileIdentifier,
        CancellationToken cancellationToken)
    {
        var checkpointChanged = false;
        var invalidCheckpointRepresentatives = new HashSet<int>();
        var removedCheckpointPositions = new HashSet<int>();

        foreach (var representative in deduplication.Representatives)
        {
            var representativePosition = representative.Position;
            var memberPositions = deduplication.GetMemberPositions(representativePosition);
            var sourceItem = new BatchSubtitleItem
            {
                Position = representativePosition,
                Line = representative.ProviderText
            };
            foreach (var memberPosition in memberPositions
                         .Where(sourcePreservedPositions.Contains)
                         .ToList())
            {
                var hasUsableSourcePreservedTranslation =
                    semanticEntriesByPosition.TryGetValue(memberPosition, out var memberEntry) &&
                    checkpointTranslations.TryGetValue(memberPosition, out var checkpointTranslation) &&
                    IsSourcePreservedTranslation(memberEntry.ProviderText, checkpointTranslation);
                if (!hasUsableSourcePreservedTranslation)
                {
                    sourcePreservedPositions.Remove(memberPosition);
                    checkpointChanged = true;
                }
            }

            var candidates = new List<(int Position, string Translation, bool IsValid, bool IsSourcePreserved)>();
            foreach (var memberPosition in deduplication
                         .GetMemberPositions(representativePosition)
                         .OrderBy(position => position))
            {
                if (!checkpointTranslations.TryGetValue(memberPosition, out var checkpointTranslation))
                {
                    continue;
                }

                var normalizedTranslation = SubtitleTextStructure.NormalizeProviderTranslationText(checkpointTranslation);
                var isSourcePreserved = sourcePreservedPositions.Contains(memberPosition) &&
                                        semanticEntriesByPosition.TryGetValue(memberPosition, out var memberEntry) &&
                                        IsSourcePreservedTranslation(memberEntry.ProviderText, normalizedTranslation);
                var candidateIsValid = isSourcePreserved ||
                                       AnalyzeProviderTranslations(
                                            [new BatchSubtitleItem
                                            {
                                                Position = memberPosition,
                                                Line = semanticEntriesByPosition.TryGetValue(memberPosition, out var sourceEntry)
                                                    ? sourceEntry.ProviderText
                                                    : sourceItem.Line
                                            }],
                                            new Dictionary<int, string>
                                            {
                                                [memberPosition] = normalizedTranslation
                                            },
                                            sourceLanguage,
                                            targetLanguage,
                                            semanticEntriesByPosition,
                                            sourcePreservedPositions)
                                        .InvalidPositions.Count == 0;
                candidates.Add((
                    memberPosition,
                    normalizedTranslation,
                    candidateIsValid,
                    isSourcePreserved));
            }

            var chosenCandidate = candidates
                .Where(candidate => candidate.IsValid)
                .OrderByDescending(candidate => candidate.IsSourcePreserved)
                .ThenBy(candidate => candidate.Position == representativePosition ? 0 : 1)
                .ThenBy(candidate => candidate.Position)
                .FirstOrDefault();
            if (!chosenCandidate.IsValid)
            {
                if (candidates.Count > 0)
                {
                    invalidCheckpointRepresentatives.Add(representativePosition);
                }

                foreach (var memberPosition in memberPositions)
                {
                    if (checkpointTranslations.Remove(memberPosition))
                    {
                        checkpointChanged = true;
                        removedCheckpointPositions.Add(memberPosition);
                    }

                    if (sourcePreservedPositions.Remove(memberPosition))
                    {
                        checkpointChanged = true;
                    }
                }

                continue;
            }

            representativeProviderTranslations[representativePosition] = chosenCandidate.Translation;
            if (chosenCandidate.IsSourcePreserved)
            {
                checkpointChanged |= sourcePreservedPositions.Add(representativePosition);
            }
            else if (sourcePreservedPositions.Remove(representativePosition))
            {
                checkpointChanged = true;
            }
            if (!checkpointTranslations.TryGetValue(representativePosition, out var canonicalTranslation) ||
                !string.Equals(canonicalTranslation, chosenCandidate.Translation, StringComparison.Ordinal))
            {
                checkpointTranslations[representativePosition] = chosenCandidate.Translation;
                checkpointChanged = true;
            }

            foreach (var memberPosition in memberPositions.Where(position => position != representativePosition))
            {
                if (checkpointTranslations.Remove(memberPosition))
                {
                    checkpointChanged = true;
                    removedCheckpointPositions.Add(memberPosition);
                }

                if (sourcePreservedPositions.Remove(memberPosition))
                {
                    checkpointChanged = true;
                }
            }
        }

        if (!checkpointChanged || checkpoint == null || _checkpointService == null)
        {
            return;
        }

        checkpoint.UpdatedAtUtc = DateTime.UtcNow;
        await SaveCheckpointAsync(translationRequest, checkpoint, cancellationToken);
        _logger.LogWarning(
            "[{FileId}] Canonicalized {RepresentativeCount} checkpoint representative(s), removed {CheckpointCount} stale or invalid checkpoint key(s), and retained {InvalidRepresentativeCount} representative(s) for fresh translation at positions [{Positions}].",
            fileIdentifier,
            deduplication.Representatives.Count,
            removedCheckpointPositions.Count,
            invalidCheckpointRepresentatives.Count,
            string.Join(", ", invalidCheckpointRepresentatives.OrderBy(position => position)));
    }

    private async Task ValidateAndCleanNonBatchCheckpointAsync(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        TranslationCheckpoint? checkpoint,
        Dictionary<int, string> checkpointTranslations,
        HashSet<int> sourcePreservedPositions,
        TranslationRequest translationRequest,
        CancellationToken cancellationToken)
    {
        if (checkpoint == null || _checkpointService == null)
        {
            return;
        }

        var checkpointChanged = false;
        var entriesByPosition = structureEntries.ToDictionary(entry => entry.Subtitle.Position, entry => entry);
        foreach (var position in sourcePreservedPositions.ToList())
        {
            var hasUsableSourcePreservedTranslation =
                entriesByPosition.TryGetValue(position, out var sourceEntry) &&
                checkpointTranslations.TryGetValue(position, out var checkpointTranslation) &&
                IsSourcePreservedTranslation(sourceEntry.ProviderText, checkpointTranslation);
            if (!hasUsableSourcePreservedTranslation)
            {
                checkpointChanged |= sourcePreservedPositions.Remove(position);
            }
        }

        if (checkpointTranslations.Count == 0)
        {
            if (!checkpointChanged)
            {
                return;
            }

            checkpoint.UpdatedAtUtc = DateTime.UtcNow;
            await SaveCheckpointAsync(translationRequest, checkpoint, cancellationToken);
            return;
        }

        var cachedSourceItems = structureEntries
            .Where(entry => entry.IsTranslatable && checkpointTranslations.ContainsKey(entry.Subtitle.Position))
            .GroupBy(entry => entry.Subtitle.Position)
            .Select(group => group.First())
            .Select(entry => new BatchSubtitleItem
            {
                Position = entry.Subtitle.Position,
                Line = entry.ProviderText
            })
            .ToList();
        var cachedTranslations = cachedSourceItems.ToDictionary(
            item => item.Position,
            item => checkpointTranslations[item.Position]);
        var invalidPositions = AnalyzeProviderTranslations(
            cachedSourceItems,
            cachedTranslations,
            translationRequest.SourceLanguage,
            translationRequest.TargetLanguage,
            entriesByPosition,
            sourcePreservedPositions).InvalidPositions;
        if (invalidPositions.Count == 0 && !checkpointChanged)
        {
            return;
        }

        foreach (var position in invalidPositions)
        {
            checkpointTranslations.Remove(position);
            checkpointChanged = true;
            sourcePreservedPositions.Remove(position);
        }

        if (checkpointChanged)
        {
            checkpoint.UpdatedAtUtc = DateTime.UtcNow;
            await SaveCheckpointAsync(translationRequest, checkpoint, cancellationToken);
        }
        _logger.LogWarning(
            "Removed {Count} invalid checkpoint translation(s) at positions [{Positions}] for request {RequestId} before single-line translation.",
            invalidPositions.Count,
            string.Join(", ", invalidPositions.OrderBy(position => position)),
            translationRequest.Id);
    }

    private static TranslationCheckpoint? EnsureCheckpointMatchesSource(
        TranslationCheckpoint? checkpoint,
        int translationRequestId,
        string sourceFingerprint)
    {
        if (checkpoint == null ||
            checkpoint.TranslationRequestId != translationRequestId ||
            !TranslationCheckpointService.IsSameSource(checkpoint.SourceFingerprint, sourceFingerprint))
        {
            return null;
        }

        return checkpoint;
    }

    private static MissingTranslationException CreateNonBatchMissingTranslationException(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        ProviderTextDeduplicationResult deduplication,
        int representativePosition,
        Exception innerException)
    {
        var entriesByPosition = structureEntries.ToDictionary(
            entry => entry.Subtitle.Position,
            entry => entry);
        var missingCues = deduplication
            .GetMemberPositions(representativePosition)
            .Select(position => entriesByPosition.TryGetValue(position, out var entry)
                ? new MissingTranslationCue(
                    position,
                    entry.ProviderText,
                    entry.CanPreserveSourceWhenProviderMissing)
                : new MissingTranslationCue(position, string.Empty, false))
            .ToList();
        return new MissingTranslationException(missingCues, innerException);
    }

    /// <summary>
    /// Translates lines with mixed-alphabet words once more and returns the ones that came back
    /// clean. The first translation is readable, so a failed retry never fails the file.
    /// </summary>
    private async Task<Dictionary<int, string>> RetryMixedAlphabetLinesAsync(
        IReadOnlyCollection<BatchSubtitleItem> lines,
        TranslationRequest request,
        CancellationToken cancellationToken)
    {
        var accepted = new Dictionary<int, string>();
        try
        {
            foreach (var chunk in lines.Take(MaximumMixedAlphabetRetries).Chunk(MixedAlphabetRetryBatchSize))
            {
                var translations = _translationService is IBatchTranslationService batchService
                    ? await batchService.TranslateBatchAsync(
                        chunk.ToList(), request.SourceLanguage, request.TargetLanguage, null, null, cancellationToken)
                    : await TranslateOneByOneAsync(chunk, request, cancellationToken);
                foreach (var line in chunk)
                {
                    if (!translations.TryGetValue(line.Position, out var translated))
                    {
                        continue;
                    }

                    translated = SubtitleTextStructure.NormalizeProviderTranslationText(translated);
                    var validation = AnalyzeProviderTranslations(
                        [line],
                        new Dictionary<int, string> { [line.Position] = translated },
                        request.SourceLanguage,
                        request.TargetLanguage);
                    if (validation.InvalidPositions.Count == 0 &&
                        !MixedAlphabetText.IsIntroducedBy(line.Line, translated))
                    {
                        accepted[line.Position] = translated;
                    }
                }
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Could not translate lines with mixed alphabets again; keeping them as they are.");
        }

        _logger.LogInformation(
            "Translated {Count} line(s) with mixed Latin and Cyrillic letters again; {Accepted} came back clean.",
            lines.Count,
            accepted.Count);
        return accepted;
    }

    private async Task<Dictionary<int, string>> TranslateOneByOneAsync(
        IEnumerable<BatchSubtitleItem> lines,
        TranslationRequest request,
        CancellationToken cancellationToken)
    {
        var translations = new Dictionary<int, string>();
        foreach (var line in lines)
        {
            translations[line.Position] = await _translationService.TranslateAsync(
                line.Line, request.SourceLanguage, request.TargetLanguage, null, null, cancellationToken);
        }

        return translations;
    }

    private static ProviderTranslationValidationResult AnalyzeProviderTranslations(
        IReadOnlyList<BatchSubtitleItem> sourceItems,
        IReadOnlyDictionary<int, string> translatedByPosition,
        string? sourceLanguage,
        string? targetLanguage,
        IReadOnlyDictionary<int, SubtitleTranslationNode>? semanticEntriesByPosition = null,
        IReadOnlySet<int>? sourcePreservedPositions = null)
    {
        var validation = ProviderTranslationValidation.Analyze(
            sourceItems,
            translatedByPosition,
            sourceLanguage,
            targetLanguage);
        var invalidPositions = validation.InvalidPositions.ToHashSet();
        var echoedPositions = validation.EchoedPositions.ToHashSet();
        var mismatchedPositions = validation.MismatchedPositions.ToHashSet();
        foreach (var position in GetSafeSemanticEchoPositions(
                     sourceItems,
                     translatedByPosition,
                     semanticEntriesByPosition))
        {
            invalidPositions.Remove(position);
            echoedPositions.Remove(position);
            mismatchedPositions.Remove(position);
        }

        foreach (var sourceItem in sourceItems)
        {
            if (sourcePreservedPositions?.Contains(sourceItem.Position) == true &&
                translatedByPosition.TryGetValue(sourceItem.Position, out var translated) &&
                IsSourcePreservedTranslation(sourceItem.Line, translated))
            {
                invalidPositions.Remove(sourceItem.Position);
                echoedPositions.Remove(sourceItem.Position);
                mismatchedPositions.Remove(sourceItem.Position);
            }
        }

        foreach (var sourceItem in sourceItems)
        {
            if (!translatedByPosition.TryGetValue(sourceItem.Position, out var translated) ||
                string.IsNullOrWhiteSpace(translated))
            {
                invalidPositions.Add(sourceItem.Position);
            }
        }

        return new ProviderTranslationValidationResult(
            invalidPositions,
            echoedPositions,
            mismatchedPositions);
    }

    private static string ValidateFreshProviderTranslation(
        int position,
        string sourceText,
        string translatedText,
        string? sourceLanguage,
        string? targetLanguage,
        SubtitleTranslationNode? semanticEntry = null,
        IReadOnlySet<int>? sourcePreservedPositions = null)
    {
        var normalizedTranslation = SubtitleTextStructure.NormalizeProviderTranslationText(translatedText);
        var sourceItem = new BatchSubtitleItem
        {
            Position = position,
            Line = sourceText
        };
        var validation = AnalyzeProviderTranslations(
            [sourceItem],
            new Dictionary<int, string>
            {
                [position] = normalizedTranslation
            },
            sourceLanguage,
            targetLanguage,
            semanticEntry == null
                ? null
                : new Dictionary<int, SubtitleTranslationNode>
                {
                    [position] = semanticEntry
                },
            sourcePreservedPositions);
        if (!validation.InvalidPositions.Contains(position))
        {
            return normalizedTranslation;
        }

        var reasons = new List<string>();
        if (string.IsNullOrWhiteSpace(normalizedTranslation))
        {
            reasons.Add("the provider returned an empty translation");
        }

        if (validation.EchoedPositions.Contains(position))
        {
            reasons.Add("the provider echoed the source text");
        }

        if (validation.MismatchedPositions.Contains(position))
        {
            reasons.Add("the provider returned the wrong target language");
        }

        var failure = new TranslationException(
            $"Provider returned an invalid translation for subtitle position {position}: {string.Join(" and ", reasons)}. " +
            "The result was not saved or applied.");
        var rejectionReason = validation.MismatchedPositions.Contains(position)
            ? ProviderRejectionReason.WrongTargetLanguage
            : validation.EchoedPositions.Contains(position)
                ? ProviderRejectionReason.SourceEcho
                : ProviderRejectionReason.InvalidTranslation;
        throw new MissingTranslationException(
            [new MissingTranslationCue(
                position,
                sourceText,
                semanticEntry?.CanPreserveSourceWhenProviderMissing == true,
                normalizedTranslation,
                rejectionReason)],
            failure);
    }

    private HashSet<int> GetMostlyEchoedPositions(
        IReadOnlyList<BatchSubtitleItem> sourceItems,
        IReadOnlyDictionary<int, string> translations,
        string sourceLanguage,
        string targetLanguage,
        string fileIdentifier,
        string phase,
        IReadOnlyDictionary<int, SubtitleTranslationNode>? semanticEntriesByPosition = null,
        IReadOnlySet<int>? sourcePreservedPositions = null)
    {
        var analysis = TranslationEchoGuard.AnalyzeBatch(
            sourceItems,
            translations,
            sourceLanguage,
            targetLanguage);
        var safeSemanticEchoPositions = GetSafeSemanticEchoPositions(
            sourceItems,
            translations,
            semanticEntriesByPosition);
        var safeSourcePreservedPositions = GetSourcePreservedEchoPositions(
            sourceItems,
            translations,
            sourcePreservedPositions);
        var excludedEchoPositions = safeSemanticEchoPositions
            .Union(safeSourcePreservedPositions)
            .ToHashSet();
        var echoedPositions = analysis.EchoedPositions
            .Where(position =>
                !safeSemanticEchoPositions.Contains(position) &&
                !safeSourcePreservedPositions.Contains(position))
            .ToHashSet();
        if (echoedPositions.Count == 0)
        {
            return [];
        }

        var effectiveComparableCount = Math.Max(0, analysis.ComparableCount -
            excludedEchoPositions.Count(position => analysis.EchoedPositions.Contains(position)));
        var effectiveEchoRatio = effectiveComparableCount == 0
            ? 0
            : (double)echoedPositions.Count / effectiveComparableCount;
        var isMostlyEchoed = effectiveComparableCount >= 3 && effectiveEchoRatio >= 0.80;

        if (isMostlyEchoed)
        {
            _logger.LogWarning(
                "[{FileId}] {Phase}: provider output appears to echo source text. Unchanged comparable cues: {Echoed}/{Comparable} ({Ratio:P0}); strongest unchanged cluster: {ClusterEchoed}/{ClusterComparable} ({ClusterRatio:P0}). Treating affected items as missing translations.",
                fileIdentifier,
                phase,
                echoedPositions.Count,
                effectiveComparableCount,
                effectiveEchoRatio,
                analysis.ClusterEchoedCount,
                analysis.ClusterComparableCount,
                analysis.ClusterEchoRatio);
        }
        else
        {
            _logger.LogWarning(
                "[{FileId}] {Phase}: provider echoed {Echoed} substantial dialogue cue(s) at positions [{Positions}]. Treating affected items as missing translations.",
                fileIdentifier,
                phase,
                echoedPositions.Count,
                string.Join(", ", echoedPositions.Take(10)));
        }

        return echoedPositions;
    }

    private HashSet<int> GetWrongTargetLanguagePositions(
        IReadOnlyList<BatchSubtitleItem> sourceItems,
        IReadOnlyDictionary<int, string> translations,
        string targetLanguage,
        string fileIdentifier,
        string phase,
        IReadOnlyDictionary<int, SubtitleTranslationNode>? semanticEntriesByPosition = null,
        IReadOnlySet<int>? sourcePreservedPositions = null)
    {
        var analysis = TranslationLanguageGuard.AnalyzeBatch(
            sourceItems,
            translations,
            targetLanguage);
        var safeSemanticEchoPositions = GetSafeSemanticEchoPositions(
            sourceItems,
            translations,
            semanticEntriesByPosition);
        var safeSourcePreservedPositions = GetSourcePreservedEchoPositions(
            sourceItems,
            translations,
            sourcePreservedPositions);
        var excludedMismatchPositions = safeSemanticEchoPositions
            .Union(safeSourcePreservedPositions)
            .ToHashSet();
        var mismatchedPositions = analysis.MismatchedPositions
            .Where(position =>
                !safeSemanticEchoPositions.Contains(position) &&
                !safeSourcePreservedPositions.Contains(position))
            .ToHashSet();
        if (mismatchedPositions.Count == 0)
        {
            return [];
        }

        var effectiveComparableCount = Math.Max(0, analysis.ComparableCount -
            excludedMismatchPositions.Count(position => analysis.MismatchedPositions.Contains(position)));
        var effectiveMismatchRatio = effectiveComparableCount == 0
            ? 0
            : (double)mismatchedPositions.Count / effectiveComparableCount;
        var isMostlyMismatched = effectiveComparableCount >= 3 && effectiveMismatchRatio >= 0.80;
        if (!isMostlyMismatched)
        {
            return [];
        }

        _logger.LogWarning(
            "[{FileId}] {Phase}: provider output appears to use the wrong target language. Expected {Expected}, observed {Observed}. Mismatched comparable cues: {Mismatched}/{Comparable} ({Ratio:P0}); strongest mismatched cluster: {ClusterMismatched}/{ClusterComparable} ({ClusterRatio:P0}). Treating affected items as missing translations.",
            fileIdentifier,
            phase,
            analysis.ExpectedDescription,
            analysis.ObservedDescription,
            mismatchedPositions.Count,
            effectiveComparableCount,
            effectiveMismatchRatio,
            analysis.ClusterMismatchedCount,
            analysis.ClusterComparableCount,
            analysis.ClusterMismatchRatio);

        return mismatchedPositions;
    }

    private static HashSet<int> GetSafeSemanticEchoPositions(
        IReadOnlyList<BatchSubtitleItem> sourceItems,
        IReadOnlyDictionary<int, string> translations,
        IReadOnlyDictionary<int, SubtitleTranslationNode>? semanticEntriesByPosition)
    {
        if (semanticEntriesByPosition == null)
        {
            return [];
        }

        return sourceItems
            .Where(sourceItem =>
                semanticEntriesByPosition.TryGetValue(sourceItem.Position, out var semanticEntry) &&
                translations.TryGetValue(sourceItem.Position, out var translated) &&
                SubtitleSemanticClassifier.IsSafeSourceEcho(
                    semanticEntry.Subtitle,
                    sourceItem.Line,
                    translated,
                    semanticEntry.Subtitle.SsaDialogue?.Style))
            .Select(sourceItem => sourceItem.Position)
            .ToHashSet();
    }

    private static HashSet<int> GetSourcePreservedEchoPositions(
        IReadOnlyList<BatchSubtitleItem> sourceItems,
        IReadOnlyDictionary<int, string> translations,
        IReadOnlySet<int>? sourcePreservedPositions)
    {
        if (sourcePreservedPositions == null)
        {
            return [];
        }

        return sourceItems
            .Where(sourceItem =>
                sourcePreservedPositions.Contains(sourceItem.Position) &&
                translations.TryGetValue(sourceItem.Position, out var translated) &&
                IsSourcePreservedTranslation(sourceItem.Line, translated))
            .Select(sourceItem => sourceItem.Position)
            .ToHashSet();
    }

    private static bool IsSourcePreservedTranslation(string sourceText, string translatedText)
    {
        var normalizedSource = SubtitleTextStructure.NormalizeProviderTranslationText(sourceText).Trim();
        var normalizedTranslation = SubtitleTextStructure.NormalizeProviderTranslationText(translatedText).Trim();
        return !string.IsNullOrWhiteSpace(normalizedSource) &&
               string.Equals(normalizedSource, normalizedTranslation, StringComparison.Ordinal);
    }

    /// <summary>
    /// Sends a progress update that arrived while a batch was still streaming. It only ever moves the bar
    /// forward, and a failure to send is logged and dropped: the batch's own update follows regardless.
    /// </summary>
    private async Task EmitStreamedProgress(TranslationRequest translationRequest, int percentage)
    {
        if (_progressService == null || percentage <= _lastProgression)
        {
            return;
        }

        _lastProgression = percentage;
        try
        {
            await _progressService.Emit(translationRequest, percentage);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Could not send streamed progress {Percentage}% for request {RequestId}",
                percentage, translationRequest.Id);
        }
    }

    private async Task EmitProgressDirect(TranslationRequest translationRequest, double progressPercent)
    {
        if (_progressService == null)
        {
            return;
        }

        var percentage = (int)(progressPercent * 100);
        if (percentage != _lastProgression)
        {
            _lastProgression = percentage;
            await _progressService.Emit(translationRequest, percentage);
        }
    }

    private static void ThrowMissingTranslationException(
        List<BatchSubtitleItem> missingItems,
        Func<BatchSubtitleItem, bool>? isAutoApprovalEligible = null,
        Exception? innerException = null,
        IReadOnlyDictionary<int, RejectedProviderTranslation>? rejectedProviderTranslations = null)
    {
        var missingCues = missingItems
            .Select(item =>
            {
                RejectedProviderTranslation? rejected = null;
                rejectedProviderTranslations?.TryGetValue(item.Position, out rejected);
                return new MissingTranslationCue(
                    item.Position,
                    item.Line,
                    isAutoApprovalEligible?.Invoke(item) ?? false,
                    rejected?.Text,
                    rejected?.Reason);
            })
            .ToList();
        throw new MissingTranslationException(missingCues, innerException);
    }

    private static Dictionary<int, RejectedProviderTranslation> ExpandRejectedProviderTranslations(
        Dictionary<int, RejectedProviderTranslation> rejectedProviderTranslations,
        ProviderTextDeduplicationResult deduplication)
    {
        if (rejectedProviderTranslations.Count == 0)
        {
            return rejectedProviderTranslations;
        }

        // A rejected representative is rejected for every cue that shares its provider text,
        // so the same rejected translation must be attached to all duplicate positions.
        var expanded = new Dictionary<int, RejectedProviderTranslation>();
        foreach (var (position, rejectedTranslation) in rejectedProviderTranslations)
        {
            foreach (var memberPosition in deduplication.GetMemberPositions(position))
            {
                expanded[memberPosition] = rejectedTranslation;
            }
        }

        return expanded;
    }

    private static void RecordRejectedProviderTranslations(
        Dictionary<int, RejectedProviderTranslation> rejected,
        IReadOnlyDictionary<int, string> translations,
        IEnumerable<int> invalidPositions,
        IEnumerable<int> echoedPositions,
        IEnumerable<int> mismatchedPositions)
    {
        var echoed = echoedPositions as ISet<int> ?? echoedPositions.ToHashSet();
        var mismatched = mismatchedPositions as ISet<int> ?? mismatchedPositions.ToHashSet();
        foreach (var position in invalidPositions)
        {
            var reason = mismatched.Contains(position)
                ? ProviderRejectionReason.WrongTargetLanguage
                : echoed.Contains(position)
                    ? ProviderRejectionReason.SourceEcho
                    : ProviderRejectionReason.InvalidTranslation;
            RecordRejectedProviderTranslation(rejected, translations, position, reason);
        }
    }

    private static void RecordRejectedProviderTranslation(
        Dictionary<int, RejectedProviderTranslation> rejected,
        IReadOnlyDictionary<int, string> translations,
        int position,
        string reason)
    {
        if (!translations.TryGetValue(position, out var text) || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        rejected[position] = new RejectedProviderTranslation(text, reason);
    }

    internal sealed record RejectedProviderTranslation(string Text, string Reason);

    private static List<string> BuildBatchContext(
        IReadOnlyList<SubtitleTranslationNode> entries,
        int edgeIndex,
        int count,
        bool before)
    {
        if (count <= 0)
        {
            return [];
        }

        var context = new List<string>(count);
        if (before)
        {
            var start = Math.Max(0, edgeIndex - count);
            for (var index = start; index < edgeIndex; index++)
            {
                var providerText = entries[index].ProviderText;
                if (!string.IsNullOrWhiteSpace(providerText))
                {
                    context.Add(providerText);
                }
            }
        }
        else
        {
            var end = Math.Min(entries.Count - 1, edgeIndex + count);
            for (var index = edgeIndex + 1; index <= end; index++)
            {
                var providerText = entries[index].ProviderText;
                if (!string.IsNullOrWhiteSpace(providerText))
                {
                    context.Add(providerText);
                }
            }
        }

        return context;
    }

    private static int ClampBatchContextCount(int count)
    {
        return Math.Clamp(count, 0, MaxBatchContextLines);
    }

    private static List<string> BuildContext(
        IReadOnlyList<SubtitleTranslationNode> subtitles,
        int startIndex,
        int count,
        bool isBeforeContext)
    {
        if (count <= 0)
        {
            return [];
        }

        var context = new List<string>();
        var start = isBeforeContext
            ? Math.Max(0, startIndex - count)
            : startIndex + 1;
        var end = isBeforeContext
            ? startIndex
            : Math.Min(subtitles.Count, startIndex + 1 + count);

        for (var index = start; index < end; index++)
        {
            var providerText = subtitles[index].ProviderText;
            if (!string.IsNullOrWhiteSpace(providerText))
            {
                context.Add(providerText);
            }
        }

        return context;
    }

    private List<SubtitleTranslationNode> BuildStructureEntries(
        List<SubtitleItem> subtitles,
        bool stripSubtitleFormatting,
        bool preserveAssFormatting)
    {
        return SubtitleTranslationNodePlanner.Plan(
                subtitles,
                stripSubtitleFormatting,
                preserveAssFormatting)
            .Nodes
            .ToList();
    }

    private void LogBatchPreparation(
        string fileIdentifier,
        int sourceCount,
        int translatableCueCount,
        int skippedCueCount,
        int rawSourceChars,
        int providerChars,
        int representativeProviderChars,
        ProviderTextDeduplicationResult deduplication,
        AssSubtitleSourceAnalysis analysis,
        int batchCount)
    {
        _logger.LogInformation(
            "[{FileId}] Batch translation prep: source subtitles={SourceCount}, translatable cues={TranslatableCount}, skipped cues={SkippedCount}, raw source chars={RawChars}, provider chars={ProviderChars}, provider request chars={ProviderRequestChars}, unique provider texts={UniqueProviderTexts}, duplicate translatable cues={DuplicateTranslatableCount}, drawing cues={DrawingCount}, avg provider chars/cue={AverageCharsPerCue:F2}, final batch count={BatchCount}",
            fileIdentifier,
            sourceCount,
            translatableCueCount,
            skippedCueCount,
            rawSourceChars,
            providerChars,
            representativeProviderChars,
            deduplication.RepresentativeCount,
            deduplication.DuplicatePositionCount,
            analysis.DrawingEvents,
            analysis.AverageProviderCharsPerTranslatableCue,
            batchCount);

        if (analysis.IsPathological)
        {
            _logger.LogWarning(
                "[{FileId}] ASS source looks pathological: highDrawingDensity={HighDrawingDensity}, highDuplicateDensity={HighDuplicateDensity}, fragmentedText={FragmentedText}, dominantStyle={DominantStyle} ({DominantStyleCount})",
                fileIdentifier,
                analysis.HasHighDrawingDensity,
                analysis.HasHighDuplicateDensity,
                analysis.HasFragmentedText,
                analysis.DominantStyleName ?? "<none>",
                analysis.DominantStyleCount);
        }
    }

    private void ApplyRepresentativeTranslations(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        IReadOnlyDictionary<int, string> representativeProviderTranslations,
        ProviderTextDeduplicationResult deduplication,
        string fileIdentifier,
        string phase)
    {
        foreach (var entry in structureEntries)
        {
            if (!entry.IsTranslatable)
            {
                ApplyTranslationToNode(entry, entry.ProviderText);
                continue;
            }

            var representativePosition = deduplication.GetRepresentativePosition(entry.Subtitle.Position);
            if (!representativeProviderTranslations.TryGetValue(representativePosition, out var translated) ||
                string.IsNullOrWhiteSpace(translated))
            {
                continue;
            }

            translated = SubtitleTextStructure.NormalizeProviderTranslationText(translated);
            if (entry.Structure.VisibleLineCount > 1 && !entry.Structure.IsProviderTranslationCompatible(translated))
            {
                _logger.LogInformation(
                    "[{FileId}] {Phase}: translated subtitle {Position} was rewrapped by provider. Reflowing into {Expected} visible lines locally.",
                    fileIdentifier,
                    phase,
                    entry.Subtitle.Position,
                    entry.Structure.VisibleLineCount);
            }

            ApplyTranslationToNode(entry, translated);
        }
    }

    private static void ApplyTranslationToNode(SubtitleTranslationNode entry, string translated)
    {
        if (!entry.IsTranslatable)
        {
            entry.Subtitle.TranslatedLines = entry.Structure.SourceLines.ToList();
            return;
        }

        translated = SubtitleTextStructure.NormalizeProviderTranslationText(translated);
        var translatedLines = entry.Structure.ApplyProviderTranslation(translated);
        if (TranslatedLinesAreEmpty(translatedLines))
        {
            translatedLines = entry.Structure.ApplyProviderTranslationAsSingleVisibleText(translated);
        }

        entry.Subtitle.TranslatedLines = translatedLines;
    }

    private static bool TranslatedLinesAreEmpty(List<string>? translatedLines)
    {
        return translatedLines == null ||
               translatedLines.Count == 0 ||
               translatedLines.All(string.IsNullOrWhiteSpace);
    }

    /// <summary>
    /// Preserves a small residual of finally-echoed cues as source text instead of
    /// failing the whole request. Names, lyrics and interjections are legitimately
    /// returned unchanged by providers; without this tolerance one such cue fails
    /// the entire subtitle file and burns quota on every retry.
    /// </summary>
    private List<BatchSubtitleItem> ApplyResidualEchoTolerance(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        List<BatchSubtitleItem> unresolvedEntries,
        ProviderTextDeduplicationResult deduplication,
        IReadOnlySet<int> echoedRepresentativePositions,
        int totalTranslatableCueCount,
        string fileIdentifier)
    {
        if (unresolvedEntries.Count == 0 || echoedRepresentativePositions.Count == 0)
        {
            return unresolvedEntries;
        }

        var allUnresolvedWereFinalEchoes = unresolvedEntries.All(item =>
            echoedRepresentativePositions.Contains(deduplication.GetRepresentativePosition(item.Position)));
        if (!allUnresolvedWereFinalEchoes)
        {
            return unresolvedEntries;
        }

        var toleranceLimit = CalculateResidualEchoTolerance(totalTranslatableCueCount);
        if (unresolvedEntries.Count > toleranceLimit)
        {
            return unresolvedEntries;
        }

        var entriesByPosition = structureEntries.ToDictionary(entry => entry.Subtitle.Position);
        foreach (var item in unresolvedEntries)
        {
            if (entriesByPosition.TryGetValue(item.Position, out var entry))
            {
                ApplyTranslationToNode(entry, entry.ProviderText);
            }
        }

        _logger.LogWarning(
            "[{FileId}] Preserved {Count} residual unchanged subtitle cue(s) within the {Ratio:P0} final echo tolerance (limit {Limit}/{Total}).",
            fileIdentifier,
            unresolvedEntries.Count,
            ResidualEchoToleranceRatio,
            toleranceLimit,
            totalTranslatableCueCount);

        return [];
    }

    /// <summary>
    /// Preserves a small residual of provider-omitted short cues (tiny artifacts like
    /// "#4", single words, interjections) as source text instead of failing the whole
    /// request. Shares the residual budget with the final echo tolerance so the total
    /// number of preserved cues never exceeds the tolerance cap.
    /// </summary>
    private List<BatchSubtitleItem> ApplyShortArtifactTolerance(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        List<BatchSubtitleItem> unresolvedEntries,
        int totalTranslatableCueCount,
        int alreadyToleratedCount,
        string fileIdentifier)
    {
        if (unresolvedEntries.Count == 0)
        {
            return unresolvedEntries;
        }

        var toleranceLimit = CalculateResidualEchoTolerance(totalTranslatableCueCount);
        var remainingBudget = Math.Max(0, toleranceLimit - alreadyToleratedCount);
        if (remainingBudget == 0)
        {
            return unresolvedEntries;
        }

        var shortEligible = unresolvedEntries
            .Where(item => ProviderTextDeduper.Normalize(item.Line).Length <= ShortArtifactToleranceLength)
            .OrderBy(item => item.Position)
            .Take(remainingBudget)
            .ToList();
        if (shortEligible.Count == 0)
        {
            return unresolvedEntries;
        }

        var entriesByPosition = structureEntries.ToDictionary(entry => entry.Subtitle.Position);
        foreach (var item in shortEligible)
        {
            if (entriesByPosition.TryGetValue(item.Position, out var entry))
            {
                ApplyTranslationToNode(entry, entry.ProviderText);
            }
        }

        _logger.LogWarning(
            "[{FileId}] Preserved {Count} short provider-omitted subtitle cue(s) from source text within the {Ratio:P0} residual tolerance (limit {Limit}/{Total}).",
            fileIdentifier,
            shortEligible.Count,
            ResidualEchoToleranceRatio,
            toleranceLimit,
            totalTranslatableCueCount);

        var filledPositions = shortEligible.Select(item => item.Position).ToHashSet();
        return unresolvedEntries
            .Where(item => !filledPositions.Contains(item.Position))
            .ToList();
    }

    private static int CalculateResidualEchoTolerance(int totalTranslatableCueCount)
    {
        if (totalTranslatableCueCount <= 0)
        {
            return 0;
        }

        var ratioLimit = (int)Math.Ceiling(totalTranslatableCueCount * ResidualEchoToleranceRatio);
        return Math.Min(ResidualEchoToleranceCap, Math.Max(1, ratioLimit));
    }

    private static List<BatchSubtitleItem> BuildUnresolvedEntries(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        IReadOnlyDictionary<int, string> representativeProviderTranslations,
        ProviderTextDeduplicationResult deduplication)
    {
        return structureEntries
            .Where(entry =>
            {
                if (!entry.IsTranslatable)
                {
                    return false;
                }

                if (entry.CanPreserveSourceWhenProviderMissing)
                {
                    return false;
                }

                var representativePosition = deduplication.GetRepresentativePosition(entry.Subtitle.Position);
                if (!representativeProviderTranslations.TryGetValue(representativePosition, out var translated) ||
                    string.IsNullOrWhiteSpace(translated))
                {
                    return true;
                }

                return entry.Subtitle.TranslatedLines == null ||
                       entry.Subtitle.TranslatedLines.Count == 0 ||
                       entry.Subtitle.TranslatedLines.All(string.IsNullOrWhiteSpace);
            })
            .Select(entry => new BatchSubtitleItem
            {
                Position = entry.Subtitle.Position,
                Line = entry.ProviderText
            })
            .ToList();
    }

    private void ApplyMissingProviderFallbacks(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        IReadOnlyDictionary<int, string> representativeProviderTranslations,
        ProviderTextDeduplicationResult deduplication,
        string fileIdentifier)
    {
        var fallbackCount = 0;
        foreach (var entry in structureEntries.Where(entry =>
                     entry.IsTranslatable &&
                     entry.CanPreserveSourceWhenProviderMissing))
        {
            var representativePosition = deduplication.GetRepresentativePosition(entry.Subtitle.Position);
            if (representativeProviderTranslations.TryGetValue(representativePosition, out var translated) &&
                !string.IsNullOrWhiteSpace(translated))
            {
                continue;
            }

            ApplyTranslationToNode(entry, entry.ProviderText);
            fallbackCount++;
        }

        if (fallbackCount > 0)
        {
            _logger.LogWarning(
                "[{FileId}] Preserved {Count} provider-omitted non-dialogue subtitle node(s) locally instead of dropping cues.",
                fileIdentifier,
                fallbackCount);
        }
    }

    private static List<BatchSubtitleItem> ExpandFailures(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        IReadOnlyList<BatchSubtitleItem> representativeFailures)
    {
        var entriesByPosition = structureEntries.ToDictionary(entry => entry.Subtitle.Position);
        return representativeFailures
            .SelectMany(failure =>
            {
                if (!entriesByPosition.TryGetValue(failure.Position, out var entry))
                {
                    return [failure];
                }

                return structureEntries
                    .Where(candidate =>
                    candidate.IsTranslatable &&
                        candidate.SemanticKind == entry.SemanticKind &&
                        string.Equals(candidate.ProviderText, entry.ProviderText, StringComparison.Ordinal))
                    .Select(candidate => new BatchSubtitleItem
                    {
                        Position = candidate.Subtitle.Position,
                        Line = candidate.ProviderText
                    });
            })
            .DistinctBy(item => item.Position)
            .OrderBy(item => item.Position)
            .ToList();
    }

    /// <summary>
    /// The repair service lists only the lines it could not translate. A line it translated that
    /// the echo or language check then rejected is just as untranslated, so it is listed too; its
    /// rejected text is attached later from the run's rejected translations.
    /// </summary>
    private static IReadOnlyList<MissingTranslationCue> IncludeRejectedRepairs(
        IReadOnlyList<MissingTranslationCue> unrepairedCues,
        IReadOnlySet<int> rejectedRepairPositions,
        IReadOnlyDictionary<int, SubtitleTranslationNode> representativeEntriesByPosition)
    {
        if (unrepairedCues.Count == 0)
        {
            // An empty list already stands for every failed line.
            return unrepairedCues;
        }

        var listedPositions = unrepairedCues.Select(cue => cue.Position).ToHashSet();
        var rejectedCues = rejectedRepairPositions
            .Where(position => !listedPositions.Contains(position))
            .Select(position => new MissingTranslationCue(
                position,
                representativeEntriesByPosition.TryGetValue(position, out var entry)
                    ? entry.ProviderText
                    : string.Empty,
                AutoApprovalEligible: false));

        return unrepairedCues.Concat(rejectedCues).ToList();
    }

    internal static MissingTranslationException CreateRepairMissingTranslationException(
        IReadOnlyList<SubtitleTranslationNode> structureEntries,
        IReadOnlyList<RepairItem> representativeFailures,
        IReadOnlyList<MissingTranslationCue>? missingCues,
        Exception innerException,
        Dictionary<int, RejectedProviderTranslation>? rejectedProviderTranslations = null)
    {
        var failedItems = missingCues == null || missingCues.Count == 0
            ? representativeFailures
                .Select(failure => new BatchSubtitleItem
                {
                    Position = failure.Position,
                    Line = failure.OriginalLine
                })
                .ToList()
            : missingCues
                .Select(cue => new BatchSubtitleItem
                {
                    Position = cue.Position,
                    Line = cue.SourceText
                })
                .ToList();
        var expandedItems = ExpandFailures(structureEntries, failedItems);
        var entriesByPosition = structureEntries.ToDictionary(entry => entry.Subtitle.Position);
        // The repair path used to rebuild cues from position/source only, which discarded the
        // rejected provider text collected for the same run. Keep both the rejected data
        // carried by the incoming cues and the run-level rejected translations.
        var rejectedByPosition = new Dictionary<int, RejectedProviderTranslation>();
        if (rejectedProviderTranslations is { Count: > 0 })
        {
            var repairDeduplication = ProviderTextDeduper.Deduplicate(
                structureEntries
                    .Where(entry => entry.IsTranslatable)
                    .Select(entry => new ProviderTextItem(
                        entry.Subtitle.Position,
                        entry.ProviderText,
                        entry.SemanticKind))
                    .ToList());
            foreach (var (position, rejectedTranslation) in
                     ExpandRejectedProviderTranslations(rejectedProviderTranslations, repairDeduplication))
            {
                rejectedByPosition[position] = rejectedTranslation;
            }
        }

        var incomingRejectedByPosition = (missingCues ?? [])
            .Where(cue => cue.RejectedText != null || cue.RejectionReason != null)
            .GroupBy(cue => cue.Position)
            .ToDictionary(group => group.Key, group => group.First());

        var cues = expandedItems
            .Select(item =>
            {
                rejectedByPosition.TryGetValue(item.Position, out var rejectedTranslation);
                incomingRejectedByPosition.TryGetValue(item.Position, out var incomingCue);
                return new MissingTranslationCue(
                    item.Position,
                    item.Line,
                    entriesByPosition.TryGetValue(item.Position, out var entry) &&
                    entry.CanPreserveSourceWhenProviderMissing,
                    incomingCue?.RejectedText ?? rejectedTranslation?.Text,
                    incomingCue?.RejectionReason ?? rejectedTranslation?.Reason);
            })
            .DistinctBy(cue => cue.Position)
            .ToList();

        return new MissingTranslationException(cues, innerException);
    }

    private static List<SubtitleBatchSlice> BuildBatches(
        IReadOnlyList<SubtitleTranslationNode> entries,
        int maxCueCount,
        int maxProviderChars)
    {
        if (entries.Count == 0)
        {
            return [];
        }

        var batches = new List<SubtitleBatchSlice>();
        var currentEntries = new List<SubtitleTranslationNode>();
        var currentProviderChars = 0;
        var currentTranslatableCount = 0;

        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var entryProviderChars = entry.IsTranslatable ? entry.Structure.ProviderVisibleCharCount : 0;
            var exceedsCueLimit = entry.IsTranslatable &&
                                  currentTranslatableCount > 0 &&
                                  currentTranslatableCount + 1 > maxCueCount;
            var exceedsCharLimit = currentProviderChars > 0 &&
                                   currentProviderChars + entryProviderChars > maxProviderChars;

            if (currentEntries.Count > 0 && (exceedsCueLimit || exceedsCharLimit))
            {
                batches.Add(
                    new SubtitleBatchSlice(
                        currentEntries[0].GlobalIndex,
                        currentEntries[^1].GlobalIndex,
                        currentEntries,
                        currentProviderChars));
                currentEntries = [];
                currentProviderChars = 0;
                currentTranslatableCount = 0;
            }

            currentEntries.Add(entry);
            currentProviderChars += entryProviderChars;
            if (entry.IsTranslatable)
            {
                currentTranslatableCount++;
            }
        }

        if (currentEntries.Count > 0)
        {
            batches.Add(
                new SubtitleBatchSlice(
                    currentEntries[0].GlobalIndex,
                    currentEntries[^1].GlobalIndex,
                    currentEntries,
                    currentProviderChars));
        }

        return batches;
    }

    private async Task EmitProgress(TranslationRequest request, int iteration, int total)
    {
        var progress = (int)Math.Round((double)iteration * 100 / total);
        if (progress == _lastProgression)
        {
            return;
        }

        var progressBar = BuildProgressBar(progress);
        _logger.LogInformation(
            "{ProgressBar} {Progress}% ({Current}/{Total})",
            progressBar,
            progress,
            iteration,
            total);

        await _progressService!.Emit(request, progress);
        _lastProgression = progress;
    }

    private Task SaveTranslationCheckpointAsync(
        TranslationRequest translationRequest,
        string sourceFingerprint,
        int position,
        string translatedText,
        CancellationToken cancellationToken)
    {
        if (_checkpointService == null)
        {
            return Task.CompletedTask;
        }

        return string.IsNullOrWhiteSpace(translationRequest.JobId)
            ? _checkpointService.SaveTranslationAsync(
                translationRequest.Id,
                sourceFingerprint,
                position,
                translatedText,
                cancellationToken)
            : _checkpointService.SaveTranslationAsync(
                translationRequest.Id,
                sourceFingerprint,
                position,
                translatedText,
                cancellationToken,
                translationRequest.JobId);
    }

    private Task SaveCheckpointAsync(
        TranslationRequest translationRequest,
        TranslationCheckpoint checkpoint,
        CancellationToken cancellationToken)
    {
        if (_checkpointService == null)
        {
            return Task.CompletedTask;
        }

        return string.IsNullOrWhiteSpace(translationRequest.JobId)
            ? _checkpointService.SaveCheckpointAsync(checkpoint, cancellationToken)
            : _checkpointService.SaveCheckpointAsync(
                checkpoint,
                cancellationToken,
                translationRequest.JobId);
    }

    private static string BuildProgressBar(int percentage, int width = 30)
    {
        var filled = (int)Math.Round((double)percentage * width / 100);
        var empty = width - filled;
        return $"[|Green|{new string('█', filled)}|/Green||Orange|{new string('░', empty)}|/Orange|]";
    }

    private static async Task<string> GetCheckpointFingerprintAsync(
        TranslationRequest translationRequest,
        CancellationToken cancellationToken)
    {
        var sourceIdentity = TranslationCheckpointService.GetFallbackCheckpointFingerprint(translationRequest);
        var subtitlePath = translationRequest.SubtitleToTranslate;
        if (string.IsNullOrWhiteSpace(subtitlePath))
        {
            return sourceIdentity;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            await using var stream = new FileStream(
                subtitlePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);
            var contentHash = await SHA256.HashDataAsync(stream, cancellationToken);
            return TranslationCheckpointService.BuildCheckpointFingerprint(
                translationRequest,
                Convert.ToHexString(contentHash));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return sourceIdentity;
        }
    }

    private sealed record BatchProcessingResult(
        Dictionary<int, string> ProviderTranslations,
        List<BatchSubtitleItem> Failures,
        Dictionary<int, RejectedProviderTranslation> RejectedProviderTranslations);

    private sealed record SubtitleBatchSlice(
        int StartIndex,
        int EndIndex,
        List<SubtitleTranslationNode> Entries,
        int ProviderCharCount);
}
