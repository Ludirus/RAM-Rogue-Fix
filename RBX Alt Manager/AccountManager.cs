using BrightIdeasSoftware;
using ICSharpCode.SharpZipLib.Zip;
using Microsoft.Win32;
using Microsoft.WindowsAPICodePack.Dialogs;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RBX_Alt_Manager.Classes;
using RBX_Alt_Manager.Forms;
using RBX_Alt_Manager.Properties;
using RestSharp;
using Sodium;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using WebSocketSharp;

#pragma warning disable CS0618 // parameter warnings

namespace RBX_Alt_Manager
{
    public partial class AccountManager : Form
    {
        public static AccountManager Instance;
        public static List<Account> AccountsList;
        public static List<Account> SelectedAccounts;
        public static List<Game> RecentGames;
        public static Account SelectedAccount;
        public static Account LastValidAccount; // this is used for the Batch class since getting place details requires authorization, auto updates whenever an account is used
        public static RestClient MainClient;
        public static RestClient AvatarClient;
        public static RestClient FriendsClient;
        public static RestClient UsersClient;
        public static RestClient AuthClient;
        public static RestClient EconClient;
        public static RestClient AccountClient;
        public static RestClient GameJoinClient;
        public static RestClient Web13Client;
        public static string CurrentPlaceId { get => Instance.PlaceID.Text; }
        public static string CurrentJobId { get => Instance.JobID.Text; }
        private ArgumentsForm afform;
        private ServerList ServerListForm;
        private AccountUtils UtilsForm;
        private ImportForm ImportAccountsForm;
        private AccountFields FieldsForm;
        private ThemeEditor ThemeForm;
        private AccountControl ControlForm;
        private SettingsForm SettingsForm;
        private RecentGamesForm RGForm;
        private readonly static DateTime startTime = DateTime.Now;
        public static bool IsTeleport = false;
        public static bool UseOldJoin = false;
        public static bool ShuffleJobID = false;
        public static string CurrentVersion;
        public OLVListItem SelectedAccountItem { get; private set; }
        private WebServer AltManagerWS;
        public System.Timers.Timer AutoCookieRefresh { get; private set; }

        public static IniFile IniSettings;
        public static IniSection General;
        public static IniSection Developer;
        public static IniSection WebServer;
        public static IniSection AccountControl;
        public static IniSection Watcher;
        public static IniSection Prompts;
        public static IniSection Login;

        private static Mutex rbxMultiMutex;
        private static Mutex legacyMultiMutex;
        private static EventWaitHandle legacyMultiEvent;
        internal bool MultiRobloxActive => rbxMultiMutex != null;
        private readonly static object saveLock = new object();
        private readonly static object rgSaveLock = new object();
        public event EventHandler<GameArgs> RecentGameAdded;

        private bool IsResettingPassword;
        private bool IsDownloadingChromium;
        private CancellationTokenSource LauncherToken;

        private static readonly byte[] Entropy = new byte[] { 0x52, 0x4f, 0x42, 0x4c, 0x4f, 0x58, 0x20, 0x41, 0x43, 0x43, 0x4f, 0x55, 0x4e, 0x54, 0x20, 0x4d, 0x41, 0x4e, 0x41, 0x47, 0x45, 0x52, 0x20, 0x7c, 0x20, 0x3a, 0x29, 0x20, 0x7c, 0x20, 0x42, 0x52, 0x4f, 0x55, 0x47, 0x48, 0x54, 0x20, 0x54, 0x4f, 0x20, 0x59, 0x4f, 0x55, 0x20, 0x42, 0x55, 0x59, 0x20, 0x69, 0x63, 0x33, 0x77, 0x30, 0x6c, 0x66 };

        [DllImport("DwmApi")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, int[] attrValue, int attrSize);

        public static void SetDarkBar(IntPtr Handle)
        {
            if (ThemeEditor.UseDarkTopBar && DwmSetWindowAttribute(Handle, 19, new[] { 1 }, 4) != 0)
                DwmSetWindowAttribute(Handle, 20, new[] { 1 }, 4);
        }

        private OLVColumn UserBubble;

        public void SetUserBubbleVisible(bool visible)
        {
            UserBubble.IsVisible = visible;
            AccountsView.RebuildColumns();
        }

