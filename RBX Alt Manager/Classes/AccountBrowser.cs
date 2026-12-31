using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Numerics;
using System.Threading.Tasks;
using System.Windows.Forms;
using Yove.Proxy;

namespace RBX_Alt_Manager.Classes
{
    internal class AccountBrowser
    {
        private const string RobloxLoginUrl = "https://www.roblox.com/login";
        private const string RobloxHomeUrl = "https://www.roblox.com/home";
        private const int LoginPollMs = 500;
        private const int LoginPollTicks = 480;

        private static Dictionary<int, Vector2> ScreenGrid;
        private static readonly string[] LastRunFiles = { "Current Session", "Current Tabs", "Last Session", "Last Tabs" };

        private ProxyClient Proxy;
        public Vector2 Size = new Vector2(880, 740);
        public Vector2 Position;
        public int Index = -1;

        public AccountBrowser() { }

        public AccountBrowser(Account account, string Url = null, string Script = null, Func<CdpClient, Task> PostNavigation = null)
        {
            _ = OpenAccountBrowserSafeAsync(account, Url, Script, PostNavigation);
        }

        private async Task OpenAccountBrowserSafeAsync(Account account, string url, string script, Func<CdpClient, Task> postNavigation)
        {
            try
            {
                await OpenAccountBrowserAsync(account, url, script, postNavigation).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Program.Logger.Error($"[AccountBrowser] Failed to open browser: {ex}");
                AccountManager.Instance?.InvokeIfRequired(() => Utilities.ShowMessage(ex.Message, "Open Browser", MessageBoxButtons.OK, MessageBoxIcon.Error));
            }
        }

        private async Task OpenAccountBrowserAsync(Account account, string url, string script, Func<CdpClient, Task> postNavigation)
        {
            if (account == null || string.IsNullOrWhiteSpace(account.SecurityToken))
                return;

            await account.ConfirmSessionAsync().ConfigureAwait(false);
            string token = NormalizeSecurityToken(account.SecurityToken);
            string targetUrl = string.IsNullOrEmpty(url) ? RobloxHomeUrl : url;
            bool persistent = AccountManager.Login?.Get<bool>("PersistentProfile") ?? false;
            bool stealth = AccountManager.Login?.Get<bool>("StealthMode") ?? true;
            string manualPath = AccountManager.Login?.Get("ManualBinaryPath");
            string binary = await ResolveBinaryWithProgressAsync(manualPath).ConfigureAwait(false);
            string profileDir = Path.Combine(ChromiumInstaller.ProfilesDir, account.UserID.ToString());

            if (!persistent)
                WipeDirectory(profileDir);

            bool needsLiveCdp = !string.IsNullOrEmpty(script) || postNavigation != null;

            if (!needsLiveCdp)
            {
                (Process planter, int? port) = await SpawnBrowserAsync(binary, profileDir, "about:blank", true, stealth, null).ConfigureAwait(false);

                if (!port.HasValue)
                {
                    KillProcess(planter);
                    throw new Exception(CdpClient.BrowserDidNotOpenMessage);
                }

                try
                {
                    using CdpClient cdp = await CdpClient.ConnectAsync(port.Value).ConfigureAwait(false);

                    if (stealth)
                        try { await cdp.InjectStealthAsync().ConfigureAwait(false); } catch { }

                    await PlantSessionAsync(cdp, token).ConfigureAwait(false);
                    await cdp.CloseBrowserAsync().ConfigureAwait(false);
                }
                finally
                {
                    await WaitForExitOrKillAsync(planter, 10000).ConfigureAwait(false);
                }

                (Process viewer, _) = await SpawnBrowserAsync(binary, profileDir, targetUrl, false, stealth, null).ConfigureAwait(false);

                if (!persistent)
                    _ = WatchAndWipeProfileAsync(viewer, profileDir);

                return;
            }

            await LaunchBrowser(targetUrl,
                PostPageCreation: async cdp => await PlantSessionAsync(cdp, token).ConfigureAwait(false),
                PostNavigation: postNavigation,
                Script: script,
                ProfileDir: profileDir,
                Persistent: persistent).ConfigureAwait(false);
        }

