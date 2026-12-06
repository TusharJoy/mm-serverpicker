using Moq;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Services.Versions;
using ServerPickerX.Settings;
using System.Net;
using System.Net.Http;
using System.Text;
using Xunit;

namespace ServerPickerX.Tests.Services.Versions
{
    public class VersionServiceTests
    {
        private sealed class StubHttpMessageHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;

            public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
            {
                _responder = responder;
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(_responder(request));
        }

        private static VersionService CreateService(HttpMessageHandler handler, out Mock<IMessageBoxService> msgBox)
        {
            msgBox = new Mock<IMessageBoxService>();
            var logger = new Mock<ILoggerService>();
            var loc = new Mock<ILocalizationService>();
            var settings = new JsonSetting(Path.Combine(Path.GetTempPath(), $"spplus-ver-test-{Guid.NewGuid():N}.json"))
            {
                version_check_on_startup = true
            };

            return new VersionService(
                logger.Object,
                msgBox.Object,
                loc.Object,
                new HttpClient(handler),
                settings);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_NoReleases404_ReturnsNoReleasesFoundWithoutThrowing()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
            VersionService service = CreateService(handler, out var msgBox);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal(VersionCheckStatus.NoReleasesFound, result.Status);
            msgBox.Verify(m => m.ShowMessageBoxAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<MsBox.Avalonia.Enums.Icon>()), Times.Never);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_EmptyReleaseArray_ReturnsNoReleasesFound()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[]", Encoding.UTF8, "application/json")
            });
            VersionService service = CreateService(handler, out _);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal(VersionCheckStatus.NoReleasesFound, result.Status);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_InvalidTag_ReturnsInvalidReleaseTag()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"tag_name\":\"nightly-build\"}]", Encoding.UTF8, "application/json")
            });
            VersionService service = CreateService(handler, out _);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal(VersionCheckStatus.InvalidReleaseTag, result.Status);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_RateLimited_ReturnsRateLimited()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
            VersionService service = CreateService(handler, out _);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal(VersionCheckStatus.RateLimited, result.Status);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_NewerRelease_ReturnsUpdateAvailable()
        {
            var handler = new StubHttpMessageHandler(req =>
            {
                Assert.Contains("fahim-dskun/serverpicker-plus", req.RequestUri!.ToString());
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("[{\"tag_name\":\"v9.9.0\",\"html_url\":\"https://github.com/fahim-dskun/serverpicker-plus/releases/tag/v9.9.0\"}]", Encoding.UTF8, "application/json")
                };
            });
            VersionService service = CreateService(handler, out _);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal(VersionCheckStatus.UpdateAvailable, result.Status);
            Assert.Equal("9.9.0", result.LatestVersion);
        }

        [Fact]
        public void TryParseSemVer_PrereleaseOrdering_FollowsSemVer2()
        {
            Assert.True(VersionService.TryParseSemVer("v0.1.0-alpha.1", out SemanticVersion? a1));
            Assert.True(VersionService.TryParseSemVer("0.1.0-alpha.2", out SemanticVersion? a2));
            Assert.True(VersionService.TryParseSemVer("0.1.0-alpha.10", out SemanticVersion? a10));
            Assert.True(VersionService.TryParseSemVer("0.1.0-beta.1", out SemanticVersion? b1));
            Assert.True(VersionService.TryParseSemVer("0.1.0", out SemanticVersion? rel));

            Assert.True(a1!.CompareTo(a2) < 0);
            Assert.True(a2!.CompareTo(a10) < 0);
            Assert.True(a10!.CompareTo(b1) < 0);
            Assert.True(b1!.CompareTo(rel) < 0);
            Assert.Equal("0.1.0-alpha.1", a1.ToString());
        }

        [Fact]
        public async Task CheckForUpdatesAsync_NewerBetaOrStableRelease_ReturnsUpdateAvailable()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"tag_name\":\"v1.0.0-beta.2\",\"prerelease\":true,\"html_url\":\"https://github.com/fahim-dskun/serverpicker-plus/releases/tag/v1.0.0-beta.2\"}]", Encoding.UTF8, "application/json")
            });
            VersionService service = CreateService(handler, out _);

            VersionCheckResult betaResult = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal("1.0.0-beta.1", betaResult.CurrentVersion);
            Assert.Equal(VersionCheckStatus.UpdateAvailable, betaResult.Status);
            Assert.Equal("1.0.0-beta.2", betaResult.LatestVersion);

            var stableHandler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"tag_name\":\"v1.0.0\",\"prerelease\":false,\"html_url\":\"https://github.com/fahim-dskun/serverpicker-plus/releases/tag/v1.0.0\"}]", Encoding.UTF8, "application/json")
            });
            VersionService stableService = CreateService(stableHandler, out _);

            VersionCheckResult stableResult = await stableService.CheckForUpdatesAsync(isManual: true);
            Assert.Equal("1.0.0-beta.1", stableResult.CurrentVersion);
            Assert.Equal(VersionCheckStatus.UpdateAvailable, stableResult.Status);
            Assert.Equal("1.0.0", stableResult.LatestVersion);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_SameBetaRelease_ReturnsUpToDate()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"tag_name\":\"v1.0.0-beta.1\",\"prerelease\":true,\"html_url\":\"https://github.com/fahim-dskun/serverpicker-plus/releases/tag/v1.0.0-beta.1\"}]", Encoding.UTF8, "application/json")
            });
            VersionService service = CreateService(handler, out _);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal("1.0.0-beta.1", result.CurrentVersion);
            Assert.Equal(VersionCheckStatus.UpToDate, result.Status);
            Assert.Equal("1.0.0-beta.1", result.LatestVersion);
        }

        [Fact]
        public async Task CheckForUpdatesAsync_OlderPrerelease_DoesNotDowngradeBeta()
        {
            var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("[{\"tag_name\":\"v0.1.0-alpha.1\",\"prerelease\":true}]", Encoding.UTF8, "application/json")
            });
            VersionService service = CreateService(handler, out _);

            VersionCheckResult result = await service.CheckForUpdatesAsync(isManual: true);

            Assert.Equal("1.0.0-beta.1", result.CurrentVersion);
            Assert.Equal(VersionCheckStatus.UpToDate, result.Status);
        }
    }
}
