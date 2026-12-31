using Microsoft.Playwright;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal static class PlaywrightFirefoxLogin
    {
        private const string LoginUrl = "https://www.roblox.com/login";
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:162.0) Gecko/20100101 Firefox/162.0";

        public static async Task RunAsync(string username, string password, bool persistent)
        {
            string profile = Path.Combine(Environment.CurrentDirectory, "firefox-profiles", $"_login_{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.GetDirectoryName(profile));

            using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(false);
            await PlaywrightFirefoxInstaller.EnsureAsync().ConfigureAwait(false);

            BrowserTypeLaunchPersistentContextOptions options = new BrowserTypeLaunchPersistentContextOptions
            {
                Headless = false,
                UserAgent = UserAgent,
                Locale = "en-US",
                ViewportSize = null,
                Args = new[] { "--no-remote", "--new-instance" }
            };

            await using IBrowserContext context = await playwright.Firefox.LaunchPersistentContextAsync(profile, options).ConfigureAwait(false);
            IPage page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync().ConfigureAwait(false);
            await page.GotoAsync(LoginUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded }).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(username) || !string.IsNullOrEmpty(password))
            {
                await page.Locator("#login-username").FillAsync(username ?? string.Empty).ConfigureAwait(false);
                await page.Locator("#login-password").FillAsync(password ?? string.Empty).ConfigureAwait(false);
            }

            string capturedCookie = null;
            string typedPassword = password;

            for (int tick = 0; tick < 480; tick++)
            {
                if (context.Pages.Count == 0)
                    break;

                try
                {
                    var cookies = await context.CookiesAsync(new[] { "https://www.roblox.com/" }).ConfigureAwait(false);
                    capturedCookie = cookies.FirstOrDefault(x => x.Name == ".ROBLOSECURITY")?.Value;

                    if (!string.IsNullOrEmpty(capturedCookie))
                        break;
                }
                catch { }

                try
                {
                    typedPassword = await page.Locator("#login-password").InputValueAsync().ConfigureAwait(false);
                }
                catch { }

                await page.WaitForTimeoutAsync(500).ConfigureAwait(false);
            }

            if (!string.IsNullOrEmpty(capturedCookie))
            {
                string passwordToSave = string.Empty;

                if (AccountManager.General.Get<bool>("SavePasswords") && !string.IsNullOrEmpty(typedPassword))
                {
                    Account probe = new Account(capturedCookie);
                    if (probe.Valid)
                        passwordToSave = typedPassword;
                }

                AccountManager.Instance.InvokeIfRequired(() => AccountManager.AddAccount(capturedCookie, passwordToSave));
            }

            if (!persistent)
                try { Directory.Delete(profile, true); } catch { }
        }
    }

    internal static class PlaywrightFirefoxInstaller
    {
        private static bool Installed;
        private static readonly object Sync = new object();
        public static string ProfilesDir => Path.Combine(Environment.CurrentDirectory, "firefox-profiles");
        public static string BrowserCacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ms-playwright");
        public static bool IsInstalled => Directory.Exists(BrowserCacheDir) && Directory.EnumerateDirectories(BrowserCacheDir, "firefox-*").Any();

        public static async Task EnsureAsync()
        {
            lock (Sync)
                if (Installed)
                    return;

            if (!IsInstalled)
            {
                int exitCode = await Task.Run(() => Microsoft.Playwright.Program.Main(new[] { "install", "firefox" })).ConfigureAwait(false);
                if (exitCode != 0)
                    throw new Exception("Playwright Firefox could not be installed.");
            }

            lock (Sync)
                Installed = true;
        }
    }
}
