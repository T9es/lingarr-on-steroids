using Moq;
using Lingarr.Server.Interfaces.Services;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Server.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Lingarr.Server.Tests.Services;

public class StartupServiceTests
{
    [Fact]
    public async Task StartAsync_MarksAnIntegrationConfiguredWhenOnlyAnInstanceExists()
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<LingarrDbContext>(builder => builder.UseInMemoryDatabase(databaseName));
        services.AddSingleton(Instances(radarr: new InstanceConfig("http://radarr:7878", "key", "default")));
        using var provider = services.BuildServiceProvider();

        // the first run seeds the flags, the second sees the instance saved since
        var service = new StartupService(provider, NullLogger<StartupService>.Instance);
        await service.StartAsync(CancellationToken.None);
        await service.StartAsync(CancellationToken.None);

        await using var scope = provider.CreateAsyncScope();
        var settings = await scope.ServiceProvider.GetRequiredService<LingarrDbContext>()
            .Settings.ToDictionaryAsync(setting => setting.Key, setting => setting.Value);
        Assert.Equal("true", settings[SettingKeys.Integration.RadarrSettingsCompleted]);
        Assert.Equal("false", settings[SettingKeys.Integration.SonarrSettingsCompleted]);
    }

    private static IInstanceConfigService Instances(InstanceConfig? radarr = null)
    {
        var instances = new Mock<IInstanceConfigService>();
        instances.Setup(service => service.GetRadarrConfigs()).ReturnsAsync(radarr == null ? [] : [radarr]);
        instances.Setup(service => service.GetSonarrConfigs()).ReturnsAsync([]);
        return instances.Object;
    }

    [Fact]
    public async Task StartAsync_SeedsSkipWhenTargetEmbeddedDefault()
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<LingarrDbContext>(builder => builder.UseInMemoryDatabase(databaseName));
        services.AddSingleton(Instances());
        using var provider = services.BuildServiceProvider();

        var service = new StartupService(provider, NullLogger<StartupService>.Instance);

        await service.StartAsync(CancellationToken.None);

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LingarrDbContext>();

        var skipWhenTargetEmbedded = await context.Settings
            .SingleAsync(setting => setting.Key == SettingKeys.SubtitleValidation.SkipWhenTargetEmbedded);

        Assert.Equal("true", skipWhenTargetEmbedded.Value);
    }

    [Fact]
    public async Task StartAsync_SeedsNanoGptProviderDefaults()
    {
        var databaseName = Guid.NewGuid().ToString();
        var services = new ServiceCollection();
        services.AddDbContext<LingarrDbContext>(builder => builder.UseInMemoryDatabase(databaseName));
        services.AddSingleton(Instances());
        using var provider = services.BuildServiceProvider();

        var service = new StartupService(provider, NullLogger<StartupService>.Instance);

        await service.StartAsync(CancellationToken.None);

        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<LingarrDbContext>();

        var settings = await context.Settings
            .Where(setting => setting.Key.StartsWith("nanogpt_"))
            .ToDictionaryAsync(setting => setting.Key, setting => setting.Value);

        Assert.Equal("true", settings[SettingKeys.Translation.NanoGpt.SubscriptionModelsOnly]);
        Assert.Equal("60000000", settings[SettingKeys.Translation.NanoGpt.WeeklyTokenAllowance]);
        Assert.Equal("0", settings[SettingKeys.Translation.NanoGpt.TokenReserve]);
        Assert.Equal("0", settings[SettingKeys.Translation.NanoGpt.DailyUnitReserve]);
        Assert.Equal("0", settings[SettingKeys.Translation.NanoGpt.MonthlyUnitReserve]);
    }
}
