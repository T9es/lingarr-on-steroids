namespace Lingarr.Server.Models.Api;

public class TranslationCompareEditRequest
{
    public string? SourceFingerprint { get; set; }
    public List<TranslationCompareEdit> Edits { get; set; } = [];
}

public class TranslationCompareEdit
{
    public int Position { get; set; }
    public string TranslatedText { get; set; } = string.Empty;
}
