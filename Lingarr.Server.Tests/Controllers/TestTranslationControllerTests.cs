using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Data;
using Lingarr.Server.Controllers;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Controllers;

public class TestTranslationControllerTests
{
    private static TestTranslationController CreateController() => new(
        Mock.Of<ITestTranslationService>(),
        new LingarrDbContext(new DbContextOptionsBuilder<LingarrDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options),
        Mock.Of<ISubtitleService>(),
        Mock.Of<ISubtitleExtractionService>(),
        Mock.Of<ILogger<TestTranslationController>>());

    private static FormFile File(string name, string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", name);
    }

    [Fact]
    public async Task Upload_StoresASubtitleUnderItsOwnName()
    {
        var response = await CreateController().Upload(File("../Episode 1.en.srt", "1"), CancellationToken.None);

        var stored = Assert.IsType<UploadedTestSubtitle>(Assert.IsType<OkObjectResult>(response.Result).Value);
        try
        {
            Assert.Equal("Episode 1.en.srt", stored.FileName);
            Assert.StartsWith(Path.Combine(Path.GetTempPath(), "lingarr-try-it"), stored.Path);
            Assert.Equal("1", System.IO.File.ReadAllText(stored.Path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(stored.Path)!, recursive: true);
        }
    }

    [Fact]
    public async Task Upload_ShortensANameTooLongForTheFileSystem()
    {
        var response = await CreateController().Upload(File(new string('é', 120) + ".srt", "1"), CancellationToken.None);

        var stored = Assert.IsType<UploadedTestSubtitle>(Assert.IsType<OkObjectResult>(response.Result).Value);
        Assert.Equal("subtitle.srt", Path.GetFileName(stored.Path));
        Directory.Delete(Path.GetDirectoryName(stored.Path)!, recursive: true);
    }

    [Theory]
    [InlineData("script.sh", "echo")]
    [InlineData("empty.srt", "")]
    public async Task Upload_RefusesWhatIsNotASubtitle(string name, string content)
    {
        var response = await CreateController().Upload(File(name, content), CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(response.Result);
    }
}
