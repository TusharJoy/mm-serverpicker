using ServerPickerX.Constants;
using ServerPickerX.Services.Localizations;
using ServerPickerX.Services.Loggers;
using ServerPickerX.Services.MessageBoxes;
using ServerPickerX.Settings;
using ServerPickerX.Views;
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Versions
{
    public sealed class SemanticVersion : IComparable<SemanticVersion>
    {
        public int Major { get; }
        public int Minor { get; }
        public int Patch { get; }
        public IReadOnlyList<string> PrereleaseIdentifiers { get; }
        public bool IsPrerelease => PrereleaseIdentifiers.Count > 0;

        public SemanticVersion(int major, int minor, int patch, IReadOnlyList<string>? prereleaseIdentifiers = null)
        {
            Major = major;
            Minor = minor;
            Patch = patch;
            PrereleaseIdentifiers = prereleaseIdentifiers ?? Array.Empty<string>();
        }

        public int CompareTo(SemanticVersion? other)
        {
            if (other is null)
            {
                return 1;
            }

            int cmp = Major.CompareTo(other.Major);
            if (cmp != 0) return cmp;
            cmp = Minor.CompareTo(other.Minor);
            if (cmp != 0) return cmp;
            cmp = Patch.CompareTo(other.Patch);
            if (cmp != 0) return cmp;

            if (!IsPrerelease && !other.IsPrerelease) return 0;
            if (!IsPrerelease) return 1;
            if (!other.IsPrerelease) return -1;

            int minCount = Math.Min(PrereleaseIdentifiers.Count, other.PrereleaseIdentifiers.Count);
            for (int i = 0; i < minCount; i++)
            {
                string left = PrereleaseIdentifiers[i];
                string right = other.PrereleaseIdentifiers[i];

                bool leftIsNum = long.TryParse(left, out long leftNum) && leftNum >= 0;
                bool rightIsNum = long.TryParse(right, out long rightNum) && rightNum >= 0;

                if (leftIsNum && rightIsNum)
                {
                    cmp = leftNum.CompareTo(rightNum);
                    if (cmp != 0) return cmp;
                }
                else if (leftIsNum != rightIsNum)
                {
                    return leftIsNum ? -1 : 1;
                }
                else
                {
                    cmp = string.Compare(left, right, StringComparison.Ordinal);
                    if (cmp != 0) return cmp;
                }
            }

            return PrereleaseIdentifiers.Count.CompareTo(other.PrereleaseIdentifiers.Count);
        }

        public override string ToString()
        {
            string core = $"{Major}.{Minor}.{Patch}";
            return IsPrerelease
                ? $"{core}-{string.Join('.', PrereleaseIdentifiers)}"
                : core;
        }
    }

    public class VersionService : IVersionService
    {
        private readonly ILoggerService _logger;
        private readonly IMessageBoxService _messageBoxService;
        private readonly ILocalizationService _localizationService;
        private readonly HttpClient _httpClient;
        private readonly JsonSetting _jsonSettings;

        public VersionService(
            ILoggerService logger,
            IMessageBoxService messageBoxService,
            ILocalizationService localizationService,
            HttpClient httpClient,
            JsonSetting jsonSettings)
        {
            _logger = logger;
            _messageBoxService = messageBoxService;
            _localizationService = localizationService;
            _httpClient = httpClient;
            _jsonSettings = jsonSettings;
        }

        public async Task CheckVersionAsync()
        {
            VersionCheckResult result = await CheckForUpdatesAsync(isManual: false);
            if (result.Status == VersionCheckStatus.UpdateAvailable)
            {
                await _messageBoxService.ShowMessageBoxWithLinkAsync(
                    _localizationService.GetLocaleValue("MessageBoxInfoTitle"),
                    _localizationService.GetLocaleValue("NewVersionDialogue"),
                    result.ReleaseUrl);
            }
        }

        public async Task<VersionCheckResult> CheckForUpdatesAsync(bool isManual = false, CancellationToken cancellationToken = default)
        {
            string currentVersion = GetCurrentAssemblyVersion();

            if (!isManual && (MainWindow.IsDebugBuild || !_jsonSettings.version_check_on_startup))
            {
                return new VersionCheckResult
                {
                    Status = VersionCheckStatus.Skipped,
                    CurrentVersion = currentVersion,
                    Message = "Startup update check skipped."
                };
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, AppMetadata.ReleasesApiUrl);
                request.Headers.UserAgent.ParseAdd(AppMetadata.UserAgent);
                request.Headers.Accept.ParseAdd("application/vnd.github+json");

                using HttpResponseMessage response = await _httpClient.SendAsync(request, cancellationToken);

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    await _logger.LogInfoAsync("Version check: no published releases found on GitHub.");
                    return new VersionCheckResult
                    {
                        Status = VersionCheckStatus.NoReleasesFound,
                        CurrentVersion = currentVersion,
                        ReleaseUrl = AppMetadata.ReleasesUrl,
                        Message = "No published releases are available yet."
                    };
                }

                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                {
                    await _logger.LogWarningAsync($"Version check rate-limited ({(int)response.StatusCode}).");
                    return new VersionCheckResult
                    {
                        Status = VersionCheckStatus.RateLimited,
                        CurrentVersion = currentVersion,
                        ReleaseUrl = AppMetadata.ReleasesUrl,
                        Message = "GitHub API rate limit reached. Try again later."
                    };
                }

                if (!response.IsSuccessStatusCode)
                {
                    await _logger.LogWarningAsync($"Version check failed with HTTP {(int)response.StatusCode}.");
                    return new VersionCheckResult
                    {
                        Status = VersionCheckStatus.NetworkError,
                        CurrentVersion = currentVersion,
                        ReleaseUrl = AppMetadata.ReleasesUrl,
                        Message = $"Unable to check updates (HTTP {(int)response.StatusCode})."
                    };
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                JsonNode? parsedNode = await JsonNode.ParseAsync(stream, cancellationToken: cancellationToken);

                if (parsedNode is not JsonArray jsonArray || jsonArray.Count == 0)
                {
                    return new VersionCheckResult
                    {
                        Status = VersionCheckStatus.NoReleasesFound,
                        CurrentVersion = currentVersion,
                        ReleaseUrl = AppMetadata.ReleasesUrl,
                        Message = "No releases published yet."
                    };
                }

                SemanticVersion currentParsed = TryParseSemVer(currentVersion, out SemanticVersion? parsedCurrent) && parsedCurrent != null
                    ? parsedCurrent
                    : new SemanticVersion(1, 0, 0);

                // Pick highest eligible non-draft release; ignore prereleases when running a stable release
                JsonObject? candidateRelease = null;
                SemanticVersion? bestCandidateVersion = null;
                foreach (JsonNode? node in jsonArray)
                {
                    if (node is not JsonObject obj)
                    {
                        continue;
                    }

                    bool isDraft = obj["draft"]?.GetValue<bool>() ?? false;
                    bool isPrerelease = obj["prerelease"]?.GetValue<bool>() ?? false;
                    if (isDraft || (isPrerelease && !currentParsed.IsPrerelease))
                    {
                        continue;
                    }

                    string? tag = obj["tag_name"]?.ToString();
                    if (!TryParseSemVer(tag, out SemanticVersion? parsedTag) || parsedTag == null)
                    {
                        continue;
                    }

                    if (bestCandidateVersion == null || parsedTag.CompareTo(bestCandidateVersion) > 0)
                    {
                        bestCandidateVersion = parsedTag;
                        candidateRelease = obj;
                    }
                }

                string? rawTag = candidateRelease?["tag_name"]?.ToString() ?? jsonArray[0]?["tag_name"]?.ToString();
                string releaseUrl = candidateRelease?["html_url"]?.ToString()
                    ?? jsonArray[0]?["html_url"]?.ToString()
                    ?? AppMetadata.ReleasesUrl;

                if (!TryParseSemVer(rawTag, out SemanticVersion? latestVersion) || latestVersion == null)
                {
                    await _logger.LogWarningAsync($"Version check encountered invalid release tag: '{rawTag ?? "null"}'.");
                    return new VersionCheckResult
                    {
                        Status = VersionCheckStatus.InvalidReleaseTag,
                        CurrentVersion = currentVersion,
                        LatestVersion = rawTag ?? string.Empty,
                        ReleaseUrl = releaseUrl,
                        Message = "Latest release tag could not be parsed."
                    };
                }

                bool latestIsPrerelease = candidateRelease?["prerelease"]?.GetValue<bool>() ?? latestVersion.IsPrerelease;
                if (!(latestIsPrerelease && !currentParsed.IsPrerelease) && latestVersion.CompareTo(currentParsed) > 0)
                {
                    return new VersionCheckResult
                    {
                        Status = VersionCheckStatus.UpdateAvailable,
                        CurrentVersion = currentVersion,
                        LatestVersion = latestVersion.ToString(),
                        ReleaseUrl = releaseUrl,
                        Message = $"Version {latestVersion} is available."
                    };
                }

                return new VersionCheckResult
                {
                    Status = VersionCheckStatus.UpToDate,
                    CurrentVersion = currentVersion,
                    LatestVersion = latestVersion.ToString(),
                    ReleaseUrl = releaseUrl,
                    Message = $"ServerPicker+ {currentVersion} is up to date."
                };
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                await _logger.LogWarningAsync($"Version check skipped due to error: {ex.Message}");
                return new VersionCheckResult
                {
                    Status = VersionCheckStatus.NetworkError,
                    CurrentVersion = currentVersion,
                    ReleaseUrl = AppMetadata.ReleasesUrl,
                    Message = "Could not reach GitHub releases (offline or network unavailable)."
                };
            }
        }

        public static bool TryParseSemVer(string? rawTag, out SemanticVersion? semanticVersion)
        {
            semanticVersion = null;
            if (string.IsNullOrWhiteSpace(rawTag))
            {
                return false;
            }

            string trimmed = rawTag.Trim();
            if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
            {
                trimmed = trimmed[1..];
            }

            int buildMetaIdx = trimmed.IndexOf('+');
            if (buildMetaIdx >= 0)
            {
                trimmed = trimmed[..buildMetaIdx];
            }

            string corePart = trimmed;
            string[] prereleaseParts = Array.Empty<string>();
            int dashIdx = trimmed.IndexOf('-');
            if (dashIdx >= 0)
            {
                corePart = trimmed[..dashIdx];
                string prereleaseRaw = trimmed[(dashIdx + 1)..];
                if (string.IsNullOrWhiteSpace(prereleaseRaw))
                {
                    return false;
                }

                prereleaseParts = prereleaseRaw.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (prereleaseParts.Length == 0)
                {
                    return false;
                }
            }

            string[] coreSegments = corePart.Split('.');
            if (coreSegments.Length is < 2 or > 3)
            {
                return false;
            }

            if (!int.TryParse(coreSegments[0], out int major) || major < 0 ||
                !int.TryParse(coreSegments[1], out int minor) || minor < 0)
            {
                return false;
            }

            int patch = 0;
            if (coreSegments.Length == 3 && (!int.TryParse(coreSegments[2], out patch) || patch < 0))
            {
                return false;
            }

            semanticVersion = new SemanticVersion(major, minor, patch, prereleaseParts);
            return true;
        }

        public static bool TryParseSemanticVersion(string? rawTag, out Version? version)
        {
            version = null;
            if (!TryParseSemVer(rawTag, out SemanticVersion? semVer) || semVer == null)
            {
                return false;
            }

            version = new Version(semVer.Major, semVer.Minor, semVer.Patch);
            return true;
        }

        public static string GetCurrentAssemblyVersion()
        {
            string? informational = typeof(VersionService).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
                .InformationalVersion;

            if (!string.IsNullOrWhiteSpace(informational) && TryParseSemVer(informational, out SemanticVersion? semVer) && semVer != null)
            {
                return semVer.ToString();
            }

            Version? version = typeof(VersionService).Assembly.GetName().Version;
            return version != null ? version.ToString(3) : "1.0.0";
        }
    }
}