        public async Task LaunchBrowser(
            string Url = "https://roblox.com/",
            Func<CdpClient, Task> PostPageCreation = null,
            Func<CdpClient, Task> PostNavigation = null,
            string Script = null,
            string[] Arguments = null,
            string ProfileDir = null,
            bool Persistent = false,
            bool WatchLogin = false)
        {
            if (string.IsNullOrEmpty(Url))
                Url = "https://roblox.com/";

            bool stealth = AccountManager.Login?.Get<bool>("StealthMode") ?? true;
            string manualPath = AccountManager.Login?.Get("ManualBinaryPath");
            string binary = await ResolveBinaryWithProgressAsync(manualPath).ConfigureAwait(false);
            string profile = ProfileDir ?? Path.Combine(ChromiumInstaller.ProfilesDir, $"_session_{Guid.NewGuid():N}");

            if (!Persistent)
                WipeDirectory(profile);

            BrowserConfig config = LoadBrowserConfig();
            (Process browserProcess, int? port) = await SpawnBrowserAsync(binary, profile, "about:blank", true, stealth, Arguments, config).ConfigureAwait(false);

            if (!port.HasValue)
            {
                KillProcess(browserProcess);
                if (!Persistent) WipeDirectory(profile);
                throw new Exception(CdpClient.BrowserDidNotOpenMessage);
            }

            try
            {
                using CdpClient cdp = await CdpClient.ConnectAsync(port.Value).ConfigureAwait(false);
                long sinceMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000;

                if (WatchLogin)
                    await cdp.WatchLoginResponseAsync().ConfigureAwait(false);

                if (stealth)
                    try { await cdp.InjectStealthAsync().ConfigureAwait(false); } catch { }

                if (WatchLogin && Persistent)
                {
                    await cdp.DeleteRoblosecurityAsync(".roblox.com").ConfigureAwait(false);
                    await cdp.DeleteRoblosecurityAsync("www.roblox.com").ConfigureAwait(false);
                }

                if (config?.PreNavigateActions != null)
                {
                    foreach (var action in config.PreNavigateActions)
                    {
                        if (!Uri.IsWellFormedUriString(action.Key, UriKind.Absolute))
                            continue;

                        await cdp.NavigateAsync(action.Key).ConfigureAwait(false);
                        await cdp.EvalAsync(action.Value).ConfigureAwait(false);
                    }
                }

                if (config?.PreNavigateScripts != null)
                {
                    foreach (string preScript in config.PreNavigateScripts)
                        await cdp.EvalAsync(preScript).ConfigureAwait(false);
                }

                if (PostPageCreation != null)
                    await PostPageCreation(cdp).ConfigureAwait(false);

                try { await cdp.NavigateAsync(Url).ConfigureAwait(false); } catch { }

                if (!string.IsNullOrEmpty(Script))
                    try { await cdp.EvalAsync(Script).ConfigureAwait(false); } catch { }

                if (PostNavigation != null)
                    try { await PostNavigation(cdp).ConfigureAwait(false); } catch { }

                if (config?.PostNavigateScripts != null)
                {
                    foreach (string postScript in config.PostNavigateScripts)
                        try { await cdp.EvalAsync(postScript).ConfigureAwait(false); } catch { }
                }

                if (WatchLogin)
                {
                    string typedPassword = null;
                    string capturedCookie = null;
                    (long Id, string Name)? loginUser = null;

                    for (int tick = 0; tick < LoginPollTicks; tick++)
                    {
                        if (browserProcess.HasExited)
                            break;

                        try
                        {
                            capturedCookie = await cdp.GetRoblosecurityAsync().ConfigureAwait(false);

                            if (!string.IsNullOrEmpty(capturedCookie))
                            {
                                loginUser = await cdp.ReadLoginUserAsync(sinceMs).ConfigureAwait(false);
                                break;
                            }
                        }
                        catch (Exception ex) when (CdpClient.MeansDisconnected(ex.Message))
                        {
                            break;
                        }
                        catch { }

                        string fieldPass = await cdp.ReadPasswordFieldAsync().ConfigureAwait(false);

                        if (!string.IsNullOrEmpty(fieldPass))
                            typedPassword = fieldPass;

                        await Task.Delay(LoginPollMs).ConfigureAwait(false);
                    }

                    await cdp.CloseBrowserAsync().ConfigureAwait(false);
                    await WaitForExitOrKillAsync(browserProcess, 5000).ConfigureAwait(false);

                    if (!string.IsNullOrEmpty(capturedCookie))
                    {
                        string passwordToSave = string.Empty;

                        if (AccountManager.General.Get<bool>("SavePasswords") && !string.IsNullOrEmpty(typedPassword))
                        {
                            Account probe = new Account(capturedCookie);

                            if (probe.Valid && loginUser.HasValue && loginUser.Value.Id == probe.UserID)
                                passwordToSave = typedPassword;
                        }

                        AccountManager.Instance.InvokeIfRequired(() => AccountManager.AddAccount(capturedCookie, passwordToSave));
                    }
                }
                else
                {
                    while (!browserProcess.HasExited)
                        await Task.Delay(500).ConfigureAwait(false);
                }
            }
            finally
            {
                DisposeProxy();
                KillProcess(browserProcess);

                if (!Persistent)
                    WipeDirectory(profile);
            }
        }

