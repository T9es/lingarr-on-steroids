using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Server.Hubs;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Services;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services;

public class ScheduleServiceSeedingTests
{
    [Fact]
    public async Task SeedDefaultSettings_FillsUnsetKeysAndKeepsChosenValues()
    {
        var written = new Dictionary<string, string>();
        var settings = new Mock<ISettingService>();
        // Like the real service, every requested key comes back; unset ones as empty strings.
        settings.Setup(service => service.GetSettings(It.IsAny<IEnumerable<string>>()))
            .ReturnsAsync((IEnumerable<string> keys) => keys.ToDictionary(
                key => key,
                key => key == SettingKeys.Maintenance.CleanupEnabled ? "false" : string.Empty));
        settings.Setup(service => service.SetSettings(It.IsAny<Dictionary<string, string>>()))
            .Callback((Dictionary<string, string> values) => written = values)
            .ReturnsAsync(true);
        var scheduleService = new ScheduleService(
            new Mock<IHubContext<JobProgressHub>>().Object,
            new Mock<IServiceProvider>().Object,
            NullLogger<IScheduleService>.Instance);

        await scheduleService.SeedDefaultSettings(settings.Object);

        Assert.Equal("true", written[SettingKeys.Automation.MovieSyncEnabled]);
        Assert.Equal("true", written[SettingKeys.Automation.ShowSyncEnabled]);
        Assert.False(written.ContainsKey(SettingKeys.Maintenance.CleanupEnabled));
    }
}
