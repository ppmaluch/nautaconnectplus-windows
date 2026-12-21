using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

/// <summary>Saved accounts, language, start with Windows and auto-reconnect preferences.</summary>
internal sealed class SettingsForm : Form
{
    private const int FieldWidth = 340;

    private readonly SessionStore _store;
    private readonly Func<string?> _accountInUse;
    private readonly Func<Task<bool>> _endSession;
    private readonly Palette _palette = Theme.Current;
    private readonly FlowLayoutPanel _accounts;
    private readonly SegmentedControl _language;
    private readonly ToggleSwitch _startWithWindows;
    private readonly ToggleSwitch _autoReconnect;
    private readonly Label _intervalLabel;
    private readonly SegmentedControl _interval;

    /// <param name="store">Where settings and the account list are kept.</param>
    /// <param name="accountInUse">The account of the live session (connected, connecting or reconnecting), or null.</param>
    /// <param name="endSession">Ends the live session; false when it is still live afterwards.</param>
    public SettingsForm(SessionStore store, Func<string?> accountInUse, Func<Task<bool>> endSession)
    {
        _store = store;
        _accountInUse = accountInUse;
        _endSession = endSession;

        SuspendLayout();
        AutoScaleMode = AutoScaleMode.None;
        Font = Theme.Body();
        BackColor = _palette.Window;
        ForeColor = _palette.Text;
        Text = L10n.T(L10nKey.SettingsTitle);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(Theme.Px(24), Theme.Px(20), Theme.Px(24), Theme.Px(20));

        _accounts = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(Theme.Px(FieldWidth), 0),
            BackColor = _palette.Window,
        };
        var addAccount = new FlatButton(ButtonKind.Secondary, L10n.T(L10nKey.AddAccount), "\uE710");
        addAccount.Click += (_, _) => AddAccount();
        _language = new SegmentedControl(LanguageExtensions.All.Select(l => l.DisplayName()).ToArray())
        {
            AccessibleName = FieldName(L10nKey.LanguageLabel),
        };
        _startWithWindows = new ToggleSwitch(L10n.T(L10nKey.LaunchAtLogin));
        _autoReconnect = new ToggleSwitch(L10n.T(L10nKey.AutoReconnect));
        _autoReconnect.CheckedChanged += (_, _) => UpdateIntervalState();
        _intervalLabel = FieldLabel(FieldName(L10nKey.AutoReconnectInterval));
        _interval = new SegmentedControl(ReconnectPolicy.SupportedIntervals.Select(FormatInterval).ToArray())
        {
            AccessibleName = FieldName(L10nKey.AutoReconnectInterval),
        };

        var save = new FlatButton(ButtonKind.Primary, L10n.T(L10nKey.Save));
        save.Size = new Size(Math.Max(save.Width, Theme.Px(110)), Theme.Px(36));
        save.Anchor = AnchorStyles.Right;
        save.Click += (_, _) => Save();
        AcceptButton = save;

