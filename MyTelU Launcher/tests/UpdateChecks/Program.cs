using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using MyTelU_Launcher.Services;

int checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
    checks++;
    Console.WriteLine("PASS " + message);
}

static string Release(string tag, bool draft = false, bool prerelease = false) => JsonSerializer.Serialize(new
{
    tag_name = tag, draft, prerelease, html_url = "https://untrusted.example/install.exe"
});
static HttpResponseMessage Reply(string body, HttpStatusCode status = HttpStatusCode.OK)
    => new(status) { Content = new StringContent(body) };

var current = new Version(4, 3, 0, 0);
foreach (var (tag, version, available) in new (string, Version, bool)[]
{
    ("v4.4.0", current, true), ("V4.4.0", current, true), ("4.4.0", current, true),
    ("v4.3.0", current, false), ("4.3.0.0", new(4, 3, 0), false),
    ("v4.2.9", current, false), ("v4.10.0", new(4, 9, 99), true),
    ("v4.3.0.1", current, true), ("v4.3.0", new(4, 3, 0, 1), false),
    ("v5.0.0", new(4, 99, 99, 99), true)
})
{
    using var document = JsonDocument.Parse(Release(tag));
    var result = AppUpdateService.SelectRelease(document.RootElement, version);
    Check(result.Succeeded && result.HasUpdate == available, "Stable release " + tag + " compares correctly against " + version);
    Check(result.ReleaseUri.AbsoluteUri == AppUpdateService.ReleasesUri + "/tag/" + tag,
        "Release links stay on the official repository, ignoring arbitrary html_url values");
}
foreach (var flags in new[] { (true, false), (false, true), (true, true) })
{
    using var document = JsonDocument.Parse(Release("v99.0.0", flags.Item1, flags.Item2));
    var result = AppUpdateService.SelectRelease(document.RootElement, current);
    Check(result.Succeeded && !result.HasUpdate && result.LatestVersion == null, "Drafts and prereleases are not offered as stable updates");
}
Check(AppUpdateService.FormatVersion(new(4, 3, 0, 0)) == "4.3.0" && AppUpdateService.FormatVersion(new(4, 3, 0, 1)) == "4.3.0.1",
    "Displayed versions come from the running app and retain nonzero MSIX revisions");

var valid = new FixtureHandler((request, _) =>
{
    Check(request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == AppUpdateService.ApiUrl,
        "Checks make a read-only request to the latest GitHub release endpoint");
    Check(request.Headers.UserAgent.ToString() == "MyTelU-Launcher/4.3.0", "User agent uses the supplied app version without a manual version constant");
    Check(request.Headers.Accept.ToString() == "application/vnd.github+json"
        && request.Headers.GetValues("X-GitHub-Api-Version").Single() == "2026-03-10", "Requests use the documented GitHub API headers");
    Check(request.Headers.Authorization == null, "Public update checks do not require or transmit an account token");
    return Task.FromResult(Reply(Release("v4.4.0")));
});
using (var http = new HttpClient(valid))
{
    var result = await AppUpdateService.CheckForUpdatesAsync(http, current, default);
    Check(result.Succeeded && result.HasUpdate && result.LatestVersion == new Version(4, 4, 0, 0), "A published newer release enables the update result");
}
Check(valid.Count == 1, "One check performs one request without the old delay, version file or emergency flag");

