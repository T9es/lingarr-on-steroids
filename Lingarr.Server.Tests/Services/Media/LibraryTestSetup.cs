using System;
using System.Collections.Generic;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Integration;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Sync;
using Lingarr.Server.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace Lingarr.Server.Tests.Services.Media;

/// <summary>
/// The in-memory database and services the library tests run against.
/// </summary>
public static class LibraryTestSetup
{
    public static LingarrDbContext BuildContext()
    {
        var options = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new LingarrDbContext(options);
    }

    public static BlockedMediaService BuildBlockedMediaService(LingarrDbContext context)
    {
        var settings = new Mock<ISettingService>();
        settings
            .Setup(service => service.GetSetting(SettingKeys.SubtitleExtraction.OcrMinQualityScore))
            .ReturnsAsync("80");
        return new BlockedMediaService(context, settings.Object, Mock.Of<IMediaStateService>());
    }

    public static MediaService BuildService(LingarrDbContext context)
    {
        var subtitles = new Mock<ISubtitleService>();
        subtitles
            .Setup(service => service.GetAllSubtitles(It.IsAny<string>()))
            .ReturnsAsync(new List<Lingarr.Server.Models.FileSystem.Subtitles>());

        return new MediaService(
            context,
            subtitles.Object,
            Mock.Of<ISonarrService>(),
            Mock.Of<IShowSyncService>(),
            Mock.Of<IRadarrService>(),
            Mock.Of<IMovieSyncService>(),
            Mock.Of<IMediaSubtitleProcessor>(),
            Mock.Of<IInstanceConfigService>(),
            NullLogger<MediaService>.Instance);
    }
}