        var stack = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Fill,
            BackColor = _palette.Window,
        };

        Add(stack, FieldLabel(L10n.T(L10nKey.Accounts)), 6);
        Add(stack, _accounts, 4);
        Add(stack, addAccount, 22);
        Add(stack, FieldLabel(FieldName(L10nKey.LanguageLabel)), 6);
        Add(stack, _language, 20);
        Add(stack, _startWithWindows, 6);
        Add(stack, _autoReconnect, 8);

        // The interval belongs to auto-reconnect, so it sits indented under its switch.
        _intervalLabel.Margin = new Padding(Theme.Px(52), 0, 0, Theme.Px(6));
        _interval.Margin = new Padding(Theme.Px(52), 0, 0, Theme.Px(24));
        stack.Controls.Add(_intervalLabel);
        stack.Controls.Add(_interval);
        stack.Controls.Add(save);

        Controls.Add(stack);
        ResumeLayout(false);
        PerformLayout();

        LoadValues();
    }

    /// <summary>Raised after the settings were stored.</summary>
    public event EventHandler? Saved;

    /// <summary>Raised when an account is added, removed or selected; these apply at once, without Save.</summary>
    public event EventHandler? AccountsChanged;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTitleBar(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
    }

    private static string FieldName(L10nKey key) => L10n.T(key).TrimEnd(':');

    private static void Add(FlowLayoutPanel stack, Control control, int gapBelow)
    {
        control.Margin = new Padding(0, 0, 0, Theme.Px(gapBelow));
        stack.Controls.Add(control);
    }

    private Label FieldLabel(string text) => new()
    {
        Text = text,
        AutoSize = true,
        UseMnemonic = false,
        Font = Theme.Body(9.25f),
        ForeColor = _palette.Muted,
        BackColor = _palette.Window,
    };

    private static string FormatInterval(int seconds) =>
        seconds < 60
            ? seconds + " " + L10n.T(L10nKey.SecondsShort)
            : seconds / 60 + " " + L10n.T(L10nKey.MinutesUnit);

    private void LoadValues()
    {
        ShowAccounts();
        _language.SelectedIndex = Math.Max(0, LanguageExtensions.All.ToList().IndexOf(_store.Language));
        _startWithWindows.Checked = StartupRegistration.IsEnabled;
        _autoReconnect.Checked = _store.AutoReconnect;
        int intervalIndex = ReconnectPolicy.SupportedIntervals.ToList().IndexOf(_store.AutoReconnectIntervalSeconds);
        _interval.SelectedIndex = intervalIndex >= 0 ? intervalIndex : 1;
        UpdateIntervalState();
    }

    /// <summary>
    /// Rebuilds the account rows. The checked row is the account that connects next.
    /// Stored passwords are never loaded into the window.
    /// </summary>
    public void ShowAccounts()
    {
        _accounts.SuspendLayout();
        foreach (Control old in _accounts.Controls.Cast<Control>().ToArray())
        {
            _accounts.Controls.Remove(old);
            old.Dispose();
        }

        string selected = _store.Username;
        foreach (string account in _store.Accounts)
        {
            string name = account;
            var row = new AccountRow(
                name,
                FieldWidth,
                L10n.T(L10nKey.ChangePassword),
                L10n.T(L10nKey.RemoveAccount),
                () => ChangePassword(name),
                () => RemoveAccount(name))
            {
                Margin = new Padding(0, 0, 0, Theme.Px(6)),
                Checked = string.Equals(name, selected, StringComparison.OrdinalIgnoreCase),
            };
            row.CheckedChanged += (_, _) =>
            {
                if (row.Checked && _store.SelectAccount(name))
                {
                    AccountsChanged?.Invoke(this, EventArgs.Empty);
                }
            };
            _accounts.Controls.Add(row);
        }

        if (_accounts.Controls.Count == 0)
        {
            Label empty = FieldLabel(L10n.T(L10nKey.NoAccounts));
            empty.Font = Theme.Body();
            empty.Margin = new Padding(0, Theme.Px(2), 0, Theme.Px(8));
            _accounts.Controls.Add(empty);
        }
        _accounts.ResumeLayout(true);

        // Start on the selected account, so opening the window never changes the selection.
        Control? start = _accounts.Controls.OfType<AccountRow>().FirstOrDefault(r => r.Checked);
        ActiveControl = start ?? AcceptButton as Control;
    }

    private void AddAccount()
    {
        (string Username, string Password)? entry = Dialogs.AskAccount(null);
        if (entry == null)
        {
            return;
        }

        // Adding an account that is already saved replaces its password.
        string? saved = _store.FindAccount(entry.Value.Username);
        string username = saved ?? entry.Value.Username;
        if (StorePassword(username, entry.Value.Password)
            && !Apply(() => _store.AddAccount(username))
            && saved == null)
        {
            // The account could not be listed: do not leave its password behind.
            WindowsCredentialStore.DeletePassword(username);
        }
    }

    private void ChangePassword(string account)
    {
        (string Username, string Password)? entry = Dialogs.AskAccount(account);
        if (entry != null)
        {
            StorePassword(account, entry.Value.Password);
        }
    }

    private async void RemoveAccount(string account)
    {
        if (IsInUse(account))
        {
            // The live session needs this account's password to reconnect, so the
            // account can only go once that session has ended.
            bool disconnect = Dialogs.ChooseSecond(
                string.Format(L10n.T(L10nKey.AccountInUse), account),
                L10n.T(L10nKey.Cancel),
                L10n.T(L10nKey.DisconnectAndRemove));
            if (!disconnect)
            {
                return;
            }

            bool ended;
            try
            {
                ended = await _endSession();
            }
            catch (Exception ex)
            {
                Dialogs.ShowError(ex.Message);
                return;
            }
            if (!ended || IsInUse(account))
            {
                // Still connected (for example the portal did not confirm the logout): keep the account.
                return;
            }
        }
        else
        {
            bool confirmed = Dialogs.ChooseSecond(
                string.Format(L10n.T(L10nKey.RemoveAccountConfirm), account),
                L10n.T(L10nKey.Cancel),
                L10n.T(L10nKey.Remove));
            if (!confirmed)
            {
                return;
            }
        }

        // The password goes first: if the list cannot be updated, the account
        // stays visible without a password instead of leaving a hidden password.
        WindowsCredentialStore.DeletePassword(account);
        if (IsDisposed)
        {
            // The window was closed while the session was ending.
            _store.RemoveAccount(account);
            return;
        }
        Apply(() => _store.RemoveAccount(account));
    }

    private bool IsInUse(string account) =>
        string.Equals(_accountInUse(), account, StringComparison.OrdinalIgnoreCase);

    private static bool StorePassword(string account, string password)
    {
        if (WindowsCredentialStore.SavePassword(account, password))
        {
            return true;
        }
        Dialogs.ShowError(L10n.T(L10nKey.PasswordNotSaved));
        return false;
    }

    /// <summary>Runs a change to the account list, shows it and tells the tray. False when it failed.</summary>
    private bool Apply(Action change)
    {
        bool applied = true;
        try
        {
            change();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is System.IO.IOException)
        {
            applied = false;
            Dialogs.ShowError(ex.Message);
        }

        // Rebuilding disposes the rows, and this may run inside a click on one
        // of their buttons, so it waits until that click has finished.
        BeginInvoke(new Action(() =>
        {
            ShowAccounts();
            AccountsChanged?.Invoke(this, EventArgs.Empty);
        }));
        return applied;
    }

    private void UpdateIntervalState()
    {
        _interval.Enabled = _autoReconnect.Checked;
    }

    private void Save()
    {
        try
        {
            Language language = LanguageExtensions.All[_language.SelectedIndex];
            _store.Language = language;
            L10n.Language = language;
            _store.AutoReconnect = _autoReconnect.Checked;
            _store.AutoReconnectIntervalSeconds = ReconnectPolicy.SupportedIntervals[_interval.SelectedIndex];
            StartupRegistration.SetEnabled(_startWithWindows.Checked);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is System.IO.IOException)
        {
            Dialogs.ShowError(ex.Message);
            return;
        }

        Saved?.Invoke(this, EventArgs.Empty);

        // The language may have changed; the window is rebuilt the next time it opens.
        Close();
    }
}
