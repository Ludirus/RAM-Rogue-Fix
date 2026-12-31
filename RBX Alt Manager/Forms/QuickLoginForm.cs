using RBX_Alt_Manager.Classes;
using RBX_Alt_Manager.Forms;
using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    public partial class QuickLoginForm : Form
    {
        private const int PollIntervalMs = 3000;

        private CancellationTokenSource SessionCts;
        private QuickLoginSession CurrentSession;

        public QuickLoginForm()
        {
            AccountManager.SetDarkBar(Handle);

            InitializeComponent();
            this.Rescale();
        }

        public void ApplyTheme()
        {
            BackColor = ThemeEditor.FormsBackground;
            ForeColor = ThemeEditor.FormsForeground;

            foreach (Control control in Controls)
            {
                if (control is Button)
                {
                    Button b = control as Button;
                    b.FlatStyle = ThemeEditor.ButtonStyle;
                    b.FlatAppearance.BorderColor = ThemeEditor.ButtonsBorder;
                    b.BackColor = ThemeEditor.ButtonsBackground;
                    b.ForeColor = ThemeEditor.ButtonsForeground;
                }
                else if (control is Label)
                {
                    control.BackColor = ThemeEditor.LabelTransparent ? Color.Transparent : ThemeEditor.LabelBackground;
                    control.ForeColor = ThemeEditor.LabelForeground;
                }
            }
        }

        private void QuickLoginForm_VisibleChanged(object sender, EventArgs e)
        {
            if (Visible)
                _ = StartSessionAsync();
            else
                CancelSession();
        }

        private void QuickLoginForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            CancelSession();
            e.Cancel = true;
            Hide();
        }

        private void NewCodeButton_Click(object sender, EventArgs e)
        {
            _ = StartSessionAsync();
        }

        private void CopyCodeButton_Click(object sender, EventArgs e)
        {
            CopyCurrentCode();
        }

        private void CodeLabel_Click(object sender, EventArgs e)
        {
            CopyCurrentCode();
        }

        private void CopyCurrentCode()
        {
            if (CurrentSession == null || string.IsNullOrEmpty(CurrentSession.Code))
                return;

            try
            {
                Clipboard.SetText(CurrentSession.Code);
                StatusLabel.Text = "Code copied to clipboard.";
            }
            catch { }
        }

        private void CancelSession()
        {
            if (SessionCts != null)
            {
                try { SessionCts.Cancel(); } catch { }
                SessionCts.Dispose();
                SessionCts = null;
            }

            CurrentSession = null;
        }

        private async Task StartSessionAsync()
        {
            CancelSession();

            SessionCts = new CancellationTokenSource();
            CancellationToken token = SessionCts.Token;

            CodeLabel.Text = "------";
            CopyCodeButton.Enabled = false;
            NewCodeButton.Enabled = false;
            StatusLabel.Text = "Asking Roblox for a code...";

            try
            {
                QuickLoginSession session = await QuickLogin.CreateAsync(token);

                if (token.IsCancellationRequested || !Visible)
                    return;

                CurrentSession = session;
                CodeLabel.Text = session.Code;
                CopyCodeButton.Enabled = true;
                NewCodeButton.Enabled = true;
                StatusLabel.Text = "Waiting for the code...";

                while (!token.IsCancellationRequested && Visible)
                {
                    await Task.Delay(PollIntervalMs, token);

                    if (token.IsCancellationRequested || !Visible)
                        return;

                    QuickLoginStatusResult status = await QuickLogin.GetStatusAsync(session, token);

                    if (token.IsCancellationRequested || !Visible)
                        return;

                    switch (status.State)
                    {
                        case QuickLoginState.Pending:
                            continue;
                        case QuickLoginState.Linked:
                            StatusLabel.Text = string.IsNullOrEmpty(status.AccountName)
                                ? "Code entered. Confirm it on the other device."
                                : $"Code entered for {status.AccountName}. Confirm it on the other device.";
                            continue;
                        case QuickLoginState.Cancelled:
                            CurrentSession = null;
                            CopyCodeButton.Enabled = false;
                            StatusLabel.Text = "The sign-in was cancelled on the other device.";
                            return;
                        case QuickLoginState.Expired:
                            CurrentSession = null;
                            CopyCodeButton.Enabled = false;
                            StatusLabel.Text = "This code expired before it was approved.";
                            return;
                        case QuickLoginState.Validated:
                            StatusLabel.Text = "Finishing sign-in...";
                            CopyCodeButton.Enabled = false;
                            NewCodeButton.Enabled = false;

                            string cookie = await QuickLogin.RedeemAsync(session, token);
                            var account = await Account.FromVerifiedSessionAsync(cookie);
                            if (token.IsCancellationRequested || !Visible) return;
                            if (string.IsNullOrWhiteSpace(account.Username))
                                throw new InvalidOperationException("Roblox did not confirm the account name.");

                            AccountManager.AddAccount(account, string.Empty);

                            CancelSession();
                            Hide();
                            return;
                    }
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested && Visible)
                {
                    CurrentSession = null;
                    CopyCodeButton.Enabled = false;
                    NewCodeButton.Enabled = true;
                    StatusLabel.Text = ex.Message;
                }
            }
        }
    }
}
