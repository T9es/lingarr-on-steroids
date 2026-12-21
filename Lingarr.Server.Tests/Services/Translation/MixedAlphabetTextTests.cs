using Lingarr.Server.Services.Translation;
using Xunit;

namespace Lingarr.Server.Tests.Services.Translation;

public class MixedAlphabetTextTests
{
    [Theory]
    [InlineData("Thank you.", "Dziекuję.", true)]
    [InlineData("Thank you.", "Dziękuję.", false)]
    [InlineData("Say привет to Anna.", "Powiedz привет Annie.", false)] // whole words may differ in script
    [InlineData("The KаMAZ truck.", "Ciężarówka KаMAZ.", false)]         // the source has the same word
    [InlineData("Спасибо.", "Спаcибо.", true)]                           // also into Cyrillic targets
    [InlineData("", "", false)]
    public void IsIntroducedBy_FlagsOnlyNewMixedWords(string source, string translation, bool expected)
    {
        Assert.Equal(expected, MixedAlphabetText.IsIntroducedBy(source, translation));
    }
}
