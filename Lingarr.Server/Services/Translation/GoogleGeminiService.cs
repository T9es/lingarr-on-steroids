using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Globalization;
using Lingarr.Core.Configuration;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Models;
using Lingarr.Server.Models.Integrations.Translation;
using Lingarr.Server.Services.Translation.Base;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.Batch;
using Lingarr.Server.Models.Batch.Response;
using Lingarr.Server.Services.Translation.Streaming;

namespace Lingarr.Server.Services.Translation;

public class GoogleGeminiService : BaseLanguageService, ITranslationService, IBatchTranslationService
{
    private readonly string? _endpoint = "https://generativelanguage.googleapis.com/v1beta";
    private readonly HttpClient _httpClient;
    private readonly IDashboardService? _dashboardService;
    private readonly IProviderCircuitBreaker? _circuitBreaker;
    private const string ServiceName = "gemini";
    private string? _model;
    private string? _apiKey;
    private string? _prompt;
    private bool _initialized;
    private readonly SemaphoreSlim _initLock = new(1, 1);

    // retry settings
    private int _maxRetries;
    private TimeSpan _retryDelay;
    private int _retryDelayMultiplier;
    private TimeSpan? _apiSuggestedRetryDelay;
    private static readonly TimeSpan MinQuotaRetryDelay = TimeSpan.FromSeconds(1);
    private const int MaxQuotaRetries = 8;

    public GoogleGeminiService(
        ISettingService settings,
        HttpClient httpClient,
        ILogger<GoogleGeminiService> logger,
        IDashboardService? dashboardService = null,
        ITranslationPromptAugmenter? translationPromptAugmenter = null,
        IProviderCircuitBreaker? circuitBreaker = null)
        : base(settings, logger, "/app/Statics/ai_languages.json", translationPromptAugmenter)
    {
        _httpClient = httpClient;
        _dashboardService = dashboardService;
        _circuitBreaker = circuitBreaker;
    }

    /// <summary>
    /// Initializes the translation service with necessary configurations and credentials.
    /// This method is thread-safe and ensures one-time initialization of service dependencies.
    /// </summary>
    /// <param name="sourceLanguage">The source language code for translation</param>
    /// <param name="targetLanguage">The target language code for translation</param>
    /// <returns>A task that represents the asynchronous initialization operation</returns>
    /// <exception cref="InvalidOperationException">Thrown when required configuration settings are missing or invalid</exception>
    private async Task InitializeAsync(string sourceLanguage, string targetLanguage)
    {
        if (_initialized) return;

        try
        {
            await _initLock.WaitAsync();
            if (_initialized) return;

            var settings = await _settings.GetSettings([
                SettingKeys.Translation.Gemini.Model,
                SettingKeys.Translation.Gemini.ApiKey,
                SettingKeys.Translation.AiPrompt,
                SettingKeys.Translation.AiContextPrompt,
                SettingKeys.Translation.AiContextPromptEnabled,
                SettingKeys.Translation.CustomAiParameters,
                SettingKeys.Translation.RequestTimeout,
                SettingKeys.Translation.MaxRetries,
                SettingKeys.Translation.RetryDelay,
                SettingKeys.Translation.RetryDelayMultiplier
            ]);
            _apiKey = settings[SettingKeys.Translation.Gemini.ApiKey];
            _model = settings[SettingKeys.Translation.Gemini.Model];
            _contextPromptEnabled = settings[SettingKeys.Translation.AiContextPromptEnabled];

            if (string.IsNullOrEmpty(_model) || string.IsNullOrEmpty(_apiKey))
            {
                throw new InvalidOperationException("Gemini API key or model is not configured.");
            }

            _replacements = new Dictionary<string, string>
            {
                ["sourceLanguage"] = GetFullLanguageName(sourceLanguage),
                ["targetLanguage"] = GetFullLanguageName(targetLanguage)
            };
            _prompt = await ApplyTranslationPromptContextAsync(
                ReplacePlaceholders(settings[SettingKeys.Translation.AiPrompt], _replacements));
            _contextPrompt = settings[SettingKeys.Translation.AiContextPrompt];
            _customParameters = PrepareCustomParameters(settings, SettingKeys.Translation.CustomAiParameters);

            var requestTimeout = int.TryParse(settings[SettingKeys.Translation.RequestTimeout],
                out var timeOut)
                ? timeOut
                : 5;
            _httpClient.Timeout = TimeSpan.FromMinutes(requestTimeout);
            _httpClient.DefaultRequestHeaders.Accept.Clear();
            _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            _maxRetries = int.TryParse(settings[SettingKeys.Translation.MaxRetries], out var maxRetries) 
                ? Math.Max(1, maxRetries) 
                : 5;
            var retryDelaySeconds = int.TryParse(settings[SettingKeys.Translation.RetryDelay], out var delaySeconds) 
                ? delaySeconds 
                : 1;
            _retryDelay = TimeSpan.FromSeconds(retryDelaySeconds);
            _retryDelayMultiplier = int.TryParse(settings[SettingKeys.Translation.RetryDelayMultiplier], out var multiplier) 
                ? multiplier 
                : 2;

            _initialized = true;
        }
        finally
        {
            _initLock.Release();
        }
    }

