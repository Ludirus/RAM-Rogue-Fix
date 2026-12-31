using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager.Forms
{
    internal sealed class BrowserLogin : Form
    {
        private readonly WebView2 browser = new WebView2 { Dock = DockStyle.Fill };
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly TaskCompletionSource<Account> result = new TaskCompletionSource<Account>(TaskCreationOptions.RunContinuationsAsynchronously);

        private BrowserLogin()
        {
            Text = "Log in to Roblox";
            var bounds = Screen.FromPoint(Cursor.Position).WorkingArea;
            ClientSize = new Size(Math.Min(500, bounds.Width - 20), Math.Min(720, bounds.Height - 50));
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ShowIcon = false;
            BackColor = ThemeEditor.FormsBackground;
            Controls.Add(browser);
            AccountManager.SetDarkBar(Handle);
        }

        internal static async Task<Account> SignInAsync(Form owner)
        {
            using var login = new BrowserLogin();
            login.Show(owner);
            return await login.result.Task;
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var token = lifetime.Token;
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Rogue Account Manager", "Login");
                var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: folder);
                if (token.IsCancellationRequested) return;
                var options = environment.CreateCoreWebView2ControllerOptions();
                options.IsInPrivateModeEnabled = true;
                options.ProfileName = "account-login";
                await browser.EnsureCoreWebView2Async(environment, options);
                if (token.IsCancellationRequested) return;

                var web = browser.CoreWebView2;
                web.Settings.IsGeneralAutofillEnabled = false;
                web.Settings.IsPasswordAutosaveEnabled = false;
                web.NavigationStarting += (sender, args) => args.Cancel = !Uri.TryCreate(args.Uri, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps;
                web.NewWindowRequested += (sender, args) => args.Handled = true;
                web.ProcessFailed += (sender, args) => Fail("The login browser stopped responding. Try again.");
                web.NavigationCompleted += (sender, args) =>
                {
                    if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                        Fail("The Roblox login page could not load. Check your connection and try again.");
                };
                web.Navigate("https://www.roblox.com/login");
                string previous = null;
                while (!token.IsCancellationRequested)
                {
                    await Task.Delay(400, token);
                    var pending = web.CookieManager.GetCookiesAsync("https://www.roblox.com/");
                    if (await Task.WhenAny(pending, Task.Delay(5000, token)) != pending)
                    {
                        if (!token.IsCancellationRequested) Fail("The login browser stopped responding. Try again.");
                        return;
                    }
                    var cookies = await pending;
                    if (token.IsCancellationRequested) return;
                    string current = cookies.FirstOrDefault(c => c.Name == ".ROBLOSECURITY" && !string.IsNullOrWhiteSpace(c.Value))?.Value;
                    if (string.IsNullOrEmpty(current) || current != previous)
                    {
                        previous = current;
                        continue;
                    }

                    var account = await Account.FromVerifiedSessionAsync(current);
                    if (token.IsCancellationRequested) return;
                    result.TrySetResult(account);
                    Close();
                    return;
                }
            }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) return;
                Program.Logger.Warn($"[BrowserLogin] {ex.GetType().Name}");
                Fail(ex is InvalidOperationException ? ex.Message : "Could not open the Roblox login window. Check the Microsoft Edge WebView2 Runtime.");
            }
        }

        private void Fail(string message)
        {
            if (!result.TrySetException(new InvalidOperationException(message))) return;
            if (!IsDisposed && IsHandleCreated) BeginInvoke(new Action(Close));
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            lifetime.Cancel();
            result.TrySetResult(null);
            lifetime.Dispose();
            base.OnFormClosed(e);
        }
    }
}
