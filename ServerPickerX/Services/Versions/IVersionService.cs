using System.Threading;
using System.Threading.Tasks;

namespace ServerPickerX.Services.Versions
{
    public enum VersionCheckStatus
    {
        Skipped,
        UpToDate,
        UpdateAvailable,
        NoReleasesFound,
        InvalidReleaseTag,
        RateLimited,
        NetworkError
    }

    public sealed record VersionCheckResult
    {
        public VersionCheckStatus Status { get; init; }
        public string CurrentVersion { get; init; } = string.Empty;
        public string LatestVersion { get; init; } = string.Empty;
        public string ReleaseUrl { get; init; } = string.Empty;
        public string Message { get; init; } = string.Empty;
    }

    public interface IVersionService
    {
        Task CheckVersionAsync();
        Task<VersionCheckResult> CheckForUpdatesAsync(bool isManual = false, CancellationToken cancellationToken = default);
    }
}