        private static readonly System.Threading.SemaphoreSlim LoginLock = new System.Threading.SemaphoreSlim(1, 1);

        public async Task Login(string Username = "", string Password = "", string[] Arguments = null)
        {
            if (!await LoginLock.WaitAsync(0).ConfigureAwait(false))
                throw new InvalidOperationException("Finish the current login before opening another.");

            try { await SignInAsync(Username, Password, Arguments).ConfigureAwait(false); }
            finally { LoginLock.Release(); }
        }

        private async Task SignInAsync(string Username, string Password, string[] Arguments)
        {
            bool persistent = AccountManager.Login?.Get<bool>("PersistentProfile") ?? false;
            string manualPath = AccountManager.Login?.Get("ManualBinaryPath");
            string binary = await ResolveBinaryWithProgressAsync(manualPath).ConfigureAwait(false);
            string profile = Path.Combine(ChromiumInstaller.ProfilesDir, persistent ? "_login" : $"_login_{Guid.NewGuid():N}");

            BrowserConfig config = LoadBrowserConfig();
            List<string> loginArguments = Arguments?.ToList() ?? new List<string>();
            (Process browserProcess, int? port) = await SpawnBrowserAsync(binary, profile, "about:blank", true, false, loginArguments.ToArray(), config).ConfigureAwait(false);

            if (!port.HasValue)
            {
                KillProcess(browserProcess);
                if (!persistent) WipeDirectory(profile);
                throw new Exception(CdpClient.BrowserDidNotOpenMessage);
            }

            try
            {
                using CdpClient cdp = await CdpClient.ConnectAsync(port.Value).ConfigureAwait(false);
                long sinceMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 1000;

                await cdp.WatchLoginResponseAsync().ConfigureAwait(false);

                if (persistent)
                {
                    await cdp.DeleteRoblosecurityAsync(".roblox.com").ConfigureAwait(false);
                    await cdp.DeleteRoblosecurityAsync("www.roblox.com").ConfigureAwait(false);
                }

                if (config?.PreNavigateActions != null)
                {
                    foreach (var action in config.PreNavigateActions)
                    {
                        if (!Uri.IsWellFormedUriString(action.Key, UriKind.Absolute))
                            continue;

                        await cdp.NavigateAsync(action.Key).ConfigureAwait(false);
                        await cdp.EvalAsync(action.Value).ConfigureAwait(false);
                    }
                }

                if (config?.PreNavigateScripts != null)
                {
                    foreach (string preScript in config.PreNavigateScripts)
                        await cdp.EvalAsync(preScript).ConfigureAwait(false);
                }

                bool userPass = !string.IsNullOrEmpty(Username) || !string.IsNullOrEmpty(Password);
                bool formReady = await OpenLoginPageAsync(cdp, browserProcess, userPass).ConfigureAwait(false);
                if (userPass && formReady)
                {
                    var result = await cdp.FillLoginAsync(Username, Password).ConfigureAwait(false);
                    if (result == CdpClient.LoginFormResult.Unavailable)
                        throw new LoginPageException("The Roblox sign-in fields did not become available. Try Add Account manually.");
                    formReady = result == CdpClient.LoginFormResult.Submitted;
                }
                if (userPass && !formReady)
                    AccountManager.Instance?.InvokeIfRequired(() => AccountManager.Instance.Text = "Finish sign-in in Chromium");

                if (config?.PostNavigateScripts != null)
                {
                    foreach (string postScript in config.PostNavigateScripts)
                        try { await cdp.EvalAsync(postScript).ConfigureAwait(false); } catch { }
                }

                string typedPassword = null;
                string capturedCookie = null;
                bool verificationPending = false;
                bool verificationFailed = false;
                (long Id, string Name)? loginUser = null;

                for (int tick = 0; tick < LoginPollTicks; tick++)
                {
                    if (browserProcess.HasExited)
                        break;

                    try
                    {
                        capturedCookie = await cdp.GetRoblosecurityAsync().ConfigureAwait(false);

                        if (!string.IsNullOrEmpty(capturedCookie))
                        {
                            int status = await cdp.LoginPageStatusAsync(checkHandoff: true).ConfigureAwait(false);
                            CheckLoginStatus(status);
                            verificationPending = status < 0;
                            verificationFailed = status == -2;
                            if (status > 0)
                            {
                                loginUser = await cdp.ReadLoginUserAsync(sinceMs).ConfigureAwait(false);
                                await Task.Delay(LoginPollMs).ConfigureAwait(false);
                                if (await cdp.GetRoblosecurityAsync().ConfigureAwait(false) == capturedCookie &&
                                    await cdp.LoginPageStatusAsync(checkHandoff: true).ConfigureAwait(false) > 0)
                                    break;
                            }
                            capturedCookie = null;
                        }
                    }
                    catch (Exception ex) when (CdpClient.MeansDisconnected(ex.Message))
                    {
                        capturedCookie = null;
                        break;
                    }
                    catch (LoginPageException) { throw; }
                    catch { capturedCookie = null; }

                    if (tick % 4 == 0)
                    {
                        int status = await cdp.LoginPageStatusAsync().ConfigureAwait(false);
                        verificationPending = status < 0;
                        verificationFailed = status == -2;
                        CheckLoginStatus(status);
                    }

                    string fieldPass = await cdp.ReadPasswordFieldAsync().ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(fieldPass)) typedPassword = fieldPass;

                    await Task.Delay(LoginPollMs).ConfigureAwait(false);
                }

                await cdp.CloseBrowserAsync().ConfigureAwait(false);
                await WaitForExitOrKillAsync(browserProcess, 5000).ConfigureAwait(false);

                if (string.IsNullOrEmpty(capturedCookie))
                {
                    if (verificationPending) throw new VerificationException(verificationFailed
                        ? "Roblox could not verify this sign-in. The account was not added."
                        : "Roblox verification was incomplete. The account was not added.");
                    if (userPass) throw new InvalidOperationException("Sign-in ended before Roblox returned a session. Complete any verification in the browser.");
                    return;
                }

                var account = await Account.FromVerifiedSessionAsync(capturedCookie).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(account.Username))
                    throw new InvalidOperationException("Roblox did not confirm the account name.");

