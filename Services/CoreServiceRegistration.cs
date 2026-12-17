using Microsoft.Extensions.DependencyInjection;

namespace StickLock.Services;

public static class CoreServiceRegistration {
    /// <summary>Registers everything that is identical on every platform. Platform hosts add their own implementations on top.</summary>
    public static IServiceCollection AddStickLockCore(this IServiceCollection services) {
        services.AddSingleton<IAppConfigService>(sp => new AppConfigService(null, sp.GetService<IStartupRegistration>()));
        services.AddSingleton<IStarCitizenDetector, StarCitizenDetector>();
        services.AddSingleton<IActivityLogService, ActivityLogService>();
        services.AddSingleton<IActionMapsXmlService, ActionMapsXmlService>();
        services.AddSingleton<IUsbWatcherService, UsbWatcherService>();
        services.AddSingleton<IBrowserService, BrowserService>();
        services.AddSingleton<IUpdateService, UpdateService>();
        services.AddSingleton<IControllerLayoutService, ControllerLayoutService>();

        // Game Plugins
        services.AddSingleton<StickLock.Plugins.GamePluginLoader>();
        services.AddSingleton<StickLock.Plugins.IGamePlugin, StickLock.Plugins.StarCitizen.StarCitizenPlugin>();
        services.AddSingleton<StickLock.Plugins.IGamePlugin, StickLock.Plugins.EliteDangerous.EliteDangerousPlugin>();
        services.AddSingleton<StickLock.Plugins.IGamePluginManager, StickLock.Plugins.GamePluginManager>();
        return services;
    }
}