foreach (string body in new[]
{
    "not JSON", "[]", "{}", "{\"tag_name\":\"v4.4.0\",\"draft\":false}",
    Release(""), Release("4.4"), Release("vv4.4.0"), Release("v4.4.0-beta"),
    Release("v4.4.0/../../other"), Release("4.4.0?url=other"), Release("+4.4.0"),
    Release("4.4.-1"), Release("4.4.0.0.1"), Release(new string('1', 129)), Release("999999999999999999999.0.0")
})
{
    using var http = new HttpClient(new FixtureHandler((_, _) => Task.FromResult(Reply(body))));
    var result = await AppUpdateService.CheckForUpdatesAsync(http, current, default);
    Check(!result.Succeeded && !result.HasUpdate && result.LatestVersion == null, "Malformed release data is an error, never an up-to-date result");
}
using (var http = new HttpClient(new FixtureHandler((_, _) => Task.FromResult(Reply("", HttpStatusCode.NotFound)))))
{
    var result = await AppUpdateService.CheckForUpdatesAsync(http, current, default);
    Check(result.Succeeded && !result.HasUpdate && result.LatestVersion == null, "No published release is distinct from up-to-date and connection errors");
}
foreach (var status in new[] { HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.InternalServerError })
{
    var handler = new FixtureHandler((_, _) =>
    {
        var response = Reply("", status);
        if (status == HttpStatusCode.Forbidden) response.Headers.Add("X-RateLimit-Remaining", "0");
        return Task.FromResult(response);
    });
    using var http = new HttpClient(handler);
    var result = await AppUpdateService.CheckForUpdatesAsync(http, current, default);
    Check(!result.Succeeded && !result.HasUpdate && handler.Count == 1, "GitHub HTTP " + (int)status + " fails visibly without retries");
    if (status != HttpStatusCode.InternalServerError)
        Check(result.ErrorMessage?.Contains("limiting", StringComparison.Ordinal) == true, "GitHub rate limits have a specific retry-later message");
}
foreach (Exception exception in new Exception[] { new HttpRequestException("Synthetic offline"), new TaskCanceledException("Synthetic timeout") })
{
    using var http = new HttpClient(new FixtureHandler((_, _) => Task.FromException<HttpResponseMessage>(exception)));
    var result = await AppUpdateService.CheckForUpdatesAsync(http, current, default);
    Check(!result.Succeeded && !result.HasUpdate, "Network failure or timeout never reports the app is up to date");
}
using (var http = new HttpClient(new FixtureHandler((_, _) => Task.FromResult(Reply(new string('x', 2 * 1024 * 1024 + 1))))))
{
    var result = await AppUpdateService.CheckForUpdatesAsync(http, current, default);
    Check(!result.Succeeded, "Oversized responses are rejected before JSON parsing");
}
using (var cancellation = new CancellationTokenSource())
using (var http = new HttpClient(new FixtureHandler(async (_, ct) =>
{
    cancellation.Cancel();
    await Task.Delay(10000, ct);
    return Reply(Release("v4.4.0"));
})))
{
    try
    {
        await AppUpdateService.CheckForUpdatesAsync(http, current, cancellation.Token);
        Check(false, "Caller cancellation propagates");
    }
    catch (OperationCanceledException) { Check(true, "Caller cancellation propagates"); }
}

var settings = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "SettingsPage.xaml"));
XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
Check(settings.Descendants().Any(e => (string?)e.Attribute(x + "Name") == "UpdateCheckProgress"), "Manual check has a native progress indicator");
Check(settings.Descendants().Any(e => (string?)e.Attribute(x + "Name") == "UpdateReleaseButton"
    && e.Name.LocalName == "HyperlinkButton"), "Settings provides its own release link when the startup banner is dismissed");
var shell = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "ShellPage.xaml"));
var banner = shell.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "UpdateAvailableInfoBar");
Check((string?)banner.Attribute("Message") == "{x:Bind ViewModel.UpdateMessage, Mode=OneWay}", "Update banner displays the detected release version");
Check((string?)banner.Attribute("IsOpen") == "{x:Bind ViewModel.IsUpdateAvailable, Mode=TwoWay}", "Dismissing the banner updates its state so a later check can reopen it");
Check(banner.Descendants().Any(e => (string?)e.Attribute("Content") == "View release"), "Update action opens the release rather than claiming to install automatically");
Console.WriteLine($"Verified {checks} update checks with mocked HTTP and no user-settings changes.");

if (args.Contains("--live", StringComparer.Ordinal))
{
    using var http = new HttpClient();
    var live = await AppUpdateService.CheckForUpdatesAsync(http, new Version(4, 2, 0, 0), default);
    Check(live.Succeeded && live.LatestVersion != null, "Live GitHub release can be read using the production update client");
    Console.WriteLine($"LIVE latest={live.LatestVersion}; older-client-update={live.HasUpdate}; release={live.ReleaseUri}");
}

sealed class FixtureHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    public int Count { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Count++;
        return send(request, cancellationToken);
    }
}
