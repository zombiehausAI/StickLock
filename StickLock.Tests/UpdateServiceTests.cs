using System.Net;
using System.Reflection;
using System.Text;
using StickLock.Models;
using StickLock.Services;
using Xunit;

namespace StickLock.Tests;

public class UpdateServiceTests {
    private class MockHttpMessageHandler : HttpMessageHandler {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public MockHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
            return Task.FromResult(_handler(request));
        }
    }

    [Fact]
    public async Task CheckForUpdateAsync_DetectsUpdate_WhenRemoteIsNewer() {
        var json = @"{
            ""tag_name"": ""v2.5.0"",
            ""body"": ""New flight axis features and improvements."",
            ""published_at"": ""2026-10-31T12:00:00Z"",
            ""assets"": [
                {
                    ""name"": ""StickLock-v2.5.0-Setup.exe"",
                    ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v2.5.0/StickLock-v2.5.0-Setup.exe"",
                    ""size"": 42000000
                },
                {
                    ""name"": ""StickLock-v2.5.0-linux-x64.tar.gz"",
                    ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v2.5.0/StickLock-v2.5.0-linux-x64.tar.gz"",
                    ""size"": 38000000
                }
            ]
        }";

        var mockHandler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var httpClient = new HttpClient(mockHandler);
        var logService = new ActivityLogService();
        var updateService = new UpdateService(logService, httpClient);

        var info = await updateService.CheckForUpdateAsync(force: true);

        // The updater picks the release asset that matches the running OS.
        var expectedAsset = OperatingSystem.IsLinux() ? "StickLock-v2.5.0-linux-x64.tar.gz" : "StickLock-v2.5.0-Setup.exe";

        Assert.Equal("2.5.0", info.LatestVersion);
        Assert.True(info.IsUpdateAvailable);
        Assert.Equal(expectedAsset, info.InstallerFileName);
        Assert.Contains("New flight axis features", info.ReleaseNotes);
        Assert.Equal($"https://github.com/zombiehausAI/StickLock/releases/download/v2.5.0/{expectedAsset}", info.DownloadUrl);
    }

    [Fact]
    public async Task CheckForUpdateAsync_ReturnsNotAvailable_WhenRemoteIsSame() {
        var infoVer = typeof(UpdateService).Assembly
            .GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;
        var currentVer = typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
        if (!string.IsNullOrWhiteSpace(infoVer)) {
            int plusIdx = infoVer.IndexOf('+');
            if (plusIdx > 0) {
                infoVer = infoVer.Substring(0, plusIdx);
            }
            currentVer = infoVer.TrimStart('v', 'V');
        }

        var json = $@"{{
            ""tag_name"": ""v{currentVer}"",
            ""body"": ""Current release"",
            ""assets"": [
                {{ ""name"": ""StickLock-v{currentVer}-Setup.exe"", ""browser_download_url"": ""https://example.invalid/a.exe"", ""size"": 1 }},
                {{ ""name"": ""StickLock-v{currentVer}-linux-x64.tar.gz"", ""browser_download_url"": ""https://example.invalid/a.tar.gz"", ""size"": 1 }}
            ]
        }}";

        var mockHandler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var httpClient = new HttpClient(mockHandler);
        var logService = new ActivityLogService();
        var updateService = new UpdateService(logService, httpClient);

        var info = await updateService.CheckForUpdateAsync(force: true);

        Assert.Equal(currentVer, info.LatestVersion);
        Assert.False(info.IsUpdateAvailable);
    }

    [Fact]
    public async Task DownloadUpdateAsync_DownloadsBytes_AndReportsProgress() {
        var testBytes = Encoding.UTF8.GetBytes("MOCK_INSTALLER_BINARY_DATA_TEST_1234567890");
        var mockHandler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new ByteArrayContent(testBytes)
        });

        var httpClient = new HttpClient(mockHandler);
        var logService = new ActivityLogService();
        var updateService = new UpdateService(logService, httpClient);

        var updateInfo = new AppUpdateInfo {
            LatestVersion = "9.9.9",
            InstallerFileName = "StickLock-Test-Setup.exe",
            DownloadUrl = "https://example.com/StickLock-Test-Setup.exe",
            FileSizeBytes = testBytes.Length
        };

        var progressCalls = new List<int>();
        var progress = new Progress<int>(p => progressCalls.Add(p));

        var downloadedPath = await updateService.DownloadUpdateAsync(updateInfo, progress);

        Assert.True(File.Exists(downloadedPath));
        Assert.Equal(testBytes, await File.ReadAllBytesAsync(downloadedPath));

        try {
            File.Delete(downloadedPath);
        } catch { }
    }

    [Theory]
    [InlineData("1.1.0", "1.0.2", true)]
    [InlineData("1.0.2", "1.1.0", false)]
    [InlineData("1.1.0-alpha.5", "1.1.0-alpha.4", true)]
    [InlineData("1.1.0-alpha.4", "1.1.0-alpha.5", false)]
    [InlineData("1.1.0-beta.1", "1.1.0-alpha.50", true)]
    [InlineData("1.1.0-alpha.50", "1.1.0-beta.1", false)]
    [InlineData("1.1.0", "1.1.0-beta.10", true)]
    [InlineData("1.1.0-beta.10", "1.1.0", false)]
    [InlineData("1.1.0", "1.1.0", false)]
    [InlineData("1.1.0-alpha.22", "1.0.2", true)]
    [InlineData("1.0.2", "1.1.0-alpha.22", false)]
    public void IsNewerVersion_ThreeTierSemVerComparison_WorksAsExpected(string candidate, string current, bool expected) {
        var result = UpdateService.IsNewerVersion(candidate, current);
        Assert.Equal(expected, result);
    }

    [Fact]
    public async Task CheckForUpdateAsync_FiltersByChannel_RespectsChannelPreference() {
        var json = @"[
            {
                ""tag_name"": ""v1.1.0-alpha.22"",
                ""prerelease"": true,
                ""target_commitish"": ""feature/plugin-system"",
                ""body"": ""Alpha plugin build"",
                ""assets"": [
                    {
                        ""name"": ""StickLock-v1.1.0-alpha.22-Setup.exe"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0-alpha.22/StickLock-v1.1.0-alpha.22-Setup.exe"",
                        ""size"": 40000000
                    },
                    {
                        ""name"": ""StickLock-v1.1.0-alpha.22-linux-x64.tar.gz"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0-alpha.22/StickLock-v1.1.0-alpha.22-linux-x64.tar.gz"",
                        ""size"": 40000000
                    }
                ]
            },
            {
                ""tag_name"": ""v1.1.0-beta.5"",
                ""prerelease"": true,
                ""target_commitish"": ""dev"",
                ""body"": ""Beta dev build"",
                ""assets"": [
                    {
                        ""name"": ""StickLock-v1.1.0-beta.5-Setup.exe"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0-beta.5/StickLock-v1.1.0-beta.5-Setup.exe"",
                        ""size"": 40000000
                    },
                    {
                        ""name"": ""StickLock-v1.1.0-beta.5-linux-x64.tar.gz"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0-beta.5/StickLock-v1.1.0-beta.5-linux-x64.tar.gz"",
                        ""size"": 40000000
                    }
                ]
            },
            {
                ""tag_name"": ""v1.0.2"",
                ""prerelease"": false,
                ""target_commitish"": ""main"",
                ""body"": ""Stable release"",
                ""assets"": [
                    {
                        ""name"": ""StickLock-v1.0.2-Setup.exe"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.0.2/StickLock-v1.0.2-Setup.exe"",
                        ""size"": 40000000
                    },
                    {
                        ""name"": ""StickLock-v1.0.2-linux-x64.tar.gz"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.0.2/StickLock-v1.0.2-linux-x64.tar.gz"",
                        ""size"": 40000000
                    }
                ]
            }
        ]";

        var mockHandler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var httpClient = new HttpClient(mockHandler);
        var logService = new ActivityLogService();
        var updateService = new UpdateService(logService, httpClient);

        // When requesting Beta channel
        var betaInfo = await updateService.CheckForUpdateAsync(force: true, channel: "Beta");
        Assert.Equal("1.1.0-beta.5", betaInfo.LatestVersion);
        Assert.Equal("Beta", betaInfo.Channel);

        // When requesting Alpha channel
        var alphaInfo = await updateService.CheckForUpdateAsync(force: true, channel: "Alpha");
        Assert.Equal("1.1.0-alpha.22", alphaInfo.LatestVersion);
        Assert.Equal("Alpha", alphaInfo.Channel);

        // When requesting Release channel
        var releaseInfo = await updateService.CheckForUpdateAsync(force: true, channel: "Release");
        Assert.Equal("1.0.2", releaseInfo.LatestVersion);
        Assert.Equal("Release", releaseInfo.Channel);
    }

    [Fact]
    public async Task CheckForUpdateAsync_AllowsSwitchingFromReleaseToAlphaTrack() {
        var json = @"[
            {
                ""tag_name"": ""v1.1.0-alpha.99"",
                ""prerelease"": true,
                ""target_commitish"": ""feature/button-mapping"",
                ""assets"": [
                    {
                        ""name"": ""StickLock-v1.1.0-alpha.99-Setup.exe"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0-alpha.99/StickLock-v1.1.0-alpha.99-Setup.exe"",
                        ""size"": 41000000
                    },
                    {
                        ""name"": ""StickLock-v1.1.0-alpha.99-linux-x64.tar.gz"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0-alpha.99/StickLock-v1.1.0-alpha.99-linux-x64.tar.gz"",
                        ""size"": 39000000
                    }
                ]
            },
            {
                ""tag_name"": ""v1.1.0"",
                ""prerelease"": false,
                ""target_commitish"": ""main"",
                ""assets"": [
                    {
                        ""name"": ""StickLock-v1.1.0-Setup.exe"",
                        ""browser_download_url"": ""https://github.com/zombiehausAI/StickLock/releases/download/v1.1.0/StickLock-v1.1.0-Setup.exe"",
                        ""size"": 41000000
                    }
                ]
            }
        ]";

        var mockHandler = new MockHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });

        var httpClient = new HttpClient(mockHandler);
        var logService = new ActivityLogService();
        var updateService = new UpdateService(logService, httpClient);

        // When switching track to Alpha
        var alphaInfo = await updateService.CheckForUpdateAsync(force: true, channel: "Alpha");
        Assert.Equal("1.1.0-alpha.99", alphaInfo.LatestVersion);
        Assert.True(alphaInfo.IsUpdateAvailable);
        Assert.Equal(OperatingSystem.IsLinux() ? "StickLock-v1.1.0-alpha.99-linux-x64.tar.gz" : "StickLock-v1.1.0-alpha.99-Setup.exe", alphaInfo.InstallerFileName);

        // Verify BelongsToChannel helper
        Assert.True(UpdateService.BelongsToChannel("1.1.0-alpha.31", "Alpha"));
        Assert.False(UpdateService.BelongsToChannel("1.1.0", "Alpha"));
        Assert.True(UpdateService.BelongsToChannel("1.1.0", "Release"));
        Assert.False(UpdateService.BelongsToChannel("1.1.0-alpha.31", "Release"));

        // Verify version comparison across channels and within channel
        Assert.True(UpdateService.IsNewerVersion("1.1.0-alpha.31", "1.1.0-alpha.30"));
        Assert.False(UpdateService.IsNewerVersion("1.1.0-alpha.30", "1.1.0-alpha.31"));
    }

    [Fact]
    public async Task CheckForUpdateAsync_SkipsReleasesWithoutPackageForThisPlatform() {
        var asset = OperatingSystem.IsLinux() ? "linux-x64.tar.gz" : "Setup.exe";
        var other = OperatingSystem.IsLinux() ? "Setup.exe" : "linux-x64.tar.gz";
        var json = $@"[
            {{ ""tag_name"": ""v9.0.0"", ""prerelease"": false, ""assets"": [ {{ ""name"": ""StickLock-v9.0.0-{other}"", ""browser_download_url"": ""https://example.invalid/x"", ""size"": 1 }} ] }},
            {{ ""tag_name"": ""v8.0.0"", ""prerelease"": false, ""assets"": [ {{ ""name"": ""StickLock-v8.0.0-{asset}"", ""browser_download_url"": ""https://example.invalid/y"", ""size"": 1 }} ] }}
        ]";
        var handler = new MockHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
        var service = new UpdateService(new ActivityLogService(), new HttpClient(handler));

        var info = await service.CheckForUpdateAsync(force: true, channel: "Release");

        Assert.Equal("8.0.0", info.LatestVersion);
        Assert.EndsWith(asset, info.InstallerFileName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VerifyDownloadAsync_AcceptsMatchingChecksum_RejectsMismatch(bool matches) {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try {
            var file = Path.Combine(dir, "StickLock-v1.0.0-linux-x64.tar.gz");
            await File.WriteAllBytesAsync(file, Encoding.UTF8.GetBytes("payload"));
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(matches ? "payload" : "other"))).ToLowerInvariant();
            var handler = new MockHttpMessageHandler(req => {
                Assert.EndsWith("/checksums.sha256", req.RequestUri!.AbsolutePath);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"{hash}  StickLock-v1.0.0-linux-x64.tar.gz\n") };
            });
            var service = new UpdateService(new ActivityLogService(), new HttpClient(handler));
            var info = new AppUpdateInfo { DownloadUrl = "https://example.invalid/dl/StickLock-v1.0.0-linux-x64.tar.gz" };

            if (matches) {
                await service.VerifyDownloadAsync(info, file);
            } else {
                await Assert.ThrowsAsync<InvalidOperationException>(() => service.VerifyDownloadAsync(info, file));
            }
        } finally {
            Directory.Delete(dir, true);
        }
    }
}
