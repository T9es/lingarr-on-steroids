using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class SubtitleLanguageIdentificationTests
{
    [Theory]
    [InlineData("en", "I think you should have told me about this.", "What are we going to do with all of that?", "He was not there when they came for her.")]
    [InlineData("pl", "Nie wiem, co to jest, ale już mam dość.", "Czy ty jesteś tu tylko dla mnie?", "To nie jest tak, jak się wydaje, ale co z nim?")]
    [InlineData("de", "Ich weiß nicht, was das ist, aber wir sind hier.", "Sie war nicht mit mir, als er das sah.", "Wie hat er das nur ohne die anderen gemacht?")]
    [InlineData("ru", "Я не знаю, что это было, но мы уже здесь.", "Ты хочешь, чтобы я все это сделал сейчас?", "Он был там, когда они за мной пришли.")]
    [InlineData("ja", "これはわたしの家ではありません。", "きのうの夜、どこへ行ったのですか。", "もう一度はじめからやりなおそう。")]
    [InlineData("ko", "우리는 지금 어디로 가고 있는 겁니까?", "그 사람은 어제 여기에 없었어요.", "다시 처음부터 시작해 봅시다.")]
    public void Identify_RecognisesTheLanguage(string expected, params string[] lines)
    {
        Assert.Equal(expected, SubtitleScriptAnalyzer.Identify(Repeat(lines)));
    }

    [Theory]
    [InlineData("Bonk! Splat!", "Aaargh!", "Hahaha!")]                       // no words to go by
    [InlineData("این کتاب را برای من بخوان", "او پیش از من رفته بود", "چرا گریه می‌کنی؟")] // Persian is not modeled
    public void Identify_WhenUnsure_LeavesItToTheProvider(params string[] lines)
    {
        Assert.Null(SubtitleScriptAnalyzer.Identify(Repeat(lines)));
    }

    [Fact]
    public void Identify_WithTooLittleText_IsUnknown()
    {
        Assert.Null(SubtitleScriptAnalyzer.Identify(["You and I are here."]));
    }

    private static List<string> Repeat(string[] lines) =>
        Enumerable.Range(0, 12).Select(index => lines[index % lines.Length]).ToList();
}
