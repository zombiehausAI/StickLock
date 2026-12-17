using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;
using StickLock.Host;
using StickLock.Services;

namespace StickLock;

static class Program {
    [STAThread]
    static void Main(string[] args) {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        ApplicationConfiguration.Initialize();

        var services = new ServiceCollection();
        services.AddWindowsFormsBlazorWebView();
        services.AddMudServices();
        services.AddStickLockCore();

        services.AddSingleton<IDirectInputService, DirectInputService>();
        services.AddSingleton<IHardwareChangeMonitor, WmiHardwareChangeMonitor>();
        services.AddSingleton<IStartupRegistration, RegistryStartupRegistration>();
        services.AddSingleton<IFileDialogService, FileDialogService>();
        services.AddSingleton<IClipboardService, WinFormsClipboardService>();

        var serviceProvider = services.BuildServiceProvider();

        var configService = serviceProvider.GetRequiredService<IAppConfigService>();
        Task.Run(() => configService.LoadConfigAsync()).GetAwaiter().GetResult();

        var launchMinimized = args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase)
                                         || string.Equals(a, "-m", StringComparison.OrdinalIgnoreCase));

        var mainForm = new MainForm(
            serviceProvider,
            configService,
            serviceProvider.GetRequiredService<IActionMapsXmlService>(),
            serviceProvider.GetRequiredService<IUsbWatcherService>(),
            serviceProvider.GetRequiredService<IBrowserService>(),
            launchMinimized);

        Application.Run(mainForm);
    }
}