    /// <inheritdoc />
    public override async Task<string> TranslateAsync(
        string text,
        string sourceLanguage,
        string targetLanguage,
        List<string>? contextLinesBefore,
        List<string>? contextLinesAfter,
        CancellationToken cancellationToken)
    {
        await InitializeAsync(sourceLanguage, targetLanguage);

        await EnsureProviderCircuitAllowedAsync(cancellationToken);

        text = ApplyContextIfEnabled(text, contextLinesBefore, contextLinesAfter);
        using var retry = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, retry.Token);
        
        var delay = _retryDelay;
        for (var attempt = 1; attempt <= _maxRetries; attempt++)
        {
            try
            {
                var result = await TranslateWithGeminiApi(text, linked.Token);
                _circuitBreaker?.RecordSuccess(ServiceName);
                return result;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var quotaRetryLimit = GetQuotaRetryLimit();
                if (attempt >= quotaRetryLimit)
                {
                    _logger.LogError(ex, "Too many requests. Max retries exhausted for text: {Text}", text);
                    var resumeDelay = _apiSuggestedRetryDelay ?? TimeSpan.FromSeconds(60);
                    _apiSuggestedRetryDelay = null;
                    throw new ProviderPauseException(
                        ServiceName,
                        "Gemini rate limit exceeded (429). Translation paused to avoid further rate limit errors.",
                        DateTime.UtcNow.Add(resumeDelay),
                        ex);
                }

                var effectiveDelay = BuildQuotaRetryDelay(delay);
                var suggestedSeconds = _apiSuggestedRetryDelay?.TotalSeconds ?? 0;
                _apiSuggestedRetryDelay = null;

                _logger.LogWarning(
                    "429 Too Many Requests. API suggests retry in {SuggestedDelay}s. Retrying in {Delay}s... (Attempt {Attempt}/{MaxRetries})",
                    suggestedSeconds, effectiveDelay.TotalSeconds, attempt, quotaRetryLimit);

                await Task.Delay(effectiveDelay, linked.Token).ConfigureAwait(false);
                
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable || 
                ex.StatusCode == HttpStatusCode.GatewayTimeout || ex.StatusCode == HttpStatusCode.BadGateway)
            {
                await RecordProviderFailureAsync(ex, cancellationToken);

                if (attempt == _maxRetries)
                {
                    _logger.LogError(ex, "Gemini server error. Max retries exhausted for text: {Text}", text);
                    throw new TranslationException("Gemini is temporarily unavailable. Retry limit reached.", ex);
                }

                await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
                
                _logger.LogWarning(
                    "Gemini service unavailable ({StatusCode}). Retrying in {Delay}... (Attempt {Attempt}/{MaxRetries})",
                    ex.StatusCode, delay, attempt, _maxRetries);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException || ex is SocketException || ex is TaskCanceledException || 
                (ex is HttpRequestException && ex.InnerException is IOException))
            {
                if (attempt == _maxRetries)
                {
                    _logger.LogError(ex, "Network error during translation. Max retries exhausted for text: {Text}", text);
                    throw new TranslationException("Network error occurred during translation.", ex);
                }

                _logger.LogWarning(ex, "Network error (Transient). Retrying in {Delay}... (Attempt {Attempt}/{MaxRetries})", 
                    delay, attempt, _maxRetries);

                await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
            }
            catch (TranslationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during translation attempt {Attempt}", attempt);
                throw new TranslationException("Unexpected error occurred during translation.", ex);
            }
        }