        public AccountManager()
        {
            Instance = this;

            ThemeEditor.LoadTheme();

            SetDarkBar(Handle);

            IniSettings = File.Exists(Path.Combine(Environment.CurrentDirectory, "RAMSettings.ini")) ? new IniFile("RAMSettings.ini") : new IniFile();

            General = IniSettings.Section("General");
            Developer = IniSettings.Section("Developer");
            WebServer = IniSettings.Section("WebServer");
            AccountControl = IniSettings.Section("AccountControl");
            Watcher = IniSettings.Section("Watcher");
            Prompts = IniSettings.Section("Prompts");
            Login = IniSettings.Section("Login");

            if (!General.Exists("CheckForUpdates")) General.Set("CheckForUpdates", "true");
            if (!General.Exists("AccountJoinDelay")) General.Set("AccountJoinDelay", "8");
            if (!General.Exists("AsyncJoin")) General.Set("AsyncJoin", "false");
            if (!General.Exists("DisableAgingAlert")) General.Set("DisableAgingAlert", "false");
            if (!General.Exists("SavePasswords")) General.Set("SavePasswords", "true");
            if (!General.Exists("ServerRegionFormat")) General.Set("ServerRegionFormat", "<city>, <countryCode>", "Visit http://ip-api.com/json/1.1.1.1 to see available format options");
            if (!General.Exists("MaxRecentGames")) General.Set("MaxRecentGames", "8");
            if (!General.Exists("ShuffleChoosesLowestServer")) General.Set("ShuffleChoosesLowestServer", "false");
            if (!General.Exists("ShufflePageCount")) General.Set("ShufflePageCount", "5");
            if (!General.Exists("IPApiLink")) General.Set("IPApiLink", "http://ip-api.com/json/<ip>");
            if (!General.Exists("WindowScale"))
            {
                General.Set("WindowScale", Screen.PrimaryScreen.Bounds.Height <= Screen.PrimaryScreen.Bounds.Width /*scuffed*/ ? Math.Max(Math.Min(Screen.PrimaryScreen.Bounds.Height / 1080f, 2f), 1f).ToString(".0#", CultureInfo.InvariantCulture) : "1.0");

                if (Program.Scale > 1)
                    if (!Utilities.YesNoPrompt("Rogue Account Manager", "RAM has detected you have a monitor larger than average", $"Would you like to keep the WindowScale setting of {Program.Scale:F2}?", false))
                        General.Set("WindowScale", "1.0");
                    else
                        Utilities.ShowMessage("In case the font scaling is incorrect, open RAMSettings.ini and change \"ScaleFonts=true\" to \"ScaleFonts=false\" without the quotes.", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            if (!General.Exists("ScaleFonts")) General.Set("ScaleFonts", "true");
            if (!General.Exists("AutoCookieRefresh")) General.Set("AutoCookieRefresh", "true");
            if (!General.Exists("AutoCloseLastProcess")) General.Set("AutoCloseLastProcess", "true");
            if (!General.Exists("ShowUserBubble")) General.Set("ShowUserBubble", "true");
            if (!General.Exists("EnableMultiRbx")) General.Set("EnableMultiRbx", "false");
            if (!General.Exists("ShowPresence")) General.Set("ShowPresence", "true");
            if (!General.Exists("PresenceUpdateRate")) General.Set("PresenceUpdateRate", "5");
            if (!General.Exists("UnlockFPS")) General.Set("UnlockFPS", "false");
            if (!General.Exists("MaxFPSValue")) General.Set("MaxFPSValue", "120");

            if (!Login.Exists("PersistentProfile")) Login.Set("PersistentProfile", "false");
            if (!Login.Exists("StealthMode")) Login.Set("StealthMode", "true");
            if (!Login.Exists("ManualBinaryPath")) Login.Set("ManualBinaryPath", "");

            if (!Developer.Exists("DevMode")) Developer.Set("DevMode", "false");
            if (!Developer.Exists("EnableWebServer")) Developer.Set("EnableWebServer", "false");

            if (!WebServer.Exists("WebServerPort")) WebServer.Set("WebServerPort", "7963");
            if (!WebServer.Exists("AllowGetCookie")) WebServer.Set("AllowGetCookie", "false");
            if (!WebServer.Exists("AllowGetAccounts")) WebServer.Set("AllowGetAccounts", "false");
            if (!WebServer.Exists("AllowLaunchAccount")) WebServer.Set("AllowLaunchAccount", "false");
            if (!WebServer.Exists("AllowAccountEditing")) WebServer.Set("AllowAccountEditing", "false");
            if (!WebServer.Exists("Password")) WebServer.Set("Password", "");
            if (!WebServer.Exists("EveryRequestRequiresPassword")) WebServer.Set("EveryRequestRequiresPassword", "false");
            if (!WebServer.Exists("AllowExternalConnections")) WebServer.Set("AllowExternalConnections", "false");

            if (!AccountControl.Exists("AllowExternalConnections")) AccountControl.Set("AllowExternalConnections", "false");
            if (!AccountControl.Exists("RelaunchDelay")) AccountControl.Set("RelaunchDelay", "60");
            if (!AccountControl.Exists("LauncherDelayNumber")) AccountControl.Set("LauncherDelayNumber", "9");
            if (!AccountControl.Exists("NexusPort")) AccountControl.Set("NexusPort", "5242");

            InitializeComponent();
            UserBubble = new OLVColumn { Text = "", Width = (int)(28 * Program.Scale), IsEditable = false, Sortable = false, Renderer = new UserBubbleRenderer() };
            AccountsView.AllColumns.Insert(0, UserBubble);
            SetUserBubbleVisible(General.Get<bool>("ShowUserBubble"));
            this.Rescale();
            string version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
            VersionLabel.Text = $"v{version}   ·   port by ludus";
            SaveTooltip.SetToolTip(VersionLabel, Application.ProductVersion);

            AccountsList = new List<Account>();
            SelectedAccounts = new List<Account>();

            AccountsView.SetObjects(AccountsList);
            UpdateAccountStatus();


            AccountsView.UnfocusedHighlightBackgroundColor = Color.FromArgb(0, 150, 215);
            AccountsView.UnfocusedHighlightForegroundColor = Color.FromArgb(240, 240, 240);

            SimpleDropSink sink = AccountsView.DropSink as SimpleDropSink;
            sink.CanDropBetween = true;
            sink.CanDropOnItem = true;
            sink.CanDropOnBackground = false;
            sink.CanDropOnSubItem = false;
            sink.CanDrop += Sink_CanDrop;
            sink.Dropped += Sink_Dropped;
            sink.FeedbackColor = Color.FromArgb(33, 33, 33);

            AccountsView.AlwaysGroupByColumn = Group;

            Group.GroupKeyGetter = delegate (object account)
            {
                return ((Account)account).Group;
            };

            Group.GroupKeyToTitleConverter = delegate (object Key)
            {
                string GroupName = Key as string;
                Match match = Regex.Match(GroupName, @"\d{1,3}\s?");

                if (match.Success)
                    return GroupName.Substring(match.Length);
                else
                    return GroupName;
            };

            var VCKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Microsoft\VisualStudio\14.0\VC\Runtimes\X86");

            if (!Prompts.Exists("VCPrompted") && (VCKey == null || (VCKey is RegistryKey && VCKey.GetValue("Bld") is int VCVersion && VCVersion < 32532)))
                Task.Run(async () => // Make sure the user has the latest 2015-2022 vcredist installed
                {
                    using HttpClient Client = new HttpClient();
                    byte[] bs = await Client.GetByteArrayAsync("https://aka.ms/vs/17/release/vc_redist.x86.exe");
                    string FN = Path.Combine(Path.GetTempPath(), "vcredist.tmp");

                    File.WriteAllBytes(FN, bs);

                    Process.Start(new ProcessStartInfo(FN) { UseShellExecute = false, Arguments = "/q /norestart" }).WaitForExit();

                    Prompts.Set("VCPrompted", "1");
                });
        }

        private void Sink_CanDrop(object sender, OlvDropEventArgs e)
        {
            if (e.DataObject.GetType() != typeof(OLVDataObject) && e.DragEventArgs.Data.GetDataPresent(DataFormats.Text))
                e.Effect = DragDropEffects.Copy;
        }

        private async void Sink_Dropped(object sender, OlvDropEventArgs e)
        {
            if (e.Effect == DragDropEffects.Copy)
            {
                string Text = (string)e.DragEventArgs.Data.GetData(DataFormats.Text);
                Regex RSecRegex = new Regex(@"(_\|WARNING:-DO-NOT-SHARE-THIS\.--Sharing-this-will-allow-someone-to-log-in-as-you-and-to-steal-your-ROBUX-and-items\.\|\w+)");
                MatchCollection RSecMatches = RSecRegex.Matches(Text);

                int failed = 0;
                foreach (Match match in RSecMatches)
                {
                    try
                    {
                        var account = await Account.FromVerifiedSessionAsync(match.Value);
                        if (IsDisposed || Disposing) return;
                        AddAccount(account, string.Empty);
                    }
                    catch (Exception ex)
                    {
                        Program.Logger.Warn($"[DropAccount] {ex.GetType().Name}");
                        failed++;
                    }
                }
                if (failed > 0 && !IsDisposed)
                    Utilities.ShowMessage(this, $"Could not import {failed} of {RSecMatches.Count} cookies.", "Import Cookies", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private readonly static string SaveFilePath = Path.Combine(Environment.CurrentDirectory, "AccountData.json");
        private readonly static string RecentGamesFilePath = Path.Combine(Environment.CurrentDirectory, "RecentGames.json"); // i shouldve combined everything that isnt accountdata into one file but oh well im too lazy : |

        private void RefreshView(object obj = null)
        {
            AccountsView.InvokeIfRequired(() =>
            {
                AccountsView.BuildList();
                UpdateAccountStatus();
                if (AccountsView.ShowGroups) AccountsView.BuildGroups();

                if (obj != null)
                {
                    AccountsView.RefreshObject(obj);
                    AccountsView.EnsureModelVisible(obj);
                }
            });
        }

        private static ReadOnlyMemory<byte> PasswordHash; // Store the hash after the data is successfully decrypted so we can encrypt again.

        private void LoadAccounts(byte[] Hash = null)
        {
            bool EnteredPassword = false;
            byte[] Data = File.Exists(SaveFilePath) ? File.ReadAllBytes(SaveFilePath) : Array.Empty<byte>();

            if (Data.Length > 0)
            {
                var Header = new ReadOnlySpan<byte>(Data, 0, Cryptography.RAMHeader.Length);

                if (Header.SequenceEqual(Cryptography.RAMHeader))
                {
                    if (Hash == null)
                    {
                        EncryptionSelectionPanel.Visible = false;
                        PasswordSelectionPanel.Visible = false;
                        PasswordLayoutPanel.Visible = true;
                        PasswordPanel.Visible = true;
                        PasswordPanel.BringToFront();
                        PasswordTextBox.Focus();

                        return;
                    }

                    Data = Cryptography.Decrypt(Data, Hash);
                    AccountsList = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(Data));
                    PasswordHash = new ReadOnlyMemory<byte>(ProtectedData.Protect(Hash, Array.Empty<byte>(), DataProtectionScope.CurrentUser));

                    PasswordPanel.Visible = false;
                    EnteredPassword = true;
                }
                else
                    try { AccountsList = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(ProtectedData.Unprotect(Data, Entropy, DataProtectionScope.CurrentUser))); }
                    catch (CryptographicException e)
                    {
                        try { AccountsList = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(Data)); }
                        catch
                        {
                            File.WriteAllBytes(SaveFilePath + ".bak", Data);

                            Utilities.ShowMessage($"Failed to load accounts!\nA backup file was created in case the data can be recovered.\n\n{e.Message}");
                        }
                    }
            }

            AccountsList ??= new List<Account>();

            if (!EnteredPassword && AccountsList.Count == 0 && File.Exists($"{SaveFilePath}.backup") && File.ReadAllBytes($"{SaveFilePath}.backup") is byte[] BackupData && BackupData.Length > 0)
            {
                var Header = new ReadOnlySpan<byte>(BackupData, 0, Cryptography.RAMHeader.Length);

                if (Header.SequenceEqual(Cryptography.RAMHeader) && Utilities.ShowMessage("The existing backup file is password-locked, would you like to attempt to load it?", "Rogue Account Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    if (File.Exists(SaveFilePath))
                    {
                        if (File.Exists($"{SaveFilePath}.old")) File.Delete($"{SaveFilePath}.old");

                        File.Move(SaveFilePath, $"{SaveFilePath}.old");
                    }

                    File.Move($"{SaveFilePath}.backup", SaveFilePath);

                    LoadAccounts();

                    return;
                }

                if (Utilities.ShowMessage("No accounts were loaded but there is a backup file, would you like to load the backup file?", "Rogue Account Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Exclamation) == DialogResult.Yes)
                {
                    try
                    {
                        string Decoded = Encoding.UTF8.GetString(ProtectedData.Unprotect(BackupData, Entropy, DataProtectionScope.CurrentUser));

                        AccountsList = JsonConvert.DeserializeObject<List<Account>>(Decoded);
                    }
                    catch
                    {
                        try { AccountsList = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(BackupData)); }
                        catch { Utilities.ShowMessage("Failed to load backup file!", "Rogue Account Manager", MessageBoxButtons.OKCancel, MessageBoxIcon.Error); }
                    }
                }
            }

            AccountsView.SetObjects(AccountsList);
            RefreshView();

            if (AccountsList.Count > 0)
            {
                LastValidAccount = AccountsList[0];

                foreach (Account account in AccountsList)
                    if (account.LastUse > LastValidAccount.LastUse)
                        LastValidAccount = account;
            }
        }

        public static void SaveAccounts(bool BypassRateLimit = false, bool BypassCountCheck = false)
        {
            if ((!BypassRateLimit && (DateTime.Now - startTime).Seconds < 2) || (!BypassCountCheck && AccountsList.Count == 0)) return;

            lock (saveLock)
            {
                byte[] OldInfo = File.Exists(SaveFilePath) ? File.ReadAllBytes(SaveFilePath) : Array.Empty<byte>();
                string SaveData = JsonConvert.SerializeObject(AccountsList);

                FileInfo OldFile = new FileInfo(SaveFilePath);
                FileInfo Backup = new FileInfo($"{SaveFilePath}.backup");

                if (!Backup.Exists || (Backup.Exists && (DateTime.Now - Backup.LastWriteTime).TotalMinutes > 60 * 8))
                    File.WriteAllBytes(Backup.FullName, OldInfo);

                if (!PasswordHash.IsEmpty)
                    File.WriteAllBytes(SaveFilePath, Cryptography.Encrypt(SaveData, ProtectedData.Unprotect(PasswordHash.ToArray(), Array.Empty<byte>(), DataProtectionScope.CurrentUser)));
                else
                {
                    if (File.Exists(Path.Combine(Environment.CurrentDirectory, "NoEncryption.IUnderstandTheRisks.iautamor")))
                        File.WriteAllBytes(SaveFilePath, Encoding.UTF8.GetBytes(SaveData));
                    else
                        File.WriteAllBytes(SaveFilePath, ProtectedData.Protect(Encoding.UTF8.GetBytes(SaveData), Entropy, DataProtectionScope.LocalMachine));
                }
            }
        }

        public void ResetEncryption(bool ManualReset = false)
        {
            foreach (var Form in Application.OpenForms.OfType<Form>())
                if (Form != this)
                    Form.Hide();

            IsResettingPassword = true;

            PasswordLayoutPanel.Visible = !PasswordHash.IsEmpty && ManualReset;
            PasswordSelectionPanel.Visible = false;
            EncryptionSelectionPanel.Visible = PasswordHash.IsEmpty || !ManualReset;

            PasswordPanel.Visible = true;
            PasswordPanel.BringToFront();
        }

        private void PasswordTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == (char)Keys.Return)
            {
                UnlockButton.PerformClick();

                e.Handled = true;
            }
        }

        private void Error(string Message)
        {
            Program.Logger.Error(Message);

            throw new Exception(Message);
        }

        private void UnlockButton_Click(object sender, EventArgs e)
        {
            try
            {
                byte[] Hash = CryptoHash.Hash(PasswordTextBox.Text);

                if (PasswordTextBox.Text.Length < 4)
                    Error("Invalid password, your password must contain 4 or more characters");

                if (IsResettingPassword)
                {
                    byte[] Data = File.Exists(SaveFilePath) ? File.ReadAllBytes(SaveFilePath) : Array.Empty<byte>();

                    if (Data.Length > 0)
                    {
                        var Header = new ReadOnlySpan<byte>(Data, 0, Cryptography.RAMHeader.Length);

                        if (Header.SequenceEqual(Cryptography.RAMHeader))
                        {
                            if (Hash == null)
                            {
                                EncryptionSelectionPanel.Visible = false;
                                PasswordSelectionPanel.Visible = false;
                                PasswordLayoutPanel.Visible = true;
                                PasswordPanel.Visible = true;
                                PasswordPanel.BringToFront();
                                PasswordTextBox.Focus();

                                return;
                            }

                            Cryptography.Decrypt(Data, Hash);

                            PasswordLayoutPanel.Visible = false;
                            EncryptionSelectionPanel.Visible = true;
                            IsResettingPassword = false;
                        }
                    }
                }
                else
                    LoadAccounts(Hash);
            }
            catch (Exception exception)
            {
                Utilities.ShowMessage($"Incorrect Password!\n\n{exception.Message}", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { PasswordTextBox.Text = string.Empty; PasswordTextBox.Focus(); }
        }

        private void DefaultEncryptionButton_Click(object sender, EventArgs e)
        {
            PasswordHash = Array.Empty<byte>();
            SaveAccounts(true, true);

            PasswordPanel.Visible = false;
        }

        private void PasswordEncryptionButton_Click(object sender, EventArgs e)
        {
            EncryptionSelectionPanel.Visible = false;
            PasswordLayoutPanel.Visible = false;
            PasswordSelectionPanel.Visible = true;
        }

        private ReadOnlyMemory<byte> LastHash = null;

        private void SetPasswordButton_Click(object sender, EventArgs e)
        {
            if (PasswordSelectionTB.Text.Length < 4)
            {
                Utilities.ShowMessage("Invalid password, your password must contain 4 or more characters", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            byte[] Hash = CryptoHash.Hash(PasswordSelectionTB.Text);

            PasswordHash = new ReadOnlyMemory<byte>(ProtectedData.Protect(Hash, Array.Empty<byte>(), DataProtectionScope.CurrentUser));

            if (LastHash.IsEmpty)
            {
                LastHash = new ReadOnlyMemory<byte>(PasswordHash.ToArray());
                PasswordSelectionTB.Text = string.Empty;
                Utilities.ShowMessage("Please confirm your password.", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
            }
            else
            {
                if (ProtectedData.Unprotect(LastHash.ToArray(), Array.Empty<byte>(), DataProtectionScope.CurrentUser).SequenceEqual(Hash.ToArray()))
                {
                    SaveAccounts(true, true);

                    PasswordSelectionTB.Text = string.Empty;
                    PasswordPanel.Visible = false;

                    LastHash = null;
                }
                else
                    Utilities.ShowMessage("You have entered the wrong password, please try again.", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        CancellationTokenSource PasswordSelectionCancellationToken;

        private void PasswordSelectionTB_TextChanged(object sender, EventArgs e)
        {
            PasswordSelectionCancellationToken?.Cancel();

            SetPasswordButton.Enabled = false;

            PasswordSelectionCancellationToken = new CancellationTokenSource();
            var Token = PasswordSelectionCancellationToken.Token;

            Task.Run(async () =>
            {
                await Task.Delay(500); // Wait until the user has stopped typing to enable the continue button

                if (Token.IsCancellationRequested)
                    return;

                AccountsView.InvokeIfRequired(() => SetPasswordButton.Enabled = true);
            }, PasswordSelectionCancellationToken.Token);
        }

        private void PasswordPanel_VisibleChanged(object sender, EventArgs e)
        {
            foreach (Control Control in Controls)
                if (Control != PasswordPanel)
                    Control.Enabled = !PasswordPanel.Visible;
        }

        public static bool GetUserID(string Username, out long UserId, out RestResponse response, Account viewer = null)
        {
            const string path = "v1/usernames/users";
            var request = (viewer ?? LastValidAccount)?.MakeRequest(path, Method.Post) ?? new RestRequest(path, Method.Post);
            request.Timeout = 10000;
            request.AddStringBody(JsonConvert.SerializeObject(new { usernames = new[] { Username?.Trim() } }), DataFormat.Json);
            UserId = -1;
            response = null;
            try
            {
                response = UsersClient.Execute(request);
                if (!response.IsSuccessful || string.IsNullOrWhiteSpace(response.Content)) return false;

                var users = JObject.Parse(response.Content)["data"] as JArray;
                return users?.First is JObject user && long.TryParse(user["id"]?.ToString(), out UserId) && UserId > 0;
            }
            catch (Exception ex) when (ex is JsonException || ex is HttpRequestException || ex is OperationCanceledException)
            {
                return false;
            }
        }

        public void UpdateAccountView(Account account) =>
            AccountsView.InvokeIfRequired(() => AccountsView.UpdateObject(account));

        public static Account AddAccount(string SecurityToken, string Password = "", string AccountJSON = null)
        {
            return AddAccount(new Account(SecurityToken, AccountJSON), Password);
        }

        internal static Account AddAccount(Account account, string Password)
        {
            if (account?.Valid == true && account.UserID > 0 && !string.IsNullOrWhiteSpace(account.Username))
            {

                Account exists = AccountsList.AsReadOnly().FirstOrDefault(acc => acc.UserID == account.UserID);

                if (exists != null)
                {
                    exists.SecurityToken = account.SecurityToken;
                    exists.CSRFToken = null;
                    exists.TokenSet = default;
                    exists.Valid = true;
                    exists.Username = account.Username;
                    account = exists;
                    if (!string.IsNullOrEmpty(Password)) exists.Password = Password;
                    exists.LastUse = DateTime.Now;

                    Instance.RefreshView(exists);
                }
                else
                {
                    if (!string.IsNullOrEmpty(Password)) account.Password = Password;
                    AccountsList.Add(account);

                    Instance.RefreshView(account);
                }

                LastValidAccount = account;
                SaveAccounts(true);

                return account;
            }

            return null;
        }

        public static string ShowDialog(string text, string caption, string defaultText = "", bool big = false) // tbh pasted from stackoverflow
        {
            using var prompt = new Form
            {
                ClientSize = new Size(340, big ? 360 : 106),
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowInTaskbar = false,
                ShowIcon = false,
                Text = caption,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = ThemeEditor.FormsBackground,
                ForeColor = ThemeEditor.FormsForeground
            };

            var label = new Label { Left = 15, Top = 12, Text = text, AutoSize = true, MaximumSize = new Size(310, 0) };
            Control input = big ? (Control)new RichTextBox { DetectUrls = false } : new TextBox();
            input.Text = defaultText;
            input.Bounds = new Rectangle(15, big ? 50 : 34, 310, big ? 254 : 22);
            var confirmation = new Button { Text = "OK", Left = 229, Width = 96, Top = big ? 318 : 68, Height = 26, DialogResult = DialogResult.OK };

            prompt.Controls.AddRange(new[] { input, confirmation, label });
            if (!big) prompt.AcceptButton = confirmation;
            prompt.Controls.ApplyTheme();
            prompt.Rescale();
            SetDarkBar(prompt.Handle);

            return prompt.ShowDialog(Instance) == DialogResult.OK ? input.Text : "/UC";
        }

        private void AccountManager_Load(object sender, EventArgs e)
        {
            PasswordPanel.Dock = DockStyle.Fill;

            string AFN = Path.Combine(Directory.GetCurrentDirectory(), "Auto Update.exe");
            string AU2FN = Path.Combine(Directory.GetCurrentDirectory(), "AU.exe");

            if (File.Exists(AFN)) File.Delete(AFN);
            if (File.Exists(AU2FN)) File.Delete(AU2FN);

            DirectoryInfo UpdateDir = new DirectoryInfo(Path.Combine(Environment.CurrentDirectory, "Update"));

            if (UpdateDir.Exists)
                UpdateDir.RecursiveDelete();

            afform = new ArgumentsForm();
            ServerListForm = new ServerList();
            UtilsForm = new AccountUtils();
            ImportAccountsForm = new ImportForm();
            FieldsForm = new AccountFields();
            ThemeForm = new ThemeEditor();
            RGForm = new RecentGamesForm();

            MainClient = new RestClient("https://www.roblox.com/");
            AvatarClient = new RestClient("https://avatar.roblox.com/");
            AuthClient = new RestClient("https://auth.roblox.com/");
            EconClient = new RestClient("https://economy.roblox.com/");
            AccountClient = new RestClient("https://accountsettings.roblox.com/");
            GameJoinClient = new RestClient(new RestClientOptions("https://gamejoin.roblox.com/") { UserAgent = "Roblox/WinInet" });
            UsersClient = new RestClient("https://users.roblox.com");
            FriendsClient = new RestClient("https://friends.roblox.com");
            Web13Client = new RestClient("https://web.roblox.com/");

            if (File.Exists(SaveFilePath))
                LoadAccounts();
            else
                ResetEncryption();

            ApplyTheme();

            RGForm.RecentGameSelected += (sender, e) => { PlaceID.Text = e.Game.Details?.placeId.ToString(); };

            PlaceID.Text = General.Exists("SavedPlaceId") ? General.Get("SavedPlaceId") : "5315046213";
            UserID.Text = General.Exists("SavedFollowUser") ? General.Get("SavedFollowUser") : string.Empty;
            UserID.KeyDown += (sender, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                Follow.PerformClick();
            };

            if (!Developer.Get<bool>("DevMode"))
            {
                AccountsStrip.Items.Remove(viewFieldsToolStripMenuItem);
                AccountsStrip.Items.Remove(getAuthenticationTicketToolStripMenuItem);
                AccountsStrip.Items.Remove(copyRbxplayerLinkToolStripMenuItem);
                AccountsStrip.Items.Remove(copySecurityTokenToolStripMenuItem);
                AccountsStrip.Items.Remove(copyAppLinkToolStripMenuItem);
            }
            else
                ArgumentsB.Visible = true;

            if (General.Get<bool>("HideUsernames"))
                HideUsernamesCheckbox.Checked = true;

            if (!General.Get<bool>("DisableAgingAlert"))
                Username.Renderer = new AccountRenderer();

            try
            {
                if (Developer.Get<bool>("EnableWebServer"))
                {
                    string Port = WebServer.Exists("WebServerPort") ? WebServer.Get("WebServerPort") : "7963";

                    List<string> Prefixes = new List<string>() { $"http://localhost:{Port}/" };

                    if (WebServer.Get<bool>("AllowExternalConnections"))
                        if (Program.Elevated)
                            Prefixes.Add($"http://*:{Port}/");
                        else
                            using (Process proc = new Process() { StartInfo = new ProcessStartInfo(AppDomain.CurrentDomain.FriendlyName, "-adminRequested") { Verb = "runas" } })
                                try
                                {
                                    proc.Start();
                                    Environment.Exit(1);
                                }
                                catch { }


                    AltManagerWS = new WebServer(SendResponse, Prefixes.ToArray());
                    AltManagerWS.Run();
                }
            }
            catch (Exception x) { Utilities.ShowMessage($"Failed to start webserver!\n\n{x}", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Error); }

            Task.Run(() =>
            {
                WebClient WC = new WebClient();
                string VersionJSON = WC.DownloadString("https://clientsettings.roblox.com/v1/client-version/WindowsPlayer");

                if (JObject.Parse(VersionJSON).TryGetValue("clientVersionUpload", out JToken token))
                    CurrentVersion = token.Value<string>();
            });

            IniSettings.Save("RAMSettings.ini");

            PlaceID.AutoCompleteCustomSource = new AutoCompleteStringCollection();
            PlaceID.AutoCompleteMode = AutoCompleteMode.Suggest;
            PlaceID.AutoCompleteSource = AutoCompleteSource.CustomSource;

            Task.Run(LoadRecentGames);
            Task.Run(RobloxProcess.UpdateMatches);

            if (General.Get<bool>("ShuffleJobId"))
                ShuffleIcon_Click(null, EventArgs.Empty);

            if (General.Get<bool>("AutoCookieRefresh"))
            {
                AutoCookieRefresh = new System.Timers.Timer(60000 * 5) { Enabled = true };
                AutoCookieRefresh.Elapsed += async (s, e) =>
                {
                    int Count = 0;

                    foreach (var Account in AccountsList)
                    {
                        if (Account.GetField("NoCookieRefresh") != "true" && (DateTime.Now - Account.LastUse).TotalDays > 20 && (DateTime.Now - Account.LastAttemptedRefresh).TotalDays >= 7)
                        {
                            Program.Logger.Info($"Attempting to refresh {Account.Username} | Last Use: {Account.LastUse}");

                            Account.LastAttemptedRefresh = DateTime.Now;

                            if (Account.LogOutOfOtherSessions(true)) Count++;

                            await Task.Delay(5000);
                        }
                    };
                };
            }

            var PresenceTimer = new System.Timers.Timer(60000 * 2) { Enabled = true };
            PresenceTimer.Elapsed += (s, e) => AccountsView.InvokeIfRequired(async () => await UpdatePresence());
        }

        public void ApplyTheme()
        {
            Icon = ThemeEditor.FormsBackground.GetBrightness() < 0.5f ? Properties.Resources.team_KX4_icon_white : Properties.Resources.team_KX4_icon;
            BackColor = ThemeEditor.FormsBackground;
            ForeColor = ThemeEditor.FormsForeground;

            if (AccountsView.BackColor != ThemeEditor.AccountBackground || AccountsView.ForeColor != ThemeEditor.AccountForeground)
            {
                AccountsView.BackColor = ThemeEditor.AccountBackground;
                AccountsView.ForeColor = ThemeEditor.AccountForeground;

                RefreshView();
            }

            var header = new HeaderFormatStyle();
            header.SetBackColor(ThemeEditor.ButtonsBackground);
            header.SetForeColor(ThemeEditor.ButtonsForeground);
            header.Hot.BackColor = ControlPaint.Light(ThemeEditor.ButtonsBackground, 0.08f);
            header.Pressed.BackColor = ThemeEditor.ButtonsBorder;
            AccountsView.HeaderUsesThemes = false;
            AccountsView.HeaderFormatStyle = header;
            AccountsView.HeaderStyle = ThemeEditor.ShowHeaders ? (AccountsView.ShowGroups ? ColumnHeaderStyle.Nonclickable : ColumnHeaderStyle.Clickable) : ColumnHeaderStyle.None;
            AccountsView.CellEditActivation = ObjectListView.CellEditActivateMode.DoubleClick;

            Controls.ApplyTheme();
            var background = ThemeEditor.ButtonsBackground;
            bool dark = background.GetBrightness() < 0.5f;
            foreach (var button in new Button[] { Add, Remove, OpenBrowser, Follow, JoinServer, CheckSessionButton })
            {
                button.FlatAppearance.MouseOverBackColor = dark ? ControlPaint.Light(background, 0.08f) : ControlPaint.Dark(background, 0.04f);
                button.FlatAppearance.MouseDownBackColor = dark ? ControlPaint.Light(background, 0.15f) : ControlPaint.Dark(background, 0.09f);
            }
            foreach (var menu in new[] { AddAccountsStrip, OpenBrowserStrip })
            {
                menu.BackColor = background;
                menu.ForeColor = ThemeEditor.ButtonsForeground;
                menu.ShowImageMargin = false;
            }
            SaveTooltip.BackColor = ThemeEditor.FormsBackground;
            SaveTooltip.ForeColor = ThemeEditor.FormsForeground;

            afform.ApplyTheme();
            ServerListForm.ApplyTheme();
            UtilsForm.ApplyTheme();
            ImportAccountsForm.ApplyTheme();
            FieldsForm.ApplyTheme();
            ThemeForm.ApplyTheme();
            RGForm.ApplyTheme();

            ControlForm?.ApplyTheme();
            SettingsForm?.ApplyTheme();
        }

        private async void LoadRecentGames()
        {
            RecentGames = new List<Game>();

            if (File.Exists(RecentGamesFilePath))
            {
                List<Game> Games = JsonConvert.DeserializeObject<List<Game>>(File.ReadAllText(RecentGamesFilePath));

                RGForm.LoadGames(Games);

                foreach (Game RG in Games)
                    await AddRecentGame(RG, true);
            }
        }

        private async Task AddRecentGame(Game RG, bool Loading = false)
        {
            await RG.WaitForDetails();

            RecentGames.RemoveAll(g => g?.Details?.placeId == RG.Details?.placeId);

            while (RecentGames.Count > General.Get<int>("MaxRecentGames"))
            {
                this.InvokeIfRequired(() => PlaceID.AutoCompleteCustomSource.Remove(RecentGames[0].Details?.filteredName));
                RecentGames.RemoveAt(0);
            }

            RecentGames.Add(RG);

            this.InvokeIfRequired(() => PlaceID.AutoCompleteCustomSource.Add(RG.Details.filteredName));

            if (!Loading)
            {
                this.InvokeIfRequired(() => RecentGameAdded?.Invoke(this, new GameArgs(RG)));

                lock (rgSaveLock)
                    File.WriteAllText(RecentGamesFilePath, JsonConvert.SerializeObject(RecentGames));
            }
        }

        private readonly List<ServerData> AttemptedJoins = new List<ServerData>();

        private string WebServerResponse(object Message, bool Success) => JsonConvert.SerializeObject(new { Success, Message });

        private string SendResponse(HttpListenerContext Context)
        {
            HttpListenerRequest request = Context.Request;

            bool V2 = request.Url.AbsolutePath.StartsWith("/v2/");
            string AbsolutePath = V2 ? request.Url.AbsolutePath.Substring(3) : request.Url.AbsolutePath;

            string Reply(string Response, bool Success = false, int Code = -1, string Raw = null)
            {
                Context.Response.StatusCode = Code > 0 ? Code : (Success ? 200 : 400);

                return V2 ? WebServerResponse(Response, Success) : (Raw ?? Response);
            }

            if (!request.IsLocal && !WebServer.Get<bool>("AllowExternalConnections")) return Reply("External connections are not allowed", false, 401, string.Empty);
            if (AbsolutePath == "/favicon.ico") return ""; // always return nothing

            if (AbsolutePath == "/Running") return Reply("Rogue Account Manager is running", true, Raw: "true");

            string Body = new StreamReader(request.InputStream).ReadToEnd();
            string Method = AbsolutePath.Substring(1);
            string Account = request.QueryString["Account"];
            string Password = request.QueryString["Password"];

            string configuredPassword = WebServer.Get("Password");
            bool authorized = configuredPassword?.Length >= 6 && Password == configuredPassword;
            if (WebServer.Get<bool>("EveryRequestRequiresPassword") && !authorized) return Reply("Invalid Password", false, 401, "Invalid Password");

            if ((Method == "GetCookie" || Method == "GetAccounts" || Method == "GetAccountsJson" || Method == "LaunchAccount" || Method == "FollowUser") && !authorized) return Reply("Invalid Password", false, 401, "Invalid Password");

            if (Method == "GetAccounts")
            {
                if (!WebServer.Get<bool>("AllowGetAccounts")) return Reply("Method `GetAccounts` not allowed", false, 401, "Method not allowed");

                string Names = "";
                string GroupFilter = request.QueryString["Group"];

                foreach (Account acc in AccountsList)
                {
                    if (!string.IsNullOrEmpty(GroupFilter) && acc.Group != GroupFilter) continue;

                    Names += acc.Username + ",";
                }

                string names = Names.TrimEnd(',');
                return Reply(names, true, Raw: names);
            }

            if (Method == "GetAccountsJson")
            {
                if (!WebServer.Get<bool>("AllowGetAccounts")) return Reply("Method `GetAccountsJson` not allowed", false, 401, "Method not allowed");

                string GroupFilter = request.QueryString["Group"];
                bool ShowCookies = authorized && request.QueryString["IncludeCookies"] == "true" && WebServer.Get<bool>("AllowGetCookie");

                List<object> Objects = new List<object>();

                foreach (Account acc in AccountsList)
                {
                    if (!string.IsNullOrEmpty(GroupFilter) && acc.Group != GroupFilter) continue;

                    object AccountObject = new
                    {
                        acc.Username,
                        acc.UserID,
                        acc.Alias,
                        acc.Description,
                        acc.Group,
                        acc.CSRFToken,
                        LastUsed = acc.LastUse.ToRobloxTick(),
                        Cookie = ShowCookies ? acc.SecurityToken : null,
                        acc.Fields,
                    };

                    Objects.Add(AccountObject);
                }

                return Reply(JsonConvert.SerializeObject(Objects), true);
            }

            if (Method == "ImportCookie")
            {
                Account New = AddAccount(request.QueryString["Cookie"]);

                bool Success = New != null;

                return Reply(Success ? "Cookie successfully imported" : "[ImportCookie] An error was encountered importing the cookie", Success, Raw: Success ? "true" : "false");
            }

            if (string.IsNullOrEmpty(Account)) return Reply("Empty Account", false);

            Account account = AccountsList.FirstOrDefault(x => x.Username == Account || x.UserID.ToString() == Account);

            if (account == null || !account.GetCSRFToken(out string Token)) return Reply("Invalid Account, the account's cookie may have expired and resulted in the account being logged out", false, Raw: "Invalid Account");

            if (Method == "GetCookie")
            {
                if (!WebServer.Get<bool>("AllowGetCookie")) return Reply("Method `GetCookie` not allowed", false, 401, "Method not allowed");

                return Reply(account.SecurityToken, true);
            }

            if (Method == "LaunchAccount")
            {
                if (!WebServer.Get<bool>("AllowLaunchAccount")) return Reply("Method `LaunchAccount` not allowed", false, 401, "Method not allowed");

                bool ValidPlaceId = long.TryParse(request.QueryString["PlaceId"], out long PlaceId); if (!ValidPlaceId) return Reply("Invalid PlaceId provided", false, Raw: "Invalid PlaceId");

                string JobID = !string.IsNullOrEmpty(request.QueryString["JobId"]) ? request.QueryString["JobId"] : "";
                string FollowUser = request.QueryString["FollowUser"];
                string JoinVIP = request.QueryString["JoinVIP"];

                _ = account.JoinServer(PlaceId, JobID, FollowUser == "true", JoinVIP == "true");

                return Reply($"Launched {Account} to {PlaceId}", true);
            }

            if (Method == "FollowUser") // https://github.com/ic3w0lf22/Roblox-Account-Manager/pull/52
            {
                if (!WebServer.Get<bool>("AllowLaunchAccount")) return Reply("Method `FollowUser` not allowed", false, 401, "Method not allowed");

                string User = request.QueryString["Username"]; if (string.IsNullOrEmpty(User)) return Reply("Invalid Username Parameter", false);

                if (!GetUserID(User, out long UserId, out var Response))
                    return Reply("Failed to look up the username.", false);

                _ = account.JoinServer(UserId, "", true);

                return Reply($"Joining {User}'s game on {Account}", true);
            }

            if (Method == "GetCSRFToken") return Reply(Token, true);
            if (Method == "GetAlias") return Reply(account.Alias, true);
            if (Method == "GetDescription") return Reply(account.Description, true);

            if (Method == "BlockUser" && !string.IsNullOrEmpty(request.QueryString["UserId"]))
                try
                {
                    var Res = account.BlockUserId(request.QueryString["UserId"], Context: Context);

                    return Reply(Res.Content, Res.IsSuccessful, (int)Res.StatusCode);
                }
                catch (Exception x) { return Reply(x.Message, false, 500); }
            if (Method == "UnblockUser" && !string.IsNullOrEmpty(request.QueryString["UserId"]))
                try
                {
                    var Res = account.UnblockUserId(request.QueryString["UserId"], Context: Context);

                    return Reply(Res.Content, Res.IsSuccessful, (int)Res.StatusCode);
                }
                catch (Exception x) { return Reply(x.Message, false, 500); }
            if (Method == "GetBlockedList") try
                {
                    var Res = account.GetBlockedList(Context);

                    return Reply(Res.Content, Res.IsSuccessful, (int)Res.StatusCode);
                }
                catch (Exception x) { return Reply(x.Message, false, 500); }
            if (Method == "UnblockEveryone" && account.UnblockEveryone(out string UbRes) is bool UbSuccess) return Reply(UbRes, UbSuccess);

            if (Method == "SetServer" && !string.IsNullOrEmpty(request.QueryString["PlaceId"]) && !string.IsNullOrEmpty(request.QueryString["JobId"]))
            {
                string RSP = account.SetServer(Convert.ToInt64(request.QueryString["PlaceId"]), request.QueryString["JobId"], out bool Success);

                return Reply(RSP, Success);
            }

            if (Method == "SetRecommendedServer")
            {
                int attempts = 0;
                string res = "-1";

                for (int i = RBX_Alt_Manager.ServerList.servers.Count - 1; i > 0; i--)
                {
                    if (attempts > 10)
                        return Reply("Too many failed attempts", false);

                    ServerData server = RBX_Alt_Manager.ServerList.servers[i];

                    if (AttemptedJoins.FirstOrDefault(x => x.id == server.id) != null) continue;
                    if (AttemptedJoins.Count > 100) AttemptedJoins.Clear();

                    AttemptedJoins.Add(server);

                    attempts++;

                    res = account.SetServer(!string.IsNullOrEmpty(request.QueryString["PlaceId"]) ? Convert.ToInt64(request.QueryString["PlaceId"]) : RBX_Alt_Manager.ServerList.CurrentPlaceID, server.id, out bool iSuccess);

                    if (iSuccess)
                        return Reply(res, iSuccess);
                }

                bool Success = !string.IsNullOrEmpty(res);

                return Reply(Success ? "Failed" : res, Success);
            }

            if (Method == "GetField" && !string.IsNullOrEmpty(request.QueryString["Field"])) return Reply(account.GetField(request.QueryString["Field"]), true);

            if (Method == "SetField" && !string.IsNullOrEmpty(request.QueryString["Field"]) && !string.IsNullOrEmpty(request.QueryString["Value"]))
            {
                if (!WebServer.Get<bool>("AllowAccountEditing")) return Reply("Method `SetField` not allowed", false, 401, "Method not allowed");

                account.SetField(request.QueryString["Field"], request.QueryString["Value"]);

                return Reply($"Set Field {request.QueryString["Field"]} to {request.QueryString["Value"]} for {account.Username}", true);
            }
            if (Method == "RemoveField" && !string.IsNullOrEmpty(request.QueryString["Field"]))
            {
                if (!WebServer.Get<bool>("AllowAccountEditing")) return Reply("Method `RemoveField` not allowed", false, 401, "Method not allowed");

                account.RemoveField(request.QueryString["Field"]);

                return Reply($"Removed Field {request.QueryString["Field"]} from {account.Username}", true);
            }

            if (Method == "SetAvatar" && Body.TryParseJson(out object _))
            {
                account.SetAvatar(Body);

                return Reply($"Attempting to set avatar of {account.Username} to {Body}", true);
            }

            if (Method == "SetAlias" && !string.IsNullOrEmpty(Body))
            {
                if (!WebServer.Get<bool>("AllowAccountEditing")) return Reply("Method `SetAlias` not allowed", false, Raw: "Method not allowed");

                account.Alias = Body;
                UpdateAccountView(account);

                return Reply($"Set Alias of {account.Username} to {Body}", true);
            }
            if (Method == "SetDescription" && !string.IsNullOrEmpty(Body))
            {
                if (!WebServer.Get<bool>("AllowAccountEditing")) return Reply("Method `SetDescription` not allowed", false, Raw: "Method not allowed");

                account.Description = Body;
                UpdateAccountView(account);

                return Reply($"Set Description of {account.Username} to {Body}", true);
            }
            if (Method == "AppendDescription" && !string.IsNullOrEmpty(Body))
            {
                if (!WebServer.Get<bool>("AllowAccountEditing")) return V2 ? WebServerResponse("Method `AppendDescription` not allowed", false) : "Method not allowed";

                account.Description += Body;
                UpdateAccountView(account);

                return Reply($"Appended Description of {account.Username} with {Body}", true);
            }

            return Reply("404 not found", false, 404);
        }

        public void SetChromiumDownloadState(bool active, int percentage)
        {
            IsDownloadingChromium = active;

            this.InvokeIfRequired(() =>
            {
                Add.Visible = !active;
                Remove.Visible = !active;
                DownloadProgressBar.Visible = active;
                DLChromiumLabel.Visible = active;
                DownloadProgressBar.Value = Math.Max(0, Math.Min(100, percentage));
            });
        }

        private void AccountManager_Shown(object sender, EventArgs e)
        {
            if (!UpdateMultiRoblox())
            {
                General.Set("EnableMultiRbx", "false");
                IniSettings.Save("RAMSettings.ini");
                if (!General.Get<bool>("HideRbxAlert"))
                    Utilities.ShowMessage("Multi Roblox is unavailable. Close Roblox and try enabling it again in Settings.", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            UpdateAccountStatus();

            Utilities.EnsureStartMenuShortcut();
            SetUpdateChecks(General.Get<bool>("CheckForUpdates"));

            if (AccountControl.Get<bool>("StartOnLaunch"))
                LaunchNexus.PerformClick();
        }

        private bool checkingUpdates;
        private string notifiedVersion;
        private Form updateWindow;

        internal void SetUpdateChecks(bool enabled)
        {
            UpdateTimer.Enabled = enabled;
            if (enabled) UpdateTimer_Tick(this, EventArgs.Empty);
            else updateWindow?.Close();
        }

        private async void UpdateTimer_Tick(object sender, EventArgs e)
        {
            if (checkingUpdates || !UpdateTimer.Enabled || IsDisposed || Disposing) return;
            checkingUpdates = true;
            try
            {
                using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
                var release = await UpdateRelease.GetLatestAsync(client);
                if (IsDisposed || Disposing || !UpdateTimer.Enabled || release == null || release.DisplayVersion == notifiedVersion) return;
                updateWindow?.Close();
                ShowUpdateWindow(release);
                notifiedVersion = release.DisplayVersion;
            }
            catch (Exception ex) { Program.Logger.Warn($"[Update] {ex.GetType().Name}"); }
            finally { checkingUpdates = false; }
        }

        private void ShowUpdateWindow(UpdateRelease release)
        {
            var window = new Form
            {
                Text = "Update available",
                FormBorderStyle = FormBorderStyle.FixedDialog,
                StartPosition = FormStartPosition.CenterParent,
                ShowInTaskbar = false,
                ShowIcon = false,
                MinimizeBox = false,
                MaximizeBox = false,
                ClientSize = new Size(320, 96),
                BackColor = ThemeEditor.FormsBackground,
                ForeColor = ThemeEditor.FormsForeground
            };
            var label = new Label { Text = $"Version {release.DisplayVersion} is available.", Bounds = new Rectangle(14, 10, 292, 32), TextAlign = ContentAlignment.MiddleLeft };
            var later = new Button { Text = "Later", Bounds = new Rectangle(94, 54, 100, 28) };
            var update = new Button { Text = "Update", Bounds = new Rectangle(206, 54, 100, 28) };
            later.Click += (sender, args) => window.Close();
            update.Click += (sender, args) =>
            {
                try
                {
                    string path = Path.Combine(Environment.CurrentDirectory, "Auto Update.exe");
                    File.Copy(Application.ExecutablePath, path, true);
                    Process.Start(path, "-update");
                    Environment.Exit(1);
                }
                catch (Exception ex) { Utilities.ShowMessage(window, ex.Message, "Update", MessageBoxButtons.OK, MessageBoxIcon.Error); }
            };
            window.Controls.AddRange(new Control[] { label, later, update });
            window.CancelButton = later;
            window.Rescale();
            window.Controls.ApplyTheme();
            SetDarkBar(window.Handle);
            window.FormClosed += (sender, args) => updateWindow = null;
            updateWindow = window;
            window.Show(this);
        }

        public bool UpdateMultiRoblox()
        {
            if (!General.Get<bool>("EnableMultiRbx"))
            {
                ReleaseMultiRoblox();
                return true;
            }

            if (rbxMultiMutex != null) return true;
            try
            {
                const string legacyName = "ROBLOX_singletonEvent";
                try { legacyMultiMutex = AcquireInstanceMutex(legacyName); }
                catch (WaitHandleCannotBeOpenedException)
                {
                    legacyMultiEvent = EventWaitHandle.OpenExisting(legacyName, System.Security.AccessControl.EventWaitHandleRights.Synchronize);
                }
                rbxMultiMutex = AcquireInstanceMutex("ROBLOX_singletonMutex");
                return true;
            }
            catch (Exception ex)
            {
                ReleaseMultiRoblox();
                Program.Logger.Warn($"[MultiRoblox] {ex.GetType().Name}");
                return false;
            }
        }

        private static Mutex AcquireInstanceMutex(string name)
        {
            var candidate = new Mutex(true, name, out bool created);
            if (created) return candidate;
            try
            {
                if (candidate.WaitOne(0)) return candidate;
            }
            catch (AbandonedMutexException) { return candidate; }
            catch
            {
                candidate.Dispose();
                throw;
            }
            candidate.Dispose();
            throw new InvalidOperationException("Multi Roblox is already in use.");
        }

        private static void ReleaseMultiRoblox()
        {
            foreach (var mutex in new[] { rbxMultiMutex, legacyMultiMutex })
            {
                if (mutex == null) continue;
                mutex.ReleaseMutex();
                mutex.Dispose();
            }
            rbxMultiMutex = legacyMultiMutex = null;
            legacyMultiEvent?.Dispose();
            legacyMultiEvent = null;
        }

        private void Remove_Click(object sender, EventArgs e)
        {
            if (AccountsView.SelectedObjects.Count > 1)
            {
                DialogResult result = Utilities.ShowMessage($"Are you sure you want to remove {AccountsView.SelectedObjects.Count} accounts?", "Remove Accounts", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                if (result == DialogResult.Yes)
                {
                    foreach (Account acc in AccountsView.SelectedObjects)
                        AccountsList.Remove(acc);

                    RefreshView();

                    SaveAccounts();
                }
            }
            else if (SelectedAccount != null)
            {
                DialogResult result = Utilities.ShowMessage($"Are you sure you want to remove {SelectedAccount.Username}?", "Remove Account", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                if (result == DialogResult.Yes)
                {
                    AccountsList.RemoveAll(x => x == SelectedAccount);

                    RefreshView();

                    SaveAccounts();
                }
            }
        }

        private async void Add_Click(object sender, EventArgs e)
        {
            if (!Add.Enabled) return;
            Add.Text = "Signing in...";
            Add.Enabled = false;
            bulkUserPassToolStripMenuItem.Enabled = false;
            try
            {
                var account = await BrowserLogin.SignInAsync(this);
                if (account != null && !IsDisposed) AddAccount(account, string.Empty);
            }
            catch (Exception ex)
            {
                Program.Logger.Warn($"[AddAccount] {ex.GetType().Name}");
                if (!IsDisposed) Utilities.ShowMessage(ex.Message, "Add Account", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (!IsDisposed)
                {
                    Add.Text = "Add Account";
                    Add.Enabled = true;
                    bulkUserPassToolStripMenuItem.Enabled = true;
                }
            }
        }

        private void DownloadProgressBar_Click(object sender, EventArgs e)
        {
            Utilities.ShowMessage("Chromium is currently being installed. Please try again when the download finishes.", "Add Account", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void DLChromiumLabel_Click(object sender, EventArgs e) => DownloadProgressBar_Click(sender, e);

        private void manualToolStripMenuItem_Click(object sender, EventArgs e) => Add.PerformClick();

        private void addAccountsToolStripMenuItem_Click(object sender, EventArgs e) => Add.PerformClick();

        private void byCookieToolStripMenuItem_Click(object sender, EventArgs e)
        {
            ImportAccountsForm.Show();
            ImportAccountsForm.WindowState = FormWindowState.Normal;
            ImportAccountsForm.BringToFront();
        }

        private const int UserPassLoginGapMs = 8000;

        private async void bulkUserPassToolStripMenuItem_Click(object sender, EventArgs e)
        {
            const string title = "User:Pass (Chromium)";
            string input = ShowDialog("Enter one username:password per line.\nComplete any verification in Chromium.", title, big: true);
            if (input == "/UC") return;

            var lines = input.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(line => line.Trim()).Where(line => line.Length > 0).ToArray();
            string previousTitle = Text;
            var failures = new List<string>();
            int added = 0;
            bool startedLogin = false;
            var size = new System.Numerics.Vector2(455, 485);
            AccountBrowser.CreateGrid(size);
            bulkUserPassToolStripMenuItem.Enabled = false;
            Add.Text = "Adding...";
            Add.Enabled = false;
            try
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    Text = $"{title} ({i + 1}/{lines.Length})";
                    int separator = lines[i].IndexOf(':');
                    if (separator < 1 || separator == lines[i].Length - 1 || string.IsNullOrWhiteSpace(lines[i].Substring(0, separator)))
                    {
                        failures.Add($"Entry {i + 1} needs a username and password.");
                        continue;
                    }

                    if (startedLogin) await Task.Delay(UserPassLoginGapMs);
                    if (IsDisposed || Disposing) return;
                    startedLogin = true;
                    try
                    {
                        Text = $"{title} ({i + 1}/{lines.Length}) - Signing in";
                        var browser = new AccountBrowser { Index = i, Size = size };
                        await browser.Login(lines[i].Substring(0, separator).Trim(), lines[i].Substring(separator + 1));
                        added++;
                    }
                    catch (AccountBrowser.VerificationException ex)
                    {
                        failures.Add($"Stopped at entry {i + 1}. {ex.Message}");
                        break;
                    }
                    catch (AccountBrowser.LoginPageException ex)
                    {
                        failures.Add($"Stopped at entry {i + 1}. {ex.Message}");
                        break;
                    }
                    catch (Exception ex)
                    {
                        Program.Logger.Warn($"[UserPass] Entry {i + 1}: {ex.GetType().Name}");
                        failures.Add($"Entry {i + 1} could not be added. {ex.Message}");
                    }
                }

                if (!IsDisposed && failures.Count > 0)
                    Utilities.ShowMessage(this, $"Added {added} of {lines.Length} accounts.\n\n{string.Join("\n", failures)}", title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (!IsDisposed)
                {
                    Text = previousTitle;
                    Add.Text = "Add Account";
                    bulkUserPassToolStripMenuItem.Enabled = true;
                    Add.Enabled = true;
                }
            }
        }


        private bool checkingSessions;

        internal void UpdateAccountStatus()
        {
            if (AccountsView == null || AccountsList == null || IsDisposed) return;
            int selected = AccountsView.SelectedObjects.Count;
            AccountStatusLabel.Text = $"{AccountsList.Count} accounts   ·   {selected} selected   ·   Multi Roblox {(MultiRobloxActive ? "on" : "off")}";
            CheckSessionButton.Enabled = LauncherToken != null ? !LauncherToken.IsCancellationRequested : !checkingSessions && selected > 0 && JoinServer.Enabled;
            Remove.Enabled = selected > 0;
            OpenBrowser.Enabled = selected > 0 && !openingBrowser;
        }

        private async void CheckSessionButton_Click(object sender, EventArgs e)
        {
            if (LauncherToken != null)
            {
                CancelLaunching();
                CheckSessionButton.Text = "Cancelling...";
                UpdateAccountStatus();
                return;
            }

            var accounts = AccountsView.SelectedObjects.Cast<Account>().ToList();
            if (checkingSessions || accounts.Count == 0) return;
            checkingSessions = true;
            UpdateAccountStatus();
            var failed = new List<string>();
            try
            {
                for (int i = 0; i < accounts.Count; i++)
                {
                    if (IsDisposed || Disposing) return;
                    CheckSessionButton.Text = $"Checking {i + 1} of {accounts.Count}...";
                    try { await accounts[i].ConfirmSessionAsync(); }
                    catch (Exception ex)
                    {
                        failed.Add(HideUsernamesCheckbox.Checked ? $"Entry {i + 1}" : accounts[i].Username);
                        Program.Logger.Warn($"[CheckSession] {ex.GetType().Name}");
                    }
                }
                if (IsDisposed) return;
                string message = $"{accounts.Count - failed.Count} of {accounts.Count} sessions verified.";
                if (failed.Count > 0) message += $"\n\nCould not verify:\n{string.Join("\n", failed)}";
                Utilities.ShowMessage(message, "Check Sessions");
            }
            finally
            {
                checkingSessions = false;
                if (!IsDisposed)
                {
                    CheckSessionButton.Text = "Check Sessions";
                    UpdateAccountStatus();
                }
            }
        }

        private void AccountsView_SelectedIndexChanged(object sender, EventArgs e)
        {
            UpdateAccountStatus();
            if (AccountsView.SelectedItems.Count != 1)
            {
                SelectedAccount = null;
                SelectedAccountItem = null;

                if (AccountsView.SelectedObjects.Count > 1)
                    SelectedAccounts = AccountsView.SelectedObjects.Cast<Account>().ToList();

                return;
            }

            SelectedAccount = AccountsView.SelectedObject as Account;
            SelectedAccountItem = AccountsView.SelectedItem;

            if (SelectedAccount == null) return;

            AccountsView.HideSelection = false;

            Alias.Text = SelectedAccount.Alias;
            DescriptionBox.Text = SelectedAccount.Description;

            if (!string.IsNullOrEmpty(SelectedAccount.GetField("SavedPlaceId"))) PlaceID.Text = SelectedAccount.GetField("SavedPlaceId");
            if (!string.IsNullOrEmpty(SelectedAccount.GetField("SavedJobId"))) JobID.Text = SelectedAccount.GetField("SavedJobId");
        }

        private void SetAlias_Click(object sender, EventArgs e)
        {
            foreach (Account account in AccountsView.SelectedObjects)
                account.Alias = Alias.Text;

            RefreshView();
        }

        private void SetDescription_Click(object sender, EventArgs e)
        {
            foreach (Account account in AccountsView.SelectedObjects)
                account.Description = DescriptionBox.Text;

            RefreshView();
        }

        private async void JoinServer_Click(object sender, EventArgs e)
        {
            Match IDMatch = Regex.Match(PlaceID.Text, @"\/games\/(\d+)[\/|\?]?"); // idiotproofing

            if (PlaceID.Text.Contains("privateServerLinkCode") && IDMatch.Success)
                JobID.Text = PlaceID.Text;

            Game G = RecentGames.FirstOrDefault(RG => RG.Details.filteredName == PlaceID.Text);

            if (G != null)
                PlaceID.Text = G.Details.placeId.ToString();

            PlaceID.Text = IDMatch.Success ? IDMatch.Groups[1].Value : Regex.Replace(PlaceID.Text, "[^0-9]", "");

            bool VIPServer = JobID.TextLength > 4 && JobID.Text.Substring(0, 4) == "VIP:";

            if (!long.TryParse(PlaceID.Text, out long PlaceId) || PlaceId <= 0)
            {
                Utilities.ShowMessage("Enter a valid Roblox place ID.", "Join Game");
                PlaceID.Focus();
                return;
            }

            if (!PlaceTimer.Enabled)
                _ = Task.Run(() => AddRecentGame(new Game(PlaceId)));

            string jobId = VIPServer ? JobID.Text.Substring(4) : JobID.Text;
            await LaunchSelectionAsync(PlaceId, jobId, false, VIPServer);
        }

        private async void Follow_Click(object sender, EventArgs e) => await LaunchSelectionAsync(0, "", true, false);

        private async Task LaunchSelectionAsync(long target, string jobId, bool followUser, bool vipServer)
        {
            var accounts = AccountsView.SelectedObjects.Cast<Account>().ToList();
            string title = followUser ? "Follow" : "Join Game";
            if (accounts.Count == 0)
            {
                Utilities.ShowMessage("Select an account first.", title);
                return;
            }
            if (accounts.Count > 1 && !MultiRobloxActive)
            {
                Utilities.ShowMessage("Enable Multi Roblox in Settings before launching multiple accounts.", title);
                return;
            }

            var button = followUser ? Follow : JoinServer;
            string label = button.Text;
            if (checkingSessions || !JoinServer.Enabled) return;
            Follow.Enabled = JoinServer.Enabled = false;
            CheckSessionButton.Enabled = false;
            try
            {
                if (followUser)
                {
                    string username = UserID.Text.Trim();
                    if (username.Length == 0)
                    {
                        Utilities.ShowMessage("Enter a Roblox username.", title);
                        UserID.Focus();
                        return;
                    }

                    button.Text = "Checking...";
                    RestResponse response = null;
                    long userId = 0;
                    if (!await Task.Run(() => GetUserID(username, out userId, out response, accounts[0])))
                    {
                        string message = response?.StatusCode == HttpStatusCode.Unauthorized
                            ? "Roblox rejected this account's session. Sign in again before following."
                            : response?.IsSuccessful == true ? "Check the username and try again."
                            : "Could not look up the username. Try again shortly.";
                        Utilities.ShowMessage(message, title);
                        return;
                    }

                    target = userId;
                    var status = await Presence.GetPresenceSingular(userId, accounts[0]);
                    if (status?.userPresenceType != UserPresenceType.InGame || !(status.placeId > 0))
                    {
                        string message = status == null ? "Roblox could not confirm this user's game status."
                            : "This user may be offline or have joins disabled.";
                        if (!Utilities.YesNoPrompt(title, message, "Try following anyway?", false)) return;
                    }
                }

                CancelLaunching();
                button.Text = followUser ? "Following..." : "Joining...";
                if (accounts.Count > 1)
                {
                    LauncherToken = new CancellationTokenSource();
                    CheckSessionButton.Text = "Cancel Launch";
                    UpdateAccountStatus();
                    await LaunchAccounts(accounts, target, jobId, followUser, vipServer);
                }
                else
                {
                    string result = await accounts[0].JoinServer(target, jobId, followUser, vipServer);
                    if (result != "Success") Utilities.ShowMessage(result, title);
                }
            }
            catch (Exception ex)
            {
                Program.Logger.Error($"[{title}] {ex.GetType().Name}");
                Utilities.ShowMessage("Could not start Roblox. Check your connection and try again.", title);
            }
            finally
            {
                LauncherToken?.Dispose();
                LauncherToken = null;
                if (!IsDisposed)
                {
                    button.Text = label;
                    Follow.Enabled = JoinServer.Enabled = true;
                    CheckSessionButton.Text = "Check Sessions";
                    UpdateAccountStatus();
                }
            }
        }

        private void ServerList_Click(object sender, EventArgs e)
        {
            if (AccountsList.Count == 0 || LastValidAccount == null)
                Utilities.ShowMessage("Some features may not work unless there is a valid account", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Warning);

            if (ServerListForm.Visible)
            {
                ServerListForm.WindowState = FormWindowState.Normal;
                ServerListForm.BringToFront();
            }
            else
                ServerListForm.Show();

            ServerListForm.Busy = false; // incase it somehow bugs out

            ServerListForm.StartPosition = FormStartPosition.Manual;
            ServerListForm.Top = Top;
            ServerListForm.Left = Right;
        }

        private void HideUsernamesCheckbox_CheckedChanged(object sender, EventArgs e)
        {
            General.Set("HideUsernames", HideUsernamesCheckbox.Checked ? "true" : "false");

            AccountsView.BeginUpdate();

            Username.Width = HideUsernamesCheckbox.Checked ? 0 : (int)(140 * Program.Scale);

            AccountsView.EndUpdate();
        }

        private void removeAccountToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (AccountsView.SelectedObjects.Count > 1)
            {
                DialogResult result = Utilities.ShowMessage($"Are you sure you want to remove {AccountsView.SelectedObjects.Count} accounts?", "Remove Accounts", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                if (result == DialogResult.Yes)
                {
                    foreach (Account acc in AccountsView.SelectedObjects)
                        AccountsList.Remove(acc);

                    RefreshView();
                    SaveAccounts();
                }
            }
            else if (SelectedAccount != null)
            {
                DialogResult result = Utilities.ShowMessage($"Are you sure you want to remove {SelectedAccount.Username}?", "Remove Account", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                if (result == DialogResult.Yes)
                {
                    AccountsList.Remove(SelectedAccount);

                    RefreshView();
                    SaveAccounts();
                }
            }
        }

        private void AccountManager_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (IsDownloadingChromium && !Utilities.YesNoPrompt("Rogue Account Manager", "Chromium is still being installed, exiting may interrupt the browser download", "Exit anyways?", false))
            {
                e.Cancel = true;

                return;
            }

            UpdateTimer.Stop();
            CancelLaunching();
            ReleaseMultiRoblox();
            AltManagerWS?.Stop();

            if (PlaceID == null || string.IsNullOrEmpty(PlaceID.Text)) return;

            General.Set("SavedPlaceId", PlaceID.Text);
            General.Set("SavedFollowUser", UserID.Text);
            IniSettings.Save("RAMSettings.ini");
        }

        private void BrowserButton_Click(object sender, EventArgs e)
        {
            if (SelectedAccount == null)
            {
                Utilities.ShowMessage("No Account Selected!");
                return;
            }

            UtilsForm.Show();
            UtilsForm.WindowState = FormWindowState.Normal;
            UtilsForm.BringToFront();
        }

        private void getAuthenticationTicketToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (SelectedAccount != null)
            {
                if (SelectedAccount.GetAuthTicket(out string STicket))
                    Clipboard.SetText(STicket);

                return;
            }

            if (SelectedAccounts.Count < 1) return;

            List<string> Tickets = new List<string>();

            foreach (Account acc in SelectedAccounts)
            {
                if (acc.GetAuthTicket(out string Ticket))
                    Tickets.Add($"{acc.Username}:{Ticket}");
            }

            if (Tickets.Count > 0)
                Clipboard.SetText(string.Join("\n", Tickets));
        }

        private void copyRbxplayerLinkToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (SelectedAccount == null) return;

            if (SelectedAccount.GetAuthTicket(out string Ticket))
            {
                bool HasJobId = string.IsNullOrEmpty(JobID.Text);
                double LaunchTime = Math.Floor((DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds * 1000);

                Random r = new Random();
                Clipboard.SetText(string.Format("<roblox-player://1/1+launchmode:play+gameinfo:{0}+launchtime:{4}+browsertrackerid:{5}+placelauncherurl:https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestGame{3}&placeId={1}{2}+robloxLocale:en_us+gameLocale:en_us>", Ticket, PlaceID.Text, HasJobId ? "" : ("&gameId=" + JobID.Text), HasJobId ? "" : "Job", LaunchTime, r.Next(100000, 130000).ToString() + r.Next(100000, 900000).ToString()));
            }
        }

        private void ArgumentsB_Click(object sender, EventArgs e)
        {
            if (afform != null)
                if (afform.Visible)
                    afform.HideForm();
                else
                    afform.ShowForm();
        }

        private void copySecurityTokenToolStripMenuItem_Click(object sender, EventArgs e)
        {
            List<string> Tokens = new List<string>();

            foreach (Account account in AccountsView.SelectedObjects)
                Tokens.Add(account.SecurityToken);

            Clipboard.SetText(string.Join("\n", Tokens));
        }

        private void copyUsernameToolStripMenuItem_Click(object sender, EventArgs e)
        {
            List<string> Usernames = new List<string>();

            foreach (Account account in AccountsView.SelectedObjects)
                Usernames.Add(account.Username);

            Clipboard.SetText(string.Join("\n", Usernames));
        }

        private void copyPasswordToolStripMenuItem_Click(object sender, EventArgs e)
        {
            List<string> Passwords = new List<string>();

            foreach (Account account in AccountsView.SelectedObjects)
                Passwords.Add($"{account.Password}");

            Clipboard.SetText(string.Join("\n", Passwords));
        }

        private void copyUserPassComboToolStripMenuItem_Click(object sender, EventArgs e)
        {
            List<string> Combos = new List<string>();

            foreach (Account account in AccountsView.SelectedObjects)
                Combos.Add($"{account.Username}:{account.Password}");

            Clipboard.SetText(string.Join("\n", Combos));
        }

        private void copyUserIdToolStripMenuItem_Click(object sender, EventArgs e)
        {
            List<string> UserIds = new List<string>();

            foreach (Account account in AccountsView.SelectedObjects)
                UserIds.Add(account.UserID.ToString());

            Clipboard.SetText(string.Join("\n", UserIds));
        }

        private void PlaceID_TextChanged(object sender, EventArgs e)
        {
            if (PlaceTimer.Enabled) PlaceTimer.Stop();

            PlaceTimer.Start();
        }

        private async void PlaceTimer_Tick(object sender, EventArgs e)
        {
            PlaceTimer.Stop();
            string placeId = PlaceID.Text;
            if (EconClient == null || !long.TryParse(placeId, out long id) || id <= 0)
            {
                CurrentPlace.Text = "Current Place";
                return;
            }

            RestRequest request = new RestRequest($"v2/assets/{id}/details", Method.Get);
            request.AddHeader("Accept", "application/json");
            RestResponse response = await EconClient.ExecuteAsync(request);

            if (IsDisposed || PlaceID.Text != placeId) return;
            CurrentPlace.Text = response.IsSuccessful && !string.IsNullOrWhiteSpace(response.Content) &&
                response.Content.TryParseJson(out ProductInfo placeInfo) && !string.IsNullOrWhiteSpace(placeInfo?.Name)
                ? placeInfo.Name : "Current Place";
        }

        private void moveToToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (AccountsView.SelectedObjects.Count == 0) return;

            string GroupName = ShowDialog("Group Name", "Move Account to Group", SelectedAccount != null ? SelectedAccount.Group : string.Empty);

            if (GroupName == "/UC") return; // User Cancelled
            if (string.IsNullOrEmpty(GroupName)) GroupName = "Default";

            foreach (Account acc in AccountsView.SelectedObjects)
                acc.Group = GroupName;

            RefreshView();
            SaveAccounts();
        }

        private void copyGroupToolStripMenuItem_Click(object sender, EventArgs e) => Clipboard.SetText(SelectedAccount?.Group ?? "No Account Selected");

        private void copyAppLinkToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (SelectedAccount == null) return;

            if (SelectedAccount.GetAuthTicket(out string Ticket))
            {
                double LaunchTime = Math.Floor((DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds * 1000);

                Random r = new Random();
                Clipboard.SetText(string.Format("<roblox-player://1/1+launchmode:app+gameinfo:{0}+launchtime:{1}+browsertrackerid:{2}+robloxLocale:en_us+gameLocale:en_us>", Ticket, LaunchTime, r.Next(500000, 600000).ToString() + r.Next(10000, 90000).ToString()));
            }
        }

        private void JoinDiscord_Click(object sender, EventArgs e) => Process.Start("https://discord.gg/MsEH7smXY8");

        private bool openingBrowser;

        private async void OpenBrowser_Click(object sender, EventArgs e)
        {
            if (openingBrowser) return;
            var accounts = AccountsView.SelectedObjects.Cast<Account>().ToList();
            if (accounts.Count == 0) return;
            openingBrowser = true;
            OpenBrowser.Text = "Opening...";
            OpenBrowser.Enabled = false;
            try
            {
                foreach (var account in accounts)
                {
                    if (IsDisposed || Disposing) return;
                    await new AccountBrowser().OpenAccountBrowserSafeAsync(account, null, null, null);
                }
            }
            finally
            {
                openingBrowser = false;
                if (!IsDisposed)
                {
                    OpenBrowser.Text = "Open Browser";
                    UpdateAccountStatus();
                }
            }
        }

        private readonly HashSet<long> activePurchases = new HashSet<long>();

        private async void buyRogueLineageToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var accounts = AccountsView.SelectedObjects.Cast<Account>().Where(account => !activePurchases.Contains(account.UserID)).ToList();
            if (accounts.Count == 0) return;
            string selection = accounts.Count == 1
                ? (HideUsernamesCheckbox.Checked ? "the selected account" : accounts[0].Username)
                : $"{accounts.Count} selected accounts";
            string message = $"Buy Rogue Lineage for {selection}?\n\nThis will spend Robux on each account that can purchase access.";
            if (Utilities.ShowMessage(this, message, "Buy Rogue Lineage", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;

            await Task.WhenAll(accounts.Select(async account =>
            {
                if (!activePurchases.Add(account.UserID)) return;
                try
                {
                    await new AccountBrowser().OpenAccountBrowserSafeAsync(account, RogueLineage.Url, null, RogueLineage.PurchaseAsync);
                }
                finally { activePurchases.Remove(account.UserID); }
            }));
        }

        private void customURLToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (Uri.TryCreate(ShowDialog("URL", "Open Browser"), UriKind.Absolute, out Uri Link))
                foreach (Account account in AccountsView.SelectedObjects)
                    new AccountBrowser(account, Link.ToString(), string.Empty);
        }

        private void URLJSToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!Utilities.YesNoPrompt("Warning", "Your accounts may be at risk using this feature", "Do not paste in javascript unless you know what it does, your account's cookies can easily be logged through javascript.\n\nPress Yes to continue", true)) return;

            if (Uri.TryCreate(ShowDialog("URL", "Open Browser"), UriKind.Absolute, out Uri Link))
            {
                string Script = ShowDialog("Javascript", "Open Browser", big: true);

                foreach (Account account in AccountsView.SelectedObjects)
                    new AccountBrowser(account, Link.ToString(), Script);
            }
        }

        private void joinGroupToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (Uri.TryCreate(ShowDialog("Group Link", "Open Browser"), UriKind.Absolute, out Uri Link))
            {
                foreach (Account account in AccountsView.SelectedObjects)
                    new AccountBrowser(account, Link.ToString(), PostNavigation: async (cdp) =>
                    {
                        if (await cdp.WaitForSelectorAsync("#group-join-button, .actions-btn-container .actions-btn", 40))
                            await cdp.EvalAsync("var b = document.querySelector('#group-join-button, .actions-btn-container .actions-btn'); if (b) b.click();");
                    });
            }
        }

        private void customURLJSToolStripMenuItem_Click(object sender, EventArgs e)
        {
            int Count = 1;

            if (ModifierKeys == Keys.Shift)
                int.TryParse(ShowDialog("Amount (Limited to 15)", "Launch Browser", "1"), out Count);

            if (Uri.TryCreate(ShowDialog("URL", "Launch Browser", "https://roblox.com/"), UriKind.Absolute, out Uri Link))
            {
                string Script = ShowDialog("Javascript", "Launch Browser", big: true);

                var Size = new System.Numerics.Vector2(550, 440);
                AccountBrowser.CreateGrid(Size);

                for (int i = 0; i < Math.Min(Count, 15); i++) {
                    var Browser = new AccountBrowser() { Size = Size, Index = i };

                    _ = Browser.LaunchBrowser(Url: Link.ToString(), Script: Script, WatchLogin: true);
                }
            }
        }

        private void copyProfileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            List<string> Profiles = new List<string>();

            foreach (Account account in AccountsView.SelectedObjects)
                Profiles.Add($"https://www.roblox.com/users/{account.UserID}/profile");

            Clipboard.SetText(string.Join("\n", Profiles));
        }

        private void viewFieldsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (SelectedAccount == null) return;

            FieldsForm.View(SelectedAccount);
        }

        private void SaveToAccount_Click(object sender, EventArgs e)
        {
            if (ModifierKeys == Keys.Shift)
            {
                List<Account> HasSaved = new List<Account>();

                foreach (Account account in AccountsList)
                    if (account.Fields.ContainsKey("SavedPlaceId") || account.Fields.ContainsKey("SavedJobId"))
                        HasSaved.Add(account);

                if (HasSaved.Count > 0 && Utilities.ShowMessage($"Are you sure you want to remove {HasSaved.Count} saved Place Ids?", "Rogue Account Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.OK)
                    foreach (Account account in HasSaved)
                    {
                        account.RemoveField("SavedPlaceId");
                        account.RemoveField("SavedJobId");
                    }
            }

            foreach (Account account in AccountsView.SelectedObjects)
            {
                if (string.IsNullOrEmpty(PlaceID.Text) && string.IsNullOrEmpty(JobID.Text))
                {
                    account.RemoveField("SavedPlaceId");
                    account.RemoveField("SavedJobId");

                    return;
                }

                string PlaceId = CurrentPlaceId;

                if (JobID.Text.Contains("privateServerLinkCode") && Regex.IsMatch(JobID.Text, @"\/games\/(\d+)\/"))
                    PlaceId = Regex.Match(CurrentJobId, @"\/games\/(\d+)\/").Groups[1].Value;

                account.SetField("SavedPlaceId", PlaceId);
                account.SetField("SavedJobId", JobID.Text);
            }
        }

        private void AccountsView_ModelCanDrop(object sender, ModelDropEventArgs e)
        {
            if (e.SourceModels[0] != null && e.SourceModels[0] is Account) e.Effect = DragDropEffects.Move;
        }

        private void AccountsView_ModelDropped(object sender, ModelDropEventArgs e)
        {
            if (e.TargetModel == null || e.SourceModels.Count == 0) return;

            Account droppedOn = e.TargetModel as Account;

            int Index = e.DropTargetIndex;

            for (int i = e.SourceModels.Count; i > 0; i--)
            {
                if (!(e.SourceModels[i - 1] is Account dragged)) continue;

                dragged.Group = droppedOn.Group;

                AccountsList.Remove(dragged);
                AccountsList.Insert(Index, dragged);
            }

            RefreshView(e.SourceModels[e.SourceModels.Count - 1]);
            SaveAccounts();
        }

        private void sortAlphabeticallyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DialogResult result = Utilities.ShowMessage($"Are you sure you want to sort every account alphabetically?", "Rogue Account Manager", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (result == DialogResult.Yes)
            {
                AccountsList = AccountsList.OrderByDescending(x => x.Username.All(char.IsDigit)).ThenByDescending(x => x.Username.Any(char.IsLetter)).ThenBy(x => x.Username).ToList();

                AccountsView.SetObjects(AccountsList);
                AccountsView.BuildGroups();
            }
        }

        private async void quickLogInToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (SelectedAccount == null) return;

            if (!Utilities.YesNoPrompt("Quick Log In", "Only enter codes that you requested\nNever enter another user's code", $"Do you understand?", SaveIfNo: false))
                return;

            if (Clipboard.ContainsText() && Clipboard.GetText() is string ClipCode && ClipCode.Length == 6 && await SelectedAccount.QuickLogIn(ClipCode))
                return;

            string Code = ShowDialog("Code", "Quick Log In");

            if (Code.Length != 6) { Utilities.ShowMessage("Quick Log In codes requires 6 characters", "Quick Log In", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }

            await SelectedAccount.QuickLogIn(Code);
        }

        private void toggleToolStripMenuItem_Click(object sender, EventArgs e)
        {
            AccountsView.ShowGroups = !AccountsView.ShowGroups;

            if (AccountsView.HeaderStyle != ColumnHeaderStyle.None) AccountsView.HeaderStyle = AccountsView.ShowGroups ? ColumnHeaderStyle.Nonclickable : ColumnHeaderStyle.Clickable;

            AccountsView.BuildGroups();
        }

        private void EditTheme_Click(object sender, EventArgs e)
        {
            if (ThemeForm != null && ThemeForm.Visible)
            {
                ThemeForm.Hide();
                return;
            }

            ThemeForm.Show();
        }

        private void LaunchNexus_Click(object sender, EventArgs e)
        {
            if (ControlForm != null)
            {
                ControlForm.Top = Bottom;
                ControlForm.Left = Left;
                ControlForm.Show();
                ControlForm.BringToFront();
            }
            else
            {
                ControlForm = new AccountControl
                {
                    StartPosition = FormStartPosition.Manual,
                    Top = Bottom,
                    Left = Left
                };
                ControlForm.Show();
                ControlForm.ApplyTheme();
            }
        }

        private async Task LaunchAccounts(List<Account> Accounts, long PlaceID, string JobID, bool FollowUser = false, bool VIPServer = false)
        {
            int Delay = General.Exists("AccountJoinDelay") ? General.Get<int>("AccountJoinDelay") : 8;

            bool AsyncJoin = General.Get<bool>("AsyncJoin");
            CancellationTokenSource Token = LauncherToken;
            var failures = new List<string>();

            foreach (Account account in Accounts)
            {
                if (Token.IsCancellationRequested) break;

                long PlaceId = PlaceID;
                string JobId = JobID;

                if (!FollowUser)
                {
                    if (!string.IsNullOrEmpty(account.GetField("SavedPlaceId")) && long.TryParse(account.GetField("SavedPlaceId"), out long PID)) PlaceId = PID;
                    if (!string.IsNullOrEmpty(account.GetField("SavedJobId"))) JobId = account.GetField("SavedJobId");
                }

                bool waitForLaunch = AsyncJoin && account != Accounts.Last();
                string result = await account.JoinServer(PlaceId, JobId, FollowUser, VIPServer, waitForLaunch: waitForLaunch ? Token.Token : default);
                if (result != "Success") failures.Add($"{account.Username} - {result}");

                if (Token.IsCancellationRequested || account == Accounts.Last()) break;
                if (Delay > 0 && (!AsyncJoin || result != "Success"))
                {
                    try { await Task.Delay(Delay * 1000, Token.Token); }
                    catch (OperationCanceledException) { break; }
                }
            }

            if (failures.Count > 0) Utilities.ShowMessage(string.Join("\n", failures), FollowUser ? "Follow" : "Join Game");
        }

        public void CancelLaunching()
        {
            if (LauncherToken != null && !LauncherToken.IsCancellationRequested)
                LauncherToken.Cancel();
        }

        private void infoToolStripMenuItem1_Click(object sender, EventArgs e) =>
            Utilities.ShowMessage("Rogue Account Manager (based on Roblox Account Manager by ic3w0lf) under the GNU GPLv3 license.", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);

        private void groupsToolStripMenuItem_Click(object sender, EventArgs e) =>
            Utilities.ShowMessage("Groups can be sorted by naming them a number then whatever you want.\nFor example: You can put Group Apple on top by naming it '001 Apple' or '1Apple'.\nThe numbers will be hidden from the name but will be correctly sorted depending on the number.\nAccounts can also be dragged into groups.", "Rogue Account Manager", MessageBoxButtons.OK, MessageBoxIcon.Information);

        private void ImportFolderButton_Click(object sender, EventArgs e)
        {
            using FolderBrowserDialog dialog = new FolderBrowserDialog
            {
                Description = "Select your previous Roblox Account Manager folder",
                ShowNewFolderButton = false
            };

            if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrWhiteSpace(dialog.SelectedPath))
                return;

            string selectedDir = Path.GetFullPath(dialog.SelectedPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string currentDir = Path.GetFullPath(Environment.CurrentDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (string.Equals(selectedDir, currentDir, StringComparison.OrdinalIgnoreCase))
            {
                Utilities.ShowMessage("Select a different folder than the current Rogue Account Manager folder.", "Import Old Data", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string accountFile = Path.Combine(selectedDir, "AccountData.json");

            if (!File.Exists(accountFile))
            {
                string backupFile = Path.Combine(selectedDir, "AccountData.json.backup");
                if (File.Exists(backupFile))
                    accountFile = backupFile;
                else
                    accountFile = null;
            }

            string[] companionFiles =
            {
                "RecentGames.json",
                "FavoriteGames.json",
                "AccountControlData.json",
                "CustomClientAppSettings.json",
                "BrowserConfig.json",
                "proxies.txt"
            };

            bool hasCompanion = companionFiles.Any(f => File.Exists(Path.Combine(selectedDir, f)));

            if (accountFile == null && !hasCompanion)
            {
                Utilities.ShowMessage("No AccountData.json or compatible data files were found in the selected folder.", "Import Old Data", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int added = 0;
            int updated = 0;

            if (accountFile != null)
            {
                byte[] data = File.ReadAllBytes(accountFile);
                List<Account> importedAccounts = null;

                if (data.Length >= Cryptography.RAMHeader.Length && new ReadOnlySpan<byte>(data, 0, Cryptography.RAMHeader.Length).SequenceEqual(Cryptography.RAMHeader))
                {
                    byte[] unlockedHash = null;

                    while (true)
                    {
                        string password = PromptPasswordDialog("Import Old Data", "This AccountData.json is password-locked. Enter the password:");

                        if (password == null)
                            return;

                        try
                        {
                            byte[] candidateHash = CryptoHash.Hash(password);
                            byte[] decrypted = Cryptography.Decrypt(data, candidateHash);
                            importedAccounts = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(decrypted));
                            unlockedHash = candidateHash;
                            break;
                        }
                        catch
                        {
                            Utilities.ShowMessage("Incorrect password, please try again.", "Import Old Data", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }

                    bool keepPasswordLock = Utilities.YesNoPrompt("Rogue Account Manager", "Keep password lock?", "Do you still want your account data to be password-locked?", false);

                    PasswordHash = keepPasswordLock
                        ? new ReadOnlyMemory<byte>(ProtectedData.Protect(unlockedHash, Array.Empty<byte>(), DataProtectionScope.CurrentUser))
                        : Array.Empty<byte>();
                }
                else if (data.Length > 0)
                {
                    try
                    {
                        byte[] unprotected = ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
                        importedAccounts = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(unprotected));
                    }
                    catch
                    {
                        try
                        {
                            importedAccounts = JsonConvert.DeserializeObject<List<Account>>(Encoding.UTF8.GetString(data));
                        }
                        catch
                        {
                            Utilities.ShowMessage("Failed to read AccountData.json from the selected folder.", "Import Old Data", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                    }
                }

                if (importedAccounts != null)
                {
                    foreach (Account imported in importedAccounts)
                    {
                        if (imported == null || imported.UserID <= 0)
                            continue;

                        Account existing = AccountsList.FirstOrDefault(a => a.UserID == imported.UserID);

                        if (existing != null)
                        {
                            if (!string.IsNullOrEmpty(imported.SecurityToken)) existing.SecurityToken = imported.SecurityToken;
                            if (!string.IsNullOrEmpty(imported.Username)) existing.Username = imported.Username;
                            if (!string.IsNullOrEmpty(imported.Password)) existing.Password = imported.Password;
                            if (!string.IsNullOrEmpty(imported.Alias)) existing.Alias = imported.Alias;
                            if (!string.IsNullOrEmpty(imported.Description)) existing.Description = imported.Description;
                            if (!string.IsNullOrEmpty(imported.Group)) existing.Group = imported.Group;
                            if (!string.IsNullOrEmpty(imported.BrowserTrackerID)) existing.BrowserTrackerID = imported.BrowserTrackerID;
                            if (imported.LastUse > existing.LastUse) existing.LastUse = imported.LastUse;

                            if (imported.Fields != null)
                            {
                                existing.Fields ??= new Dictionary<string, string>();
                                foreach (var kv in imported.Fields)
                                    if (!existing.Fields.ContainsKey(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                                        existing.Fields[kv.Key] = kv.Value;
                            }

                            updated++;
                        }
                        else
                        {
                            imported.Fields ??= new Dictionary<string, string>();
                            AccountsList.Add(imported);
                            added++;
                        }
                    }

                    if (AccountsList.Count > 0)
                    {
                        LastValidAccount = AccountsList.OrderByDescending(a => a.LastUse).First();
                        AccountsView.SetObjects(AccountsList);
                        RefreshView();
                    }

                    SaveAccounts(true, true);
                }
            }

            int copiedFiles = 0;

            foreach (string fileName in companionFiles)
            {
                string src = Path.Combine(selectedDir, fileName);
                string dst = Path.Combine(Environment.CurrentDirectory, fileName);

                if (File.Exists(src) && !File.Exists(dst))
                {
                    try
                    {
                        File.Copy(src, dst, false);
                        copiedFiles++;
                    }
                    catch { }
                }
            }

            if ((RecentGames == null || RecentGames.Count == 0) && File.Exists(RecentGamesFilePath))
                LoadRecentGames();

            string summary = $"Imported {added} account(s)";
            if (updated > 0) summary += $", updated {updated} existing account(s)";
            if (copiedFiles > 0) summary += $", and copied {copiedFiles} data file(s)";
            summary += ".";

            Utilities.ShowMessage(summary, "Import Old Data", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static string PromptPasswordDialog(string caption, string promptText)
        {
            using Form prompt = new Form
            {
                Width = 380,
                Height = 150,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                MaximizeBox = false,
                MinimizeBox = false,
                ShowIcon = false,
                Text = caption,
                StartPosition = FormStartPosition.CenterParent,
                BackColor = ThemeEditor.FormsBackground,
                ForeColor = ThemeEditor.FormsForeground
            };

            SetDarkBar(prompt.Handle);

            Label label = new Label
            {
                Left = 14,
                Top = 12,
                MaximumSize = new Size(336, 0),
                AutoSize = true,
                Text = promptText,
                BackColor = ThemeEditor.LabelTransparent ? Color.Transparent : ThemeEditor.LabelBackground,
                ForeColor = ThemeEditor.LabelForeground
            };

            TextBox input = new TextBox
            {
                Left = 14,
                Top = 44,
                Width = 336,
                PasswordChar = '*',
                BackColor = ThemeEditor.TextBoxesBackground,
                ForeColor = ThemeEditor.TextBoxesForeground
            };

            Button okButton = new Button
            {
                Text = "OK",
                Left = 190,
                Top = 78,
                Width = 76,
                DialogResult = DialogResult.OK,
                FlatStyle = ThemeEditor.ButtonStyle,
                BackColor = ThemeEditor.ButtonsBackground,
                ForeColor = ThemeEditor.ButtonsForeground
            };
            okButton.FlatAppearance.BorderColor = ThemeEditor.ButtonsBorder;

            Button cancelButton = new Button
            {
                Text = "Cancel",
                Left = 274,
                Top = 78,
                Width = 76,
                DialogResult = DialogResult.Cancel,
                FlatStyle = ThemeEditor.ButtonStyle,
                BackColor = ThemeEditor.ButtonsBackground,
                ForeColor = ThemeEditor.ButtonsForeground
            };
            cancelButton.FlatAppearance.BorderColor = ThemeEditor.ButtonsBorder;

            prompt.Controls.Add(label);
            prompt.Controls.Add(input);
            prompt.Controls.Add(okButton);
            prompt.Controls.Add(cancelButton);
            prompt.AcceptButton = okButton;
            prompt.CancelButton = cancelButton;
            prompt.Rescale();

            return prompt.ShowDialog(Instance) == DialogResult.OK ? input.Text : null;
        }

        private void ConfigButton_Click(object sender, EventArgs e)
        {
            SettingsForm ??= new SettingsForm();

            if (SettingsForm.Visible)
            {
                SettingsForm.WindowState = FormWindowState.Normal;
                SettingsForm.BringToFront();
            }
            else
                SettingsForm.Show();

            SettingsForm.StartPosition = FormStartPosition.Manual;
            SettingsForm.Top = Top;
            SettingsForm.Left = Right;
        }

        private void HistoryIcon_MouseHover(object sender, EventArgs e) => RGForm.ShowForm();

        private void ShuffleIcon_Click(object sender, EventArgs e)
        {
            ShuffleJobID = !ShuffleJobID;

            if (sender != null)
            {
                General.Set("ShuffleJobId", ShuffleJobID ? "true" : "false");
                IniSettings.Save("RAMSettings.ini");
            }

            if (ShuffleJobID)
                if (ThemeEditor.LightImages)
                    ShuffleIcon.ColorImage(87, 245, 102);
                else
                    ShuffleIcon.ColorImage(57, 152, 22);
            else
            {
                if (BackColor.GetBrightness() < 0.5)
                    ShuffleIcon.ColorImage(255, 255, 255);
                else
                    ShuffleIcon.ColorImage(0, 0, 0);
            }
        }

        private void ShowDetailsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!Directory.Exists(Path.Combine(Environment.CurrentDirectory, "AccountDumps")))
                Directory.CreateDirectory(Path.Combine(Environment.CurrentDirectory, "AccountDumps"));

            foreach (Account Account in AccountsView.SelectedObjects)
            {
                Task.Run(async () =>
                {
                    var UserInfo = await Account.GetUserInfo();
                    double AccountAge = -1;

                    if (DateTime.TryParse(UserInfo["created"].Value<string>(), out DateTime CreationTime))
                        AccountAge = (DateTime.UtcNow - CreationTime).TotalDays;

                    StringBuilder builder = new StringBuilder();

                    builder.AppendLine($"Username: {Account.Username}");
                    builder.AppendLine($"UserId: {Account.UserID}");
                    builder.AppendLine($"Robux: {await Account.GetRobux()}");
                    builder.AppendLine($"Account Age: {(AccountAge >= 0 ? $"{AccountAge:F1}" : "UNKNOWN")}");
                    builder.AppendLine($"Email Status: {await Account.GetEmailJSON()}");
                    builder.AppendLine($"User Info: {UserInfo}");
                    builder.AppendLine($"Other: {await Account.GetMobileInfo()}");
                    builder.AppendLine($"Fields: {JsonConvert.SerializeObject(Account.Fields)}");

                    string FileName = Path.Combine(Environment.CurrentDirectory, "AccountDumps", Account.Username + ".txt");

                    File.WriteAllText(FileName, builder.ToString());

                    Process.Start(FileName);
                });
            }
        }

        CancellationTokenSource PresenceCancellationToken;

        private void AccountsView_Scroll(object sender, ScrollEventArgs e)
        {
            PresenceCancellationToken?.Cancel();
            if (!General.Get<bool>("ShowPresence")) return;

            PresenceCancellationToken = new CancellationTokenSource();
            var Token = PresenceCancellationToken.Token;

            Task.Run(async () =>
            {
                await Task.Delay(3500); // Wait until the user has stopped scrolling before updating account presence

                if (Token.IsCancellationRequested)
                    return;

                AccountsView.InvokeIfRequired(async () => await UpdatePresence());
            }, PresenceCancellationToken.Token);
        }

        private async Task UpdatePresence()
        {
            if (!General.Get<bool>("ShowPresence")) return;

            List<Account> VisibleAccounts = new List<Account>();

            var Bounds = AccountsView.ClientRectangle;
            int Padding = (int)(AccountsView.HeaderStyle == ColumnHeaderStyle.None ? 4f * Program.Scale : 20f * Program.Scale);

            for (int Y = Padding; Y < Bounds.Height - (Padding / 2); Y += (int)(6f * Program.Scale))
            {
                var Item = AccountsView.GetItemAt(4, Y);

                if (Item != null && AccountsView.GetModelObject(Item.Index) is Account account && !VisibleAccounts.Contains(account))
                    VisibleAccounts.Add(account);
            }

            try { await Presence.UpdatePresence(VisibleAccounts.Select(account => account.UserID).ToArray()); } catch { }
        }

        private void JobID_Click( object sender, EventArgs e )
        {
            JobID.SelectAll(); // Allows quick replacing of the JobID with a click and ctrl-v.
        }

        private void PlaceID_Click( object sender, EventArgs e )
        {
            PlaceID.SelectAll(); // Allows quick replacing of the PlaceID with a click and ctrl-v.
        }
    }
}
