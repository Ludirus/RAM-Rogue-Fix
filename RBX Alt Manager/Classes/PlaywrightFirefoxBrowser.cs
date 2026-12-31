using Microsoft.Playwright;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RBX_Alt_Manager.Classes
{
    internal static class PlaywrightFirefoxBrowser
    {
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:162.0) Gecko/20100101 Firefox/162.0";
        private static readonly List<IPlaywright> Sessions = new List<IPlaywright>();

        public static async Task OpenAsync(Account account, string url, string script)
        {
            string profile = Path.Combine(Environment.CurrentDirectory, "firefox-profiles", account.UserID.ToString());
            Directory.CreateDirectory(Path.GetDirectoryName(profile));

            IPlaywright playwright = await Playwright.CreateAsync().ConfigureAwait(false);
            await PlaywrightFirefoxInstaller.EnsureAsync().ConfigureAwait(false);

            IBrowserContext context = await playwright.Firefox.LaunchPersistentContextAsync(profile, new BrowserTypeLaunchPersistentContextOptions
            {
                Headless = false,
                UserAgent = UserAgent,
                Locale = "en-US",
                ViewportSize = null,
                Args = new[] { "--no-remote", "--new-instance" }
            }).ConfigureAwait(false);

            IPage page = context.Pages.FirstOrDefault() ?? await context.NewPageAsync().ConfigureAwait(false);
            await context.AddCookiesAsync(new[]
            {
                new Cookie
                {
                    Name = ".ROBLOSECURITY",
                    Value = account.SecurityToken,
                    Domain = ".roblox.com",
                    Path = "/"
                }
            }).ConfigureAwait(false);

            await page.GotoAsync(string.IsNullOrWhiteSpace(url) ? "https://www.roblox.com/home" : url).ConfigureAwait(false);

            if (!string.IsNullOrWhiteSpace(script))
                await page.EvaluateAsync(script).ConfigureAwait(false);

            lock (Sessions)
                Sessions.Add(playwright);
        }
    }
}