                ValidateLoginIdentity(account, loginUser?.Id, userPass ? Username : null);

                string passwordToSave = string.Empty;
                if (loginUser.HasValue && AccountManager.General.Get<bool>("SavePasswords"))
                    passwordToSave = typedPassword;

                AccountManager.Instance.InvokeIfRequired(() => AccountManager.AddAccount(account, passwordToSave));
            }
            finally
            {
                DisposeProxy();
                KillProcess(browserProcess);

                if (!persistent)
                    WipeDirectory(profile);
            }
        }

        private static void ValidateLoginIdentity(Account account, long? loginId, string requestedName)
        {
            if (loginId.HasValue && loginId.Value != account.UserID)
                throw new InvalidOperationException("The session belongs to a different account. Try signing in again.");
            if (requestedName != null && !string.Equals(requestedName.Trim(), account.Username, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The signed-in username does not match this entry. Use the Roblox username or Add Account.");
        }

        private static async Task<bool> OpenLoginPageAsync(CdpClient cdp, Process process, bool userPass)
        {
            for (int attempt = 0; ; attempt++)
            {
                bool navigationFailed = false;
                try { await cdp.NavigateAsync(RobloxLoginUrl).ConfigureAwait(false); }
                catch (Exception ex) when (ex.Message.StartsWith("The page did not load:", StringComparison.Ordinal))
                {
                    navigationFailed = !ex.Message.Contains("net::ERR_ABORTED");
                }

                var deadline = Stopwatch.StartNew();
                bool retry = false;
                while (deadline.Elapsed < TimeSpan.FromSeconds(30))
                {
                    if (process.HasExited) throw new InvalidOperationException("Chromium closed before login.");
                    int status = await cdp.LoginPageStatusAsync().ConfigureAwait(false);
                    if (status >= 500 && status <= 504 && attempt == 0)
                    {
                        Program.Logger.Warn($"[Login] Roblox login unavailable (HTTP {status}). Waiting before retrying.");
                        await Task.Delay(15000).ConfigureAwait(false);
                        retry = true;
                        break;
                    }

                    CheckLoginStatus(status);
                    if (status < 0) return false;
                    if (!userPass && status > 0) return true;
                    if (status > 0 && await cdp.WaitForSelectorAsync("#login-username", 1).ConfigureAwait(false) &&
                        await cdp.WaitForSelectorAsync("#login-password", 1).ConfigureAwait(false)) return true;
                    if (navigationFailed && deadline.Elapsed.TotalSeconds >= 2)
                        throw new LoginPageException("Could not reach the Roblox login page. Try again later.");
                    await Task.Delay(300).ConfigureAwait(false);
                }
                if (!retry) throw new LoginPageException("The Roblox sign-in page did not finish loading. Try again later.");
            }
        }

        private static void CheckLoginStatus(int status)
        {
            if (status == 429) throw new LoginPageException("Roblox is limiting login requests. Wait before trying again.");
            if (status >= 500) throw new LoginPageException("Roblox login is temporarily unavailable. Try again later.");
            if (status >= 400) throw new LoginPageException($"Roblox returned HTTP {status} opening the login page.");
        }

        internal sealed class VerificationException : Exception
        {
            public VerificationException(string message) : base(message) { }
        }

        internal sealed class LoginPageException : Exception
        {
            public LoginPageException(string message) : base(message) { }
        }

        public static void CreateGrid(Vector2 Size)
        {
            ScreenGrid = new Dictionary<int, Vector2>();

            for (int x = 0; x < SystemInformation.VirtualScreen.Width; x += (int)Size.X)
                for (int y = 0; y < SystemInformation.VirtualScreen.Height - (Size.Y / 2); y += (int)Size.Y)
                    ScreenGrid.Add(ScreenGrid.Count, new Vector2(x, y));
        }

        private async Task<string> ResolveBinaryWithProgressAsync(string manualPath)
        {
            if (string.IsNullOrWhiteSpace(manualPath) && string.IsNullOrEmpty(ChromiumInstaller.GetCachedBinary()))
            {
                AccountManager.Instance?.SetChromiumDownloadState(true, 0);

                Progress<float> progress = new Progress<float>(p =>
                {
                    AccountManager.Instance?.SetChromiumDownloadState(true, (int)Math.Max(0, Math.Min(100, p * 100f)));
                });

                try
                {
                    return await ChromiumInstaller.ResolveBrowserBinaryAsync(manualPath, progress).ConfigureAwait(false);
                }
                finally
                {
                    AccountManager.Instance?.SetChromiumDownloadState(false, 0);
                }
            }

            return await ChromiumInstaller.ResolveBrowserBinaryAsync(manualPath).ConfigureAwait(false);
        }

        private async Task<(Process Process, int? Port)> SpawnBrowserAsync(
            string binary,
            string profileDir,
            string startUrl,
            bool debug,
            bool stealth,
            string[] customArguments,
            BrowserConfig config = null)
        {
            Directory.CreateDirectory(profileDir);
            PrepareProfile(profileDir);

            string portFile = Path.Combine(profileDir, "DevToolsActivePort");

            if (debug && File.Exists(portFile))
                try { File.Delete(portFile); } catch { }

            if (Index >= 0 && ScreenGrid != null && ScreenGrid.Count > 0)
                Position = ScreenGrid[Index % Math.Max(1, ScreenGrid.Count)];
            else
            {
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Size = new Vector2(Math.Min(Size.X, area.Width), Math.Min(Size.Y, area.Height));
                Position = new Vector2(area.Left + (area.Width - Size.X) / 2, area.Top + (area.Height - Size.Y) / 2);
            }

            List<string> args = new List<string>
            {
                $"--user-data-dir=\"{profileDir}\"",
                "--no-first-run",
                "--no-default-browser-check",
                "--disable-infobars",
                "--disable-sync",
                "--hide-crash-restore-bubble",
                "--disable-search-engine-choice-screen",
                "--disable-features=Translate,PasswordLeakDetection"
            };

            string extensionPath = Path.Combine(Environment.CurrentDirectory, "extension");

            if (Directory.Exists(extensionPath))
                args.AddRange(new[] { $"--disable-extensions-except=\"{extensionPath}\"", $"--load-extension=\"{extensionPath}\"" });
            else
                args.Add("--disable-extensions");

            if (stealth)
                args.Add("--lang=en-US");

            if (customArguments != null)
                args.AddRange(customArguments);

            if (config?.CustomArguments != null)
                args.AddRange(config.CustomArguments);

            if (customArguments == null)
                args.AddRange(new[] { $"--window-size={(int)Size.X},{(int)Size.Y}", $"--window-position={(int)Position.X},{(int)Position.Y}" });

            string proxyArg = await ResolveProxyArgumentAsync().ConfigureAwait(false);

            if (!string.IsNullOrEmpty(proxyArg))
                args.Add(proxyArg);

            if (debug)
            {
                args.Add("--remote-debugging-port=0");
                args.Add("--remote-debugging-address=127.0.0.1");
            }

            args.Add($"\"{startUrl}\"");

            ProcessStartInfo startInfo = new ProcessStartInfo
            {
                FileName = binary,
                Arguments = string.Join(" ", args),
                UseShellExecute = false
            };

            Process process = Process.Start(startInfo);

            if (process == null)
                throw new Exception("Could not start browser.");

            if (!debug)
                return (process, null);

            for (int i = 0; i < 600; i++)
            {
                if (File.Exists(portFile))
                {
                    try
                    {
                        string content = File.ReadAllText(portFile);
                        string firstLine = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();

                        if (int.TryParse(firstLine, out int port) && port > 0)
                            return (process, port);
                    }
                    catch { }
                }

                if (process.HasExited)
                    break;

                await Task.Delay(50).ConfigureAwait(false);
            }

            return (process, null);
        }

        private async Task<string> ResolveProxyArgumentAsync()
        {
            string proxiesPath = Path.Combine(Environment.CurrentDirectory, "proxies.txt");

            if (!AccountManager.General.Get<bool>("UseProxies") || !File.Exists(proxiesPath))
                return null;

            Random rng = new Random();
            int timeout = AccountManager.General.Exists("ProxyTimeout") ? AccountManager.General.Get<int>("ProxyTimeout") : 3000;
            int limit = AccountManager.General.Exists("ProxyTestLimit") ? AccountManager.General.Get<int>("ProxyTestLimit") : 10;
            List<string> proxies = File.ReadAllLines(proxiesPath).OrderBy(x => rng.Next()).ToList();

            for (int i = 0; i < limit && i < proxies.Count; i++)
            {
                string proxyLine = proxies[i]?.Trim();

                if (string.IsNullOrEmpty(proxyLine))
                    continue;

                string stripped = proxyLine.Contains("://") ? proxyLine.Substring(proxyLine.IndexOf("://", StringComparison.Ordinal) + 3) : proxyLine;
                string hostPart = stripped.Contains("@") ? stripped.Substring(0, stripped.IndexOf('@')) : stripped;

                if (!Uri.TryCreate($"http://{hostPart}", UriKind.Absolute, out Uri proxyUri))
                    continue;

                string username = string.Empty;
                string password = string.Empty;
                string protocolPart = proxyLine;

                if (proxyLine.Contains("@") && proxyLine.Substring(proxyLine.IndexOf('@')).Contains(":"))
                {
                    string combo = proxyLine.Substring(proxyLine.IndexOf('@') + 1);
                    protocolPart = proxyLine.Substring(0, proxyLine.IndexOf('@'));
                    int colon = combo.IndexOf(':');
                    username = combo.Substring(0, colon);
                    password = combo.Substring(colon + 1);
                }

                ProxyType protocol = ProxyType.Http;

                if (protocolPart.StartsWith("socks5://", StringComparison.OrdinalIgnoreCase))
                    protocol = ProxyType.Socks5;
                else if (protocolPart.StartsWith("socks4://", StringComparison.OrdinalIgnoreCase))
                    protocol = ProxyType.Socks4;

                ProxyClient clientProxy = new ProxyClient(proxyUri.Host, proxyUri.Port, username, password, protocol);

                try
                {
                    using HttpClientHandler handler = new HttpClientHandler { Proxy = clientProxy };
                    using HttpClient http = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(timeout) };
                    HttpResponseMessage response = await http.GetAsync("https://auth.roblox.com/").ConfigureAwait(false);
                    response.EnsureSuccessStatusCode();

                    Proxy = clientProxy;
                    string resolved = Proxy.GetProxy(null)?.Authority ?? protocolPart;

                    if (resolved.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || resolved.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        resolved = resolved.Substring(resolved.IndexOf("://", StringComparison.Ordinal) + 3);

                    return $"--proxy-server={resolved}";
                }
                catch
                {
                    clientProxy.Dispose();
                }
            }

            return null;
        }

        private void DisposeProxy()
        {
            if (Proxy != null)
            {
                try { Proxy.Dispose(); } catch { }
                Proxy = null;
            }
        }

        private static BrowserConfig LoadBrowserConfig()
        {
            string configPath = Path.Combine(Environment.CurrentDirectory, "BrowserConfig.json");

            if (File.Exists(configPath) && File.ReadAllText(configPath).TryParseJson(out BrowserConfig config))
                return config;

            return null;
        }

        private static void PrepareProfile(string profileDir)
        {
            string defaultDir = Path.Combine(profileDir, "Default");
            string sessionsDir = Path.Combine(defaultDir, "Sessions");

            if (Directory.Exists(sessionsDir))
                try { Directory.Delete(sessionsDir, true); } catch { }

            foreach (string name in LastRunFiles)
            {
                string file = Path.Combine(defaultDir, name);

                if (File.Exists(file))
                    try { File.Delete(file); } catch { }
            }

            string prefsFile = Path.Combine(defaultDir, "Preferences");
            JObject prefs;

            if (File.Exists(prefsFile))
            {
                try
                {
                    prefs = JObject.Parse(File.ReadAllText(prefsFile));
                }
                catch
                {
                    return;
                }
            }
            else
            {
                prefs = new JObject();
            }

            SetPref(prefs, false, "credentials_enable_service");
            SetPref(prefs, false, "profile", "password_manager_enabled");
            SetPref(prefs, false, "profile", "password_manager_leak_detection");
            SetPref(prefs, false, "autofill", "profile_enabled");
            SetPref(prefs, false, "autofill", "credit_card_enabled");
            SetPref(prefs, 2, "profile", "default_content_setting_values", "notifications");
            SetPref(prefs, false, "translate", "enabled");
            SetPref(prefs, "Normal", "profile", "exit_type");
            SetPref(prefs, true, "profile", "exited_cleanly");

            Directory.CreateDirectory(defaultDir);
            File.WriteAllText(prefsFile, prefs.ToString(Formatting.None));
        }

        private static void SetPref(JObject root, JToken value, params string[] keys)
        {
            JObject current = root;

            for (int i = 0; i < keys.Length - 1; i++)
            {
                string key = keys[i];

                if (!(current[key] is JObject child))
                {
                    child = new JObject();
                    current[key] = child;
                }

                current = child;
            }

            current[keys[keys.Length - 1]] = value;
        }

        private static async Task PlantSessionAsync(CdpClient cdp, string token)
        {
            double expires = DateTimeOffset.UtcNow.AddYears(1).ToUnixTimeSeconds();
            await cdp.DeleteRoblosecurityAsync("www.roblox.com").ConfigureAwait(false);
            await cdp.DeleteRoblosecurityAsync(".roblox.com").ConfigureAwait(false);
            await cdp.SetRoblosecurityAsync(token, ".roblox.com", expires).ConfigureAwait(false);
            if (await cdp.GetRoblosecurityAsync().ConfigureAwait(false) != token)
                throw new InvalidOperationException("Chromium could not restore this session. Try signing in again.");
        }

        private static async Task WaitForExitOrKillAsync(Process process, int timeoutMs)
        {
            if (process == null)
                return;

            int elapsed = 0;

            while (!process.HasExited && elapsed < timeoutMs)
            {
                await Task.Delay(200).ConfigureAwait(false);
                elapsed += 200;
            }

            KillProcess(process);
        }

        private static void KillProcess(Process process)
        {
            if (process == null)
                return;

            try
            {
                if (!process.HasExited)
                    process.Kill();
            }
            catch { }
        }

        private static async Task WatchAndWipeProfileAsync(Process process, string profileDir)
        {
            try
            {
                while (process != null && !process.HasExited)
                    await Task.Delay(2000).ConfigureAwait(false);

                await Task.Delay(1000).ConfigureAwait(false);
                WipeDirectory(profileDir);
            }
            catch { }
        }

        private static void WipeDirectory(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                return;

            try { Directory.Delete(dir, true); } catch { }
        }

        private static string NormalizeSecurityToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            string trimmed = raw.Trim();

            if (trimmed.StartsWith(".ROBLOSECURITY=", StringComparison.Ordinal))
                trimmed = trimmed.Substring(".ROBLOSECURITY=".Length);

            int semicolon = trimmed.IndexOf(';');

            if (semicolon >= 0)
                trimmed = trimmed.Substring(0, semicolon);

            return trimmed.Trim().Trim('"').Trim();
        }
    }

    internal class BrowserConfig
    {
        public Dictionary<string, string> PreNavigateActions { get; set; }
        public List<string> PreNavigateScripts { get; set; }
        public List<string> PostNavigateScripts { get; set; }
        public List<string> CustomArguments { get; set; }
    }
}
