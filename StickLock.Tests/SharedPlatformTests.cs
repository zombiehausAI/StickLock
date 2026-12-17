using StickLock.Services;

namespace StickLock.Tests;

public class SharedPlatformTests : IDisposable {
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"sticklock_shared_{Guid.NewGuid():N}");

    public SharedPlatformTests() {
        Directory.CreateDirectory(_root);
    }

    public void Dispose() {
        try {
            Directory.Delete(_root, true);
        } catch { }
    }

    [Fact]
    public void WinePrefixLocator_FindsPrefixesAndTranslatesWindowsPaths() {
        if (!OperatingSystem.IsLinux()) {
            return;
        }

        var home = Path.Combine(_root, "home");
        var prefix = Path.Combine(home, "Games", "star-citizen");
        Directory.CreateDirectory(Path.Combine(prefix, "drive_c", "windows"));
        Directory.CreateDirectory(Path.Combine(prefix, "drive_c", "users", "wineuser", "AppData", "Local", "Foo"));
        File.WriteAllText(Path.Combine(prefix, "system.reg"), "");
        // A directory that merely looks similar must not be detected.
        Directory.CreateDirectory(Path.Combine(home, "Games", "not-a-prefix", "docs"));

        var prefixes = WinePrefixLocator.FindPrefixes(home);
        Assert.Contains(prefix, prefixes);
        Assert.DoesNotContain(Path.Combine(home, "Games", "not-a-prefix"), prefixes);

        var users = WinePrefixLocator.GetPrefixUserDirs(prefix);
        Assert.Contains(users, u => u.EndsWith("wineuser"));
    }

    [Theory]
    [InlineData("StarCitizen", "StarCitizen")]
    [InlineData("StarCitizen.exe", "StarCitizen")]
    public void GameProcess_DoesNotFindAbsentProcess(string name, string _) {
        Assert.False(GameProcess.IsRunning(name + "_definitely_not_running"));
    }

    [Fact]
    public void GameProcess_IgnoresEmptyName() {
        Assert.False(GameProcess.IsRunning(""));
        Assert.False(GameProcess.IsRunning(null));
    }

    [Fact]
    public void WinePrefixLocator_ExpandPath_PassesThroughNativeLinuxPaths() {
        if (!OperatingSystem.IsLinux()) {
            return;
        }

        Assert.Equal("/opt/game/config", WinePrefixLocator.ExpandPath("/opt/game/config"));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"),
            WinePrefixLocator.ExpandPath("~/.config"));
    }
}
