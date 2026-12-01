using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace MyTelU_Launcher.Services;

public sealed record AppUpdateResult(Version CurrentVersion, Version? LatestVersion, Uri ReleaseUri, string? ErrorMessage = null)
{
    public bool HasUpdate => LatestVersion != null && AppUpdateService.Normalize(LatestVersion) > AppUpdateService.Normalize(CurrentVersion);
    public bool Succeeded => ErrorMessage == null;
}

public static class AppUpdateService
{
    internal const string ApiUrl = "https://api.github.com/repos/GID0317/MyTel-U_WinUI3/releases/latest";
    public static Uri ReleasesUri { get; } = new("https://github.com/GID0317/MyTel-U_WinUI3/releases");
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static Task<AppUpdateResult> CheckForUpdatesAsync(Version currentVersion, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return InternetConnection.IsAvailable
            ? CheckForUpdatesAsync(Client, currentVersion, ct)
            : Task.FromResult(new AppUpdateResult(currentVersion, null, ReleasesUri,
                "You're offline. Connect to the internet to check for updates."));
    }

    internal static async Task<AppUpdateResult> CheckForUpdatesAsync(HttpClient http, Version currentVersion, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var request = new HttpRequestMessage(HttpMethod.Get, ApiUrl);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("MyTelU-Launcher", FormatVersion(currentVersion)));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.Add("X-GitHub-Api-Version", "2026-03-10");
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new(currentVersion, null, ReleasesUri);
            if (response.StatusCode == HttpStatusCode.TooManyRequests
                || response.StatusCode == HttpStatusCode.Forbidden
                && response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining) && remaining.Contains("0"))
                return new(currentVersion, null, ReleasesUri, "GitHub is temporarily limiting update checks. Try again later.");
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(2 * 1024 * 1024, timeout.Token);
            using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
            return SelectRelease(document.RootElement, currentVersion);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
            or OperationCanceledException or InvalidDataException)
        {
            return new(currentVersion, null, ReleasesUri,
                ex is InvalidDataException or JsonException ? "GitHub returned invalid release information. Try again later."
                : ex is OperationCanceledException ? "The update check timed out. Try again."
                : "Couldn't check GitHub for updates. Check your connection and try again.");
        }
    }

    internal static AppUpdateResult SelectRelease(JsonElement release, Version currentVersion)
    {
        if (release.ValueKind != JsonValueKind.Object
            || !release.TryGetProperty("draft", out var draft) || draft.ValueKind is not (JsonValueKind.True or JsonValueKind.False)
            || !release.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new InvalidDataException("GitHub did not return a release.");
        if (draft.GetBoolean() || prerelease.GetBoolean()) return new(currentVersion, null, ReleasesUri);
        if (!release.TryGetProperty("tag_name", out var tagValue) || tagValue.ValueKind != JsonValueKind.String)
            throw new InvalidDataException("The release tag is missing.");
        string tag = tagValue.GetString() ?? string.Empty;
        string versionText = tag.StartsWith('v') || tag.StartsWith('V') ? tag[1..] : tag;
        if (versionText.Length > 128 || versionText.Count(c => c == '.') is not (2 or 3)
            || versionText.Any(c => !char.IsAsciiDigit(c) && c != '.')
            || !Version.TryParse(versionText, out var version))
            throw new InvalidDataException("The release tag is not a stable version.");
        return new(currentVersion, Normalize(version), new Uri(ReleasesUri + "/tag/" + Uri.EscapeDataString(tag)));
    }

    internal static Version Normalize(Version version)
        => new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));

    public static string FormatVersion(Version version) => version.Revision > 0
        ? $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}.{version.Revision}"
        : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
}