        throw new TranslationException("Translation failed after maximum retry attempts.");
    }

    private async Task<string> TranslateWithGeminiApi(string? message, CancellationToken cancellationToken)
    {
        var endpoint = $"{_endpoint}/models/{_model}:generateContent?key={_apiKey}";
        var requestBody = new Dictionary<string, object>
        {
            ["systemInstruction"] = new
            {
                parts = new[]
                {
                    new
                    {
                        text = _prompt
                    }
                }
            },
            ["contents"] = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new
                        {
                            text = message
                        }
                    }
                }
            }
        };

        if (_customParameters is { Count: > 0 })
        {
            var generationConfig = new Dictionary<string, object>();
            foreach (var param in _customParameters)
            {
                generationConfig[param.Key] = param.Value;
            }

            requestBody["generationConfig"] = generationConfig;
        }

        var content = new StringContent(
            JsonSerializer.Serialize(requestBody),
            Encoding.UTF8,
            "application/json");

        var stopwatch = Stopwatch.StartNew();
        var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);
        stopwatch.Stop();

        if (!response.IsSuccessStatusCode)
        {
            var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            
            if (_dashboardService != null && response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                await _dashboardService.LogApiUsage(ServiceName, null, stopwatch.ElapsedMilliseconds, false, $"Status: {response.StatusCode}");
            }

            _logger.LogError("Response Status Code: {StatusCode}", response.StatusCode);
            _logger.LogError("Response Content: {ResponseContent}", errorBody);
            
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                _apiSuggestedRetryDelay = ExtractRetryDelay(errorBody);
                throw new HttpRequestException("Rate limit exceeded", null, HttpStatusCode.TooManyRequests);
            }

            var failureMessage = BuildFailureMessage("Translation using Gemini API", response.StatusCode, errorBody);
            if (IsRetryableStatus(response.StatusCode))
            {
                throw new HttpRequestException(failureMessage, null, response.StatusCode);
            }

            throw new TranslationException(failureMessage);
        }

        var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
        var geminiResponse = JsonSerializer.Deserialize<GeminiResponse>(responseBody);

        if (_dashboardService != null)
        {
            int? tokensUsed = null;
            int? promptTokens = null;
            int? completionTokens = null;
            if (geminiResponse?.UsageMetadata != null)
            {
                promptTokens = geminiResponse.UsageMetadata.PromptTokenCount;
                completionTokens = geminiResponse.UsageMetadata.OutputTokenCount;
                tokensUsed = promptTokens + completionTokens;
            }
            await _dashboardService.LogApiUsage(ServiceName, tokensUsed, stopwatch.ElapsedMilliseconds, true, null, promptTokens, completionTokens);
        }

        if (geminiResponse?.Candidates == null || geminiResponse.Candidates.Count == 0 ||
            geminiResponse.Candidates[0].Content?.Parts == null ||
            geminiResponse.Candidates[0].Content?.Parts.Count == 0)
        {
            throw new TranslationException("Invalid or empty response from Gemini API.");
        }

        return geminiResponse.Candidates[0].Content?.Parts[0].Text ?? string.Empty;
    }

    /// <inheritdoc />
    public override async Task<ModelsResponse> GetModels()
    {
        var supportedGenerationMethods = new List<string> { "generateMessage", "generateContent", "generateText" };
        var apiKey = await _settings.GetSetting(
            SettingKeys.Translation.Gemini.ApiKey
        );

        if (string.IsNullOrEmpty(apiKey))
        {
            return new ModelsResponse
            {
                Message = "Gemini API key is not configured."
            };
        }

        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"{_endpoint}/models?key={apiKey}");
            var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError("Failed to fetch models. Status: {StatusCode}", response.StatusCode);
                return new ModelsResponse
                {
                    Message = $"Failed to fetch models. Status: {response.StatusCode}"
                };
            }

            var responseContent = await response.Content.ReadAsStringAsync();
            var jsonResponse = JsonSerializer.Deserialize<JsonElement>(responseContent);

            if (!jsonResponse.TryGetProperty("models", out var modelsElement))
            {
                return new ModelsResponse
                {
                    Message = "Invalid response format from Gemini API."
                };
            }

            var labelValues = modelsElement.EnumerateArray()
                .Where(model =>
                {
                    if (!model.TryGetProperty("supportedGenerationMethods", out var methods))
                        return false;

                    return methods.EnumerateArray()
                        .Any(method => method.GetString() is string methodName && supportedGenerationMethods.Contains(methodName));
                })
                .Select(model => new LabelValue
                {
                    // Set label to be name instead of displayName
                    Label = model.GetProperty("name").GetString() ?? string.Empty,
                    Value = model.GetProperty("name").GetString()?.Replace("models/", "") ?? string.Empty
                })
                .ToList();

            return new ModelsResponse
            {
                Options = labelValues
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching models from Gemini API");
            return new ModelsResponse
            {
                Message = "Error fetching models from Gemini API: " + ex.Message
            };
        }
    }

    /// <summary>
    /// Translates a batch of subtitles in a single API call
    /// </summary>
    /// <param name="subtitleBatch">List of subtitles with position and content</param>
    /// <param name="sourceLanguage">Source language code</param>
    /// <param name="targetLanguage">Target language code</param>
    /// <param name="preContext">Optional context lines before the batch</param>
    /// <param name="postContext">Optional context lines after the batch</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Dictionary mapping position to translated content</returns>
    public async Task<Dictionary<int, string>> TranslateBatchAsync(
        List<BatchSubtitleItem> subtitleBatch,
        string sourceLanguage,
        string targetLanguage,
        List<string>? preContext,
        List<string>? postContext,
        CancellationToken cancellationToken)
    {
        await InitializeAsync(sourceLanguage, targetLanguage);

        await EnsureProviderCircuitAllowedAsync(cancellationToken);
        
        using var retry = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, retry.Token);
        
        var translations = new Dictionary<int, string>();
        var remainingLines = subtitleBatch;
        var delay = _retryDelay;
        for (var attempt = 1; attempt <= _maxRetries; attempt++)
        {
            var receivedLines = false;
            try
            {
                var reply = await TranslateBatchWithGeminiApi(
                    remainingLines,
                    BuildRemainingPreContext(subtitleBatch, remainingLines, preContext),
                    postContext,
                    linked.Token);
                foreach (var (position, translation) in reply.Translations)
                {
                    translations[position] = translation;
                }

                receivedLines = reply.Translations.Count > 0;
                remainingLines = remainingLines
                    .Where(line => !translations.ContainsKey(line.Position))
                    .ToList();
                if (reply.InterruptedBy is { } interruptedBy && remainingLines.Count > 0)
                {
                    throw new HttpRequestException(
                        $"Gemini stopped partway through the batch reply with status {(int)interruptedBy} ({interruptedBy}).",
                        null,
                        interruptedBy);
                }

                _circuitBreaker?.RecordSuccess(ServiceName);
                return translations;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var quotaRetryLimit = GetQuotaRetryLimit();
                if (attempt >= quotaRetryLimit)
                {
                    _logger.LogError(ex, "Too many requests. Max retries exhausted for batch translation");
                    var resumeDelay = _apiSuggestedRetryDelay ?? TimeSpan.FromSeconds(60);
                    _apiSuggestedRetryDelay = null;
                    throw new ProviderPauseException(
                        ServiceName,
                        "Gemini rate limit exceeded (429). Translation paused to avoid further rate limit errors.",
                        DateTime.UtcNow.Add(resumeDelay),
                        ex);
                }

                var effectiveDelay = BuildQuotaRetryDelay(delay);
                var suggestedSeconds = _apiSuggestedRetryDelay?.TotalSeconds ?? 0;
                _apiSuggestedRetryDelay = null;

                _logger.LogWarning(
                    "429 Too Many Requests. API suggests retry in {SuggestedDelay}s. Retrying in {Delay}s... (Attempt {Attempt}/{MaxRetries})",
                    suggestedSeconds, effectiveDelay.TotalSeconds, attempt, quotaRetryLimit);

                await Task.Delay(effectiveDelay, linked.Token).ConfigureAwait(false);
                
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.ServiceUnavailable || 
                ex.StatusCode == HttpStatusCode.GatewayTimeout || ex.StatusCode == HttpStatusCode.BadGateway)
            {
                // A reply that delivered lines before stopping shows that Gemini still answers, and
                // pausing now would throw those lines away. Only empty-handed attempts count.
                if (!receivedLines)
                {
                    await RecordProviderFailureAsync(ex, cancellationToken);
                }

                if (attempt == _maxRetries)
                {
                    _logger.LogError(ex, "Service unavailable. Max retries exhausted for batch translation");
                    throw new TranslationException("Gemini is temporarily unavailable. Retry limit reached.", ex);
                }

                _logger.LogWarning(
                    "Gemini service unavailable ({StatusCode}). Retrying in {Delay}... (Attempt {Attempt}/{MaxRetries})",
                    ex.StatusCode, delay, attempt, _maxRetries);

                await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is IOException || ex is SocketException || ex is TaskCanceledException || 
                (ex is HttpRequestException && ex.InnerException is IOException))
            {
                if (attempt == _maxRetries)
                {
                    _logger.LogError(ex, "Network error during batch translation. Max retries exhausted");
                    throw new TranslationException("Network error occurred during batch translation.", ex);
                }

                _logger.LogWarning(ex, "Network error (Transient). Retrying in {Delay}... (Attempt {Attempt}/{MaxRetries})", 
                    delay, attempt, _maxRetries);

                await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
            }
            catch (TranslationException ex) when (translations.Count > 0)
            {
                _logger.LogWarning(
                    ex,
                    "Gemini failed after an interrupted batch reply. Keeping the {ReceivedLines} line(s) it had already translated; {RemainingLines} remain.",
                    translations.Count,
                    remainingLines.Count);
                return translations;
            }
            catch (TranslationException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unexpected error during batch translation attempt {Attempt}", attempt);
                throw new TranslationException("Unexpected error occurred during batch translation.", ex);
            }
        }

        throw new TranslationException("Batch translation failed after maximum retry attempts.");
    }

    /// <summary>
    /// The context before the lines still to translate. Lines finished before an interruption move
    /// into it, so the rest is still translated with the dialogue right before it. Keeps the size of
    /// the requested context, and adds none when none was requested.
    /// </summary>
    private static List<string>? BuildRemainingPreContext(
        List<BatchSubtitleItem> subtitleBatch,
        List<BatchSubtitleItem> remainingLines,
        List<string>? preContext)
    {
        if (preContext is not { Count: > 0 } || remainingLines.Count == subtitleBatch.Count)
        {
            return preContext;
        }

        var firstRemainingPosition = remainingLines[0].Position;
        return preContext
            .Concat(subtitleBatch
                .TakeWhile(line => line.Position != firstRemainingPosition)
                .Select(line => line.Line))
            .TakeLast(preContext.Count)
            .ToList();
    }

    private async Task<GeminiBatchReply> TranslateBatchWithGeminiApi(
        List<BatchSubtitleItem> subtitleBatch,
        List<string>? preContext,
        List<string>? postContext,
        CancellationToken cancellationToken)
    {
        // Build user content with context wrapper
        var userContent = BuildBatchUserContent(subtitleBatch, preContext, postContext);

        var endpoint = $"{_endpoint}/models/{_model}:streamGenerateContent?alt=sse&key={_apiKey}";
        var requestBody = new Dictionary<string, object>
        {
            ["systemInstruction"] = new
            {
                parts = new[]
                {
                    new
                    {
                        text = _prompt
                    }
                }
            },
            ["contents"] = new[]
            {
                new
                {
                    parts = new[]
                    {
                        new
                        {
                            text = userContent
                        }
                    }
                }
            },
            ["generationConfig"] = new Dictionary<string, object>
            {
                ["response_mime_type"] = "application/json",
                ["response_schema"] = new
                {
                    type = "array",
                    items = new
                    {
                        type = "object",
                        properties = new
                        {
                            position = new
                            {
                                type = "integer"
                            },
                            sourceKey = new
                            {
                                type = "string"
                            },
                            line = new
                            {
                                type = "string"
                            },
                            language = new
                            {
                                type = "string"
                            }
                        },
                        required = new[] { "position", "sourceKey", "line" },
                    }
                }
            }
        };

        if (_customParameters is { Count: > 0 })
        {
            var generationConfig = (Dictionary<string, object>)requestBody["generationConfig"];
            foreach (var param in _customParameters)
            {
                if (param.Key != "response_mime_type" && param.Key != "response_schema")
                {
                    generationConfig[param.Key] = param.Value;
                }
            }
        }

        var content = new StringContent(
            JsonSerializer.Serialize(requestBody),
            Encoding.UTF8,
            "application/json");

        var stopwatch = Stopwatch.StartNew();
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = content };
        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        stopwatch.Stop();
        
        if (!response.IsSuccessStatusCode)
        {
            var batchErrorBody = await response.Content.ReadAsStringAsync(cancellationToken);
            
            if (_dashboardService != null && response.StatusCode != HttpStatusCode.TooManyRequests)
            {
                await _dashboardService.LogApiUsage(ServiceName, null, stopwatch.ElapsedMilliseconds, false, $"Status: {response.StatusCode}");
            }

            _logger.LogError("Response Status Code: {StatusCode}", response.StatusCode);
            _logger.LogError("Response Content: {ResponseContent}", batchErrorBody);
            
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                _apiSuggestedRetryDelay = ExtractRetryDelay(batchErrorBody);
                throw new HttpRequestException("Rate limit exceeded", null, HttpStatusCode.TooManyRequests);
            }

            var failureMessage = BuildFailureMessage("Batch translation using Gemini API", response.StatusCode, batchErrorBody);
            if (IsRetryableStatus(response.StatusCode))
            {
                throw new HttpRequestException(failureMessage, null, response.StatusCode);
            }

            throw new TranslationException(failureMessage);
        }

        var streamResult = await GeminiStreamAccumulator.AccumulateAsync(response, cancellationToken);
        LogAbnormalStreamEnd(streamResult, subtitleBatch.Count);

        // Whatever Gemini reported is billed, including for a reply it broke off.
        if (_dashboardService != null && (streamResult.Content.Length > 0 || streamResult.TotalTokens != null))
        {
            await _dashboardService.LogApiUsage(
                ServiceName,
                streamResult.TotalTokens,
                stopwatch.ElapsedMilliseconds,
                true,
                null,
                streamResult.PromptTokens,
                streamResult.CompletionTokens);
        }

        if (streamResult.StreamErrorStatus is not { } errorStatus || !IsTemporaryInterruption(errorStatus))
        {
            return new GeminiBatchReply(ParseBatchReply(streamResult.Content, subtitleBatch), null);
        }

        try
        {
            return new GeminiBatchReply(ParseBatchReply(streamResult.Content, subtitleBatch), errorStatus);
        }
        catch (TranslationException)
        {
            // The reply broke off before its first complete line.
            return new GeminiBatchReply([], errorStatus);
        }
    }

    /// <summary>
    /// Reads the translated lines out of a batch reply, keeping the complete lines of a truncated one.
    /// </summary>
    private Dictionary<int, string> ParseBatchReply(
        string translatedJson,
        List<BatchSubtitleItem> subtitleBatch)
    {
        if (string.IsNullOrEmpty(translatedJson))
        {
            throw new TranslationException("Empty response received from streaming Gemini API");
        }

        try
        {
            translatedJson = StructuredJsonResponseSanitizer.SanitizeInvalidEscapes(
                translatedJson,
                _logger,
                ServiceName);

            var translatedItems = JsonSerializer.Deserialize<List<StructuredBatchResponse>>(translatedJson);
            if (translatedItems == null)
            {
                throw new TranslationException("Failed to deserialize translated subtitles");
            }

            return BatchTranslationResponseMapper.MapAlignedTranslationsSafe(
                subtitleBatch,
                translatedItems,
                _logger,
                ServiceName).ValidTranslations;
        }

        catch (JsonException ex)
        {
            try
            {
                var repairedJson = TryRepairJson(translatedJson);
                if (repairedJson != translatedJson)
                {
                    repairedJson = StructuredJsonResponseSanitizer.SanitizeInvalidEscapes(
                        repairedJson,
                        _logger,
                        ServiceName);

                    var translatedItems = JsonSerializer.Deserialize<List<StructuredBatchResponse>>(repairedJson);
                    if (translatedItems != null)
                    {
                        _logger.LogWarning("Successfully repaired the truncated JSON response from Gemini. Please verify the result.");
                        return BatchTranslationResponseMapper.MapAlignedTranslationsSafe(
                            subtitleBatch,
                            translatedItems,
                            _logger,
                            ServiceName).ValidTranslations;
                    }
                }
            }
            catch
            {
                // Ignore repair failure
            }

            _logger.LogError(ex, "Failed to parse translated JSON: {Json}", translatedJson);
            throw new TranslationException("Failed to parse translated subtitles", ex);
        }
    }

    /// <summary>
    /// Logs why a batch reply ended when it did not end normally, so cut-off replies can be
    /// told apart: token limit, safety stop, blocked prompt, an error sent inside the stream,
    /// or a stream that simply stopped.
    /// </summary>
    private void LogAbnormalStreamEnd(GeminiStreamResult streamResult, int requestedLineCount)
    {
        if (streamResult.BlockReason != null)
        {
            _logger.LogWarning(
                "Gemini blocked the batch prompt for {RequestedLines} line(s): blockReason={BlockReason}",
                requestedLineCount,
                streamResult.BlockReason);
            return;
        }

        if (streamResult.StreamError != null)
        {
            _logger.LogWarning(
                "Gemini sent an error inside the batch reply for {RequestedLines} line(s), finishReason={FinishReason} after {CompletionTokens} output tokens ({ContentLength} chars): {StreamError}",
                requestedLineCount,
                streamResult.FinishReason ?? "<none>",
                streamResult.CompletionTokens,
                streamResult.Content.Length,
                streamResult.StreamError);
            return;
        }

        if (streamResult.StoppedNormally)
        {
            return;
        }

        _logger.LogWarning(
            "Gemini batch reply for {RequestedLines} line(s) ended with finishReason={FinishReason} after {CompletionTokens} output tokens ({ContentLength} chars)",
            requestedLineCount,
            streamResult.FinishReason ?? "<none>",
            streamResult.CompletionTokens,
            streamResult.Content.Length);
    }

    private static string TryRepairJson(string json)
    {
        json = json.Trim();
        if (json.StartsWith("[") && !json.EndsWith("]"))
        {
            var lastBrace = json.LastIndexOf('}');
            if (lastBrace > -1)
            {
                return json.Substring(0, lastBrace + 1) + "]";
            }
        }
        return json;
    }

    private static TimeSpan? ExtractRetryDelay(string? errorBody)
    {
        if (string.IsNullOrWhiteSpace(errorBody)) return null;
        
        try
        {
            var errorResponse = JsonSerializer.Deserialize<GeminiErrorResponse>(errorBody);
            var retryInfo = errorResponse?.Error?.Details?
                .FirstOrDefault(d => d.Type == "type.googleapis.com/google.rpc.RetryInfo");
            
            if (retryInfo?.RetryDelay is { } delayStr)
            {
                if (delayStr.EndsWith('s') && double.TryParse(
                    delayStr[..^1], 
                    NumberStyles.Float, 
                    CultureInfo.InvariantCulture, 
                    out var seconds))
                {
                    return TimeSpan.FromSeconds(Math.Ceiling(seconds));
                }
            }
        }
        catch
        {
            // Fall back to default backoff
        }
        
        return null;
    }

    private int GetQuotaRetryLimit()
    {
        return Math.Min(Math.Max(_maxRetries, 1), MaxQuotaRetries);
    }

    private TimeSpan BuildQuotaRetryDelay(TimeSpan fallbackDelay)
    {
        // The API can ask for a retry hours away. Bounding it here keeps the retry loop inside
        // the job instead of sleeping until the quota resets; the pause mechanism handles the
        // long wait after the retries are exhausted.
        var delay = RetryDelayPolicy.Clamp(_apiSuggestedRetryDelay ?? fallbackDelay);
        if (delay < MinQuotaRetryDelay)
        {
            delay = MinQuotaRetryDelay;
        }

        var jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 500));
        return RetryDelayPolicy.Clamp(delay + jitter);
    }

    private Task EnsureProviderCircuitAllowedAsync(CancellationToken cancellationToken)
    {
        return _circuitBreaker?.EnsureAllowedAsync(ServiceName, cancellationToken) ?? Task.CompletedTask;
    }

    private async Task RecordProviderFailureAsync(Exception exception, CancellationToken cancellationToken)
    {
        if (_circuitBreaker == null)
        {
            return;
        }

        _circuitBreaker.RecordFailure(ServiceName, exception);
        await _circuitBreaker.EnsureAllowedAsync(ServiceName, cancellationToken);
    }

    private static bool IsTemporaryInterruption(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.TooManyRequests || IsRetryableStatus(statusCode);
    }

    private static bool IsRetryableStatus(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.ServiceUnavailable ||
               statusCode == HttpStatusCode.GatewayTimeout ||
               statusCode == HttpStatusCode.BadGateway;
    }

    private static string BuildFailureMessage(string operationName, HttpStatusCode statusCode, string? responseBody)
    {
        var trimmedBody = TrimResponseBody(responseBody);
        return string.IsNullOrWhiteSpace(trimmedBody)
            ? $"{operationName} failed with status {(int)statusCode} ({statusCode})."
            : $"{operationName} failed with status {(int)statusCode} ({statusCode}). Response: {trimmedBody}";
    }

    private static string TrimResponseBody(string? responseBody, int maxLength = 300)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return string.Empty;
        }

        var trimmed = responseBody.Trim();
        return trimmed.Length <= maxLength
            ? trimmed
            : trimmed[..maxLength] + "...";
    }

    /// <summary>
    /// The lines one batch request returned, and the temporary error that broke the reply off, if any.
    /// </summary>
    private sealed record GeminiBatchReply(
        Dictionary<int, string> Translations,
        HttpStatusCode? InterruptedBy);
}
