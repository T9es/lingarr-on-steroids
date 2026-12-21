using System.Net;
using GTranslate.Translators;
using Lingarr.Core.Configuration;
using Lingarr.Server.Exceptions;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Services.Translation.Base;

namespace Lingarr.Server.Services.Translation;

public class GTranslatorService<T> : BaseLanguageService where T : ITranslator
{
    private readonly T _translator;
    private bool _initialized;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private int _maxRetries;
    private TimeSpan _retryDelay;
    private int _retryDelayMultiplier;

    public GTranslatorService(
        T translator,
        string languageFilePath,
        ISettingService settings,
        ILogger logger) : base(settings, logger, languageFilePath)
    {
        _translator = translator;
    }

    private async Task InitializeAsync()
    {
        if (_initialized) return;

        try
        {
            await _initLock.WaitAsync();
            if (_initialized) return;

            var settings = await _settings.GetSettings([
                SettingKeys.Translation.MaxRetries,
                SettingKeys.Translation.RetryDelay,
                SettingKeys.Translation.RetryDelayMultiplier
            ]);

            _maxRetries = int.TryParse(settings[SettingKeys.Translation.MaxRetries], out var maxRetries)
                ? Math.Max(1, maxRetries)
                : 5;
            var retryDelaySeconds = int.TryParse(settings[SettingKeys.Translation.RetryDelay], out var delaySeconds)
                ? delaySeconds
                : 1;
            _retryDelay = TimeSpan.FromSeconds(retryDelaySeconds);
            _retryDelayMultiplier =
                int.TryParse(settings[SettingKeys.Translation.RetryDelayMultiplier], out var multiplier)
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
        await InitializeAsync();

        using var retry = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, retry.Token);

        var delay = _retryDelay;
        for (var attempt = 1; attempt <= _maxRetries; attempt++)
        {
            try
            {
                var result = await _translator.TranslateAsync(text, targetLanguage, sourceLanguage)
                    .WaitAsync(linked.Token)
                    .ConfigureAwait(false);

                return result.Translation;
            }
            catch (HttpRequestException ex) when (
                ex.StatusCode == HttpStatusCode.TooManyRequests ||
                ex.StatusCode == HttpStatusCode.ServiceUnavailable)
            {
                if (attempt == _maxRetries)
                {
                    _logger.LogError(
                        ex,
                        "Translator request failed with {StatusCode}. Max retries exhausted for text: {Text}",
                        ex.StatusCode,
                        text);
                    throw new TranslationException("Retry limit reached.", ex);
                }

                _logger.LogWarning(
                    "Translator request failed with {StatusCode}. Retrying in {Delay}... (Attempt {Attempt}/{MaxRetries})",
                    ex.StatusCode,
                    delay,
                    attempt,
                    _maxRetries);

                await Task.Delay(delay, linked.Token).ConfigureAwait(false);
                delay = RetryDelayPolicy.Next(delay, _retryDelayMultiplier);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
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
}
