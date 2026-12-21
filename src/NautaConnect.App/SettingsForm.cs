using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using NautaConnect.Core;

namespace NautaConnect.App;

/// <summary>Credentials, language, start with Windows and auto-reconnect preferences.</summary>
internal sealed class SettingsForm : Form
{
    private const int FieldWidth = 340;

    private readonly SessionStore _store;
    private readonly Palette _palette = Theme.Current;
    private readonly InputBox _username = new(FieldWidth);
    private readonly InputBox _password = new(FieldWidth, password: true);
    private readonly SegmentedControl _language;
    private readonly ToggleSwitch _startWithWindows;
    private readonly ToggleSwitch _autoReconnect;
    private readonly Label _intervalLabel;
    private readonly SegmentedControl _interval;

    public SettingsForm(SessionStore store)
    {
        _store = store;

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

        _username.Box.AccessibleName = FieldName(L10nKey.UsernameLabel);
        _password.Box.AccessibleName = FieldName(L10nKey.PasswordLabel);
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

        Add(stack, FieldLabel(FieldName(L10nKey.UsernameLabel)), 6);
        Add(stack, _username, 14);
        Add(stack, FieldLabel(FieldName(L10nKey.PasswordLabel)), 6);
        Add(stack, _password, 14);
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

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyTitleBar(Handle);
        ApplyPlaceholders();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        (_store.Username.Length == 0 ? _username.Box : _password.Box).Select();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Do not keep the typed password around in a closed window.
        _password.Box.Clear();
        base.OnFormClosed(e);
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
        _username.Box.Text = _store.Username;
        _language.SelectedIndex = Math.Max(0, LanguageExtensions.All.ToList().IndexOf(_store.Language));
        _startWithWindows.Checked = StartupRegistration.IsEnabled;
        _autoReconnect.Checked = _store.AutoReconnect;
        int intervalIndex = ReconnectPolicy.SupportedIntervals.ToList().IndexOf(_store.AutoReconnectIntervalSeconds);
        _interval.SelectedIndex = intervalIndex >= 0 ? intervalIndex : 1;
        UpdateIntervalState();
    }

    /// <summary>
    /// The stored password is never loaded into the window; a placeholder shows
    /// that one exists, and leaving the field empty keeps it.
    /// </summary>
    private void ApplyPlaceholders()
    {
        string username = _store.Username;
        bool hasStoredPassword = username.Length > 0 && WindowsCredentialStore.LoadPassword(username) != null;
        _password.SetPlaceholder(hasStoredPassword ? "••••••••" : string.Empty);
        _username.SetPlaceholder("usuario@nauta.com.cu");
    }

    private void UpdateIntervalState()
    {
        _interval.Enabled = _autoReconnect.Checked;
        _intervalLabel.Enabled = _autoReconnect.Checked;
    }

    private void Save()
    {
        string username = _username.Box.Text.Trim();
        try
        {
            _store.Username = username;
            if (username.Length > 0 && _password.Box.Text.Length > 0
                && !WindowsCredentialStore.SavePassword(username, _password.Box.Text))
            {
                Dialogs.ShowError(L10n.T(L10nKey.PasswordNotSaved));
                return;
            }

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
