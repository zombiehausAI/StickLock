using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MudBlazor.Services;
using StickLock.Components;
using StickLock.Services;

namespace StickLock;

static class Program {
    private const int DefaultPort = 47821;

    static async Task<int> Main(string[] args) {
        Directory.SetCurrentDirectory(AppContext.BaseDirectory);

        bool Flag(params string[] names) => args.Any(a => names.Any(n => string.Equals(a, n, StringComparison.OrdinalIgnoreCase)));
        var minimized = Flag("--minimized", "-m");
        var noTray = Flag("--no-tray");
        var noWindow = Flag("--no-window");

        var port = int.TryParse(Environment.GetEnvironmentVariable("STICKLOCK_PORT"), out var envPort) ? envPort : DefaultPort;
        var url = $"http://127.0.0.1:{port}";

        // Single instance: if one is already serving, just show its window.
        if (await IsStickLockRunningAsync(url)) {
            if (!minimized && !noWindow) {
                new AppWindow(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".sticklock", "browser-profile"),
                    new BrowserService()).Open(url);
            }
            return 0;
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.WebHost.UseUrls(url);
        builder.WebHost.UseStaticWebAssets();

        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddMudServices();
        builder.Services.AddStickLockCore();

        builder.Services.AddSingleton<IDirectInputService, EvdevInputService>();
        builder.Services.AddSingleton<IHardwareChangeMonitor, InotifyHardwareChangeMonitor>();
        builder.Services.AddSingleton<IStartupRegistration, LinuxStartupRegistration>();
        builder.Services.AddSingleton<IFileDialogService, LinuxFileDialogService>();
        builder.Services.AddSingleton<IClipboardService, LinuxClipboardService>();

        builder.Services.AddSingleton<CircuitTracker>();
        builder.Services.AddSingleton<CircuitHandler>(sp => sp.GetRequiredService<CircuitTracker>());
        builder.Services.AddSingleton(new LinuxLaunchOptions(url, minimized, noTray, noWindow));
        builder.Services.AddHostedService<LinuxShell>();

        var app = builder.Build();

        // The server only listens on loopback, but also reject foreign Host headers (DNS-rebinding defence).
        app.Use(async (ctx, next) => {
            var host = ctx.Request.Host.Host;
            if (host != "127.0.0.1" && host != "localhost" && host != "[::1]") {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }
            await next();
        });

        app.UseStaticFiles();
        app.UseAntiforgery();
        app.MapRazorComponents<LinuxRoot>().AddInteractiveServerRenderMode();

        var configService = app.Services.GetRequiredService<IAppConfigService>();
        await configService.LoadConfigAsync();
        WinePrefixLocator.PreferredPrefix = configService.Config.WinePrefixPath;

        try {
            await app.RunAsync();
        } catch (IOException ex) when (ex.InnerException is System.Net.Sockets.SocketException) {
            Console.Error.WriteLine($"StickLock could not listen on {url}: {ex.Message}. Set STICKLOCK_PORT to use another port.");
            return 1;
        }

        return 0;
    }

    private static async Task<bool> IsStickLockRunningAsync(string url) {
        try {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1.5) };
            var html = await http.GetStringAsync(url);
            return html.Contains("StickLock", StringComparison.Ordinal);
        } catch {
            return false;
        }
    }
}
