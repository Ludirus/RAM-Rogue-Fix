using RBX_Alt_Manager.Forms;
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RBX_Alt_Manager
{
    public partial class ImportForm : Form
    {
        public ImportForm()
        {
            AccountManager.SetDarkBar(Handle);

            InitializeComponent();
            this.Rescale();
        }

        public void ApplyTheme()
        {
            BackColor = ThemeEditor.FormsBackground;
            ForeColor = ThemeEditor.FormsForeground;

            foreach (Control control in this.Controls)
            {
                if (control is Button || control is CheckBox)
                {
                    if (control is Button)
                    {
                        Button b = control as Button;
                        b.FlatStyle = ThemeEditor.ButtonStyle;
                        b.FlatAppearance.BorderColor = ThemeEditor.ButtonsBorder;
                    }

                    if (!(control is CheckBox)) control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
                else if (control is TextBox || control is RichTextBox)
                {
                    if (control is Classes.BorderedTextBox)
                    {
                        Classes.BorderedTextBox b = control as Classes.BorderedTextBox;
                        b.BorderColor = ThemeEditor.TextBoxesBorder;
                    }

                    if (control is Classes.BorderedRichTextBox)
                    {
                        Classes.BorderedRichTextBox b = control as Classes.BorderedRichTextBox;
                        b.BorderColor = ThemeEditor.TextBoxesBorder;
                    }

                    control.BackColor = ThemeEditor.TextBoxesBackground;
                    control.ForeColor = ThemeEditor.TextBoxesForeground;
                }
                else if (control is Label)
                {
                    control.BackColor = ThemeEditor.LabelTransparent ? Color.Transparent : ThemeEditor.LabelBackground;
                    control.ForeColor = ThemeEditor.LabelForeground;
                }
                else if (control is ListBox)
                {
                    control.BackColor = ThemeEditor.ButtonsBackground;
                    control.ForeColor = ThemeEditor.ButtonsForeground;
                }
            }
        }

        private void ImportForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            e.Cancel = true;
            Hide();
        }

        private async void ImportButton_Click(object sender, EventArgs e)
        {
            var entries = Accounts.Text.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
            if (entries.Length == 0) return;

            ImportButton.Enabled = false;
            Accounts.ReadOnly = true;
            Accounts.Clear();
            try
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    if (IsDisposed || !Visible) return;
                    try
                    {
                        var account = await Account.FromVerifiedSessionAsync(entries[i]);
                        if (IsDisposed || !Visible) return;
                        AccountManager.AddAccount(account, string.Empty);
                        Accounts.AppendText($"Entry {i + 1}: Added {account.Username}\r\n");
                    }
                    catch (Exception ex)
                    {
                        Program.Logger.Warn($"[Import] Entry {i + 1}: {ex.GetType().Name}");
                        if (IsDisposed || !Visible) return;
                        Accounts.AppendText($"Entry {i + 1}: Could not verify this session.\r\n");
                    }
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    ImportButton.Enabled = true;
                    Accounts.ReadOnly = false;
                }
            }
        }
    }
}
