using Microsoft.Playwright;

namespace MyTelU_Launcher.Services;

internal static class AuthenticationSelfTest
{
    public static async Task<int> RunAsync()
    {
        var scratch = Path.Combine(Path.GetTempPath(), "MyTelU-auth-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var path = Path.Combine(scratch, "settings.dat");
        try
        {
            SecureSettingsStore.Save(path, new Dictionary<string, string> { ["test"] = "SYNTHETIC" });
            if (SecureSettingsStore.Load(path).GetValueOrDefault("test") != "SYNTHETIC"
                || System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains("SYNTHETIC"))
                throw new InvalidOperationException("Encrypted storage validation failed.");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            Directory.Delete(scratch);
        }
        Console.WriteLine("PASS: encrypted settings and source-generated JSON round trip using temporary synthetic data.");
        using var playwright = await Playwright.CreateAsync();
        await using var browser = await playwright.Chromium.LaunchAsync(new()
        {
            Channel = "msedge", Headless = true, Timeout = 20000,
            Args = ["--disable-background-networking"]
        });
        await using var context = await browser.NewContextAsync();
        bool captured = false;
        const string origin = "https://mytelu-auth.test/";
        await context.RouteAsync(origin + "**", async route =>
        {
            if (route.Request.Method == "POST")
            {
                string body = route.Request.PostData ?? "";
                captured = body.Contains("textUsername=SYNTHETIC", StringComparison.Ordinal)
                    && body.Contains("textPassword=p%2B%26%3Dword", StringComparison.Ordinal);
                await route.FulfillAsync(new()
                {
                    Status = 200, ContentType = "text/html",
                    Headers = new Dictionary<string, string>
                    {
                        ["Set-Cookie"] = "PHPSESSID=SYNTHETIC; Path=/; Secure; HttpOnly; SameSite=Lax"
                    },
                    Body = "<html><body>Authenticated fixture</body></html>"
                });
            }
            else await route.FulfillAsync(new()
            {
                Status = 200, ContentType = "text/html",
                Body = "<form method='post' action='/dashboard'><input name='textUsername' id='user'>"
                    + "<input type='password' name='textPassword' id='password'><button id='submit'>Sign in</button></form>"
            });
        });
        var page = await context.NewPageAsync();
        await page.GotoAsync(origin);
        await page.EvaluateAsync("([u,p]) => {document.getElementById('user').value=u;document.getElementById('password').value=p;}",
            new[] { "SYNTHETIC", "p+&=word" });
        await page.ClickAsync("#submit");
        await page.WaitForURLAsync(origin + "dashboard");
        var cookies = await context.CookiesAsync();
        string text = await page.EvaluateAsync<string>("document.body.innerText");
        if (!captured || !cookies.Any(c => c.Name == "PHPSESSID" && c.Value == "SYNTHETIC" && c.HttpOnly)
            || text != "Authenticated fixture")
            throw new InvalidOperationException("Authentication driver validation failed.");
        Console.WriteLine("PASS: Edge launch, protocol serialization, form submission, request routing, cookies and JavaScript evaluation.");
        Console.WriteLine("All fixture requests were intercepted locally. No university requests or saved credentials were used.");
        return 0;
    }
}
