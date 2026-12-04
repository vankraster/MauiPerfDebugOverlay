using System.Text.Json;

namespace MauiPerfDebugOverlay.Services
{
    /// <summary>
    /// Checks NuGet for a newer release of PerformanceDebugOverlay on the same major line
    /// as the running library (net8 → 1.x, net9 → 2.x, net10 → 3.x).
    /// </summary>
    public class VersionChecker
    {
        private const string NugetUrl = "https://api.nuget.org/v3-flatcontainer/performancedebugoverlay/index.json";

        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(10) };
        private static readonly object _gate = new();
        private static Task? _checkTask;

        /// <summary>
        /// Message to display when a newer version exists; empty otherwise.
        /// </summary>
        public static string NewVersionLabelText { get; private set; } = string.Empty;

        /// <summary>
        /// Raised (on a background thread) with the display message once a newer version is found.
        /// </summary>
        public static event Action<string>? NewVersionAvailable;

        /// <summary>
        /// The version of the running library, or null if it cannot be determined.
        /// </summary>
        public static Version? CurrentVersion => typeof(VersionChecker).Assembly.GetName().Version;

        /// <summary>
        /// Runs the update check once per process; later calls return the same task.
        /// Never throws.
        /// </summary>
        internal static Task CheckForUpdatesAsync()
        {
            lock (_gate)
                return _checkTask ??= Task.Run(CheckForUpdatesCoreAsync);
        }

        private static async Task CheckForUpdatesCoreAsync()
        {
            var current = CurrentVersion;
            if (current is null)
                return;

            var latest = await GetLatestNugetVersionForMajorAsync(current.Major).ConfigureAwait(false);
            if (!IsNewerVersionAvailable(current.ToString(), latest))
                return;

            NewVersionLabelText = $"New version {latest} available on NuGet!";
            NewVersionAvailable?.Invoke(NewVersionLabelText);
        }

        /// <summary>
        /// Returns the highest stable version published for <paramref name="major"/>, or null if
        /// none exists or NuGet cannot be reached.
        /// </summary>
        public static async Task<string?> GetLatestNugetVersionForMajorAsync(int major, CancellationToken cancellationToken = default)
        {
            try
            {
                using var stream = await _httpClient.GetStreamAsync(NugetUrl, cancellationToken).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

                if (!doc.RootElement.TryGetProperty("versions", out var versions))
                    return null;

                // Version.TryParse rejects pre-release tags (e.g. "3.1.0-beta"), so only stable releases count.
                return versions.EnumerateArray()
                               .Select(v => Version.TryParse(v.GetString(), out var ver) ? ver : null)
                               .Where(v => v is not null && v.Major == major)
                               .Max()
                               ?.ToString();
            }
            catch
            {
                // Offline, timeout, NuGet down, malformed JSON: the check is best-effort.
                return null;
            }
        }

        /// <summary>
        /// Synchronous wrapper kept for compatibility; prefer <see cref="GetLatestNugetVersionForMajorAsync"/>.
        /// </summary>
        public static string? GetLatestNugetVersionForMajor(int major) =>
            GetLatestNugetVersionForMajorAsync(major).GetAwaiter().GetResult();

        public static bool IsNewerVersionAvailable(string currentVersion, string? latestVersion)
        {
            if (!Version.TryParse(currentVersion, out var current) ||
                !Version.TryParse(latestVersion, out var latest))
                return false;

            return Normalize(latest) > Normalize(current);
        }

        // Treat missing components as 0 so "3.0.0" and "3.0.0.0" compare equal
        // (System.Version uses -1 for missing build/revision).
        private static Version Normalize(Version v) =>
            new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
    }
}
