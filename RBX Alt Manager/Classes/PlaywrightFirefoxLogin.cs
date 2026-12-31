using Microsoft.Playwright;
using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Classes
{
    internal static class PlaywrightFirefoxLogin
    {
        private const string LoginUrl = "https://www.roblox.com/login";

        public static async Task RunAsync(string username, string password, bool persistent)
        {
            string requestedUsername = username?.Trim() ?? string.Empty;
            string profile = Path.Combine(Environment.CurrentDirectory, "firefox-profiles", $"_login_{ProfileKey(username)}");
            Directory.CreateDirectory(Path.GetDirectoryName(profile));

            using IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(false);
            await PlaywrightFirefoxInstaller.EnsureAsync().ConfigureAwait(false);

            BrowserTypeLaunchPersistentContextOptions options = new BrowserTypeLaunchPersistentContextOptions
            {
                Headless = false,
                Locale = "en-US",
                ViewportSize = null,
                Args = new[] { "--no-remote", "--new-instance" }
            };

            await using IBrowserContext context = await playwright.Firefox.LaunchPersistentContextAsync(profile, options).ConfigureAwait(false);
            IPage page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync().ConfigureAwait(false);
            await page.GotoAsync(LoginUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded }).ConfigureAwait(false);
            await page.WaitForSelectorAsync("#login-username, #login-button", new PageWaitForSelectorOptions { Timeout = 30000 }).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(username) || !string.IsNullOrEmpty(password))
            {
                await page.Locator("#login-username").FillAsync(username ?? string.Empty).ConfigureAwait(false);
                await page.Locator("#login-password").FillAsync(password ?? string.Empty).ConfigureAwait(false);
            }

            string capturedCookie = null;
            string typedPassword = password;
            string failure = null;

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

                string pageText = string.Empty;
                try { pageText = (await page.Locator("body").InnerTextAsync().ConfigureAwait(false)).ToLowerInvariant(); } catch { }

                if (pageText.Contains("incorrect username") || pageText.Contains("incorrect password") || pageText.Contains("invalid username"))
                {
                    failure = "Roblox rejected the username or password.";
                    break;
                }

                if (pageText.Contains("too many requests") || pageText.Contains("try again later"))
                {
                    failure = "Roblox is rate limiting this login. Try again later.";
                    break;
                }

                try
                {
                    typedPassword = await page.Locator("#login-password").InputValueAsync().ConfigureAwait(false);
                }
                catch { }

                await page.WaitForTimeoutAsync(500).ConfigureAwait(false);
            }

            if (!string.IsNullOrEmpty(failure))
            {
                Program.Logger.Error($"[PlaywrightLogin] {failure}");
                MessageBox.Show(failure, "Login", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            else if (!string.IsNullOrEmpty(capturedCookie))
            {
                string passwordToSave = string.Empty;

                if (AccountManager.General.Get<bool>("SavePasswords") && !string.IsNullOrEmpty(typedPassword))
                {
                    Account probe = new Account(capturedCookie);
                    if (probe.Valid && string.Equals(probe.Username, requestedUsername, StringComparison.OrdinalIgnoreCase))
                        passwordToSave = typedPassword;
                }

                AccountManager.Instance.InvokeIfRequired(() => AccountManager.AddAccount(capturedCookie, passwordToSave));
            }
            else
                Program.Logger.Error("[PlaywrightLogin] Login ended without a Roblox session cookie. Complete any verification or two-step prompt in the browser before retrying.");

            if (!persistent)
                try { Directory.Delete(profile, true); } catch { }
        }

        private static string ProfileKey(string username)
        {
            if (string.IsNullOrWhiteSpace(username))
                return "manual";

            using SHA256 hash = SHA256.Create();
            byte[] bytes = hash.ComputeHash(Encoding.UTF8.GetBytes(username.Trim().ToLowerInvariant()));
            return string.Concat(bytes.Select(value => value.ToString("x2")));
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
